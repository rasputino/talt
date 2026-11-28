# Feature Specification: Ships and aircraft

**Feature branch** `codex/021-ships-and-aircraft`

**Created** 2026-11-28

**Status** Implemented, verification results in quickstart.md and docs/ARCHITECTURE.md

**Release** Version 2

## Clarifications

### Session 2026-11-28

- Q: How do ships share a lock? → A: One ship occupies the lock for the entire maneuver. Ships enter in arrival-tick order, with the lower ship ID first for same-tick arrivals.
- Q: How does a runway choose between arrivals and departures? → A: Alternate landings and take-offs when both queues have eligible aircraft. Use arrival order within each queue. Serve the waiting queue immediately when the other is empty.
- Q: What capacity does each airport size provide? → A: A small airport has one short runway and one gate. A large airport has two independent long runways and four gates, allowing a landing and a take-off to overlap on different runways.
- Q: How does the player build a canal across multiple elevation levels? → A: The player builds level canal stretches and manually places one lock per level of elevation change.
- Q: Does the initial fleet include a passenger and mail ferry? → A: Yes. Offer a ferry alongside the bulk carrier so passengers and mail can cross water and transfer through existing station groups.

## User Scenarios & Testing

### User story 1 — Connect ports by water (P1)

Build two docks on a navigable shore, buy a bulk carrier and assign it to a line. The ship follows connected seas, lakes, rivers and built waterways.

1. Between docks with a peninsula in the way, the ship rounds the peninsula and delivers its load.
2. Between isolated lakes, the line reports the missing connection. Building a continuous canal allows the ship to serve both docks.
3. An ordinary canal stretch must be level. To connect waterways two levels apart, the player places two locks, each spanning one level. Ships can traverse the connection in either direction once the entire waterway is connected.
4. Two ships request the same lock from opposite sides in the same tick. The lower-ID ship enters first. Saving and loading during its passage preserves the occupant and the waiting ship's turn.

### User story 2 — Operate a busy airport (P1)

Build airports of different sizes, buy aircraft and fly passengers or mail between compatible airports.

1. The player can see whether the model can use each airport on its line. Assigning an incompatible model fails before any money or orders change.
2. Aircraft fly above terrain, approach, land, taxi, visit a gate and take off. When arrivals and departures compete, each runway admits one aircraft at a time.
3. With both queues continuously ready, successive runway operations alternate between landing and take-off, serving each queue in arrival order. With only one queue ready, its next aircraft may use the free runway immediately. Reloading during an operation preserves the occupant, both queue orders and which operation is due next.
4. A long-runway aircraft can serve the large airport. At the small airport its assignment is rejected. At the large airport, an arrival can land while a departure takes off on the other runway. Each aircraft holds only its own runway.

### User story 3 — Manage a multimodal company (P2)

Manage both fleets through the existing orders, station cargo, destination demand, finance, catalog and line statistics screens.

1. A consignment changing mode at a station group retains its destination and quantity. Final delivery earns the applicable revenue once.
2. The catalog respects model availability and exposes capacity, compatible cargo and costs. Purchase, operation and sale appear in the existing accounts.
3. The line statistics show actual service and cargo after a completed journey and across a monthly close.

### Edge cases

Reject builds outside the map or overlapping incompatible infrastructure, and explain the reason in the selected language. A disconnected route must not move a ship across land or lose its load. Check demolition during service and same-tick runway requests. An unavailable gate must not cause simultaneous runway use.

## Requirements

- **FR-001** Build and remove ports, canals, locks and airports through normal construction controls with validated siting, quotes and charges.
- **FR-002** Find navigable water paths and reconsider affected paths after construction and demolition.
- **FR-003** Enforce airport and model runway compatibility at purchase or assignment as appropriate, and enforce exclusive runway use for the whole operation.
- **FR-004** Offer original ship and aircraft models, era eligibility, operating costs and load capabilities through validated catalog data.
- **FR-005** Provide the ordinary purchase, line, order, cargo handling and financial workflows plus service and profit statistics for both modes.
- **FR-006** Render infrastructure and moving vehicles and expose construction, operating and failure states in English and Spanish.
- **FR-007** Load 014 saves. Preserve new infrastructure, vehicles, cargo, active operations and queues across a save and replay all player actions deterministically.
- **FR-008** Document shared data changes for integration with feature 020. Version 2 transport must work independently of its goals and settings.
- **FR-009** Each lock admits one ship at a time in arrival-tick order. Break ties by ascending ship ID. Preserve the occupant, remaining maneuver time and waiting order across save/load.
- **FR-010** Each runway alternates eligible arrivals and departures under contention and respects arrival order within each queue. Saving and loading preserves the next turn.
- **FR-011** Provide a small airport with one short runway and one gate and a large airport with two independent long runways and four gates. Allocate each runway and gate to at most one aircraft at a time.
- **FR-012** Let the player trace level canal stretches and place individual locks at chosen locations. A lock spans exactly one elevation level. Reject a sloping ordinary canal or a lock spanning multiple levels during construction preview and command validation.
- **FR-013** Provide a ferry eligible for passengers and mail. A passenger transferring from bus to ferry must retain the destination and earn final delivery revenue once.

### Key entities

A port connects a station to navigable water. A canal or lock alters reachable water. An airport has gates and runway capacity. A vehicle model determines availability, carrying capacity, cost and infrastructure compatibility. Each ship or aircraft serves orders on a line.

## Success Criteria

- **SC-001** A search between distant reachable points on a 4096 × 4096 map averages under 2 ms on the reference machine, matching feature 007. Measure distinct routes and repeated lookups separately.
- **SC-002** Under simultaneous demand, observed runway ownership never exceeds one aircraft per runway per tick. Report completed arrivals and departures per simulated day by airport size at saturation.
- **SC-003** The same seed and command sequence yield identical fingerprints after sequential execution, parallel execution, replay and save/resume, including mid-transit and mid-reservation.
- **SC-004** Verify hot-path allocation with AllocationAssert and evaluate the reference tick, rendering, memory and save/load budgets from section 5 of the guide.
- **SC-005** Demonstrate both journeys through the client, including construction, vehicle purchase, line assignment, a completed delivery and inspection of line results.

## Assumptions

The baseline is main at 03dbf99 with features 014–019 integrated. Road and rail services continue to run in existing games. The initial fleet includes bulk shipping, a passenger and mail ferry, and long-distance passenger and mail aviation.
