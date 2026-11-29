# Tasks

- [X] T001 Record the five product decisions in spec.md and complete the plan, research and contracts.
- [X] T002 [P] [US1] Implement and test WaterNetwork in src/Talt.Core/Water, including canals, locks, deterministic queues and route cache invalidation.
- [X] T003 [P] [US1] Implement validated facility construction, removal and cargo stations in src/Talt.Core/Intermodal and src/Talt.Core/Stations.
- [X] T004 [P] [US2] Implement and test runway and gate operation and fleet movement in src/Talt.Core/Intermodal/IntermodalSystem.cs.
- [X] T005 [P] [US3] Add original catalog and validated data under src/Talt.Core/Intermodal/Data.
- [X] T006 [US3] Connect cargo routing, line orders, finances, service statistics and lifecycle commands in src/Talt.Core/Intermodal.
- [X] T007 [P] [US3] Integrate construction, terminal purchase, fleet management, visual models, picking and EN/ES in src/Talt.Client.
- [X] T008 Integrate tick, replay codec, 014 save sections and manifest under src/Talt.Core and tests/Talt.Core.Tests/Saves. Verify continuation, fingerprints and allocation.
- [X] T009 Measure distinct/cached water routes and saturated airports under benchmarks/Talt.Benchmarks, verify budgets and document findings in docs/ARCHITECTURE.md.
- [X] T010 Run build, full tests, fingerprint gate and playable client demonstration. Record shared data changes for 020 in contracts/integration.md.
- [X] T011 Review follow-up: lock drags in either direction with a one-level reason, protect dock access waterways, refuse line stops the fleet cannot use, harden TERM/IMFL loading, add ship lock allocation checks, IntermodalMotion layout check and the rich-intermodal save fixture with its CI continuation.

Performance acceptance remains open for the reference tick and full-client frame budgets. See the measurements in docs/ARCHITECTURE.md.
