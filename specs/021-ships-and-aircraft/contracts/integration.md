# Integration contracts

Construction validates a preview and commits it through the construction command pipeline. Intermodal buy, assign and sell commands use stable station, company, line and vehicle identities. Terminal and fleet save sections restore after stations and lines. Missing sections take empty defaults. Never renumber existing object, station or save identifiers. Reconcile new command registrations, save section registrations, model assets and EN/ES keys by identifier when integrating feature 020. Neither feature requires the other to load a world.

## Shared registrations for feature 020

- Preserve section IDs TERM and IMFL (both v1) and CNTN v2. Its tenth ID table is IntermodalModel. Version 1 has nine tables. Merge additional fingerprints and content tables by appending stable entries.
- Append the buildTerminal, removeTerminal, buyIntermodalVehicle, assignIntermodalLine and sellIntermodalVehicle command codecs alongside 020 command registrations. Merge GameSimulation tick and calendar subscriptions in deterministic order.
- Merge stations.json dock and airport piece types and their finance maintenance entries by ID. Water and air models and maneuver durations live in a separate intermodal.json resource.
- Merge construction actions, icons, voxel model IDs and paired localization keys by name. The 021 changes do not depend on objectives, news feeds or a 020 settings schema.
- The existing createLine command accepts an optional intermodalVehicleId. An absent field keeps 014 replay and pending-command behavior. Road and intermodal IDs belong to separate fleets.

The feature branch was created from main at 03dbf99, which includes the ARM64 map-site serialization fix immediately after the 014 merge at bb4701d. The original 014 comparison for road performance used bb4701d. The read/write changes to map sites in 03dbf99 belong to the base revision.
