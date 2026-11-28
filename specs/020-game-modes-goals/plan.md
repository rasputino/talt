# Implementation plan

## Technical context

Extend the existing .NET simulation, retained client UI, finance settings and versioned saves. Reuse the road and rail final-delivery path, dated ledger and calendar events. Store fixed scenario definitions and numerical difficulty choices as validated resources. No new dependencies.

## Constitution check

Core owns rules, integer counters and ordered evaluation. The client owns translated labels and news filters. Commands retain their existing tick order. Test behavior, determinism and allocation alongside each story. Preserve original content and use AllocationAssert for steady-state checks. Run the full suite and fingerprint gate. Benchmark evaluation and news with BenchmarkDotNet. Compare reference budgets from section 5 of the guide, explicitly distinguishing local measurements from manual frame checks.

## Delivery sequence

1. Difficulty, scenario evaluation and event reporting have independent owners. Coordinate their additive registry and simulation hooks.
2. Publish configuration and progress through new-game and company screens. Preserve default free-game configuration and legacy settings.
3. Verify fixed scenario viability, interrupted progression, practice status, rendering and localization. Record measurements and shared-file integration guidance.

## Complexity tracking

A separate period-state save section permits legacy files to load without reconstructing unavailable historical deliveries.
