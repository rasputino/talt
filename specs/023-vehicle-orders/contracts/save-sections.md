# Contract: save sections (feature 023)

Sections are read in the existing restore order. Each `Read` receives the stored version and migrates older
layouts. Section ids and order are unchanged.

## `RVEH` 2 → 3

Version 3 writes, after the road vehicle state:

1. Destination list registry: count; per live list in id order: id, owner, mode, number, destination count,
   destinations (station id, rule), reference count, in-service count, last departure, round-trip ticks.
   The hash is recomputed on load and not stored.
2. Per road vehicle (slot order): list id, stop index, last loop start, current and previous
   `VehicleYearStatistics`, has-previous-year flag.

Reading version 2: the old line table (`id, owner, number, colour, name, stops`) goes into a temporary legacy table
in the registry; each road vehicle's old `_line` value is mapped with `AcquireLegacy(lineId, owner, Road)`, which
interns that line's stops for the vehicle's mode (−1 if the line is missing or has no stops); the stop index is kept.
Statistics start at zero with has-previous-year false.

## `TRAI` 2 → 3, `IMFL` 1 → 2

Same per-vehicle fields as `RVEH` v3 (list id, stop index, last loop start, statistics). Older versions map the
vehicle's old line id through the legacy table with mode Rail, Ship or Aircraft. `IMFL` v1's `_departures` table is
read and discarded.

## `LSTA` 1 → 2

Version 2 drops the line statistics block; town history, station history and traffic are unchanged. Reading version
1 reads and discards line statistics, interval days and last departures.

## After all sections are read

The legacy table is dropped. Reference counts and in-service counts are recomputed from the vehicles and compared
with the stored values (version 3) — a mismatch fails the load with a clear error. For migrated saves they are set
from the scan. Route numbers for migrated lists are assigned in acquisition order (road slots, then trains, then
intermodal vehicles), so the same old save always migrates to the same state and fingerprint.

## Compatibility

A save with these versions is refused by older builds through the existing "too new" check. Old saves load with no
warning beyond the existing data-change warning.
