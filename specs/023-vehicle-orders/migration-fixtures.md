# Migration fixtures (feature 023, task T002)

Recorded on 2026-12-02 with the pre-023 build (commit 82962cf) by loading each fixture in
`tests/Talt.Core.Tests/Saves/Fixtures/` and listing every vehicle with its line, stop index and the line's stops
(`station:rule`). After migration each vehicle must hold a list equal to these stops, with the same stop index;
the number of routes must equal the distinct (mode, owner, stops) count.

## rich-modes.talt (status LoadedWithChangedData)
lines 9; road 40; trains 12; intermodal 0
road 1 line 1 idx 1 stops 2:0 3:0
road 2 line 2 idx 1 stops 4:0 3:0
road 3 line 3 idx 1 stops 5:0 2:0
road 4 line 4 idx 1 stops 6:0 3:0
road 5 line 5 idx 1 stops 7:0 4:0
road 6 line 6 idx 1 stops 8:0 6:0
road 7 line 7 idx 1 stops 9:0 10:0
road 8 line 1 idx 1 stops 2:0 3:0
road 9 line 2 idx 1 stops 4:0 3:0
road 10 line 3 idx 0 stops 5:0 2:0
road 11 line 4 idx 1 stops 6:0 3:0
road 12 line 5 idx 1 stops 7:0 4:0
road 13 line 6 idx 1 stops 8:0 6:0
road 14 line 7 idx 1 stops 9:0 10:0
road 15 line 1 idx 1 stops 2:0 3:0
road 16 line 2 idx 1 stops 4:0 3:0
road 17 line 3 idx 1 stops 5:0 2:0
road 18 line 4 idx 1 stops 6:0 3:0
road 19 line 5 idx 1 stops 7:0 4:0
road 20 line 6 idx 1 stops 8:0 6:0
road 21 line 7 idx 1 stops 9:0 10:0
road 22 line 1 idx 1 stops 2:0 3:0
road 23 line 2 idx 1 stops 4:0 3:0
road 24 line 3 idx 1 stops 5:0 2:0
road 25 line 4 idx 1 stops 6:0 3:0
road 26 line 5 idx 1 stops 7:0 4:0
road 27 line 6 idx 1 stops 8:0 6:0
road 28 line 7 idx 1 stops 9:0 10:0
road 29 line 1 idx 1 stops 2:0 3:0
road 30 line 2 idx 1 stops 4:0 3:0
road 31 line 3 idx 1 stops 5:0 2:0
road 32 line 4 idx 0 stops 6:0 3:0
road 33 line 5 idx 1 stops 7:0 4:0
road 34 line 6 idx 1 stops 8:0 6:0
road 35 line 7 idx 1 stops 9:0 10:0
road 36 line 1 idx 1 stops 2:0 3:0
road 37 line 2 idx 1 stops 4:0 3:0
road 38 line 3 idx 0 stops 5:0 2:0
road 39 line 4 idx 1 stops 6:0 3:0
road 40 line 5 idx 0 stops 7:0 4:0
train 1 line 8 idx 0 stops 12:0 13:0
train 2 line 8 idx 0 stops 12:0 13:0
train 3 line 8 idx 0 stops 12:0 13:0
train 4 line 8 idx 0 stops 12:0 13:0
train 5 line 8 idx 0 stops 12:0 13:0
train 6 line 8 idx 0 stops 12:0 13:0
train 7 line 8 idx 0 stops 12:0 13:0
train 8 line 8 idx 0 stops 12:0 13:0
train 9 line 9 idx 0 stops 14:0 15:0
train 10 line 9 idx 0 stops 14:0 15:0
train 11 line 9 idx 0 stops 14:0 15:0
train 12 line 9 idx 0 stops 14:0 15:0
distinct (mode, owner, stops) incl. empty: 9

