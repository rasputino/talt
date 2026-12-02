# Data model: Per-vehicle destination lists (feature 023)

All simulation fields are integers (fixed-point where noted) and included in the state fingerprint. New simulation
types are registered in `NoFloatingPointStateTests`. Decisions referenced as R*n* are in [research.md](research.md).

## Destination

| Field | Type | Rules |
|---|---|---|
| StationId | int | A station of the list's owner that the list's mode can serve |
| Rule | `StopRule` (byte) | LoadIfAvailable (0, default), FullLoad (1), UnloadOnly (2), NoLoading (3) — unchanged enum |

`LineStop` is renamed `Destination`; `StopRule` keeps its name and values.

## ServiceMode (new, byte)

Road (0), Rail (1), Ship (2), Aircraft (3). Fixed per vehicle by its model.

## DestinationList (internal, interned — R1, R2)

| Field | Type | Rules |
|---|---|---|
| Id | int | ≥ 0; lowest free id is reused after removal |
| Owner | int | Company id |
| Mode | ServiceMode | Part of the identity |
| Destinations | Destination[1..64] | Immutable once interned; no two consecutive entries share a station, and with 2 or more entries the last and first differ too; a single entry is valid |
| Hash | ulong | XxHash3 of (Owner, Mode, Destinations); lookup key and colour seed |
| RefCount | int | Number of vehicles pointing at the list; the list is removed when it reaches 0 |
| InService | int | Vehicles of the list that are started and not in a depot, stopped or broken down (R7) |
| Number | int | ≥ 1, unique per owner among live lists; lowest free on creation (R8) |
| LastDeparture | long | Tick of the last departure from destination 0, −1 none (R7) |
| RoundTripTicks | long | Moving average of measured loops, 0 unknown (R7) |

**Invariants** (checked by tests and, in debug builds, after load):
- No two live lists have equal (Owner, Mode, Destinations).
- `RefCount` equals the number of vehicles whose list id is `Id`; `InService` equals the number of those in service.
- `Number` is unique per owner.
- An empty list is never interned; vehicles without destinations hold −1.

**Lifecycle**: created on the first reference (`Acquire(owner, mode, destinations)` → id); shared by later identical
references; on `Release(id)` reaching zero it is removed, its number and id freed. When one command both releases
and acquires for the same vehicle, release happens first (R8).

## DestinationListRegistry (replaces LineRegistry)

| Member | Purpose |
|---|---|
| `Count`, `IdAt(i)` | Live lists in id order (deterministic iteration) |
| `StopCount(id)`, `StopAt(id, i)` | Read API kept from `LineRegistry` for hot paths |
| `OwnerOf`, `ModeOf`, `NumberOf`, `HashOf`, `RefCountOf` | Queries |
| `Acquire`, `Release`, `Edit(id, op…) → newId` | Copy-on-write operations used by commands |
| `TryDepart(id, tick)`, `RecordLoop(id, ticks)`, `SetInService(id, delta)` | Spacing (R7) |
| `RemoveStation(stationId) → remap` | Rebuilds every list containing the station, merging adjacent repeats; lists that become identical merge; returns old→new id mapping for vehicles |
| `Version` | Increments on any change (link rebuilds, client caches) |
| `NextId` | One past the highest id in use (sizes per-list arrays) |

## Vehicle additions (road SoA arrays, `Train` fields, `IntermodalVehicle` fields)

| Field | Type | Replaces | Rules |
|---|---|---|---|
| ListId | int | `_line[slot]`, `Train.LineId`, `IntermodalMotion.Line` | −1 when empty |
| StopIndex | int | unchanged | Index into the list; −1 when empty; kept by `DestinationRetarget` on changes (R5) |
| LastLoopStart | long | — | Tick of this vehicle's last departure from destination 0, −1 none |
| Current | VehicleYearStatistics | line `Current` | Open year |
| Previous | VehicleYearStatistics | line `Previous` | Last closed year |
| HasPreviousYear | bool | line flag | False for new and migrated vehicles until a year closes |

`VehicleYearStatistics` (renamed from `LineYearStatistics`): Profit (money units), Passengers, Freight,
OccupiedDistance and CapacityDistance (unit × fixed-point distance), with `LoadPercent` as today.

## Route (derived, not stored — R6, R8, R9)

A live `DestinationList` seen from the player's side: number, colour (client, from `Hash`), ordered stations, mode,
vehicle count (`RefCount`), and sums of its vehicles' `Current`/`Previous` statistics with load factor =
ΣOccupiedDistance / ΣCapacityDistance (none when the sum of capacity is 0). Previous-year figures show as unavailable
while any of its vehicles has `HasPreviousYear = false` and none has true.

`RouteSummaries` (Core): fills a reused array indexed by list id with the sums, walking each system's vehicles once.
Called by the client at most every 500 ms while the routes window is open; never from the tick.

## State transitions

**Vehicle list**: Empty (−1) ⇄ HasList(id). `editDestinations`/`copyDestinations`/station removal move between ids;
`Clear` or removing the last destination → Empty. Starting a vehicle in Empty is refused (`no-destinations`); a
running vehicle that becomes Empty shows the `NoDestinations` status (renamed from `NoOrders` in road and rail status
enums, added to intermodal) and takes no new target.

**Spacing at destination 0** (only when list `InService ≥ 2` and `RoundTripTicks > 0`):
Arrived → Unloading/Loading (rules as today) → ReadyToLeave → (gap not elapsed) WaitingForSpacing → Departing.
On Departing: `RecordLoop(now − LastLoopStart)` if `LastLoopStart ≥ 0`; `LastLoopStart = now`;
`LastDeparture = now`. Rail signals/reservations and airport/lock queues are evaluated after spacing.

**InService counter** changes on: start (+1), stop/enter depot (−1), leave depot started (+1), breakdown begin (−1)
and end (+1), list change (−1 old, +1 new, if in service), sale (−1 if in service).

## Removed state

Line number, colour, name, `IntervalDays`, `LastRoadDeparture`, `LastRailDeparture`, `IntermodalSystem._departures`,
per-line statistics and open distances, `LineRegistry.EverUsed` (replaced by the registry having ever held a list).

## Validation rules (commands — see contracts/commands.md)

- Vehicle exists and belongs to the company.
- Add: index 0..count, count < 64, station owned and servable by the mode, not equal to the neighbours it would sit
  between (wrap-around neighbours count only when the resulting list has 2 or more entries).
- Remove/Move/Rule: index (and target index) in range. Adjacent repeats that a Remove or Move creates are merged
  (keeping the first row's rule), as for station removal; only Add refuses an adjacent duplicate.
- Copy: source exists and belongs to the company; at least one source destination servable by the target's mode
  (otherwise `nothing-to-copy`);
  after filtering, adjacent repeats are merged (never refused for that reason).
