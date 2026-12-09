# Sheeter — Architecture Plan

## Overview

Sheeter is a C# WPF desktop application that:

1. Loads multiple Excel spreadsheets
2. Joins them on two matching ID fields
3. Filters the joined rows (empty, not empty, equals, gt, lt, date before/after, etc.)
4. Runs one or more pluggable **actions** against the resulting rows — starting with generating HTML mail-merge emails (Scriban templating, output as `.eml`/`.html` for manual review — no automatic sending), with webhook push and spreadsheet export planned as additional action types
5. Saves the full configuration (data sources, join, filter, actions) and templates to disk for reuse

**Stack:** .NET 8, WPF, ClosedXML (Excel read/write), Scriban (templating), CommunityToolkit.Mvvm, System.Text.Json (config persistence), MailKit/MimeKit (`.eml` generation).

## Decisions locked in

- **App type:** WPF desktop app
- **Sending:** Generate only — produces `.eml`/`.html` files for manual review/send, no direct SMTP/Outlook/Graph integration in v1
- **Templating engine:** Scriban (sandboxed by default — matters since templates are user-authored and saved/shared)
- **Input formats:** Excel (`.xlsx`) only, via ClosedXML

## Core pipeline

```
DataSources → Join → Filter → MergeResult (ordered rows + column schema)
                                     │
                                     ▼
                         one or more IMergeAction instances
                    (Email generation, Webhook push, Spreadsheet export, …)
```

The join/filter stages don't know or care what happens to the rows afterward — they just produce a `MergeResult`. Everything downstream is an **action**. This keeps future output types (webhook push, spreadsheet export, etc.) from requiring a rewrite of the core pipeline.

## Domain model

```
DataSource       — one loaded spreadsheet: file path, sheet name, column list, rows (as dictionaries)
JoinDefinition   — LeftSource, RightSource, LeftKeyField, RightKeyField, JoinType (inner/left)
                   → supports chaining (join result of A+B against C) via a JoinNode tree
FilterCondition  — Field, Operator (Equals, NotEquals, Empty, NotEmpty, GreaterThan, LessThan,
                   Contains, DateBefore, DateAfter, DateEquals), Value
FilterGroup      — list of conditions + AND/OR combinator, nestable
MergedRow        — flattened dictionary<string, object?> per output row after join+filter,
                   with column names disambiguated (e.g. "Orders.Status" vs "Customers.Status")
MergeResult      — ordered MergedRow list + merged column schema (names + inferred types)
```

## Action abstraction

```csharp
// Sheeter.Core/Actions/IMergeAction.cs
public interface IMergeAction
{
    string TypeId { get; }              // "email.generate", "webhook.post", "export.xlsx"
    ActionScope Scope { get; }          // PerRow or Batch
    IReadOnlyList<string> GetReferencedFields(); // for validation/autocomplete against merged columns
    Task<ActionRunResult> RunAsync(MergeResult rows, ActionRunContext ctx, CancellationToken ct);
}

public enum ActionScope { PerRow, Batch }
```

- **PerRow** actions execute once per surviving row (email generation, per-row webhook POST).
- **Batch** actions execute once against the whole result set (spreadsheet export, a single webhook call with a JSON array payload).

Each action type has its own config class (`EmailActionConfig`, `WebhookActionConfig`, `SpreadsheetExportActionConfig`), serialized polymorphically (type-discriminated JSON) as part of the saved project. A project can hold **multiple configured actions** at once (e.g. generate emails *and* export filtered rows to xlsx in the same run).

Registration is a simple internal registry (`Dictionary<string, Func<IMergeAction>>` in `Sheeter.Core`) for v1. The interface is shape-compatible with a future reflection/plugin-based loader (scan a `Plugins/` folder for `IMergeAction` implementations) without breaking existing saved configs — deliberately out of scope for v1.

### Shared services actions draw on

- **`ITemplateRenderer`** (Scriban-backed) — not owned by the email action. Any action that needs to turn row data + a template string into text uses this: email subject/body, webhook JSON payload, export filename patterns.
- **`FieldCatalog`** — the merged column schema (names + inferred types), used to drive template autocomplete and filter/field pickers, shared across the Filter tab and every action's config UI.

### Built-in actions for v1

| Action | Scope | Config | Behavior |
|---|---|---|---|
| **Email generation** | PerRow | Subject template, HTML body template, To-field mapping, output folder | Renders Scriban templates per row → writes `.eml` via MimeKit |
| **Webhook push** | PerRow or Batch (user choice) | URL, HTTP method, headers, JSON body template (Scriban), batch wrapper option | POSTs rendered JSON per row, or one array payload for the whole result set |
| **Spreadsheet export** | Batch | Column selection/order (including Scriban calculated columns), templated output path, sheet name, header row | Writes the merged+filtered `MergeResult` to a new `.xlsx` via ClosedXML |

Email is the flagship action for v1 but is not special-cased in Core — it's just the first implementation of `IMergeAction`.

## Solution layout

```
Sheeter.sln
 ├─ Sheeter.Core
 │   ├─ DataSources/       (ExcelDataSourceLoader, DataSource, ColumnInfo)
 │   ├─ Joining/           (JoinEngine, JoinDefinition, JoinNode)
 │   ├─ Filtering/         (FilterEngine, FilterCondition, FilterGroup, Operators)
 │   ├─ Templating/        (ScribanTemplateRenderer, TemplateValidator)
 │   ├─ Actions/
 │   │   ├─ IMergeAction.cs, ActionRunContext.cs, ActionRunResult.cs
 │   │   ├─ Email/         (EmailActionConfig, EmailMergeAction, EmlWriter)
 │   │   ├─ Webhook/       (WebhookActionConfig, WebhookMergeAction)
 │   │   └─ Export/        (SpreadsheetExportActionConfig, SpreadsheetExportAction)
 │   └─ Projects/          (SheeterProject, ProjectSerializer)
 ├─ Sheeter.App             (WPF: Views, ViewModels)
 └─ Sheeter.Core.Tests
```