## rich-intermodal.talt (status Loaded)
lines 16; road 40; trains 12; intermodal 4
road 1 line 1 idx 1 stops 1:0 2:0
road 2 line 2 idx 0 stops 3:0 7:0
road 3 line 3 idx 1 stops 4:0 3:0
road 4 line 4 idx 1 stops 5:0 9:0
road 5 line 5 idx 0 stops 6:0 2:0
road 6 line 6 idx 1 stops 8:0 11:0
road 7 line 7 idx 1 stops 10:0 11:0
road 8 line 8 idx 1 stops 12:0 11:0
road 9 line 9 idx 1 stops 13:0 14:0
road 10 line 10 idx 1 stops 15:0 13:0
road 11 line 11 idx 1 stops 16:0 14:0
road 12 line 12 idx 1 stops 17:0 18:0
road 13 line 1 idx 1 stops 1:0 2:0
road 14 line 2 idx 0 stops 3:0 7:0
road 15 line 3 idx 0 stops 4:0 3:0
road 16 line 4 idx 1 stops 5:0 9:0
road 17 line 5 idx 1 stops 6:0 2:0
road 18 line 6 idx 1 stops 8:0 11:0
road 19 line 7 idx 1 stops 10:0 11:0
road 20 line 8 idx 1 stops 12:0 11:0
road 21 line 9 idx 1 stops 13:0 14:0
road 22 line 10 idx 1 stops 15:0 13:0
road 23 line 11 idx 1 stops 16:0 14:0
road 24 line 12 idx 1 stops 17:0 18:0
road 25 line 1 idx 1 stops 1:0 2:0
road 26 line 2 idx 1 stops 3:0 7:0
road 27 line 3 idx 0 stops 4:0 3:0
road 28 line 4 idx 1 stops 5:0 9:0
road 29 line 5 idx 1 stops 6:0 2:0
road 30 line 6 idx 1 stops 8:0 11:0
road 31 line 7 idx 1 stops 10:0 11:0
road 32 line 8 idx 1 stops 12:0 11:0
road 33 line 9 idx 1 stops 13:0 14:0
road 34 line 10 idx 1 stops 15:0 13:0
road 35 line 11 idx 1 stops 16:0 14:0
road 36 line 12 idx 1 stops 17:0 18:0
road 37 line 1 idx 1 stops 1:0 2:0
road 38 line 2 idx 1 stops 3:0 7:0
road 39 line 3 idx 0 stops 4:0 3:0
road 40 line 4 idx 1 stops 5:0 9:0
train 1 line 13 idx 0 stops 19:0 20:0
train 2 line 13 idx 0 stops 19:0 20:0
train 3 line 13 idx 0 stops 19:0 20:0
train 4 line 13 idx 0 stops 19:0 20:0
train 5 line 13 idx 0 stops 19:0 20:0
train 6 line 13 idx 0 stops 19:0 20:0
train 7 line 13 idx 0 stops 19:0 20:0
train 8 line 13 idx 0 stops 19:0 20:0
train 9 line 14 idx 0 stops 21:0 22:0
train 10 line 14 idx 0 stops 21:0 22:0
train 11 line 14 idx 0 stops 21:0 22:0
train 12 line 14 idx 0 stops 21:0 22:0
intermodal 1 line 15 idx 1 stops 24:0 25:0
intermodal 2 line 15 idx 0 stops 24:0 25:0
intermodal 3 line 16 idx 0 stops 26:0 27:0
intermodal 4 line 16 idx 1 stops 26:0 27:0
distinct (mode, owner, stops) incl. empty: 16

## rich-statistics.talt (status LoadedWithChangedData)
lines 9; road 40; trains 12; intermodal 0
road 1 line 1 idx 1 stops 2:0 3:0
road 2 line 2 idx 1 stops 4:0 3:0
road 3 line 3 idx 1 stops 5:0 2:0
road 4 line 4 idx 1 stops 6:0 3:0
road 5 line 5 idx 1 stops 7:0 4:0
road 6 line 6 idx 1 stops 8:0 6:0
road 7 line 7 idx 1 stops 9:0 10:0
road 8 line 1 idx 1 stops 2:0 3:0
road 9 line 2 idx 1 stops 4:0 3:0
road 10 line 3 idx 0 stops 5:0 2:0
road 11 line 4 idx 1 stops 6:0 3:0
road 12 line 5 idx 1 stops 7:0 4:0
road 13 line 6 idx 1 stops 8:0 6:0
road 14 line 7 idx 1 stops 9:0 10:0
road 15 line 1 idx 1 stops 2:0 3:0
road 16 line 2 idx 1 stops 4:0 3:0
road 17 line 3 idx 1 stops 5:0 2:0
road 18 line 4 idx 1 stops 6:0 3:0
road 19 line 5 idx 1 stops 7:0 4:0
road 20 line 6 idx 1 stops 8:0 6:0
road 21 line 7 idx 1 stops 9:0 10:0
road 22 line 1 idx 1 stops 2:0 3:0
road 23 line 2 idx 1 stops 4:0 3:0
road 24 line 3 idx 1 stops 5:0 2:0
road 25 line 4 idx 1 stops 6:0 3:0
road 26 line 5 idx 1 stops 7:0 4:0
road 27 line 6 idx 1 stops 8:0 6:0
road 28 line 7 idx 1 stops 9:0 10:0
road 29 line 1 idx 1 stops 2:0 3:0
road 30 line 2 idx 1 stops 4:0 3:0
road 31 line 3 idx 1 stops 5:0 2:0
road 32 line 4 idx 0 stops 6:0 3:0
road 33 line 5 idx 1 stops 7:0 4:0
road 34 line 6 idx 1 stops 8:0 6:0
road 35 line 7 idx 1 stops 9:0 10:0
road 36 line 1 idx 1 stops 2:0 3:0
road 37 line 2 idx 1 stops 4:0 3:0
road 38 line 3 idx 0 stops 5:0 2:0
road 39 line 4 idx 1 stops 6:0 3:0
road 40 line 5 idx 0 stops 7:0 4:0
train 1 line 8 idx 0 stops 12:0 13:0
train 2 line 8 idx 0 stops 12:0 13:0
train 3 line 8 idx 0 stops 12:0 13:0
train 4 line 8 idx 0 stops 12:0 13:0
train 5 line 8 idx 0 stops 12:0 13:0
train 6 line 8 idx 0 stops 12:0 13:0
train 7 line 8 idx 0 stops 12:0 13:0
train 8 line 8 idx 0 stops 12:0 13:0
train 9 line 9 idx 0 stops 14:0 15:0
train 10 line 9 idx 0 stops 14:0 15:0
train 11 line 9 idx 0 stops 14:0 15:0
train 12 line 9 idx 0 stops 14:0 15:0
distinct (mode, owner, stops) incl. empty: 9

