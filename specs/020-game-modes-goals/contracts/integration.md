# Integration contract

Version 1 scenarios must work with road and rail transport. Future modes must report final deliveries to the same accounting path and avoid crediting intermediate transfers. Merge additive registration changes for sections, calendar hooks, content, EN/ES and the save manifest by subsystem. Never reuse section IDs. Old files keep legacy financial behavior. News display preferences cannot enter the simulation fingerprint.

## Settings and period outcomes

New games and recorded sessions write optional scenario and difficulty values into the same settings JSON carried in CORE. Old settings are valid inputs. Effective free-game settings travel with the save, including percentages and both industry and breakdown switches. A frozen scenario start includes the map, starting date, town settings, inflation and effective difficulty.

GOAL v1 stores the catalog fingerprint, annual scoring targets and maxima, scenario kind and stable cargo identifier, target and inclusive deadline when applicable, current progress, required count, terminal state, practice flag, open-month passenger pairs and dated annual results. Missing sections start tracking from the restored game. A missing scenario id is missing content. Retuning a known scenario returns the changed-data load status and uses the rules recorded with the game. The client translates the saved goal kind and cargo id.

The original catalog assigns 500 points each to operating profit of 500,000 and to delivery volume of 10,000. Each component scales independently between zero and its cap. Train or bus transfers have no effect on the delivery total. Every closed assessment stores both contributions, the underlying measures and eligibility.
