# AGENTS.md

Guidance for AI coding agents working in this repository. See `PLAN.md` for the full architecture writeup — this file is the condensed, action-oriented version.

## What this project is

Sheeter is a C# WPF desktop app that loads multiple Excel spreadsheets, joins them on two matching ID fields, filters the joined rows, and runs one or more pluggable **actions** against the result (email generation, webhook push, spreadsheet export). Configuration and templates are saved to disk for reuse.

## Solution layout

```
Sheeter.sln
 ├─ Sheeter.Core            # no UI dependencies — all pipeline/domain logic lives here
 │   ├─ DataSources/        # ExcelDataSourceLoader, DataSource, ColumnInfo
 │   ├─ Joining/            # JoinEngine, JoinDefinition, JoinNode
 │   ├─ Filtering/          # FilterEngine, FilterCondition, FilterGroup, Operators
 │   ├─ Templating/         # ScribanTemplateRenderer, TemplateValidator
 │   ├─ Actions/            # IMergeAction + built-in actions (Email, Webhook, Export)
 │   └─ Projects/           # SheeterProject, ProjectSerializer
 ├─ Sheeter.App             # WPF: Views, ViewModels (MVVM via CommunityToolkit.Mvvm)
 └─ Sheeter.Core.Tests      # xUnit
```

## Build / test commands

Once the solution is scaffolded:

```
dotnet build
dotnet test
dotnet run --project Sheeter.App
```

Run `dotnet test` after any change to `Sheeter.Core` — join/filter/action logic is the part most likely to have subtle edge-case bugs and is fully unit-testable without touching WPF.

## Current state

Phases 1–3 are done — see `PLAN.md` milestones table. `Sheeter.App` (WPF, CommunityToolkit.Mvvm) is scaffolded with Data Sources/Join/Filter tabs and a single Email Action panel wired into a straight-line pipeline (`DataSourcesViewModel → JoinViewModel → FilterViewModel → EmailActionViewModel`). The email action (`Sheeter.Core/Actions/Email/`, MimeKit-backed) is the only built-in action so far; Webhook and Spreadsheet export start at Phases 5–6. See "Phase 3 implementation notes" in `PLAN.md` for the deliberate phase-3 simplifications (single pairwise join, flat filter group, one fixed action panel instead of an Actions tab) that phases 4+ build on.

## Architectural invariants — do not violate

- **`Sheeter.Core` must stay UI-free.** No `System.Windows.*` references. All pipeline logic (data source loading, joining, filtering, templating, actions) belongs in Core so it stays testable and reusable.
- **The pipeline is one-directional and stage-agnostic**: `DataSources → Join → Filter → MergeResult → IMergeAction[]`. Join/filter code must never depend on which action(s) will run afterward — that coupling is exactly what the `IMergeAction` abstraction exists to prevent. Email is not special-cased anywhere in Core.
- **New output types are `IMergeAction` implementations**, not special cases bolted onto the pipeline. Each new action gets its own subfolder under `Actions/`, its own config class, and a `TypeId` string used for polymorphic JSON serialization in saved projects.
- **Action configs must serialize/deserialize via the existing type-discriminated JSON scheme** in `Projects/ProjectSerializer`. Don't add a parallel serialization path for a new action type. Concretely: a new action registers a `typeId`, an `ActionConfig` subclass, and a `Func<ActionConfig, IMergeAction>` factory with an `ActionRegistry` instance — the `ActionEntryJsonConverter` resolves the config's CLR type from that registry at read time. `ActionRegistry` is an instance class, not static/global state — don't make it static, tests rely on constructing their own registry with fake action types.
- **Scriban stays pinned to a current release**, not an old 5.x line — `dotnet build` will surface `NU190x` warnings if the referenced version has known CVEs. Check for those warnings after bumping the package.
- **Scriban templates stay sandboxed.** Do not relax the default sandboxing (arbitrary member/reflection access) for convenience — templates are user-authored, saved to disk, and reused across projects.
- **Type inference for filter operators happens at load time**, per column, with user override — not per-filter guessing. Gt/lt/date-before/date-after operators rely on the column's inferred type, not string comparison.

## Known edge cases to handle deliberately (not silently)

- **Join key duplicates**: if the "right" side of a join has duplicate keys (one-to-many), this must be an explicit, chosen behavior (error / first-match / row-multiplication) — not an accident of implementation.
- **Join misses**: unmatched rows on inner/left joins should be surfaced as a count to the user, never dropped silently.
- **Mixed-type spreadsheet columns**: Excel cells that look numeric/date but are stored as text (or vice versa) should be caught at column-type inference, with a way for the user to override.
- **Action failures are per-row, not fatal to the batch**: one row failing to render/post/export should be recorded in the run summary and not abort the rest of the run.

## Conventions

- MVVM in `Sheeter.App`: ViewModels contain no direct references to `Sheeter.Core` I/O side effects beyond calling into Core services — keep view logic thin.
- Prefer adding unit tests in `Sheeter.Core.Tests` alongside any new join/filter/action logic rather than relying on manual WPF testing for correctness.
- Shared test-only fakes (e.g. a minimal `IMergeAction`/`ActionConfig` pair for exercising the registry/serialization without a real built-in action) live under `Sheeter.Core.Tests/TestSupport/`.
- No sending of email/webhooks should happen automatically as a side effect of loading or previewing — actions only execute on an explicit user-triggered "Generate/Run" action.
