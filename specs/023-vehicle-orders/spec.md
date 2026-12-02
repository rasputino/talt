# Feature Specification: Per-vehicle destination lists

**Feature Branch**: `023-vehicle-orders`

**Created**: 2026-12-01

**Status**: Clarified

**Input**: User description: "vehicle-orders: Replace shared lines with a personal, ordered destination list on every vehicle
(road vehicles, trains, ships, aircraft), with copying from other vehicles."

## Context

Today a line is a shared, numbered and coloured list of stops that road vehicles, trains, ships and aircraft are
assigned to (features 012, 015, 017 and 021). Playtesting showed that shared lines confuse players: editing a line
silently changes every vehicle on it, and a vehicle's route lives in a different window from the vehicle. This
feature gives every vehicle its own ordered list of destinations, edited in the vehicle's window and copied from
other vehicles when the player wants several vehicles on the same route. Shared lines disappear as player-facing
objects; the lines window becomes a derived overview of routes.

The decisions below were agreed with the developer as recommended defaults before this spec was written. Each is
recorded as a clarification the developer can still revisit (see "Open questions").

## Clarifications

### Session 2026-12-01 (defaults agreed before specification)

- Q: Do vehicles share or link their destination lists? A: No. Every vehicle owns its own ordered list of up to 64
  destinations, each with one of the existing load rules (load if available, full load, unload only, no loading).
  Editing one vehicle's list never changes another vehicle's list.
- Q: How does a player put several vehicles on the same route? A: "Copy destinations from another vehicle" (picked
  from a list or by clicking the vehicle on the map) makes an independent copy. Cloning a vehicle copies its list.
- Q: What list does a newly bought vehicle get? A: An empty one. Starting a vehicle whose list is empty is refused
  with a reason (as trains already are with the "no orders" reason).
- Q: What happens to the lines window? A: It becomes a derived "routes" overview that groups vehicles whose lists are
  identical and sums their statistics. It is a view only; nothing is assigned to a route.
- Q: What happens to departure intervals per line (feature 017)? A: The player-set interval is dropped (replaced by
  automatic spacing, see session 2026-12-02).
- Q: What happens to line numbers, names and colours? A: Player-chosen numbers, names and colours are dropped. Route
  overlay colours are derived from the list itself (automatic route numbers added in session 2026-12-02).
- Q: Are other order kinds (go to depot or service, pass a station without stopping) included? A: No, out of scope
  for this feature.
- Q: What happens to old saves and recorded sessions? A: Old saves are migrated: each vehicle receives a copy of its
  former line's stops and rules. Old recorded sessions are no longer supported. The CI reference session and the
  golden fingerprints are regenerated because the simulation rules change on purpose.

### Session 2026-12-02

- Q: Without per-line intervals, how do vehicles on the same route avoid bunching? → A: Automatic spacing among the
  company's vehicles whose lists are identical: at the first destination a vehicle waits so that departures of that
  route are spread evenly over its round-trip time.
- Q: When an old save is loaded, what happens to each line's yearly statistics? → A: Every vehicle starts from zero;
  the former figures remain only in the company totals and company history.
- Q: What happens when a copied list contains stations the target vehicle's mode cannot serve? → A: Copy only the
  servable stations and tell the player which were left out; refuse the copy if none is servable.
- Q: Where does a running vehicle go after its list is edited? → A: On to its current target if that station is still
  in the list; otherwise to the destination now at the target's former position, wrapping to the first.
- Q: How does the player tell routes apart without line numbers, names or colours? → A: Derived identity (stations in
  order, colour from the list) plus an automatic route number, stable while the route exists and never chosen by the
  player.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Give a vehicle its own destinations (Priority: P1)

A player buys a bus in a depot, opens its window and, in the "Destinations" section, adds three stations by clicking
them on the map. The rows are numbered 1–3. The player sets "full load" on row 1, moves row 3 up, removes row 2 and
starts the bus, which then visits its destinations in order and loops back to the first.

**Why this priority**: Without a per-vehicle list no vehicle can run at all once shared lines are gone; this is the
core of the feature and is playable on its own.

**Independent Test**: In a new game with two stations and a depot, buy one vehicle of each mode, give each a list
through the vehicle window only, start them and check that each visits its stations in list order with the chosen
load rules, without opening any other window.

**Acceptance Scenarios**:

1. **Given** a newly bought vehicle, **When** its window opens, **Then** the Destinations section is empty and the
   start action is refused with a reason saying the vehicle has no destinations.
