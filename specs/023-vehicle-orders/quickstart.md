# Quickstart: validating per-vehicle destination lists (feature 023)

Contracts: [commands](contracts/commands.md), [save sections](contracts/save-sections.md), [UI](contracts/ui.md).
Data model: [data-model.md](data-model.md).

## Prerequisites

.NET 10 SDK; a Release build (`dotnet build -c Release`). A reference save from the build before this feature with
shared lines of every mode (kept under `tests/Talt.Core.Tests/Saves/` as test data).

## Automated checks

```powershell
dotnet build
dotnet test --filter "Category!=Gpu"
dotnet test tests/Talt.Core.Tests --filter "FullyQualifiedName~Destination"
dotnet test tests/Talt.Core.Tests --filter "FullyQualifiedName~Spacing"
dotnet test tests/Talt.Core.Tests --filter "FullyQualifiedName~Migration"
pwsh ci/check-fingerprints.ps1
```

Expected:

| Scenario | Test area | Outcome |
|---|---|---|
| US1 edit ops | `DestinationCommandTests` | Each op changes only the target vehicle; refusals carry the documented reasons; empty list refuses start |
| FR-007 retarget | `DestinationRetargetTests` | Exhaustive small lists × ops × positions keep the target as specified |
| US2 copy | `DestinationCommandTests` | Copies are independent; partial copy keeps servable stations; none servable is refused; clone shares then diverges |
| Interning | `DestinationListRegistryTests` | Identical lists share one id; reference counts and numbers stay consistent under random edit sequences |
| US3 routes | `RouteSummariesTests` | Sums equal per-vehicle figures; load factor uses summed distances |
| Spacing | `SpacingTests` | Four vehicles, round trip 20 days → departures ~5 days apart; late arrival does not wait; one vehicle never waits; full load combined |
| US4 migration | `LineMigrationTests` | Each vehicle's list equals its former line, same next destination, company totals unchanged, statistics zero |
| Sessions | `RecordedSessionTests` | Format 1 refused with the documented message; format 2 round-trips |
| Determinism | `GoldenFingerprintTests`, parallel-vs-sequential tests | Pass with regenerated goldens |
| Demand | `RouterDeterminismTests`, `LineReconciliationTests` (renamed) | Migrated save yields the same links and routing as before |

## Benchmarks

```powershell
dotnet run --project benchmarks/Talt.Benchmarks -c Release -- --filter "*Destination*" --job short
dotnet run --project benchmarks/Talt.Benchmarks -c Release -- --filter "*Demand*" --job short
dotnet run --project benchmarks/Talt.Benchmarks -c Release -- --filter "*Tick*" --job short
```

Expected: link rebuild within 10 % of the recorded baseline; tick within 4 ms average / 8 ms worst; zero allocated
bytes in steady ticks; route summaries for 20 000 vehicles well under one frame. Record the numbers in
`docs/ARCHITECTURE.md`.

## Manual checks in the client (developer)

```powershell
dotnet run --project src/Talt.Client -c Release -- --map 512x512 --seed 7
```

1. Build two bus stops and a depot, buy a bus: the Destinations section is empty and Start is disabled with a reason.
2. Add both stops by clicking them, set full load on row 1, start: the bus loops between them.
3. Buy two more buses, use Copy from… once from the list and once with "Pick on map": both follow the route; edit one
   and check the others did not change.
4. Open the routes window (F4): one row per distinct list with route number, colour and summed figures; the edited bus
   has its own row.
5. With three buses on one route, watch departures from the first stop spread out; the vehicle window shows the
   spacing wait.
6. Repeat 1–3 for a train, a ship and an aircraft; copy a bus route into a train and check the notice names the
   stations left out.
7. Load the reference save from the previous version: vehicles keep running, the routes window shows the former lines
   as routes with zero statistics.
8. Switch the language to Spanish and check every new text.