Keeping join/filter/action logic in a UI-free Core project matters most here: it's the part with real edge cases (type coercion for gt/lt on mixed string/number/date columns, null handling, duplicate keys on join) and needs to be unit-testable independent of WPF.

## Saved project file (`.shtr`)

```jsonc
{
  "dataSources": [ /* ... */ ],
  "join": { /* ... */ },
  "filter": { /* ... */ },
  "actions": [
    { "typeId": "email.generate", "config": { /* EmailActionConfig */ } },
    { "typeId": "export.xlsx", "config": { /* SpreadsheetExportActionConfig */ } }
  ]
}
```

Templates are also saved independently (`.scriban-html` / `.scriban-json`) so an email body or a webhook payload template can be reused across projects.

## UI flow (WPF screens)

1. **Data Sources tab** — add/remove spreadsheets, pick sheet, preview grid (first N rows), column type override.
2. **Join tab** — pick left/right source + key fields per pair, live preview of match/no-match counts.
3. **Filter tab** — visual filter-group builder (field dropdown populated from merged columns, operator dropdown, value input that adapts to field type — date picker for date fields, etc.), live "N of M rows match" counter.
4. **Actions tab** — a list of configured actions (add/remove/reorder), each opening its own editor pane:
   - **Email**: Scriban editor (subject + HTML body) with a field-picker sidebar and live rendered preview against a selected sample row.
   - **Webhook**: URL/headers/JSON-template editor.
   - **Export**: column picker + output path.
   "Generate" runs all configured actions against the current `MergeResult` in one pass, with a per-action summary (rows processed, failures).
5. Menu: **Save Project / Open Project** (`.shtr`), **Save Template As / Load Template**.

## Distribution: CI/CD, install and update

Everything so far assumes the app is run from a local build. Getting it onto a machine that isn't this one — and keeping it current — is its own piece of design, with one gotcha (below) that existing code will trip over if it isn't planned for.

Repo is `github.com/glombek/sheeter`, single `main` branch, no CI yet, so **GitHub Actions + GitHub Releases** is the path of least resistance for both halves.

### CI (build + test on every push/PR)

- **`windows-latest` runner is mandatory**, not a preference: `Sheeter.App` and `Sheeter.App.Tests` both target `net8.0-windows` with `UseWPF`, so `dotnet build Sheeter.slnx` can't run on Linux even though `Sheeter.Core`/`Sheeter.Core.Tests` alone could.
- `dotnet build Sheeter.slnx` + `dotnet test Sheeter.slnx` is the whole job. **The suite is headless-safe by construction** — per AGENTS.md the App tests never open a window or a dialog, they drive view models directly against real temp `.xlsx` fixtures — so no virtual display, no UI agent, no special runner config is needed.
- **The live UI check stays a local, manual gate.** AGENTS.md requires launching the app and driving it for WPF changes; that is explicitly *not* something to attempt in CI. CI proves the logic, not the bindings — don't let a green pipeline become an argument for skipping the live check.
- Worth failing the build on vulnerable packages (`dotnet list package --vulnerable --include-transitive`, or `-warnaserror:NU1901,NU1902,NU1903,NU1904`). That mechanises the existing "Scriban stays pinned to a current release" invariant instead of relying on someone noticing an `NU190x` warning scroll past.

### Versioning

One version number, set at build time from the release tag (`v1.2.3` → `-p:Version=1.2.3`), rather than a number checked into the csproj that drifts from what was actually shipped. It has to be the same number in three places or the update story breaks:

