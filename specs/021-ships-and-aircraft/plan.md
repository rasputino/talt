# Implementation plan — Ships and aircraft

Deliver version 2 transport on main at 03dbf99. The accepted product rules are in spec.md. Use .NET 10 and existing packages only.

## Constitution check

Core owns integer movement, reservation, construction and cargo decisions. The client submits replayable commands and reads poses. Independent water and airport scenarios exercise each P1 story. Tests precede their corresponding logic. Benchmark distinct and repeated 4096² routes and saturated airports, and check warmed loops with AllocationAssert. Keep empty 021 state out of existing fingerprints. Validate original content at load and provide both localizations. Update architecture with results and measured limits.

## Delivery

1. Define validated intermodal rules, stable terminal and vehicle identifiers, construction and section contracts.
2. Implement water navigation, terminals, fleet operations and client adapters against those contracts. Parallel file ownership keeps pure navigation, operational simulation, construction and presentation independently testable.
3. Connect the simulation tick, cargo router, command codec and save registry. Verify in-progress movements and ownership across restore, and exercise the two playable journeys.
4. Measure and document results, including independent integration with feature 020.

## Budgets

Use the section 5 reference scenario. Measure cold-pair mean below 2 ms for distant water routes and separate cache hits. Check normal ticks against 4 ms mean / 8 ms worst, frames against 16.6 ms, fast forward against 30 FPS, 4096² generation against 20 s, save/load against 3/5 s and total memory against 4 GB. Distinguish subsystem results from end-to-end measurements.