2. **Given** a vehicle with destinations A, B, C, **When** the player moves C up one row, **Then** the list reads A,
   C, B and the vehicle's next destination follows the new order.
3. **Given** a vehicle heading to B, **When** the player removes B, **Then** the vehicle continues to the destination
   that followed B and no other vehicle's list changes.
4. **Given** a list with 64 destinations, **When** the player tries to add another, **Then** the action is refused
   with a reason.
5. **Given** a station that a vehicle's mode cannot serve (for example a truck stop for a train), **When** the player
   clicks it while adding destinations, **Then** it is refused with a reason.
6. **Given** a running vehicle, **When** the player clears its list, **Then** the vehicle stops taking new
   destinations and shows the "no destinations" status.

---

### User Story 2 - Copy destinations from another vehicle (Priority: P1)

A player with one working truck route wants five more trucks on it. In each new truck's window the player chooses
"Copy from…", then picks the first truck from a list or clicks it on the map. Each new truck receives the same
destinations and load rules. Later the player edits one truck's list to add a stop; the other trucks are unaffected.
Cloning a vehicle in a depot produces a vehicle with a copy of the original's list.

**Why this priority**: Copying is what makes running many vehicles on one route practical without shared lines.

**Independent Test**: Give vehicle A a list, copy it to B through a list pick and to C by clicking A on the map,
clone A into D, then edit B; A, C and D keep the original list and B shows the edit.

**Acceptance Scenarios**:

1. **Given** vehicle A with a list, **When** the player copies from A into vehicle B, **Then** B's list equals A's,
   replacing whatever B had.
2. **Given** B copied from A, **When** the player edits A's list, **Then** B's list is unchanged.
3. **Given** vehicle A whose list has stations P, Q, R, of which vehicle B's mode cannot serve Q, **When** the player
   copies from A into B, **Then** B's list becomes P, R (with their load rules) and a message names Q as left out.
4. **Given** vehicle A none of whose stations vehicle B's mode can serve, **When** the player tries to copy from A
   into B, **Then** the copy is refused with a reason and B is unchanged.
5. **Given** vehicle A with a list, **When** the player clones A, **Then** the new vehicle has an independent copy of
   A's list.
6. **Given** the copy picker, **When** it opens, **Then** it offers the player's vehicles whose lists have at least one
   station the target can serve, and marks those whose copy would leave stations out.

---

### User Story 3 - See routes at a glance (Priority: P2)

A player opens the routes window and sees one row per distinct destination list in use, showing the stations in
order, the mode, the number of vehicles following it, profit this year and last year, passengers and freight carried
and load factor. Sorting and filtering work as in the former lines window. Opening a row lists the vehicles that
follow that route; selecting one opens its vehicle window.

**Why this priority**: Players with many vehicles still need a network-level view, but vehicles can run without it.

**Independent Test**: Run three vehicles with identical lists and one with a different list; the routes window shows
two rows, with counts 3 and 1, and the summed figures equal the sum of the vehicles' own figures.

**Acceptance Scenarios**:

1. **Given** two vehicles whose lists are identical (same stations, order and load rules), **When** the routes window
   is open, **Then** they appear under one route with a vehicle count of 2.
2. **Given** that route, **When** the player changes one load rule on one of the vehicles, **Then** the route splits
   into two rows on the next refresh.
3. **Given** a route row, **When** the player opens it, **Then** it offers no assign, rename, recolour or interval
   controls; editing happens only in vehicle windows.
4. **Given** four vehicles with identical lists and a measured round trip of 20 days, **When** they arrive at the
   first destination together, **Then** they leave about 5 days apart, and a vehicle that arrives late leaves as soon
   as it is ready.
5. **Given** the route overlay on the map, **When** it is shown, **Then** each distinct route is drawn along roads,
   railways, waterways or flight paths in a colour derived from its list, the same route always gets the same colour,
   and disconnected legs are marked as interrupted.

---

### User Story 4 - Keep playing an old save (Priority: P2)

A player loads a game saved before this feature. Every vehicle that was assigned to a line now has its own list
with that line's stations and load rules, and keeps running where it was. Vehicles without a line have empty lists.
The routes window shows the former lines as routes.

**Why this priority**: Saves are the player's investment; losing them on update is not acceptable.

**Independent Test**: Load a reference save from the previous version with several lines shared by vehicles of
different modes; every vehicle's list matches its former line, the vehicles continue toward the same next stop, and
the game keeps running without errors.

**Acceptance Scenarios**:

