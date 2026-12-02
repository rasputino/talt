# Contract: commands (feature 023)

Commands are `ISimulationCommand`s, validated on submission, applied at the start of the next tick, and serialized
in recorded sessions (format version 2). Refusal reasons are `ConstructionReasons` ids with English and Spanish
messages.

## VehicleRef

`{ "kind": 0|1|2, "id": int }` — 0 road vehicle, 1 train, 2 intermodal vehicle (ship or aircraft). Each system has
its own id space.

## `editDestinations`

```json
{ "type": "editDestinations", "companyId": 1, "vehicle": { "kind": 0, "id": 42 },
  "op": 0, "index": 2, "stationId": 17, "to": 0, "rule": 0 }
```

| op | Meaning | Uses |
|---|---|---|
| 0 Add | Insert `stationId` with `rule` at `index` (0..count) | index, stationId, rule |
| 1 Remove | Remove the row at `index` | index |
| 2 Move | Move the row at `index` to `to` | index, to |
| 3 Rule | Set the rule of the row at `index` | index, rule |
| 4 Clear | Remove every row | — |

Refusals: `no-map`, `no-vehicle` (missing or another company's: `owned-by-other`), `invalid-index`,
`too-many-stops` (64), `no-station`, `owned-by-other` (station), `stop-incompatible` / `wrong-kind` (station not
servable by the mode — existing reasons), `adjacent-duplicate` (new; Add only), `invalid-value` (op or rule).

Apply: computes the new content, `Release(old)` then `Acquire(new)` (empty → −1), moves the in-service count,
retargets with `DestinationRetarget` (FR-007), bumps the system's link version.

## `copyDestinations`

```json
{ "type": "copyDestinations", "companyId": 1, "vehicle": { "kind": 1, "id": 7 }, "source": { "kind": 0, "id": 42 } }
```

Filters the source's destinations to those the target's mode can serve (keeping order and rules), merges adjacent
repeats, and replaces the target's list. Same mode and nothing filtered → the target simply acquires the source's list
id. Refusals: `no-vehicle` (target or source), `owned-by-other`, `nothing-to-copy` (new: the source is empty or no
destination is servable by the target). Copying a vehicle onto itself is accepted and changes nothing.

The client computes the same filter (`DestinationFilter.ForMode`, Core, pure) to show which stations will be left
out before submitting.

## Changed commands

| Command | Change |
|---|---|
| `buyVehicle`, `buyRailVehicle`, `buyIntermodalVehicle` | New vehicles have an empty list |
| `cloneVehicle`, `cloneTrain` | The clone acquires the source's list id (same list, independent from then on) |
| `startVehicle`, `startTrain`, intermodal start | Refused with `no-destinations` when the list is empty |
| Replacement (feature 016) | The replacement keeps the replaced vehicle's list id, stop index and statistics |

## Removed commands

`createLine`, `deleteLine`, `renameLine`, `editLineStops`, `setLineInterval`, `assignLine`, `assignTrainLine`,
`assignIntermodalLine` are removed from `CommandSerializer`. Reasons `no-line` and `last-stop` are removed when no
longer used.

## Recorded sessions

`RecordedSession.CurrentFormatVersion = 2`. Reading `formatVersion: 1` throws `NotSupportedException`; the client
shows `session.unsupportedFormat` and `Talt.Headless replay` prints "Recorded session format 1 is no longer supported
(lines were replaced by per-vehicle destinations in feature 023)." and exits with a non-zero code.
