# Manual verification

Start a new game in English and Spanish. Inspect the Career and Sandbox descriptions. Customize free-game settings. Select both scenarios and check the displayed rules and map code. Repeat a scenario and compare the terrain and settlements.

Open the finance window, check goal progress, confirm infinite money, save, load, and check the practice label. Inspect annual component scores. Change a news filter and confirm it survives restarting the client. Check that the Start and Back controls remain reachable at the minimum supported window size.

## Manual observations on 2026-11-28

Pablo opened New Game, selected Coal Corridor in Spanish and supplied a screenshot at 1600 × 900. The goal, inclusive deadline, fixed difficulty, map code and both action buttons were visible. He confirmed the screen looked good. The pictured build used the provisional seed 21. The final seed is covered by a generated-world test that checks both ends of the coal supply chain.

## Automated verification

The Windows x64 Release build completed with zero warnings and errors. All 893 Core, 332 Client and 28 headless CLI tests passed, including the GPU tests. The final full-suite run used a maximum of two concurrent xUnit collections to limit disk contention on the shared workstation. This included the 200-save catalog budget check, which had exceeded its time allowance during a concurrent run.

Reproduce the outcome and news microbenchmarks with `dotnet run --project benchmarks/Talt.Benchmarks -c Release -- --filter "*CompanyGoalBenchmarks*" "*NewsHistoryBenchmarks*" --job short`. See the feature 020 section of `docs/ARCHITECTURE.md` for the populated world, matching pre-feature revision and measured budgets.

The Windows fingerprint gate passed both default runs, the 50,000-vehicle reference, the recorded Windows session and 1,000-tick continuations for all four saved fixtures, including rich-modes. Byte-stable restore is exercised in the save tests. An independent copy on the Ubuntu WSL filesystem also passed all 893 Core tests. Using the Linux .NET 10.0.404 SDK, the headless executable matched every run, replay and save continuation from the same CI manifest. PowerShell was unavailable in Ubuntu, so the Linux check invoked the CLI and compared its output directly. The hosted macOS and Arm jobs require publication.

Pablo exercised normal speed and fast forward in the populated GPU reference game. A second, independently driven client run selected the same speed actions, printed its checkpoint at tick 2401, and exited with code 0. Its fingerprint matched a headless run of the same save for 2,000 more ticks. The renderer used the normal player settings throughout.
