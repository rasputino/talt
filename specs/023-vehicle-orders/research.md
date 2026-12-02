# Research: Per-vehicle destination lists (feature 023)

Each entry gives the decision, the rationale and the alternatives considered. Current code facts come from
`src/Talt.Core/Vehicles/LineRegistry*.cs`, `LineCommands.cs`, `RoadVehicleSystem.*`, `Rails/TrainSystem.*`,
`Intermodal/IntermodalSystem.*`, `Demand/ILinkSource.cs` and `Saves/SaveSystemSections.cs`.

## Current state (what changes)

- One `LineRegistry` owned by `RoadVehicleSystem` holds every line (1–64 `LineStop`s, owner, number, colour, name,
  yearly statistics, interval and last road/rail departures). Road vehicles hold `_line[slot]` + `_stopIndex[slot]`,
  trains `Train.LineId` + `StopIndex`, intermodal vehicles `IntermodalMotion.Line` + `StopIndex`; all three read stops
  through `Lines.StopCount(id)` / `Lines.StopAt(id, i)`.
- Statistics are attributed to the line (`RecordProfit`, `RecordBoarding`, `RecordDistance`, open distances collected
  on demand) and saved in section `LSTA`; lines themselves are saved inside `RVEH`.
- Interval keeping: `LineRegistry.TryDispatch` (road, rail) and `IntermodalSystem._departures` keyed by
  `(line, isAircraft)`.
- Cargo routing (`ILinkSource.CollectLinks`) reports one service per (line × cargo) with vehicles, sized by
  `Lines.NextId × cargoCount`. The reference scenario seeds 7 722 lines with at most eight vehicles each.
- Commands: `createLine`, `deleteLine`, `renameLine`, `editLineStops`, `setLineInterval`, `assignLine`,
  `assignTrainLine`, `assignIntermodalLine` (plus the intermodal `createLine` path with `IntermodalVehicleId`).

## R1 — Storage: interned, reference-counted destination lists

**Decision**: Replace `LineRegistry` with `DestinationListRegistry` (Core, `Vehicles/`): an internal store of
immutable lists, each keyed by **(owner, service mode, destinations)**. A vehicle holds a list id (or −1 for an empty
list). Editing a vehicle's list builds the new content, looks it up (or creates it), points the vehicle at it and
releases the old one. Each list keeps a reference count; a list whose count drops to zero is removed and its id goes
back to a free pool that hands out the lowest free id first.

**Rationale**: This is the copy-on-write sharing allowed by FR-023, and the shared id *is* the derived route
(FR-012), so grouping, cargo links (FR-018) and spacing (FR-017a) all key on one small integer. The existing
`StopCount(id)` / `StopAt(id, i)` read API stays the same, so the hot paths in the three vehicle systems change very
little. Reusing the lowest free id keeps the per-(list × cargo) link arrays bounded and deterministic.

**Alternatives considered**: a 64-entry inline array per vehicle (simple, but 20 000 × 64 × 5 bytes ≈ 6.4 MB and
grouping needs hashing every refresh); per-vehicle `List<>` objects (allocation per vehicle, still needs grouping);
monotonic never-reused ids (link arrays would grow without bound with every edit).

## R2 — Lookup key and hashing

**Decision**: Look lists up by a 64-bit XxHash3 of (owner, mode, station ids, rules), with collisions resolved by
comparing content, in a `Dictionary<ulong, int>` plus a collision chain. The hash is stored with the list and is also
the seed for the derived colour (R9).

**Rationale**: Deterministic on every platform (XxHash3 is already used for fingerprints), cheap, and exact.

**Alternatives considered**: a string key (allocates); a `SortedDictionary` on content (slower, no gain).

## R3 — Service mode in the key

**Decision**: `ServiceMode` = Road, Rail, Ship, Aircraft. Lists of different modes are never shared, so a route
always has a single mode; the spec's "mode(s)" column shows one mode per row.

**Rationale**: Spacing (FR-017a) only makes sense among vehicles with the same round trip; the old interval was
already kept separately for road and rail, and for ships and aircraft (`(line, isAircraft)`). Station sets per mode
rarely coincide anyway.

**Alternatives considered**: mode-free key (a bus and a train on the "same" list would share spacing and statistics,
which would be misleading).

## R4 — Player actions

**Decision**: Two new commands replace the eight line commands (contracts/commands.md):
`editDestinations` (ops Add, Remove, Move, Rule, Clear) and `copyDestinations` (from a source vehicle, any kind).
Vehicles are addressed by a `VehicleRef` (kind Road/Train/Intermodal + id), because each system has its own ids.
`cloneVehicle` and `cloneTrain` keep the source list id (reference count +1, no copy). Replacement keeps the list.
Edits may empty a list (no more "last stop" refusal); `startVehicle`, `startTrain` and starting intermodal vehicles
refuse an empty list with a new `no-destinations` reason (today only the `NoOrders` train and road status exists; it
is renamed `NoDestinations` and added to intermodal vehicles). A copy with nothing servable is refused with
`nothing-to-copy`.

