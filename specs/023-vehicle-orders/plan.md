# Implementation Plan: Per-vehicle destination lists

**Branch**: `023-vehicle-orders` | **Date**: 2026-12-02 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/023-vehicle-orders/spec.md`

## Summary

Shared lines are replaced by a destination list owned by each vehicle (road, rail, ship, aircraft). Internally,
identical lists of the same owner and mode are interned in a reference-counted `DestinationListRegistry` (copy on
write), so the shared list id doubles as the derived route used by the routes overview, cargo routing links,
automatic spacing and the route number. Statistics move from lines to vehicles and are summed per route on demand.
Two commands (`editDestinations`, `copyDestinations`) replace eight line commands; vehicle windows get a Destinations
section, the lines window becomes a read-only routes overview. Old saves are migrated per section version; recorded
sessions move to format version 2 and goldens are regenerated. Details: [research.md](research.md).

## Technical Context

**Language/Version**: C# latest on .NET 10 (nullable, warnings as errors)

**Primary Dependencies**: existing only: Silk.NET + wgpu-native (client), System.IO.Hashing (XxHash3, Core). No new
dependencies.

**Storage**: `.talt` save sections (`RVEH` v3, `TRAI` v3, `IMFL` v2, `LSTA` v2) with migration from the previous
versions; `.talt-session.json` format version 2.

**Testing**: xUnit (`Talt.Core.Tests`, `Talt.Client.Tests`, `Talt.Headless.Tests`), golden fingerprints, CI
fingerprint gate, BenchmarkDotNet.

**Target Platform**: Windows, Linux, macOS (x64 and arm64).

**Project Type**: desktop game (Core library + client + headless tool).

**Performance Goals**: reference tick 4 ms average / 8 ms worst; frame 16.6 ms; routes window with 20 000 vehicles
scrolls within the frame budget; cargo link rebuild ≤ 10 % over the current line-based figure.

**Constraints**: zero managed allocation in steady tick and frame paths; integer-only deterministic state; parallel
ticks equal sequential ones; player-facing text in English and Spanish.

**Scale/Scope**: 20 000+ vehicles; reference scenario with 7 722 seeded routes; up to 64 destinations per list.
Touches `Vehicles/`, `Rails/`, `Intermodal/`, `Demand/`, `Saves/`, `Commands/` in Core; vehicle, train, terminal,
lines and overlay screens in the client; seeders, headless tool, benchmarks and many tests.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-checked after Phase 1 design.*

| Principle | Status | How |
|---|---|---|
| I. Core and client separation | Pass | Registry, commands, retargeting, spacing, statistics and `RouteSummaries` live in `Talt.Core`; the client only renders and submits commands. |
| II. Performance is a feature | Pass | Hot paths keep the `StopCount/StopAt(id)` reads; spacing is O(1) per departure; route sums are off the tick path. New `DestinationBenchmarks`, re-run of demand/tick/train/save benchmarks, numbers in `docs/ARCHITECTURE.md`. |
| III. Data-oriented, deterministic simulation | Pass | Integer state only (new types registered in `NoFloatingPointStateTests`); lowest-free-id reuse and XxHash3 keys are deterministic; spacing runs in the sequential event phase; all edits are commands. |
| IV. Tested increments | Pass | Each user story has independent tests (see quickstart); retargeting and interning are pure and unit-tested; migration tested on reference saves of the previous version. |
| V. Readable, idiomatic C# | Pass | One registry type replacing one, two commands replacing eight, one shared window section; the interning adds a small, documented amount of complexity (justified below). |
| VI. Original content | Pass | Own design and names; the reference game is not named; no assets. |
| VII. Data-driven content | Pass | No new content or balancing values; spacing has no tunables beyond the 3:1 moving average (a rule, not balancing). |
| VIII. Living documentation | Pass | `docs/ARCHITECTURE.md` (vehicles, lines → destination lists, demand, saves, benchmarks), `docs/VISION.md` (decision row already added), `README.md` if options change; strings in both languages. |

Development workflow: no commits unless the developer asks; one feature on this branch.

**Post-design re-check (after Phase 1)**: still passes. The data model keeps every simulation type integer-only, the
contracts add no new dependency, and the migration path follows the existing per-section versioning.

## Project Structure

### Documentation (this feature)

```text
specs/023-vehicle-orders/
├── plan.md              # This file
├── research.md          # Phase 0: decisions R1–R16
├── data-model.md        # Phase 1: entities, fields, invariants, transitions
├── quickstart.md        # Phase 1: validation scenarios
├── contracts/
│   ├── commands.md      # editDestinations, copyDestinations, removed commands, session v2
│   ├── save-sections.md # RVEH v3, TRAI v3, IMFL v2, LSTA v2 and migration
│   └── ui.md            # Destinations section, copy picker, routes window, overlay, string keys
└── tasks.md             # Phase 2 (/speckit-tasks; not created here)
```

### Source Code (repository root)

```text
src/Talt.Core/
├── Vehicles/
│   ├── DestinationListRegistry.cs        # replaces LineRegistry.cs (interning, refcount, numbers, spacing state)
│   ├── DestinationListRegistry.Save.cs   # write/read, legacy-line migration table
│   ├── DestinationRetarget.cs            # FR-007 pure function
│   ├── DestinationCommands.cs            # editDestinations, copyDestinations, VehicleRef; replaces LineCommands.cs
│   ├── VehicleYearStatistics.cs          # replaces LineYearStatistics (LineRegistry.Statistics.cs removed)
│   ├── RouteSummaries.cs                 # on-demand per-route sums for the client
│   ├── SetLineIntervalCommand.cs         # removed
│   └── RoadVehicleSystem.*.cs            # _line → _list, per-vehicle statistics, spacing, links, save v3
├── Rails/TrainSystem.*.cs, Train.cs, TrainCommands.cs, TrainSeeder.cs
├── Intermodal/IntermodalSystem*.cs, IntermodalVehicle.cs, IntermodalCommands.cs
├── Demand/ILinkSource.cs                 # comments only ("service" for "line")
├── Commands/CommandSerializer.cs, RecordedSession.cs (format 2)
└── Saves/SaveSystemSections.cs           # section versions and migration wiring

