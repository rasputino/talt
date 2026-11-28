# Cross-artifact analysis

| Requirement | Implementation tasks | Acceptance check |
| --- | --- | --- |
| FR-001, FR-012 | T002, T003, T007 | Trace level waterways, place a one-level lock, build and remove a complete station footprint. |
| FR-002, FR-009 | T002, T004, T008 | Route against a tile-level reference, change connectivity and restore a contested lock. |
| FR-003, FR-010, FR-011 | T003, T004, T008 | Reject incompatible runways, alternate operations, reserve gates, save and resume under demand. |
| FR-004, FR-005, FR-013 | T005, T006 | Catalog era and cargo eligibility, ferry transfers, revenue and line-distance accounting. |
| FR-006 | T007, T010 | Both language packs, client construction, model rendering and hit testing. |
| FR-007 | T008, T010 | Preserve 014 continuation and replay 021 commands across parallel and sequential execution. |
| FR-008 | T008, T010 | Append stable shared data IDs and document the merge points for 020. |

Analysis identified a compatibility constraint in destination routing. Adding a permanently empty link source changes the legacy router version and therefore the timing of route updates. Register the source only on the first intermodal purchase or restore of a previously used fleet. Recheck allocations and benchmark results on the actual code after integration.