- the assembly version the running app reports (what the update check compares against),
- the Win32 version resource (Explorer's "Open with" picker already reads `AssemblyTitle`/`Product` from there — see Phase 5 follow-ups),
- the GitHub Release tag that the update feed is keyed on.

### Packaging: the actual decision

| Option | Update story | Signing | Notes |
|---|---|---|---|
| **Velopack** *(recommended)* | Built in — delta updates, GitHub Releases as the feed, in-app `UpdateManager` | Optional | Per-user install to `%LocalAppData%`, no admin. Successor to Squirrel/Clowd.Squirrel. Adds a dependency, and is per-user only. |
| **MSIX** | OS-native via App Installer | **Required**, even to sideload | Clean uninstall and *declarative* file associations — but see the conflict below. Self-signed means the user must install the cert first. |
| **ClickOnce** | Built into `dotnet publish` | Optional | Cheapest to stand up, per-user, no admin. Dated UX and awkward file-association support. |
| **Inno Setup / WiX MSI** | **None** — you write the updater yourself | Optional | Most control over the install UX, least help with the "updating" half of the requirement. |

Velopack is the recommendation because it matches what the app already is: per-user throughout (HKCU file association, `%AppData%\Sheeter\settings.json`), no admin rights needed anywhere, and GitHub Releases is already the natural home.

### The file-association gotcha (plan for this before packaging)

`FileAssociationService.Register()` writes `Environment.ProcessPath` into `HKCU\Software\Classes\...\shell\open\command`, and Velopack/Squirrel-style installers put each version in its **own versioned folder** under `%LocalAppData%`. So the moment the app updates, the registered `.shtr` handler points at the previous version's directory — double-clicking a project either launches a stale build or fails outright, silently, until someone re-registers.

Two ways out, decided at packaging time rather than discovered later:

1. Register the installer's **stable stub launcher** path (the shim that always points at the current version) instead of `Environment.ProcessPath`, or
2. **Re-register on every launch** when the recorded path no longer matches the running one — cheap, self-healing, and reuses the existing `IsAssociatedWithThisApp()` check.

MSIX has the mirror-image version of this problem: it declares associations in its manifest, so `FileAssociationService`'s HKCU writes would need to become a no-op under MSIX rather than fighting the platform. Whichever is chosen, `AppSettingsStore` (`%AppData%\Sheeter\settings.json`, including the "don't ask again" flag) lives outside the install directory and survives updates as-is.

### Runtime shape

Self-contained (no "install .NET 8 first" step) at roughly 80–150 MB, versus framework-dependent at a few MB plus a runtime prerequisite. **Don't trim**: WPF's reflection-based XAML loading and `System.Text.Json`'s reflection-based serialization — including `ActionEntryJsonConverter`, which resolves an action's config CLR type from the registry at read time — are exactly the patterns trimming breaks, and it would fail at runtime on opening a saved project rather than at build time. ReadyToRun is a safe way to claw back startup time.

### Update UX

- Check in the background at startup and surface it quietly. The existing `MainViewModel.ShowConfirmation` transient-message mechanism is the right home for "Update available" — it doesn't need a new dialog system.
- **Never restart to update mid-run.** Actions write real files (`.eml`, `.xlsx`) and a project may have unsaved config; an update that interrupts a run is the same class of mistake as an action firing without an explicit user trigger. Apply on next launch, or on an explicit "Restart and update".
- Reuse `AppSettingsStore` for any update preference (e.g. don't auto-check), same as the file-association prompt flag.

### Code signing — an open decision with a cost attached

Unsigned means SmartScreen's "Windows protected your PC" on first run of *every new version*, until reputation accrues. Options: accept it (reasonable for a personal tool), Azure Trusted Signing (cheap monthly, needs org validation), or an OV/EV certificate (materially more expensive). This is a cost/identity call, not a technical one — it's listed under open decisions below rather than assumed either way.

### Open decisions for this phase

- Packaging tool (Velopack recommended, but MSIX/ClickOnce are live options).
- Code signing: unsigned, Trusted Signing, or a purchased certificate.
- Whether releases are cut from tags manually or on every merge to `main`.
- Which of the two file-association fixes above to take.

## Milestones

| Phase | Deliverable | Status |
|---|---|---|
| 1 | Core: Excel loading, join engine, filter engine + unit tests (no UI) | Done |
| 2 | Core: `IMergeAction` abstraction, `ITemplateRenderer`, project JSON serialization | Done |
| 3 | Core + App: Email action end-to-end (config → render → `.eml`) wired to WPF Data Sources/Join/Filter tabs | Done |
| 4 | Save/load project (`.shtr`) & template files end-to-end | Done |
| 5 | WPF: Actions tab (add/remove/configure), Filter builder polish | Done |
| 6 | Webhook action (Core + config UI) | Done (live UI check pending) |
| 7 | Spreadsheet export action (Core + config UI) | Done |
| 8 | Error surfacing, polish (Run All, preview paging, stale-result fix done) | In progress |
| 9 | CI/CD, packaged install & in-app update (see "Distribution" above) | Not started |

### Phase 2 implementation notes

- `ActionRegistry` is an instance class (not static/global) mapping `typeId` → config CLR type + a `Func<ActionConfig, IMergeAction>` factory. The app composes one instance at startup and registers each built-in action against it; tests construct their own registry with fake action types. This is a slight refinement of the "simple internal registry" language above, needed so a saved project's actions can actually be reconstructed (config → concrete `IMergeAction`), and so the registry doesn't leak process-wide mutable state into tests.
- The `{ "typeId": ..., "config": {...} }` shape from the saved-project example below is implemented literally as `ActionEntry` (`TypeId` + `ActionConfig Config`), serialized via a custom `ActionEntryJsonConverter` that resolves `config`'s CLR type from the `ActionRegistry` at read time — new action types don't need compile-time JSON attributes to round-trip.
- Project persistence uses separate `*Definition` DTOs (`DataSourceDefinition`, `JoinNodeDefinition`/`JoinSourceDefinition`) rather than serializing the runtime `DataSource`/`JoinNode` graph directly, since those embed the fully loaded row data — a saved project stores only file/sheet references (re-read from the workbook on open) plus the join tree by data source name.
- Scriban is pinned to the latest release (7.2.5 as of this writing), not an older 5.x line — `dotnet build` flagged multiple known CVEs against Scriban 5.10.0. Bump deliberately and re-check `dotnet build` output for `NU190x` warnings when touching this dependency.

### Phase 3 implementation notes

- `EmailActionConfig`/`EmailMergeAction`/`EmlWriter` live under `Sheeter.Core/Actions/Email/`, following the `FakeMergeAction` registration pattern exactly (a `RegisteredTypeId` const, a plain-data config, a factory registered into an `ActionRegistry`). MimeKit 4.17.0 was added to `Sheeter.Core` for `.eml` generation — `EmlWriter` only ever writes to disk, never sends.
- `EmailActionConfig.ToField` names the merged column holding each row's recipient address (looked up at run time via `MergedRow`'s indexer); subject/body are independent Scriban templates rendered per row through the shared `ITemplateRenderer`. A missing/blank To-field value or a template/render failure is recorded as a per-row `ActionRowFailure` — it does not abort the rest of the batch.
- `Sheeter.App` (WPF, `net8.0-windows`, CommunityToolkit.Mvvm) was scaffolded for the first time this phase. `App.xaml.cs` is the composition point: it builds one `ActionRegistry` and registers `EmailMergeAction` against it, then constructs `MainViewModel` and shows `MainWindow`. The four PLAN.md UI-flow tabs (Data Sources, Join, Filter, "Email Action" standing in for the future Actions tab) are each a `UserControl` + view model pair under `Views/`/`ViewModels/`, wired as a straight-line pipeline: `DataSourcesViewModel.Sources` → `JoinViewModel` (reads the sources, produces a `MergeResult`) → `FilterViewModel` (reads the join's `MergeResult`, produces a filtered `MergeResult`) → `EmailActionViewModel` (reads the filtered result, runs the registered email action).
- **Known phase-3 simplifications, deliberately deferred, not accidental:**
  - The Join tab only builds a single pairwise `JoinNode` between two selected sources. `JoinNode`/`JoinSource` already support chaining (nested joins), but a tree-building UI is out of scope until it's needed — `JoinViewModel.PreviewJoin` would need to build a `JoinSource.From(JoinNode)` for a 3+-source tree.
  - `JoinViewModel.GetEffectiveMergeResult()` passes a single loaded data source straight through to the Filter tab (no join required) when only one source is loaded, so the app is usable end-to-end without forcing a two-source join.
  - The Filter tab builds one flat `FilterGroup` (all conditions combined with a single AND/OR, no nested groups) — nested filter-group UI is explicitly phase 4 ("Filter builder polish" in the milestones table above), even though `FilterGroup`/`FilterCondition` already support nesting.
  - The "Email Action" tab is a single fixed panel, not the add/remove/configure Actions tab described in the UI flow — that's phase 4's "WPF: Actions tab" milestone. `ActionRegistry`/`ActionEntry` already support multiple configured actions; the UI to manage a list of them doesn't exist yet.
  - Column-type override (mentioned in the Data Sources tab UI flow) isn't wired into the UI yet — `ColumnInfo.Type` is settable and `DataSourceEntry` exposes the loaded `DataSource`, so this is additive when it's prioritized.

### Phase 4 implementation notes

- No `Sheeter.Core` changes were needed — `SheeterProject`/`ProjectSerializer`/`DataSourceDefinition`/`JoinNodeDefinition`/`ActionEntry` already covered the full round trip (see Phase 2 notes above); this phase was purely wiring `Sheeter.App` up to them.
- Each pipeline-stage view model (`DataSourcesViewModel`, `JoinViewModel`, `FilterViewModel`, `EmailActionViewModel`) grew a `Build*()` method (state → Core definition, `null`/empty when there's nothing configured) and a `LoadFrom(...)` method (Core definition → state, re-running that stage's existing preview/apply logic so downstream tabs immediately see the result). `MainViewModel.OpenProjectCommand` calls them in pipeline order (`DataSources → Join → Filter → EmailAction`) since each stage's `LoadFrom` depends on the previous stage already being populated.
- Save/load carries forward the exact simplifications noted under "Phase 3 implementation notes": `JoinViewModel.BuildDefinition`/`LoadFrom` only handle a single pairwise join (`DataSourceRefJoinSourceDefinition` on both sides) — loading a project with a nested `JoinNodeDefinition` tree sets `JoinViewModel.Error` and stops rather than throwing. `FilterViewModel.LoadFrom` only loads top-level `FilterGroup.Conditions`; a project with nested `Groups` loads the flat conditions and sets a non-fatal `Error` note rather than silently dropping them.
- `JoinNodeDefinition.LeftKeyField`/`RightKeyField` are fully-qualified (`"SourceName.Field"`), but `JoinViewModel.LeftKeyField`/`RightKeyField` bind to unqualified column names (see `JoinView.xaml`'s `ComboBox` over `LeftSource.DataSource.Columns`) — `BuildDefinition`/`LoadFrom` qualify/strip the source-name prefix at the boundary rather than changing what the Join tab's combo boxes bind to.
- `DataSourcesViewModel.BuildDefinitions()` saves every loaded column's current `ColumnInfo.Type` as a `ColumnTypeOverrides` entry (not just ones the user explicitly overrode) — harmless today since there's no override UI yet, and it's the same hook Phase 3's notes already flagged as "additive when it's prioritized."
- Templates: rather than inventing a new serialization format, "Save Template As"/"Load Template" on the Email tab (`EmailActionViewModel.SaveBodyTemplateCommand`/`LoadBodyTemplateCommand`) read/write the body template as plain text — `.scriban-html` or `.scriban-md` depending on `BodyFormat` — since a Scriban template is already just text with no wrapper needed. Subject wasn't given its own file round-trip (one-liner, not worth it).
- Whole-project failures (bad file, unknown action typeId, malformed JSON) surface via a new `MainViewModel.Error` bound in a `TextBlock` under the new `Menu` in `MainWindow.xaml` — there wasn't an existing app-level error surface to reuse, and per-tab `Error` properties don't fit a "the whole project failed to open" case. Making all error surfacing consistent/prettier is explicitly deferred to Phase 8.
- `App.xaml.cs` accepts command-line args so a project or spreadsheets can be opened without a file dialog: a `.shtr` path opens that project (`MainViewModel.OpenProjectFromFile`); any other paths are added as data sources in order (`DataSourcesViewModel.AddDataSource(string filePath)`). `SaveProject`/`OpenProject` commands and `AddDataSource()` were each split into a dialog-driving wrapper plus a path-taking method so both the UI and startup args share one code path. This exists mainly so this app can be driven/tested without native OS file-picker automation (see `AGENTS.md`'s "Verifying WPF changes" section on why that's unreliable here), but it's also a real feature — double-click a `.shtr` or drag a batch of workbooks onto the exe.
- A new `Sheeter.App.Tests` project (xUnit, `net8.0-windows`, added to `Sheeter.slnx`) covers the `Build*()`/`LoadFrom()` methods on every pipeline-stage view model plus `MainViewModel.SaveProjectToFile`/`OpenProjectFromFile`, using real temp `.xlsx` fixtures (`TestSupport/WorkbookFile.cs`) rather than mocking `DataSourcesViewModel`'s Excel loading — the dialog-driving `[RelayCommand]` methods themselves (`AddDataSource()`, `SaveProject()`, etc.) are intentionally not covered, since they only wrap a `Microsoft.Win32` dialog around the now-tested path-taking methods.
- **Follow-up fix, same phase:** `JoinViewModel.LoadFrom` originally matched `AvailableSources` on `s.DataSource?.Name` — since a source that failed to load has a `null` `DataSource`, this silently failed to reselect `LeftSource`/`RightSource` even though the entry (and its `Name`) still existed. Fixed to match on `s.Name` instead, which is always set. This is what makes a moved/missing spreadsheet degrade gracefully instead of looking like the whole join config was lost.
- **Follow-up feature, same phase — recovering from a moved/missing/replaced spreadsheet:** `DataSourcesViewModel` gained `ReplaceDataSourceCommand`/`ReplaceFile(entry, filePath)` (a "Replace..." button per Data Sources row, next to "Remove") to repoint an existing row at a different workbook — a moved file, or a newer version of the same one — without touching `Name`, which is what any existing Join/Filter/Email config is keyed on; the row's previously-selected sheet is kept if the new workbook still has it, else falls back to the first sheet, and the reload is forced explicitly (`entry.Load()`) since the `[ObservableProperty]`-generated `SelectedSheetName` setter no-ops when set to an unchanged value. `DataSourcesViewModel.LoadFrom` also gained an optional `Func<DataSourceDefinition, string?>? resolveMissingFile` callback, invoked per source that fails to load; `MainViewModel.OpenProject` (and `App.xaml.cs`'s command-line-arg path) supply a concrete callback that opens an `OpenFileDialog` titled with the missing source's name/path. Because this resolution happens inside `DataSources.LoadFrom`, which runs before `Join.LoadFrom`/`Filter.LoadFrom`, a successfully-relocated source flows straight through to a working join/filter preview with no further wiring — the existing `PreviewJoin()`/`ApplyFilter()` calls inside those methods just work. Declining (or no callback) leaves that source's `LoadError` set, but the Join/Filter field configuration itself is preserved and visible (per the matching fix above) rather than appearing lost — `MainViewModel.Error` stays `null`, since a broken data source is a per-source problem, not a whole-project failure. Templates were explicitly out of scope for this fix: template text is embedded directly in `EmailActionConfig`, not referenced by an external file, so there's nothing for Open Project to find missing there.

### Phase 5 implementation notes

- **Actions tab**: `MainViewModel.EmailAction` (a single fixed `EmailActionViewModel`) is replaced by `MainViewModel.Actions` (`ActionsViewModel`), which owns `ObservableCollection<IActionEditorViewModel> Items` plus add/remove/select. `IActionEditorViewModel` (`DisplayName`, `BuildEntry()`, `LoadFrom(ActionEntry)`) is the seam a new action type's editor VM implements to plug into the tab with no other changes — `ActionsViewModel._editorFactories` maps an `ActionRegistry` `typeId` to a `Func<IActionEditorViewModel>` UI-only factory (separate from, but parallel to, `ActionRegistry`'s own `typeId → IMergeAction` factory), and `AvailableActionTypes` (`ActionTypeOption { TypeId, DisplayName }`) drives the "Add action" type picker with a human label instead of the raw `typeId` string. `EmailActionViewModel` keeps its existing public `BuildActionEntries()`/`LoadFrom(IReadOnlyList<ActionEntry>)` (used directly by its own tests) and satisfies the new interface via explicit interface implementations that delegate to them.
- `SheeterProject.Actions`/`ActionEntryJsonConverter` needed zero changes — they already handled an arbitrary-length, polymorphic action list (see Phase 2 notes); all the Phase-5 work was in the WPF layer. `ActionsViewModel.LoadFrom` skips any entry whose `typeId` isn't in `_editorFactories` (e.g. a project saved by a future version with a Webhook/Export action this build doesn't have) rather than throwing, surfaced as a non-fatal `Error` note — consistent with how `JoinViewModel`/`FilterViewModel` already degrade on other saved-project shapes they don't support.
- A fresh project now starts with zero configured actions (add one explicitly via "Add Action") rather than always having exactly one blank Email tab — `BuildActionEntries()` returning an empty list is a valid, expected state, not a "nothing configured yet" special case.
- **Filter builder polish**: `FilterViewModel`'s flat `Conditions`/`Combinator` are replaced by `RootGroup` (a `FilterGroupViewModel`), a recursive VM mirroring `FilterGroup`'s already-nestable `Conditions` + `Groups` shape one-to-one. Each `FilterGroupViewModel` holds its own `Combinator`, `Conditions`, and `Subgroups`, plus `AddCondition`/`AddSubgroup`/`RemoveCondition`/`RemoveSelf` commands; `RemoveSelf` is disabled (`CanRemoveSelf => _parent is not null`) on the root since it can't remove itself from anything. `Build()`/`LoadFrom(FilterGroup, FilterViewModel, parent)` recurse; an all-empty tree still means "match every row" (`FilterViewModel.ApplyFilter` substitutes an explicit empty `FilterGroup` when `RootGroup.Build()` returns `null`), matching the old flat-list behavior.
- `FilterView.xaml`'s per-group UI (`Views/FilterGroupView.xaml`) is a recursive `UserControl` — its `Subgroups` `ItemsControl` instantiates the same `FilterGroupView` for each child, which is the standard WPF way to render a recursive tree without the self-referencing-`DataTemplate`-resource gotcha (a `DataTemplate` can't `StaticResource`-reference itself by key before it's fully parsed; a `UserControl` referencing its own type has no such restriction). Each node reaches the shared `AvailableFields`/`Operators` lists via `RelativeSource AncestorType=UserControl`, which resolves to that same node's own `FilterGroupView` regardless of nesting depth.
- `LoadFrom_NestedGroups_LoadsTopLevelConditionsAndSetsNonFatalError` (the Phase-3/4 test asserting the old lossy behavior) is replaced by `LoadFrom_NestedGroups_RehydratesTheWholeTreeAndReappliesTheFilter` in `FilterViewModelTests`; `MainViewModelTests`'s round-trip test updated its direct `Filter.Conditions`/`EmailAction.*` references to `Filter.RootGroup.Conditions`/`Actions.Items[0]` accordingly.
- Verified live per AGENTS.md's "Verifying WPF changes": nested Add Subgroup/Remove Group, multi-action add/remove, and the Email editor's Preview/Generate buttons no longer being clipped were all checked by launching the app and driving it (UIAutomation clicks + `PrintWindow` screenshots), not just by `dotnet test` passing.