**Rationale**: Fewer commands, one validation path for every mode; copy-with-omissions (FR-009) is a pure filter
applied identically in validation, apply and the client preview, so the client can name the stations left out
without the command having to return data.

**Alternatives considered**: one command per mode (triplicates validation); a "set whole list" command (larger
recorded sessions, and edits in the window are naturally single operations).

## R5 — Keeping the target after an edit (FR-007)

**Decision**: One pure function `DestinationRetarget.NextIndex(oldList, oldIndex, newList)` used by all three
systems: if the old target station occurs in the new list, take the occurrence at or after `oldIndex` (wrapping);
otherwise take `min(oldIndex, newCount − 1)` wrapping to 0 past the end; −1 for an empty list. A vehicle loading at
the station keeps loading only if the chosen row is the same station; the load rule is read from that row.

**Rationale**: Deterministic, unit-testable over every op, and identical across modes (today each system has its own
"skip invalid stops" logic, e.g. `IntermodalSystem.Movement` re-finds the station by scanning).

## R6 — Statistics per vehicle (FR-015, FR-016)

**Decision**: Each system keeps `VehicleYearStatistics` (profit, passengers, freight, occupied distance, capacity
distance) for the current and previous year plus a `HasPreviousYear` flag per vehicle: SoA arrays in
`RoadVehicleSystem`, fields on `Train` and `IntermodalVehicle`. `RecordProfit/Boarding/Distance` move from the
registry to the vehicle. Open (unfinished-leg) distances keep the existing on-demand collection, now per vehicle.
Year close iterates vehicles. Route figures are summed on demand by a Core query (`RouteSummaries`) that walks the
vehicles once into a reused buffer indexed by list id; the client calls it at most every 500 ms while the routes
window is open. Migration starts every vehicle at zero with `HasPreviousYear = false`; old per-line figures are read
and discarded (company totals live in finance and are untouched).

**Rationale**: Matches the spec; 20 000 vehicles × ~88 bytes ≈ 1.8 MB; summing is O(vehicles) and off the tick path.

**Alternatives considered**: statistics per list id (lost or wrongly merged whenever a vehicle edits its list).

## R7 — Automatic spacing (FR-017a, FR-017b)

**Decision**: Per list id the registry keeps `LastDeparture` (tick of the last departure from destination 0, −1 none)
and `RoundTripTicks` (0 = unknown). Per vehicle the system keeps `LastLoopStart` (tick of its last departure from
destination 0). On a departure from destination 0: if `LastLoopStart ≥ 0`, the measured loop updates the route's
round trip with an integer moving average `rt = rt == 0 ? loop : (3 × rt + loop) / 4`. A vehicle ready to leave
destination 0 (after unloading/loading and full load) asks `TryDepart(list, tick)`: with `n` = vehicles of the list
in service, if `n ≥ 2`, `rt > 0`, `LastDeparture ≥ 0` and `tick − LastDeparture < rt / n`, it waits; otherwise it
departs and sets `LastDeparture = tick`. A late vehicle therefore never waits more than the remaining gap.
`n` is an in-service counter per list id, updated incrementally at the state transitions (start, stop, depot
enter/leave, breakdown begin/end, list change, sale); a debug consistency check and a test compare it with a full scan.
Rail signals, reservations, airport and lock queues are checked after spacing as today.

**Rationale**: Integer-only and deterministic; reuses the existing dispatch call sites (`TryDispatch` for road and
rail, `_departures` for intermodal), which already run in the sequential event phase. The moving average follows
changes in traffic without storing history.

**Alternatives considered**: target departure slots computed from the first vehicle's schedule (fragile when vehicles
break down); spacing at every destination (more waiting, little gain); a per-vehicle minimum wait (rejected in
clarification).

## R8 — Automatic route numbers (FR-013a)

**Decision**: Each list stores a `Number`, unique per owner, assigned when the list is created (lowest free number for
that owner, kept in a per-owner sorted free set) and released when it is removed. When a vehicle's edit removes its
old list and creates a new one in the same command, the old list is released **before** the new one is acquired, so a
lone vehicle keeps its number. Numbers are saved with the registry.

**Rationale**: Deterministic, stable while the route exists, survives save and load at no extra cost because the
registry is saved anyway.

## R9 — Derived colour

**Decision**: The client maps the list's stored hash to a colour of the existing overlay palette
(`NetworkOverlay.LineColors`, hash modulo its length); the same list always gets the same colour. Number and colour together disambiguate routes.

**Alternatives considered**: colour by number (changes if a route is re-created with a different number).

## R10 — Cargo routing (FR-018, FR-019)

**Decision**: `CollectLinks` in the three systems iterates list ids instead of line ids, exactly as today: per
(list × cargo) cell, summed capacity and slowest speed of the vehicles on it; one `BeginLine/AddStop/EndLine` per
cell with vehicles. `LinkVersion` combines the registry version and the system version. `ILinkSource` and
`LinkCollector` keep their names and shapes (doc comments say "service" instead of "line").

