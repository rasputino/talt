# Company news

## Sources and ordering

Industry opening and closure callbacks run after a successful placement and before releasing a closing industry's slot, respectively. Initial map generation predates listener attachment. Road vehicles and trains report service arrivals in their sequential stop handlers. The first arrival by the player's company across both modes is a lifetime milestone.

The monthly delivery record uses the player's closed finance ledger after rotation. The comparison is strictly greater than the previous record and counts physical units delivered to final destinations, including zero-payment deliveries. At year change, each road and rail model whose first year matches the new year generates a release. Messages use the simulation date and retain any content name key even after an industry closes.

## NEWS section, version 1

| Field | Encoding |
|---|---|
| Lifetime published count | Signed 64-bit integer |
| First service arrival reported | Boolean |
| Highest monthly delivery volume | Signed 64-bit integer |
| Most recent entries, oldest first | Each of the last min(128, count) entries stores kind (byte), day number (32-bit integer), value (64-bit integer) and nullable name key (save string) |

The kind values in order from zero are vehicle release, industry opening, industry closing, first road arrival, first rail arrival and monthly delivery record. Value holds the industry ID, station ID or delivery volume, as applicable. Name keys reference localizable content without relying on a live vehicle or industry. Saves predating the section begin collecting news when resumed. The first recorded arrival and highest recorded monthly volume refer to the tracking period, so earlier journeys are never presented as new achievements. Mapless games have no news section. An empty archive contributes nothing to the simulation fingerprint.

## Client preferences

Player settings version 6 stores `newsCategories` as an integer bit mask. Bits 1, 2, 4 and 8 select model releases, industries, first arrival and records. Missing and invalid masks default to 15. The same filters apply to the news archive in the pause menu and to notifications. A frame with several notifications presents the highest-priority visible item, preferring the latest on a tie. Every event stays available in the archive until its entry ages out, including events initially hidden by the player's filters. Loading a game initializes the notification cursor to the end of the saved history.
