# Tasks

- [X] T001 Clarify eligibility, town connections, annual ratings, fixed difficulty and map identity in spec.md.
- [X] T002 [P] [US1, US2] Implement effective mode and difficulty rules in Talt.Core/Finance and affected simulation systems. Exercise both entry points and legacy saves.
- [X] T003 [P] [US3, US5] Implement fixed scenario data, counters, monthly results, annual assessments and versioned save state in Talt.Core. Test replay, period boundaries and eligibility.
- [X] T004 [P] [US4] Implement categorized simulation news, persistence, player filters and news presentation in Core and Client. Test allocation and filtering.
- [X] T005 [US1, US2, US3] Bind settings and scenario previews in NewGameOptions.cs and Screens.cs. Test fixed and free configuration.
- [X] T006 [US3, US5] Display progress, practice status and rating components in FinanceWindow.cs. Cover English and Spanish.
- [X] T007 Run build, tests, fingerprints and benchmarks. Record results, budget coverage and integration notes in docs/ARCHITECTURE.md.
- [X] T008 Launch the client and record manual verification in quickstart.md.

## Acceptance status

Pablo accepted feature 020 on 2026-11-28 after the paired comparison with main at a1426b1. Both versions reached 30 FPS in fast forward. At normal speed main reached 54 FPS and feature 020 reached 54.5–55 FPS. The populated-world tick and normal frame-time budget shortfalls are documented in docs/ARCHITECTURE.md.