1. **Given** an old save with a line of four stops shared by six vehicles, **When** it is loaded, **Then** each of the
   six vehicles has its own list with the same four stops and rules, and the routes window shows one route with six
   vehicles.
2. **Given** an old save where a vehicle was heading to the third stop of its line, **When** it is loaded, **Then** the
   vehicle is still heading to that destination.
3. **Given** an old save with per-line yearly statistics, **When** it is loaded, **Then** company totals and company
   history are unchanged, and every vehicle and route starts with zero figures for the current and previous year.
4. **Given** an old recorded session file, **When** the player or a tool tries to replay it, **Then** it is refused
   with a clear message that the session format is no longer supported.

---

### Edge Cases

- A station in one or more lists is demolished or removed: it is dropped from every list that contains it; adjacent
  repeated destinations created by the removal are merged; vehicles heading to it continue to the next destination;
  a list left empty puts its vehicle in the "no destinations" status.
- Adding a station next to the same station (including last next to first in a list of two or more): refused with a
  reason; non-adjacent repeats are allowed. Removing or moving a row so that the same station ends up twice in a row
  merges the two rows (keeping the first row's load rule), as for a removed station.
- A list with a single destination is allowed: the vehicle keeps serving that station under its load rule. It links
  no stations, so it adds nothing to cargo destination routing.
- Copying from a vehicle that is sold while the picker is open: the copy is refused with a reason and the target is
  unchanged.
- Copying a vehicle's list into itself: no effect.
- A vehicle is sold: its list and its statistics leave the routes overview at the next refresh; company totals keep
  what it earned.
- A vehicle is replaced by the replacement policy (feature 016): the replacement keeps the list and statistics of the
  vehicle it replaces.
- Automatic spacing on a route with one vehicle, or before any round trip has been completed: no waiting.
- Automatic spacing and a "full load" rule at the first destination: the vehicle leaves only when both are satisfied
  (full, and its spacing wait over); railway signals, reservations, airport and lock queues still govern safe
  departures.
- A vehicle whose list is edited stops counting toward its old route's spacing and starts counting toward the new
  one at once; a vehicle that is stopped, in a depot or broken down does not count.
- 20 000 vehicles with only a handful of distinct lists: the routes window and cargo routing treat them as a handful
  of routes, not 20 000.
- Cargo already waiting at a station for a destination that only the edited vehicle could reach: handled by the
  existing destination demand rules when the reachable network changes (feature 013), with no special case.
- An intermodal vehicle (ship or aircraft) whose list contains a station it can no longer reach: same behaviour as
  today for unreachable stops of its mode.

## Requirements *(mandatory)*

### Functional Requirements

**Destination lists**

- **FR-001**: Every road vehicle, train, ship and aircraft MUST own one ordered list of 0 to 64 destinations. Each
  destination is a station of the vehicle's company that the vehicle's mode can serve, with one load rule: load if
  available (default), full load, unload only, or no loading.
- **FR-002**: Lists MUST never be shared or linked between vehicles as far as the player can observe: any change to
  one vehicle's list leaves every other vehicle's list unchanged.
- **FR-003**: A vehicle MUST visit its destinations in list order and return to the first after the last, applying
  each destination's load rule exactly as the current stop rules do.
- **FR-004**: Players MUST be able to add a destination at the end or at a chosen position, remove one, move one up
  or down, change its load rule, and clear the whole list. Each change MUST be a replayable player action validated
  with a reason when refused (not the player's vehicle, station not servable by the mode, list full, adding next to
  the same station, index out of range). Adjacent repeats created by removing or moving a row are merged instead of
  refused.
- **FR-005**: A newly bought vehicle MUST start with an empty list. Starting a vehicle with an empty list MUST be
  refused with a "no destinations" reason, for every mode.
- **FR-006**: Removing a station MUST drop it from every list, merge adjacent repeats that the removal creates, and
  send any vehicle heading to it on to its next destination.
- **FR-007**: When a vehicle's list changes while it is running (any edit, a copy or a station removal), the vehicle
  MUST continue toward its current target station if that station is still in the list, choosing the occurrence at or
  after the target's former position (wrapping) when it appears more than once; otherwise it MUST head to the
  destination now at the target's former position, wrapping to the first when that position is past the end. A
  vehicle loading at a station keeps loading under the rule of the matching row if one remains; otherwise it finishes unloading and leaves.

**Copying**

- **FR-008**: Players MUST be able to copy the destination list of another vehicle of their company into a vehicle,
  choosing the source from a list or by clicking it on the map. The copy replaces the target's list and is
  independent from then on.
- **FR-009**: A copy MUST keep only the destinations the target's mode can serve, in their order and with their load
  rules, merge adjacent repeats the omission creates, and tell the player which stations were left out. It MUST be
  refused with a reason, leaving the target unchanged, if no destination is servable or the source no longer exists.
- **FR-010**: Cloning a vehicle or train MUST give the new vehicle an independent copy of the original's list.
  Replacing a vehicle under the replacement policy MUST keep its list.

**Vehicle window**

- **FR-011**: The vehicle window of every mode MUST show a "Destinations" section in place of the line selector, with
  numbered rows (station name and load rule), a per-row load-rule dropdown, and actions to add by clicking stations
  on the map, remove, move up, move down, copy from…, and clear. The row the vehicle is heading to MUST be marked.

**Routes overview**

- **FR-012**: The former lines window MUST become a routes overview that groups the company's vehicles whose lists
  are identical (same stations in the same order with the same load rules, and the same mode) into one row, showing
  the ordered stations, mode, vehicle count, profit this year and last year, passengers and freight carried, and load factor,
  with the sorting and filtering the lines window has today.
- **FR-013**: The routes overview MUST be a view only: it MUST NOT offer creating, assigning, renaming, recolouring,
  interval or stop-editing controls. Opening a route lists its vehicles and each can open its vehicle window.
- **FR-013a**: Each route MUST show an automatic number, unique within the company: a list that first gets a vehicle
  takes the lowest free number; the route keeps it while at least one vehicle follows that exact list (including
  across save and load, alongside the route's saved spacing state) and releases it when the last vehicle leaves. The
  player cannot choose or edit it. Each row and the overlay legend show the number, the colour and the stations in
  order (shortened when long). When a vehicle's list changes, the vehicle joins the route of its new list or a new
  route; the old route keeps its number.
- **FR-014**: The route map overlay MUST draw each distinct route along the infrastructure of its mode between
  consecutive destinations, including the return to the first, mark disconnected legs, and colour each route with a
  colour derived deterministically from its list so the same list always gets the same colour.

**Statistics**

- **FR-015**: Operating statistics now kept per line (profit this year and last year, passengers, freight, occupied
  distance and offered capacity distance) MUST be kept per vehicle instead. A route's figures MUST be the sum of the
  figures of the vehicles currently following it, and its load factor the summed occupied distance divided by the
  summed offered capacity distance. Company totals and transfer credits MUST be unchanged by this move.
- **FR-016**: When an old save is migrated, every vehicle's statistics MUST start from zero for the current and
  previous year; per-line figures are discarded and survive only in the company totals and company history, which
  MUST be unchanged by the migration. Until a year closes, the routes overview shows no previous-year figures for
  migrated vehicles (distinguishable from a measured zero).

**Dropped features**

- **FR-017**: Line creation, deletion, renaming, numbering, colours and player-set departure intervals MUST be removed
  from the game, including their player actions, windows, keys and saved data, without leaving dead controls.

**Automatic spacing**

- **FR-017a**: Vehicles of one company whose destination lists are identical and that are in service MUST space
  their departures from the first destination automatically: a vehicle ready to leave waits until the time since the
  route's previous departure from that destination reaches the route's round-trip time divided by the number of its
  vehicles in service. The round-trip time MUST be measured in ticks from completed loops of that route, with
  integer arithmetic, so the result is deterministic.
- **FR-017b**: Automatic spacing MUST NOT delay a vehicle that arrives late (the wait never exceeds the remainder of
  the target gap), MUST NOT apply to a route with one vehicle or with no completed loop yet, and MUST combine with
  "full load" so the vehicle leaves when both conditions are met. It needs no player setting and is shown in the
  vehicle window as a waiting status with the remaining time.

**Cargo destination routing (feature 013)**

- **FR-018**: Destination routing MUST build its network links from vehicles' lists instead of lines, treating
  vehicles with identical lists as one service, so that the cost of rebuilding links with 20 000 vehicles stays within
  10 % of today's cost with the same number of distinct routes.
- **FR-019**: Destination demand behaviour (which units appear, which routes they take, transfers, payment on arrival)
  MUST be unchanged for an old save whose vehicles keep their migrated lists.

**Saves, replays and determinism**

- **FR-020**: Saves MUST store each vehicle's list. Loading a save from the previous version MUST give each vehicle a
  copy of its former line's stops and rules and keep its current target; vehicles without a line get an empty list.
- **FR-021**: Recorded sessions from before this feature MUST be refused with a clear "unsupported session format"
  message instead of replaying incorrectly. The CI reference session and the golden fingerprints MUST be regenerated
  in the same change, and the commit MUST say that simulation rules changed on purpose.
- **FR-022**: All new state MUST follow the determinism rules of the constitution: integer state only, commands
  applied at the start of the next tick, identical results for sequential and parallel ticks, and included in the
  state fingerprint. The state automatic spacing needs (last departure and measured round trip per route) MUST be
  saved so a loaded game departs exactly as uninterrupted play would.

**Performance and text**

- **FR-023**: The tick and frame hot paths MUST stay allocation-free. Vehicles with identical lists MAY share one
  stored list internally and copy it when one of them is edited (copy on write), invisibly to the player.
- **FR-024**: All player-facing text MUST be added in both English and Spanish string files. No names, text or art
  from existing tycoon games may be used.

### Key Entities

- **Destination**: a station of the company plus a load rule.
- **Destination list**: the ordered destinations (0–64) owned by one vehicle, plus which entry the vehicle is heading
  to. Identical lists may share storage internally but behave as separate lists.
- **Vehicle statistics**: per-vehicle yearly figures (current and previous year) that replace per-line figures.
- **Route (derived)**: the set of a company's vehicles whose destination lists are identical at a given moment, with
  summed statistics, a derived colour and the spacing state (last departure from the first destination, measured
  round-trip time) and an automatic number. Not assignable and not named. The route itself is not a saved object;
  its number and spacing state are saved with the shared list it is derived from.
- **Service link (derived)**: the connection between consecutive destinations of a route used by cargo destination
  routing, one per distinct route rather than per vehicle.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A player can give a newly bought vehicle a three-destination route and start it in under 30 seconds
  using only the vehicle window and map clicks.
- **SC-002**: A player can put ten vehicles on an existing route by copying in under one minute, and editing any one
  of them changes no other vehicle's list (verified by test over every edit action).
- **SC-003**: Every reference save from the previous version loads with each vehicle's list equal to its former
  line's stops and rules and the same next destination, and company totals are unchanged.
- **SC-004**: With 20 000 vehicles following 200 distinct routes, the reference simulation stays within the 4 ms
  average and 8 ms worst-case tick budgets, steady ticks and frames allocate zero managed bytes, and rebuilding cargo
  routing links costs no more than 10 % above the current line-based figure.
- **SC-005**: The routes window with 20 000 vehicles opens and scrolls within the 16.6 ms frame budget, and each
  route's summed figures equal the sum of its vehicles' figures.
- **SC-006**: Identical commands produce identical fingerprints under sequential and parallel simulation, and the
  regenerated CI reference session replays identically on every CI platform.

## Assumptions

- The existing load rules, stop behaviour, rail reservations, signals, airport and lock queues are unchanged; only
  where the stop list comes from changes.
- The 64-destination limit is carried over from today's line rules; adjacent repeats are refused when adding and
  merged otherwise.
- Mixed-mode vehicles are not introduced: each vehicle has one mode; copying between modes keeps only the stations the
  target's mode can serve.
- Per-line statistics history before this feature is kept in company totals and company history only.
- The routes overview refreshes on demand or at a low rate; it does not need to update every tick.
- Features 012, 013, 014, 015, 016, 017 and 021 are built; this feature changes their line-related parts and their
  documentation in `docs/ARCHITECTURE.md`.

## Out of scope

- Order kinds other than "go to station with a load rule": go to depot, service, pass without stopping, conditional
  or timetabled orders.
- Player-set departure intervals or timetables.
- Route names, numbers and colours chosen by the player.
- Replaying recorded sessions made before this feature.

## Open questions (defaults taken, revisit in `/speckit-clarify`)

1. ~~Departure spacing~~: resolved 2026-12-02 — automatic spacing among vehicles with identical lists (FR-017a,
   FR-017b).
2. ~~Route identity~~: resolved 2026-12-02 — derived stations and colour plus an automatic, stable route number
   (FR-013a). A per-vehicle name or colour remains possible later.
3. **Extra order kinds**: go to depot or service and pass without stopping are out of scope for now.
4. ~~Migrated statistics~~: resolved 2026-12-02 — vehicles start from zero; history stays in company totals (FR-016).
5. **Old recorded sessions**: refused rather than converted; conversion could be added later if testers need old
   sessions.
6. ~~Copy across modes~~: resolved 2026-12-02 — copy the servable stations and name those left out (FR-009).