**Rationale**: With interned lists the number of reported services equals the number of distinct routes, which for
migrated saves equals the number of former lines in use, so routing results (FR-019) and cost (FR-018) are unchanged
by construction. Benchmarked with `DemandBenchmarks` on the reference scenario.

## R11 — Saves and migration (FR-020)

**Decision**: Section versions: `RVEH` 2 → 3 (registry with lists, reference counts, numbers, spacing state; per
vehicle list id, `LastLoopStart` and statistics), `TRAI` 2 → 3, `IMFL` 1 → 2 (same per-vehicle fields), `LSTA` 1 → 2
(line statistics removed; town, station and traffic history unchanged). Reading older versions: `RVEH` v2 reads the
old lines into a temporary legacy table inside the registry; each system maps a vehicle's old line id to
`Intern(owner, mode, stops of that line)` and keeps its stop index (same content, same index); `LSTA` v1 reads and
discards line statistics and intervals; after all sections are read the legacy table is dropped and reference counts
are verified. Vehicles whose line no longer exists get −1. Numbers are assigned in restore order (road slots, then
trains, then intermodal), so migration is deterministic.

**Rationale**: Uses the existing per-section version migration (`SaveSection.Read` receives the stored version).

## R12 — Recorded sessions and goldens (FR-021)

**Decision**: `RecordedSession.CurrentFormatVersion` 1 → 2; version 1 is refused with an "unsupported session format"
message (the existing `NotSupportedException` path, with a localized message in the client and a clear error in
`Talt.Headless replay`). `ci/sessions/windows-reference.json` is re-recorded, and the values in
`ci/golden-fingerprints.json` and `GoldenFingerprintTests.cs` are regenerated, with the commit message saying the
simulation rules changed on purpose.

## R13 — Client

**Decision**: A shared `DestinationsSection` widget used by `VehicleWindows`, `TrainWindows` and `TerminalWindows`
(numbered rows, current-target marker, per-row rule dropdown, up/down/remove, Add (map pick mode that adds clicked
stations, Esc ends), Copy from… (picker list of compatible vehicles plus "pick on map"), Clear, and the spacing wait
status). `LinesWindow` becomes `RoutesWindow` (F4 kept; virtualized rows from `RouteSummaries`); `LineWindow` becomes
a read-only `RouteWindow` listing the route's vehicles. `NetworkOverlay` draws list ids instead of lines, with the
derived colour and number in the legend. Line-mode tool, "New line", rename, delete, interval controls and their
string keys are removed; new keys go to both `Strings.en.json` and `Strings.es.json`.

## R14 — Seeders, scenarios, tools

**Decision**: `VehicleSeeder` and `TrainSeeder` give the first vehicle of each pair a list with `editDestinations`
and the rest `copyDestinations` (so seeded scenarios still share lists and keep 7 722 routes). `Talt.Headless`
options that mention lines are renamed. Tests that build lines (`VehicleKit`, `RailKit`, `DemandKit`,
`SaveTestGames`, ...) use a helper that gives vehicles lists.

## R15 — Performance

**Decision**: Budgets: tick 4 ms average / 8 ms worst on the reference scenario, zero allocation in steady ticks and
frames, link rebuild ≤ 10 % over the current figure. New `DestinationBenchmarks`: edit and copy (intern) cost,
`RouteSummaries` over 20 000 vehicles / 200 routes, spacing dispatch. Existing `DemandBenchmarks`,
`VehicleTickBenchmarks`, `TrainBenchmarks`, `SaveLoadBenchmarks` re-run and recorded in `docs/ARCHITECTURE.md`.
Edits allocate a small array per new list; they are player commands, not steady-state tick work (the current line
commands allocate the same way).

**Baselines before the change** (T001, 2026-12-02, Release, BenchmarkDotNet default job, same machine as T053; the
road tick runs as `RoadVehicleBenchmarks`):

| Benchmark | Size | Mean | Allocated |
|---|---|---:|---:|
| `DemandBenchmarks.BuildProblems` (link rebuild) | 50 000 vehicles | 3 246 µs | 0 |
| `DemandBenchmarks.Solve` | 50 000 | 9 831 µs | 9 997 B |
| `DemandBenchmarks.TablesDay` | 50 000 | 280 µs | 0 |
| `DemandBenchmarks.Tick` | 50 000 | 3 777 µs | 8 730 B |
| `RoadVehicleBenchmarks.Tick` | 10 000 / 50 000 / 100 000 | 629 / 3 705 / 3 556 µs | 4.6 / 6.5 / 6.9 KB |
| `RoadVehicleBenchmarks.TickSequential` | 10 000 / 50 000 / 100 000 | 1 524 / 12 210 / 12 186 µs | 0.5 / 1.3 / 1.3 KB |
| `TrainBenchmarks.Tick` | 1 000 / 5 000 trains | 204 / 1 444 µs | 2.1 / 3.4 KB |
| `SaveLoadBenchmarks.Capture` / `Write` / `Load` | reference | 81.8 / 136.1 / 241.0 ms | 0 / 361 KB / 641 MB |

## R16 — No new dependencies

**Decision**: None. XxHash3 (`System.IO.Hashing`) is already referenced.
