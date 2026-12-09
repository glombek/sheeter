# AGENTS.md

Guidance for AI coding agents working in this repository. See `PLAN.md` for the full architecture writeup — this file is the condensed, action-oriented version.

## What this project is

Sheeter is a C# WPF desktop app that loads multiple Excel spreadsheets, joins them on two matching ID fields, filters the joined rows, and runs one or more pluggable **actions** against the result (email generation, webhook push, spreadsheet export). Configuration and templates are saved to disk for reuse.

## Solution layout

```
Sheeter.slnx
 ├─ Sheeter.Core            # no UI dependencies — all pipeline/domain logic lives here
 │   ├─ DataSources/        # ExcelDataSourceLoader, DataSource, ColumnInfo
 │   ├─ Joining/            # JoinEngine, JoinDefinition, JoinNode
 │   ├─ Filtering/          # FilterEngine, FilterCondition, FilterGroup, Operators
 │   ├─ Templating/         # ScribanTemplateRenderer, TemplateValidator, MarkdownRenderer
 │   ├─ Actions/
 │   │   ├─ Email/          # EmailActionConfig, EmailMergeAction, EmlWriter (MimeKit) — implemented.
 │   │   ├─ Export/         # SpreadsheetExportActionConfig, SpreadsheetExportAction, ExportColumn
 │   │   │                  #   (ClosedXML) — implemented.
 │   │   └─ Webhook/        # WebhookActionConfig, WebhookMergeAction, WebhookPayloadBuilder — implemented (Phase 6).
 │   └─ Projects/           # SheeterProject, ProjectSerializer
 ├─ Sheeter.App             # WPF: Views, ViewModels (MVVM via CommunityToolkit.Mvvm)
 ├─ Sheeter.Core.Tests      # xUnit — Sheeter.Core only
 └─ Sheeter.App.Tests       # xUnit, net8.0-windows — ViewModel logic (Build*/LoadFrom, no dialogs/rendering)
```

## Build / test commands

```
dotnet build Sheeter.slnx
dotnet test Sheeter.slnx
dotnet run --project Sheeter.App/Sheeter.App.csproj
```

Run `dotnet test` after any change to `Sheeter.Core` or `Sheeter.App` view models — join/filter/action/templating logic (`Sheeter.Core.Tests`) and the save/load `Build*()`/`LoadFrom()` methods on each pipeline-stage view model (`Sheeter.App.Tests`) are both fully unit-testable without touching a live WPF window. `Sheeter.App.Tests` targets `net8.0-windows` (same as `Sheeter.App`) since it references WPF-adjacent types, but its tests never open a window or a dialog — they exercise `DataSourcesViewModel`/`JoinViewModel`/`FilterViewModel`/`EmailActionViewModel`/`MainViewModel` directly against real temp `.xlsx` fixtures built with ClosedXML (`Sheeter.App.Tests/TestSupport/WorkbookFile.cs`, mirroring the temp-file convention in `Sheeter.Core.Tests/DataSources/ExcelDataSourceLoaderTests.cs`). A live UI check (see "Verifying WPF changes" below) is still required for anything these tests can't reach — actual dialog wiring, bindings, and rendering.

## Current state