### Phase 5 follow-up fixes (post-review polish)

- **Save vs Save As, with shortcuts and a confirmation**: `MainViewModel.SaveProjectCommand` (Ctrl+S) now writes straight back to `CurrentProjectPath` when the project has one, falling back to `SaveProjectAsCommand` (Ctrl+Shift+S) — which always prompts — the first time. A green "Saved" message (`MainViewModel.SavedMessage`) appears next to the Project menu after a successful save and auto-clears after 2.5s via a `DispatcherTimer`; `ShowConfirmation(string)` is written generically so the file-association command (below) reuses the same mechanism instead of growing its own transient-message property.
- **Dialogs open where you'd expect**: Save As/Open Project default to the current project's own folder (`Path.GetDirectoryName(CurrentProjectPath)`), falling back to the last folder a project was saved to/opened from (`MainViewModel._lastProjectDirectory`) for a never-yet-saved project. "Replace…" on a Data Sources row defaults to *that row's* current file's folder; "Add Spreadsheet…" has no current file to anchor to, so it just remembers the last folder it was pointed at (`DataSourcesViewModel._lastAddedDirectory`, shared between Add and Replace). The Email tab's Load/Save Template dialogs remember the last template path the same way (`EmailActionViewModel._lastTemplatePath`). None of this is persisted across app restarts — it's session-only, plain private fields, not written to `AppSettingsStore` (see below).
- **`.sheeter.json` → `.shtr`**: switched because Windows resolves a file's type from the text after the *last* dot, so `project.sheeter.json` registered as extension `.json` — indistinguishable from every other JSON file on the system, so it could never get its own icon/double-click handler. `.shtr` is a real, associable extension. No back-compat with old `.sheeter.json` saves was needed (pre-release). `ProjectSerializer`/`SheeterProject` are unaffected — they already just read/write JSON text regardless of what the file's called.
- **`Sheeter.App/FileAssociation/`** (new folder): `FileAssociationService.Register()`/`IsAssociatedWithThisApp()` write/check the `HKCU\Software\Classes\.shtr → ProgId → shell\open\command` chain, scoped to the current user (no admin rights needed) and to whatever `Environment.ProcessPath` currently is. `Sheeter.App` is `OutputType=WinExe`, so `dotnet run` launches the built apphost (`Sheeter.App.exe`) directly rather than going through `dotnet.exe` — confirmed via `(Get-Process ...).Path` while dev-testing — so `Environment.ProcessPath` resolves correctly even under `dotnet run`, not just from an installed build. The initial prompt used a plain `MessageBox` (Yes/No) before being replaced with a custom three-button `FileAssociationPromptWindow` (Associate / Not Now / Don't Ask Again — see below) since `MessageBox` can't relabel its buttons. `App.xaml.cs.PromptForFileAssociationIfNeeded()` asks once, on startup, only if `.shtr` isn't already mapped to this exe; "Don't Ask Again" sets `AppSettingsStore`'s `DeclinedFileAssociationPrompt` flag (a one-field JSON file at `%AppData%\Sheeter\settings.json`, best-effort read/write — a failure to persist it just means it might ask once more, not a crash) so it stops nagging on future launches, while "Not Now" leaves the flag unset so it asks again next launch. `MainViewModel.RegisterFileAssociationCommand` (Project menu → "Register .shtr Files with Sheeter") re-registers on demand regardless of a past decline, for "I changed my mind." `FileAssociationService.Register()` also writes a `DefaultIcon` value under the ProgId (`"<exe path>,0"`) — without it Explorer shows a generic file icon for `.shtr` rather than falling back to the exe's own icon.
- **App icon**: user-supplied artwork (a spreadsheet being pulled into a copper pipe) at `Sheeter.App/Assets/sheeter-source.png`, hand-converted to a proper multi-resolution `Assets/sheeter.ico` (16/24/32/48/64/128/256px, PNG-compressed frames — valid on Vista+) via a one-off PowerShell + `System.Drawing` script rather than a bundled tool, since no icon-authoring dependency was already in the repo. Wired in two places that don't share a mechanism: `Sheeter.App.csproj`'s `<ApplicationIcon>` embeds it as the exe's native Win32 icon resource (what Explorer/"Open with" and the taskbar-while-not-running show), and `Assets\sheeter.ico` is *also* included as an MSBuild `<Resource>` so `MainWindow.xaml`'s `Icon="Assets/sheeter.ico"` can resolve it via pack URI for the live window/taskbar icon. Also set `<AssemblyTitle>`/`<Product>` to `Sheeter` in the same csproj — Explorer's "Open with" picker reads the exe's `FileDescription`/`ProductName` version-resource fields, which silently default to the project's `AssemblyName` (`Sheeter.App`) when left unset.
- **Join key field reset on spreadsheet replace, fixed**: `JoinView.xaml`'s key-field ComboBoxes used to bind `ItemsSource` straight to `LeftSource.DataSource.Columns`/`RightSource.DataSource.Columns`. Reloading that `DataSource` (e.g. via "Replace…", or via any sheet/name change — see `DataSourceEntry.Load()`) swaps in a brand-new `Columns` collection instance, and WPF's `Selector` clears `SelectedValue` to `null` whenever `ItemsSource` is swapped to a different collection instance — which flowed straight back into the two-way-bound `LeftKeyField`/`RightKeyField`, silently unbinding the join's key field on every reload. Fixed by giving `JoinViewModel` its own stable `LeftAvailableColumns`/`RightAvailableColumns` (`ObservableCollection<string>`, never replaced, only mutated in place) that `JoinView.xaml` binds to instead; `RefreshLeftColumns()`/`RefreshRightColumns()` capture the current key field *before* clearing the collection and explicitly restore it afterward if the reloaded source still has a column with that name, subscribing to each `DataSourceEntry.PropertyChanged` (via `OnLeftSourceChanged`/`OnRightSourceChanged` CommunityToolkit partial hooks) so this fires on both a source reload and a Left/Right source switch. This is a synchronous, testable fix (no `Dispatcher.BeginInvoke` timing games needed) — see `JoinViewModelTests.ReplaceFile_PreservesKeyFieldWhenReplacementStillHasTheColumn`/`ReplaceFile_ClearsKeyFieldWhenReplacementNoLongerHasTheColumn`.

### Phase 6 implementation notes (webhook)

- `Actions/Webhook/`: `WebhookActionConfig` (URL, method, headers, body template, `Scope`, optional `BatchWrapperProperty`; every field defaults), `WebhookMergeAction` (`webhook.post`) and `WebhookPayloadBuilder`, which builds the JSON without sending and is shared with the editor's preview so the preview is exactly what would be sent.
- The action takes an `HttpClient` in its constructor rather than via `ActionRunContext`: `App.xaml.cs` registers it with one shared client (30s timeout), and tests pass a client over a fake `HttpMessageHandler`. Nothing else needed it, so `ActionRunContext` is unchanged.
- An empty body template sends each row as a JSON object of its fields, serialized from the dictionary (not via Scriban), so merged names keep their literal `.` (`"Orders.Status"`). With a template, every rendered body must parse as JSON, or that row fails; templates should use Scriban's built-in `object.to_json` for values (the editor's Insert button does), which escapes quotes and keeps numbers as numbers. No sandboxing change was needed for that.
- PerRow: one request per row; a non-2xx status, network error or timeout fails that row only. Batch: rows that don't render are left out and reported, the rest go in one array (wrapped as `{ "<property>": [...] }` when set); a failed request is one batch-level failure. A batch with no rows sends nothing.
- Allowed methods: POST, PUT, PATCH, DELETE (a body with GET isn't meaningful). Validation (absolute http/https URL, method, header names) returns a batch-level failure, never throws.
- Body templates save/load as `.scriban-json`, mirroring the Email tab.

### Phase 7 implementation notes (spreadsheet export)

- **Core** (`Sheeter.Core/Actions/Export/`): `SpreadsheetExportAction` (`typeId` `export.xlsx`, `ActionScope.Batch`) + `SpreadsheetExportActionConfig` + `ExportColumn`. Registered in `App.xaml.cs` alongside Email; `ActionsViewModel` gained one `_editorFactories` entry and one `AvailableActionTypes` option, which was the whole of the Phase-5 seam working as designed — no other WPF change was needed to get a second action type into the tab.
- **Columns are one ordered list, not "fields plus extras"**: `ExportColumn` is either a source column (`Template` null, `Name` = the merged field to read) or a Scriban **calculated column** (`Template` set, `Name` = header text only). Keeping both kinds in a single ordered `Config.Columns` is what lets a formula sit *between* source columns rather than being appended after them. An empty `Columns` means "every merged column, in schema order" — that's both the sensible default and what a config saved before column selection existed deserializes to.
- **Both the output path and the calculated columns are Scriban templates**, rendered by the same shared `ITemplateRenderer` the email action uses (PLAN.md already listed "export filename patterns" as a use of it):
  - *Output path* — rendered **once per run**, before any workbook is built, so a broken template fails fast instead of after the work. A batch action has no row to render against, so the variables are export-scope: `Now`, `Today`, `RowCount` (`SpreadsheetExportAction.BuildFileNameVariables`), plus Scriban's own built-ins. The rendered file-name segment is sanitized (a rendered `%H:%M` contains `:`) and given an `.xlsx` extension if it lacks one — tested for the literal extension, not `Path.GetExtension`, because a `%Y.%m.%d` stamp would otherwise make `.18` look like the extension. `RenderOutputPath` is public precisely so the config UI's live "Resolves to:" preview shows the same string the run will use, rather than reimplementing those rules.
  - *Calculated columns* — rendered **per row** against that row's fields, so `{{ Customers.Name }}` and `{{ Orders.Qty * Orders.Price }}` both work (the renderer's dotted-name handling covers the merged `"Source.Column"` naming). Every calculated template is `TemplateValidator.Validate`d once up front, since a template that can't parse would otherwise fail identically on every single row.
