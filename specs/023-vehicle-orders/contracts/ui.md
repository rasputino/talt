# Contract: user interface (feature 023)

All text comes from string keys present in both `Strings.en.json` and `Strings.es.json`. Key names below are
proposals; the plan's tasks fix the final list.

## Destinations section (vehicle, train, ship and aircraft windows)

Replaces the line dropdown and "New line" button.

- Header "Destinations (n/64)".
- Rows: number, station name, rule dropdown (`destinations.rule.*`, reusing the four rule texts), up, down, remove.
  The row the vehicle is heading to is highlighted (`destinations.current.tooltip`).
- Empty state: "No destinations. Add stations or copy them from another vehicle." (`destinations.empty`).
- Buttons: Add (`destinations.add`), Copy from… (`destinations.copy`), Clear (`destinations.clear`, asks for
  confirmation when the list has more than one row).
- Add mode: clicked stations are appended (after the selected row if one is selected); invalid clicks show the
  refusal reason; Esc or the button again ends the mode (`destinations.addMode.*`).
- Status line shows "Waiting to keep spacing: n days" (`destinations.spacingWait`) while spacing holds the vehicle,
  and "No destinations" for the `NoDestinations` status (renamed from `NoOrders`; existing status text renamed).
- Start button disabled with tooltip `destinations.cannotStart` when the list is empty.

## Copy picker

- A list of the company's vehicles whose lists have at least one station the target can serve, filterable by mode
  and text, each row showing the vehicle name, route number and stations; rows whose copy would leave stations out
  carry a marker and tooltip naming them (`destinations.copy.partial`).
- "Pick on map" (`destinations.copy.pickOnMap`) switches to vehicle picking; clicking an incompatible or foreign
  vehicle shows the reason.
- After a partial copy, a notice names the stations left out (`destinations.copy.leftOut`).

## Routes window (replaces the lines window, F4)

- Title "Routes" (`routes.title`). One virtualized row per live list of the company: route number with its colour
  swatch, mode icon, stations (shortened with "…" when long), vehicles, profit this year, profit last year,
  passengers, freight, load factor. Sorting and mode/profitability filters as in the former lines window.
- Empty state `routes.none`.
- Opening a row shows a read-only route window: stations in order with rules, the vehicles following it (each opens
  its vehicle window) and the summed figures. No edit, rename, colour, interval, assign or delete controls.
- Refreshes from `RouteSummaries` at most every 500 ms, and only while open.

## Network overlay

- Draws each live list of the player's company along its mode's infrastructure with the colour derived from the
  list hash; disconnected legs dashed as today. Legend rows: number, colour, first and last station.

## Removed

Line mode tool, `LineWindow` editing controls, rename/delete/interval controls and the keys `line.*`, `lines.*`,
`lineMode.*` that no screen uses any more (both language files, kept in sync by the existing key-parity test).