src/Talt.Client/
├── Screens/DestinationsSection.cs        # new shared widget
├── Screens/VehicleWindows.cs, TrainWindows.cs, TerminalWindows.cs
├── Screens/RoutesWindow.cs               # replaces LinesWindow.cs (+ read-only RouteWindow)
├── Screens/NetworkOverlay.cs, InGameScreen.cs
└── Localization/Strings.en.json, Strings.es.json

tools/Talt.Headless/Program.cs            # session v1 refusal message, renamed options
benchmarks/Talt.Benchmarks/DestinationBenchmarks.cs (new), DemandBenchmarks.cs, RoadVehicleBenchmarks.cs
tests/Talt.Core.Tests/Vehicles/           # DestinationListRegistryTests, RetargetTests, DestinationCommandTests,
                                          # SpacingTests, VehicleStatisticsTests, RouteSummariesTests
tests/Talt.Core.Tests/Saves/              # migration tests from previous-version reference saves
tests/Talt.Core.Tests/Determinism/        # goldens regenerated, NoFloatingPointStateTests registrations
ci/golden-fingerprints.json, ci/sessions/windows-reference.json   # regenerated
```

**Structure Decision**: existing three-project layout (Core, Client, Headless) with tests and benchmarks; no new
projects. Files are renamed in place so history stays readable.

## Implementation order (for /speckit-tasks)

1. Registry, retargeting and per-vehicle statistics in Core with unit tests; the three systems on list ids; new save
   layout and migration of previous-version saves, so the compatibility tests stay green; cargo links per list id.
2. `editDestinations`, start refusal for empty lists, session format 2, Destinations section (US1).
3. `copyDestinations`, clone and replacement keep the list (US2).
4. Automatic spacing, route numbers, `RouteSummaries`, routes window, overlay (US3).
5. Demand equivalence on migrated saves and final goldens and CI reference session (US4, FR-019, FR-021).
6. Benchmarks and `docs/ARCHITECTURE.md`.

Commits only when the developer asks, at phase ends, with the goldens regenerated first, so the full suite passes on
every commit (constitution IV).

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| Interned, reference-counted lists instead of a plain list per vehicle | One id per distinct route keeps cargo routing, spacing, route numbers and the routes view O(routes), and keeps hot-path reads unchanged (FR-018, FR-023) | Inline per-vehicle arrays cost ~6 MB at 20 000 vehicles and need re-grouping by hashing on every refresh and link rebuild |