- **Rendered values are re-typed, with an opt-out.** Scriban always renders to a string, so `{{ Qty * Price }}` would land in the sheet as text Excel can't sum. Rendered values therefore go back through the new shared `Model/TextValueParser` (extracted from `ExcelDataSourceLoader`'s private `ParseText`, which now delegates to it — the "text that looks typed" rule is the same in both directions). `ExportColumn.KeepAsText` opts out per column, for values like `007` or `1-2` that Excel would mangle.
- **Failure granularity follows the existing rule** even though this is a batch action: a per-row render failure records an `ActionRowFailure` with that `RowIndex` and skips only that row (the output row counter deliberately doesn't advance, so a skipped row leaves no blank gap in the sheet); a configured source column missing from the current schema is a `RowIndex = null` batch failure and is skipped, never silently dropped; a save failure reports `SucceededCount = 0` regardless of how many rows rendered, since nothing reached disk.
- **App**: `SpreadsheetExportActionViewModel` + `Models/ExportColumnEntry` + `Views/SpreadsheetExportActionView.xaml` — a `DataGrid` of ordered columns (tick to include, ▲▼ to reorder, "Add Calculated Column"/"Remove") plus the templated path with its live preview. `ExportColumnEntry.IsCalculated` is fixed at construction (a source column can't become a formula, or its name would stop resolving to a field), so the view binds `IsSourceColumn`/`IsCalculated` directly for per-cell read-only/enabled state with no negating converter. `SyncColumns()` reconciles *source* columns against the live schema while leaving calculated ones alone, and relays `FilterViewModel.PropertyChanged` explicitly — the pass-through-property gotcha called out in AGENTS.md.
- Verified live per AGENTS.md: loaded a workbook, added a Spreadsheet Export action, typed `merged-{{ Today | date.to_string '%Y-%m-%d' }}` (preview resolved to `merged-2026-08-18.xlsx`, extension auto-added), added a `LineTotal` = `{{ Qty * Price }}` calculated column, and ran Export — "3 row(s) exported, 0 failed", with `LineTotal` written as real numbers (21, 12, 99.99), not text.

### Phase 8 notes (run-all, preview paging, stale-result fix)

- **"Run All Actions"** (`ActionsViewModel.RunAllCommand`, bottom of the Actions tab) is PLAN.md's "Generate runs all configured actions against the current `MergeResult` in one pass, with a per-action summary". It drives the join and filter stages through the *same commands their own tabs use* (`PreviewJoinCommand`/`ApplyFilterCommand`) so it can't diverge from them, skipping the join when there's nothing to join (`JoinViewModel.RequiresJoin`). A failing *stage* stops the run (there'd be no rows to act on) and reports which one; a failing *action* doesn't — each result lands in `RunSummaries` and the remaining actions still run, the same rule that already governs a failing row inside one action.
- To make that possible, `IActionEditorViewModel` gained `RunAsync(MergeResult, CancellationToken)`. The editor owns its own run because only it knows how to validate its config and build its `ActionRunContext` (Email uses its configured output folder; Export resolves its own templated path). Each editor's own Generate/Export button is now a thin wrapper over the same method, so the two entry points can't drift apart in validation or reporting. A config that fails validation comes back as an `ActionRunResult` carrying a batch-level `ActionRowFailure` rather than throwing — that's what keeps one misconfigured action from aborting the pass.
- **Email preview paging**: the preview used to be hardwired to `Rows.FirstOrDefault()`. It now tracks `PreviewRowIndex`/`PreviewRowCount` with ◀/▶ commands and a "Row *n* of *m*" label. The index is deliberately an index rather than a row reference, and is re-clamped against the live row count on every render, so paging still lands somewhere sensible when the rows have been re-filtered underneath it.
- **Replacing a spreadsheet now re-runs the join and filter.** Previously a "Replace…" (or a sheet switch, or a rename-triggered reload) updated the Data Sources tab while the Join and Filter tabs kept displaying results computed from data that was no longer loaded. The chain is now explicit: `DataSourcesViewModel.SourceDataChanged` (raised on any entry's `DataSource` change and on add/remove) → `JoinViewModel` → its own `ResultChanged` → `FilterViewModel`. Filter chains off the *join*, not off the data sources directly, so the stages always re-run in pipeline order rather than in whatever order two handlers on one event happened to be subscribed.
  - An already-run, still-configured join re-runs; one that can't re-run has its stale `Result`/`Stats`/`PreviewTable` cleared instead, saying so only while a join is still needed at all (dropping to a single source makes the join moot, not misconfigured — the pass-through takes over).
  - `JoinViewModel` additionally requires that both `LeftSource`/`RightSource` are still *listed* in `AvailableSources`: after a project is opened, or a source removed, those properties can still reference a discarded entry holding the previous project's loaded data, and re-running against that would be worse than not re-running.
  - The filter only *re-applies* if it had already been applied once, so this never runs a filter the user hasn't asked for — it just stops an already-shown result going stale. Its field pickers refresh either way.
  - `DataSourcesViewModel.LoadFrom` suppresses the event while it rebuilds the list and raises one at the end, so opening a project doesn't fire one re-run per source against a half-loaded list. It also unsubscribes explicitly before `Sources.Clear()`, since a `Reset` carries no `OldItems`.
- Verified live per AGENTS.md, with two sources loaded and neither stage run by hand: "Run All Actions" drove join → filter → action and reported a misconfigured Email action per-action (`0 succeeded, 1 failed — Choose which field holds each row's recipient address.`) without aborting; after fixing the To-field it reported `Ran 1 action(s) over 1 row(s).` and wrote the `.eml`. Swapping in a workbook with an extra matching row then re-ran both stages untouched (join Matched 1 → 2, filter "2 of 2 rows match"). The preview pager stepped `Row 1 of 2` → `Row 2 of 2` re-rendering each row, with ▶ correctly disabled at the end. *(The live reload was driven through a rename, which reloads from disk via the identical `DataSource`-changed chain — the "Replace…" button's own path opens a native file dialog that AGENTS.md says not to automate, and is covered by four `JoinViewModelTests` cases calling `ReplaceFile` directly.)*

### Phase 8 notes (join and filter are optional stages)

The pipeline was described as `DataSources → Join → Filter → Actions`, but only the *data* flows that way — the *user* shouldn't have to walk every tab. A one-spreadsheet project has nothing to join, and a filter is a refinement, not a required step.

- **Join is unavailable below two loaded spreadsheets.** `JoinViewModel.RequiresJoin` became an `[ObservableProperty]` (refreshed from `SourceDataChanged`) so it can gate both `PreviewJoinCommand`'s `CanExecute` and the whole editor grid's `IsEnabled`; `JoinUnavailableMessage` replaces the editor with the reason ("Only one spreadsheet is loaded, so there's nothing to join. Its rows pass straight through…" / "No spreadsheets are loaded yet…"). Previously the button was live and clicking it just produced "Select two loaded data sources to join." — an error for doing something the UI had invited.
- **The filter is optional.** Every action path (`Generate`, `Export`, `RunAll`, and the email template preview) used to read `FilterViewModel.FilteredResult` and refuse with "Apply a filter first" when it was null — which made the Filter tab a mandatory waypoint on the way to Actions. They now go through one new method, `FilterViewModel.GetRowsForActions()`.
  - It **applies** the filter rather than reading whatever `FilteredResult` happens to hold. That's the important bit: conditions that were configured but never applied are honoured, instead of being silently ignored. Quietly acting on unfiltered rows is the dangerous failure mode here, so it's the one the design rules out.
  - `ApplyFilter` already treats an empty group tree as "match every row", so "no filter configured" needs no special case at all — it just returns every upstream row.
  - It returns null only when there's genuinely nothing upstream, with the reason left in `FilterViewModel.Error`, which callers surface rather than inventing their own "apply a filter first" message.
- Verified live per AGENTS.md with a single spreadsheet loaded: the Join tab showed the explanatory banner with every control and Preview Join disabled; the Filter tab was never opened; and configuring an Email action worked straight away (the To-field picker offered `Name`/`Email`, Preview showed "Row 1 of 3"), with "Run All Actions" reporting `Ran 1 action(s) over 3 row(s).` and writing all three `.eml` files.

## Key risks to flag now

- **Type coercion for gt/lt/date filters**: Excel cells can look like text but be numbers/dates — infer types at load time and let the user override per column rather than guessing per-filter.
- **Join key ambiguity**: duplicate keys on the "right" source (one-to-many) — decide now whether that's an error, first-match, or row-multiplication, since it changes merge semantics.
- **Template safety**: since templates are saved/loaded from disk and reusable, Scriban's default sandboxing (no arbitrary member access) should stay on rather than being relaxed for convenience.
- **File association vs. versioned install directories**: `FileAssociationService` registers `Environment.ProcessPath`, which most auto-updating installers change on every update — decide how that's kept pointing at the current build *before* picking a packaging tool, not after the first update silently breaks double-click (see "Distribution" above).
- **Action extensibility**: v1 uses an internal registry, not a true plugin loader. `IMergeAction` and the polymorphic action config serialization should stay stable enough that a future plugin loader can be added without breaking saved `.shtr` projects.
