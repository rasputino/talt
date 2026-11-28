# Quickstart

1. Start a generated game with a navigable coast. Build two docks, create a line, purchase a bulk carrier or ferry and assign the line. Inspect the loaded vehicle and delivery statistics.
2. Across separate water levels, trace level canals and join adjacent levels with one lock each. Dispatch two ships toward one lock. Save during passage and check the same ship completes first after loading.
3. Build a small and a large airport. Assign a short-runway model to both. Check that a large-only model rejects the small airport. Run mixed traffic at the large airport and observe simultaneous use of different runways.
4. Change language and inspect tools, models and failure reasons. Save with active gate and runway reservations, continue, reload and compare the next departures, accounting and fingerprint.

## Manual verification on Windows

Pablo tested the demonstration on 2026-11-28. Selecting a landing Swift Courier opened aircraft 3 on line 2. On line 1 the Estuary Ferry showed Sailing and the Basin Freighter showed Loading in separate windows. The Spanish interface showed capacities of 28, 72 and 180 respectively. The screenshot at normal speed showed 60 FPS (16.7 ms/frame, 19.6 ms worst in that sample) on the 256 x 256 demonstration map.

## Automated verification

Release build on Windows completed with zero warnings and errors. All 1,251 tests passed (889 Core, 334 client including the GPU test, and 28 headless). The full CI fingerprint script passed the parallel and sequential scenarios, both recorded sessions and all three 014 save fixtures with 1,000-tick continuation. The 021 reference reaches fingerprint `D45C8F4894DB987D` at tick 1,000.

The final tests used a temporary directory on the D: drive. The existing sequential 200-file save-browser timing test exceeded its three-second threshold in the default Windows temp folder during concurrent I/O and passed on D:. Its threshold and production implementation were preserved. The global reference tick and frame budgets remain open in docs/ARCHITECTURE.md.
On Ubuntu under WSL, 34 targeted intermodal, water network, lock construction and compatibility tests passed with .NET SDK 10.0.404. Replaying the 021 reference produced the same tick 1,000 fingerprint as Windows.
