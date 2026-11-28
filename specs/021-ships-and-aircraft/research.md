# Research

- MapData already identifies seas, lakes and rivers. Keep a separate construction overlay so navigable rivers retain their generated water levels and canal edits invalidate cached routes. A coarse water grid reduces exploration across open water. Retain exact connectivity through narrow channels.
- Store new terminals as stations to share cargo handling, warehouse groups, demand and statistics. Terminal footprints must remain distinct when adjacent to road stops.
- Share RoadVehicles.Lines and register another cargo link source. CargoHold, StationRegistry and FinanceSystem already implement transfer credits and delivery attribution.
- Collect requests before granting navigation resources. Stable arrival-tick and vehicle-ID ordering avoids dependence on fleet traversal order. A landing reserves space at a gate before it occupies a runway.
- The client already shares construction previews with command validation. Extend mode-aware identities in fleet windows and terrain-independent picking for aircraft.
- The 014 section registry accepts optional sections. Serialize operational state and stable model IDs, and leave legacy worlds idle until the first intermodal action.
