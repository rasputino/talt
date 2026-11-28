# Feature Specification: Game modes, goals and settings

**Feature branch** `codex/020-game-modes-goals`
**Created** 2026-11-28
**Status** Clarified

## Clarifications

### Session 2026-11-28

- Q: How does infinite money affect goals and company ratings? → A: Continue both in practice mode from activation onward. Earlier results retain their validity.
- Q: When does a town count towards the town connection goal? → A: At month end, each town above the scenario population threshold must have received at least one passenger from a different qualifying town during that month.
- Q: What should the annual company rating reward? → A: Operating profit and the volume delivered to final destinations during the year. Show each component’s contribution to the score.
- Q: Can players customize scenario difficulty? → A: Each scenario fixes its difficulty. Players can customize difficulty in free games.
- Q: Does a scenario always start on the same map? → A: Each scenario fixes its seed and generation parameters. Replaying it starts with the same towns and industries.

## User Scenarios & Testing

### Start a company (P1)

Start a Career game, spend the available cash, borrow to the limit and reach the existing insolvency warning and bankruptcy thresholds. Start the same map in Sandbox and build beyond the starting balance. The ledger still reports spending. Enabling infinite money during Career requires confirmation and permanently marks the game, including after saving and loading.

### Choose difficulty (P1)

Before starting a free game, change starting money, loan limit, interest, vehicle running costs, construction costs, breakdowns, inflation, town growth speed and industry changes. Each setting affects its corresponding rule. Reloading a game preserves the selected rules. Standard difficulty reproduces the existing economic rules.

### Play a scenario (P2)

Choose a scenario and inspect its goal, deadline and fixed difficulty before starting. Scenario difficulty, map seed and generation parameters are read-only. Deliver cargo or connect towns using transport available in version 1. Check progress after month end, then reload and continue. Crossing the target by the deadline completes the goal. Missing the final evaluation records failure.

### Read the news (P2)

See a dated news item when a vehicle becomes available, an industry opens or closes, a first vehicle arrives or a record is broken. Change which categories appear. Two players following the same company with different filters obtain identical simulation results.

### Review company performance (P3)

At year end, inspect the company rating and the points earned separately for annual operating profit and final delivered volume. Loading a save restores the last completed assessment. The player can identify results obtained with infinite money.

### Edge cases

- A save made immediately before a period boundary yields the same result and news after loading and advancing as uninterrupted play.
- Legacy games preserve financial history and infinite-money eligibility when loaded. Introducing goals must never invent past deliveries or achievements.
- Completion on the deadline counts. Repeated evaluation must never award the same goal twice.
- A passenger transferred between vehicles counts once upon final arrival. Trips within a town, arrivals from outside the qualifying towns and arrivals in earlier months do not satisfy the monthly goal.
- English and Spanish players see the same values and results.

## Requirements

- FR-001: Select Career or Sandbox before starting. Apply the established ledger, borrowing, bankruptcy and infinite-money rules in every entry point.
- FR-002: Allow difficulty customization in free games. For scenarios, display and enforce the authored difficulty settings. Validate effective values before starting and preserve them across save/load.
- FR-003: Offer original scenarios with monthly, visible progress and a terminal outcome. For the town connection goal, show how many qualifying towns received a passenger from another qualifying town in the evaluation month. Count final arrivals by road or rail, including journeys with transfers. All shipped objectives must be achievable with version 1 transport.
- FR-004: Produce prioritized news from company and world events. Presentation filters belong to the player.
- FR-005: At each year end, compute a deterministic company rating from annual operating profit and the volume delivered to final destinations that year. Show both contributions. Transfers do not count as additional deliveries.
- FR-006: Persist settings, scenario progress, news history and assessment through feature 014. Retain the irreversible mark when resuming or replaying.
- FR-007: Localize all new player-facing content in English and Spanish.
- FR-008: Preserve progress when infinite money is enabled. Mark each subsequent goal result and company rating as practice, including after reload. Keep earlier results valid.

### Key entities

A game has financial rules, effective difficulty settings and an optional scenario. Each scenario specifies goals and deadlines. A company accumulates goal progress, receives dated news and earns assessments for completed periods.

## Success Criteria

- Every difficulty control produces an observable rule change in a controlled game.
- Both shipped goal families can reach success and failure using version 1 systems. Saving at a boundary gives the same subsequent result as uninterrupted play.
- Identical seeds, settings and commands yield identical fingerprints across repeated and sequential/parallel runs. Changing news filters preserves that fingerprint.
- Representative tick and frame paths satisfy repository allocation and timing budgets. Both locales cover every new label.

## Assumptions and dependencies

Feature 011 defines financial behavior. Feature 014 supplies the versioned save format. Feature 021 is developed independently. Sandbox starts in practice mode under the infinite-money rules of feature 011.