Phases 1–7 are done (Phase 6 still needs its live UI check) — see `PLAN.md` milestones table. `Sheeter.App` has Data Sources, Join, Filter, and Actions tabs wired into a straight-line pipeline (`DataSourcesViewModel → JoinViewModel → FilterViewModel → ActionsViewModel`), composing one `ActionRegistry` at startup in `App.xaml.cs`. The Actions tab (`ActionsViewModel`/`IActionEditorViewModel`) supports adding/removing/selecting multiple configured actions. There are three built-in action types, each with an editor VM implementing `IActionEditorViewModel`: **Email** (`EmailActionViewModel`, HTML or Markdown body templates via `EmailActionConfig.BodyFormat`, converted with Markdig) and **Spreadsheet Export** (`SpreadsheetExportActionViewModel`, Phase 7 — an ordered column list mixing merged fields with Scriban calculated columns, plus a Scriban-templated output path; see "Phase 7 implementation notes" in `PLAN.md`) and **Webhook** (`WebhookActionViewModel`, Phase 6 — per-row or batch JSON requests from a Scriban body template; see "Phase 6 implementation notes" in `PLAN.md`). The Filter tab (`FilterViewModel.RootGroup`) is a recursive tree of `FilterGroupViewModel` nodes (each with its own combinator, conditions, and subgroups) matching `FilterGroup`'s nestable shape one-to-one, rendered by the recursive `Views/FilterGroupView.xaml`. `MainViewModel` has Save/Open Project commands (Project menu in `MainWindow.xaml`) that round-trip the whole pipeline through `ProjectSerializer`/`SheeterProject`, and the Email tab has independent Save/Load Body Template commands (plain-text `.scriban-html`/`.scriban-md` files). See "Phase 3"/"Phase 4"/"Phase 5 implementation notes" in `PLAN.md` — Phase 5 closed out the flat-filter-group and single-fixed-action-panel simplifications flagged in Phases 3/4; the single-pairwise-join limitation (`JoinViewModel`) is still open for a future phase.

## Architectural invariants — do not violate

- **`Sheeter.Core` must stay UI-free.** No `System.Windows.*` references. All pipeline logic (data source loading, joining, filtering, templating, actions) belongs in Core so it stays testable and reusable.
- **The pipeline is one-directional and stage-agnostic**: `DataSources → Join → Filter → MergeResult → IMergeAction[]`. Join/filter code must never depend on which action(s) will run afterward — that coupling is exactly what the `IMergeAction` abstraction exists to prevent. Email is not special-cased anywhere in Core.
- **New output types are `IMergeAction` implementations**, not special cases bolted onto the pipeline. Each new action gets its own subfolder under `Actions/`, its own config class, and a `TypeId` string used for polymorphic JSON serialization in saved projects.
- **Action configs must serialize/deserialize via the existing type-discriminated JSON scheme** in `Projects/ProjectSerializer`. Don't add a parallel serialization path for a new action type. Concretely: a new action registers a `typeId`, an `ActionConfig` subclass, and a `Func<ActionConfig, IMergeAction>` factory with an `ActionRegistry` instance — the `ActionEntryJsonConverter` resolves the config's CLR type from that registry at read time. `ActionRegistry` is an instance class, not static/global state — don't make it static, tests rely on constructing their own registry with fake action types.
- **New `ActionConfig` fields must be optional with a default**, never `required`, once any built-in action ships — a saved `.shtr` from before the field existed must still deserialize (see `EmailActionConfig.BodyFormat` defaulting to `Html`).
- **Scriban stays pinned to a current release**, not an old 5.x line — `dotnet build` will surface `NU190x` warnings if the referenced version has known CVEs. Check for those warnings after bumping the package.
- **Scriban templates stay sandboxed.** Do not relax the default sandboxing (arbitrary member/reflection access) for convenience — templates are user-authored, saved to disk, and reused across projects.
- **Type inference for filter operators happens at load time**, per column, with user override — not per-filter guessing. Gt/lt/date-before/date-after operators rely on the column's inferred type, not string comparison.
- **Merged column names contain a literal `.`** (`JoinEngine` always qualifies as `"SourceName.ColumnName"`). This has already broken two different consumers that treat `.` as a path separator instead of a literal character: WPF's auto-generated `DataGrid` columns (fixed via `DataGridPreviewBehavior`, rebinding with `[ColumnName]` indexer syntax) and Scriban templates (fixed in `ScribanTemplateRenderer`, which now exposes each source as a nested object so `{{ Source.Field }}` resolves as member access). Any new code that binds to or renders a `MergeResult` field by name needs to account for this.

## Known edge cases to handle deliberately (not silently)

- **Join key duplicates**: if the "right" side of a join has duplicate keys (one-to-many), this must be an explicit, chosen behavior (error / first-match / row-multiplication) — not an accident of implementation.
- **Join misses**: unmatched rows on inner/left joins should be surfaced as a count to the user, never dropped silently.
- **Mixed-type spreadsheet columns**: Excel cells that look numeric/date but are stored as text (or vice versa) should be caught at column-type inference, with a way for the user to override.
- **Action failures are per-row, not fatal to the batch**: one row failing to render/post/export should be recorded in the run summary and not abort the rest of the run.

## Conventions

- MVVM in `Sheeter.App`: ViewModels contain no direct references to `Sheeter.Core` I/O side effects beyond calling into Core services — keep view logic thin.
- Prefer adding unit tests in `Sheeter.Core.Tests` alongside any new join/filter/action/templating logic rather than relying on manual WPF testing for correctness.
- Shared test-only fakes (e.g. a minimal `IMergeAction`/`ActionConfig` pair for exercising the registry/serialization without a real built-in action) live under `Sheeter.Core.Tests/TestSupport/`.
- No sending of email/webhooks should happen automatically as a side effect of loading or previewing — actions only execute on an explicit user-triggered "Generate/Run" action.
- **The pipeline stages re-run themselves when the data underneath them changes.** `DataSourcesViewModel.SourceDataChanged` → `JoinViewModel` → `JoinViewModel.ResultChanged` → `FilterViewModel`, so a replaced/reloaded spreadsheet can't leave a stale join or filter result on screen. Keep that chain in pipeline order — a new stage listens to the stage *above* it, never to `SourceDataChanged` directly, or two handlers on one event would re-run in subscription order instead of pipeline order. A stage that can't re-run must clear its stale result rather than keep displaying it.
- **Join and Filter are optional stages for the *user*, even though the data always flows through them.** A single loaded spreadsheet passes straight through (`JoinViewModel.RequiresJoin` gates the Preview Join command and the whole Join editor), and nothing may require a filter to have been applied before actions can run. Anything that needs rows to act on calls `FilterViewModel.GetRowsForActions()`, never `FilteredResult` directly — it applies whatever filter is configured (an empty tree meaning "every row"), so configured-but-unapplied conditions are honoured rather than silently ignored.
- **An action's editor VM owns running it** (`IActionEditorViewModel.RunAsync`), because only it can validate its own config and build its own `ActionRunContext`. Its own Generate/Export button and the Actions tab's "Run All Actions" must both go through that one method so they can't diverge. Validation failures return an `ActionRunResult` with a batch-level failure — never an exception, which would abort the whole Run All pass.
- **A computed pass-through property over another view model's property (e.g. `EmailActionViewModel.AvailableFields` over `FilterViewModel.AvailableFields`) does not raise its own `PropertyChanged` for free.** Either back it with `[ObservableProperty]` directly, or explicitly relay the source view model's `PropertyChanged` and re-raise your own — otherwise bound controls silently never refresh.

## Verifying WPF changes

`dotnet test` covers `Sheeter.Core` but proves nothing about the UI. For `Sheeter.App` changes, build and actually launch the app (`dotnet run --project Sheeter.App`), then confirm the change live — don't rely on "it compiles" as evidence a binding or command wiring works.

This environment can drive most of that itself: invoke buttons/tabs via `UIAutomationClient`, and capture the running window with `PrintWindow` (a plain screen-region screenshot misses it — the window can render on a virtual desktop with negative screen coordinates that a naive full-screen capture won't include). What it can't reliably automate is native OS dialogs (the Open File / Save File / Save Folder pickers) — when a change needs one, **stop and ask the user to pick the file/folder or otherwise complete the dialog** rather than spending time hunting for it. Concretely: clicking a button that opens an `OpenFileDialog`/`SaveFileDialog`/`OpenFolderDialog` does not spawn a new top-level window under the app's process the way you'd expect (it doesn't reliably show up via `AutomationElement.RootElement.FindAll` by `ProcessIdProperty`, nor as a separate process with its own `MainWindowTitle`) — repeated attempts to locate/drive it this way have burned time without success. Don't loop trying alternate automation strategies for these dialogs; ask the user directly, then resume driving the rest of the flow once they confirm the dialog is done. Several real bugs in this app (stale join column names after a rename, empty Filter/Email field pickers, the join-preview blank-cell bug) were only caught this way, not by compiling or by reasoning about the binding in isolation — treat a live check as required before calling a UI fix done, not optional polish.
