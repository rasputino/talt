# Architecture

This document describes how the code is organized today. Update it whenever the structure changes.

## Solution layout

```
Talt.slnx
├── src/
│   ├── Talt.Core/          Game logic. No graphics, no window, no platform code.
│   │   ├── Voxels/         Chunk, ChunkCoord, RegionCoord, VoxelWorld, VoxelMaterial
│   │   ├── Terrain/        ValueNoise, Heightmap
│   │   ├── Construction/   ConstructionState, rules (Data/construction.json), planner, plan, commands
│   │   │                   (terraform, clearArea, undoConstruction), Company, TileObjects, UndoRecord
│   │   ├── Roads/          RoadLayer (tile road pieces), Dir8, RoadRules (+ Data/roads.json), RoadPlanner
│   │   │                   (path, bridge, tunnel, removal, one-way, motorway, connector), RoadSeeder, commands
│   │   ├── Maps/           MapSettings, MapGenerator (+ Stages/), MapData, WorldBuilder (feature 004)
│   │   ├── Content/        Cargo and industry definitions + embedded JSON data (feature 009)
│   │   ├── Industries/     IndustryFleet (SoA state), placement, economy, delivery, read model (009)
│   │   ├── Towns/          TownRegistry (founding, month update, growth, streets, ratings), TownBuildings,
│   │   │                   TownRules, TownNames (+ Data/town-buildings.json, towns.json, town-names.json) (008)
│   │   ├── Stations/       StationRegistry (pieces, stations, warehouse groups, coverage, supply, ratings,
│   │   │                   Load/Unload), StationPlanner, station commands, CargoHold, CargoDelivery,
│   │   │                   StationSeeder, StationRules (+ Data/stations.json) (010)
│   │   ├── Vehicles/       RoadVehicleSystem (lanes, drive step, events, daily), DepotRegistry,
│   │   │                   DestinationListRegistry (023), VehicleRules (+ Data/vehicles.json), DepotPlanner,
│   │   │                   vehicle/destination/depot commands, RouteSummaries (023),
│   │   │                   VehicleSeeder (012)
│   │   ├── Finance/        FinanceSystem (payments, running costs, maintenance, interest, value, bankruptcy,
│   │   │                   inflation), Ledger, PaymentCalculator, RunningCosts, changeLoan command,
│   │   │                   FinanceRules (+ Data/finance.json), MoneyEvent feed (011)
│   │   ├── Meshing/        GreedyMesher, LodVolume, PackedVertex, PackedMesh, FaceDirections,
│   │   │                   MaterialPalette; ChunkMesher/ChunkMesh/VoxelVertex (naive reference)
│   │   ├── Network/        RoadNetwork (incremental road graph), RoadRouter (A* + route cache);
│   │   │                   prototype: TransportNetwork (+ builder), GridPoint, PathFinder (A*),
│   │   │                   GridNetworkGenerator, NetworkTerrainPainter (map-less scenarios only)
│   │   ├── Simulation/     GameSimulation, GameClock/GameDate, SimulationEvents, SimulationRunner,
│   │   │                   VehicleFleet, SyntheticTraffic, PoseInterpolator (render-only)
│   │   ├── Commands/       ISimulationCommand, CommandInbox, Add/RemoveVehicleCommand,
│   │   │                   RecordedSession, SessionRecorder, SessionReplayer, CommandSerializer
│   │   ├── Determinism/    FixedMath, DeterministicRandom (xoshiro256**), StateHasher (XxHash3)
│   │   └── Scenarios/      ScenarioSettings (+ map settings), ScenarioBuilder (shared by client and headless)
│   └── Talt.Client/        Executable: window, input, rendering, interface, runs the simulation.
│       ├── GameWindow.cs   Window lifecycle, screens, input routing, settings, UI pass, title status
│       ├── GameSetup.cs    Builds map + simulation + world + heightmap from NewGameOptions (background task)
│       ├── GameSession.cs  A running game: runner, pose interpolation, vehicle/industry instances, commands
│       ├── PlayerSettings.cs  Persisted settings (language, currency, scale, display, bindings...)
│       ├── DataFiles.cs    Embedded JSON data files with validation errors
│       ├── Ui/             Retained-mode interface: UiContext, widgets, windows, SDF font, icons, theme
│       ├── Screens/        Main menu, new game, credits, in-game HUD and pause menu, settings, key bindings,
│       │                   object information (incl. industries, TownWindow), TownLabels and sample
│       │                   windows; INewGameOptionsSource
│       ├── Input/          KeyBindings (data-driven actions), InputRouter
│       ├── Picking/        Ray, MapPicker and pick layers (terrain, road, vehicle, industry, town)
│       ├── Construction/   ConstructionTool (terrain and road tools), ToolController (preview, drag,
│       │                   confirm), RoadToolOptions, PreviewBoxes, TerrainSync (tile changes → voxels)
│       ├── Localization/   Strings (17 languages, plurals), LanguageCatalog, MoneyFormatter and currencies
│       └── Rendering/      WebGpuRenderer, WorldRenderer, UiRenderer, HighlightRenderer, BoxRenderer,
│                           TreeInstances, RoadMesher, RoadRenderer, TownRenderer, TownInstances,
│                           ChunkMeshScheduler, Frustum, LodSelector, RenderStatistics, OrbitCamera,
│                           UnitCube, IndustryInstance, Shaders/*.wgsl
├── tools/
│   ├── Talt.Headless/      Console runner: run and replay simulations without a window; `showcase` builds a
│   │                       large mature-network save with ordinary commands (ShowcaseBuilder)
│   └── Talt.ModelGen/      Writes the original .vox models and models.json (feature 018)
├── tests/
│   ├── Talt.Core.Tests/    xUnit tests for Talt.Core (determinism, calendar, runner, commands...)
│   ├── Talt.Client.Tests/  Strings and localization coverage, money, layout, draw list, input
│   │                       routing, windows, tooltips, key bindings, settings, picking, screens,
│   │                       frustum, LOD selection, camera, frame-time tests
│   └── Talt.Headless.Tests/ Command-line parsing tests
└── benchmarks/
    └── Talt.Benchmarks/    BenchmarkDotNet: full tick, vehicle tick, pathfinding, SoA vs Arch ECS,
                            chunk meshing (naive vs greedy, LOD), UI frame cost, picking, industries, towns
```

**Rule:** `Talt.Core` must never reference graphics or windowing libraries. Everything in it must be
testable without a GPU. The client depends on the core, never the other way around.

## Build configuration

- `Directory.Build.props`: shared settings for every project (.NET 10, nullable, warnings as errors,
  recommended analyzers).
- `Directory.Packages.props`: NuGet versions are managed centrally. Projects reference packages
  without a version.

## World model

- The world is made of **voxels**, one byte each (`VoxelMaterial`).
- Voxels are grouped into **chunks** of 32 × 32 × 32, stored as a flat array
  (`index = x + z * 32 + y * 32²`). Y is the vertical axis.
- `VoxelWorld` is a sparse dictionary of chunks. Missing chunks are air.
- `ChunkCoord.FromVoxel` uses floor division, so negative coordinates work.

## Map generation (feature 004)

`Talt.Core.Maps` replaced the prototype `TerrainGenerator`. Design: `specs/004-map-generation/`
(research R1–R13, data-model, contracts). Summary:

- **Settings**: `MapSettings` (width and depth in tiles, multiples of 32, 64 to 16 384 – players 256 and
  up; seed; roughness 0–100; maximum height 8–127; water amount 0–90 %; sea level). Validation errors
  name the setting and its range. `ToText()`/`TryParse` turn a map into one shareable text such as
  `T2-1024x512-s2026-r50-h28-w25-l7`; the leading `T2` is the generator version, bumped whenever the
  same settings would produce a different map. `MapSettingsBuilder` parses the same option names for the
  client and the headless tool.
- **Result**: `MapData` holds five bytes per tile in separate arrays (ground height, terrain type, water
  surface level, flags such as river/lake/cliff/buildable, scenery) plus the reserved `Site`s. Gameplay
  reads it directly; voxels are only for drawing. `Fingerprint()` hashes all of it (determinism tests,
  goldens).
- **Stages** (`MapGenerator.Generate`, progress through `IProgress<MapGenerationProgress>`, cancellable):
  1. *Terrain* – continents, hills (octaves driven by roughness) and ridged mountains from `ValueNoise`
     with domain warping; a monotone histogram remap puts exactly the requested share of tiles under the
     sea and the peak at the maximum height.
  2. *Slopes* – a raster-scan distance transform lowers ground so neighbouring land tiles differ by at
     most one voxel ("one step per tile"), except in rocky high cliff zones (two); sea tiles are never
     touched, so the water share is exact. Tiles still steeper are flagged `Cliff` and not buildable.
  3. *Water* – priority-flood from the sea: lakes (deep depressions at their spill level), levelled
     shallow pits, and a drainage forest where every land tile points to its lowest neighbour. A smooth
     sub-voxel jitter keeps flat ground from draining in straight lines.
  4. *Rivers* – tiles with a large enough catchment become rivers; because every tile drains to the sea
     or a lake, a river cannot dead-end. The water surface never rises downstream and is lowered (or the
     bank raised) so no water floats above a lower bank; the bed is carved one voxel below the water.
  5. *Surface* – water, beach (within 2 tiles of sea or lake and low), rock (cliffs and high rocky
     patches), snow above the snow line (72 % of the land height range, never below sea level + 8), grass;
     coast and buildable flags.
  6. *Scenery* – forest density noise (wetter maps are more wooded) and one tree per tile at most, stored
     as scenery data (kind and variant in one byte). Trees are not drawn yet: the renderer has no
     instanced objects; removable scenery is the design (trees are not terrain voxels).
  7. *Sites* – land is split into connected components; Poisson-disc sampling (Bridson, integer
     arithmetic) places town sites only on the largest landmass and industry sites on components of at
     least 2 000 tiles, on spots whose surrounding square (towns 9 × 9, industries 5 × 5) is buildable and
     nearly flat, spaced by land area (towns about one per 25 000 land tiles, industries one per 12 000;
     minimums 48 town–town and 24 industry–industry). Towns are sampled first; an industry site must lie
     60 to 120 tiles from the nearest town site (`MinTownIndustryDistance`, `MaxTownIndustryDistance`,
     checked by `MapGenerationTuning.Validate`), so every industry belongs to a nearby town that can grow
     to `industryClearancePopulation` (25 000 inhabitants, radius 52, `towns.json`) without reaching it.
     Land with no town in reach (small islands) gets no industry. Industry sites are classified as coast,
     forest, hills or plain. Generator version 2 (the town–industry rule) changed every map.
- **Determinism**: float math is limited to `+ − × ÷`, `MathF.Sqrt`, floor and casts (no `Pow`, `Exp`,
  trigonometry; a test scans the sources); parallel stages split the map into fixed 16-row bands that do
  not depend on core count and sequential stages stay sequential. Tests compare 1, 3 and all threads, and
  golden fingerprints (`MapGoldenTests`) run on every CI platform.
- **World**: `WorldBuilder` creates the chunks (up to four stacked, 127 voxels fit one 128³ region column)
  and fills them in parallel; `Heightmap.FromMapData` builds the camera/vehicle heightmap straight from the
  tile data; `VoxelWorld.GetSurfaceHeight` searches from the top of the highest chunk.
- **Tuning**: thresholds and densities live in `MapGenerationTuning` (changing a default alters maps and
  needs a `GeneratorVersion` bump).

### Screenshots of generated maps (SC-007, T043)

Three 1024×512 maps from the client at generator version `T1` (`-c Release`, whole map in view with
`--zoom 1100`; the grid of roads is the prototype network of the sample simulation, not map data):

| Image | Command line | Shows |
|---|---|---|
| [`004-seed-7.png`](screenshots/004-seed-7.png) | `dotnet run --project src/Talt.Client -c Release -- --map 1024x512 --seed 7 --water 35 --zoom 1100` | sea and bays, beaches, rivers, snowy peaks |
| [`004-seed-11.png`](screenshots/004-seed-11.png) | `... -- --map 1024x512 --seed 11 --water 15 --roughness 80 --max-height 64 --zoom 1100` | rugged mountains with snow, many small lakes |
| [`004-seed-42.png`](screenshots/004-seed-42.png) | `... -- --map 1024x512 --seed 42 --water 45 --roughness 30 --zoom 1100` | large inland sea, gentle hills, rivers |

Project owner's verdict (2026-11-23): approved.

### New game in the client (command line only for now)

`Talt.Client` accepts `--map <N|WxD>`, `--seed`, `--roughness`, `--max-height`, `--water`, `--sea-level`
and `--map-text` (any of them starts a game straight away); the map settings text is printed so the map
can be shared. Progress is printed per stage (`[ 37%] Rivers`). `Talt.Headless map ...` generates without a
window and prints stage timings, counts and the fingerprint (`--build-world` also times the voxel world;
`--threads n` limits workers).

**Follow-up (feature 005's new-game screen exists)**: the screen (`NewGameScreen`, built from
`INewGameOptionsSource` descriptors) still offers only map size, vehicles and seed. Adding roughness,
maximum height, water amount and sea level means new descriptors and a source that fills
`NewGameOptions.Map` (a `MapSettings`); the overview preview of the map before starting can be derived
from `MapData` (terrain, heights, water level) without touching voxels. `GameSetup.Create` already
generates through `MapGenerator` and reports stage progress through its `report` callback. Drawing trees
as instances is deferred to the rendering features.

### Known limits

- The prototype road grid (`GridNetworkGenerator`) is only used by map-less scenarios since feature 007;
  games with a map start with town streets on the reserved town sites (feature 008 grows them).
- Maps with a very large maximum height on a small map are clipped by the slope rule (a 127-voxel peak
  needs at least 127 tiles of run, 64 on cliffs).

## Map generation numbers

Windows, AMD Ryzen/Radeon dev machine, BenchmarkDotNet short job (`MapGenerationBenchmarks`), default
settings, all cores:

| Map | Generate | Build voxel world | Allocated (generate / world) |
|-----|---------:|------------------:|-----------------------------:|
| 256 × 256 | 6 ms | 1 ms | 2.7 / 2.0 MB |
| 1024 × 1024 | 102 ms | 27 ms | 40 / 32 MB |
| 2048 × 2048 | 384 ms | 91 ms | 154 / 129 MB |
| 4096 × 4096 | 2.0 s | 0.32 s | 577 / 515 MB |

Budget: 4096 × 4096 in under 20 s – met with a factor of about 8 (2.3 s in total). Stage shares at 4096
(`Talt.Headless map --map 4096`): terrain 19 %, slopes 4 %, water 45 %, rivers 15 %, surface 5 %,
scenery 2 %, sites 9 %. With `--threads 1` and `--max-height 127` the same map takes 5.0 s, still far
below budget. Client check (`--map 4096 --max-height 127 --stats`): 60 FPS, frame 16.7 ms (worst 19.6 ms),
22 draws, 0.84 M triangles, world memory 176 MB, 0 B allocated per frame.

## Meshing

Feature 003 replaced the naive mesher in the game with `GreedyMesher`
(`specs/003-large-map-rendering/research.md` R1–R5). `ChunkMesher` stays as the reference that the
tests and benchmarks compare against.

### Reference mesher (`ChunkMesher`)

`ChunkMesher` turns a chunk into triangles:

1. Copies the chunk plus a one-voxel border from neighbours into a padded 34³ buffer, so
   neighbour lookups are plain array reads and faces on chunk borders are culled correctly.
2. Emits a quad only where a solid voxel touches air (face culling).
3. Computes per-vertex **ambient occlusion** from the three voxels around each corner and splits
   each quad along its brighter diagonal to avoid artifacts.
4. Applies a deterministic ±5% brightness variation per voxel for the voxel art look.

Vertices are in world space (`VoxelVertex`: position, normal, color = 36 bytes), plus 32-bit indices:
168 bytes per face.

### Greedy mesher (`GreedyMesher`)

- **Same surface, fewer quads.** Faces exist exactly where the reference mesher puts them, with the
  same AO and diagonal rule, except faces pointing down at the bottom of the world (below the world
  is a marker that hides faces without darkening AO). Per face direction and slice, a 2D mask of
  faces keyed by material + four corner AO levels is merged into rectangles, but only where linear
  AO interpolation stays exact (uniform AO: both directions; AO constant along one axis: that axis
  only). Tests check that greedy and naive cover the same unit faces with the same AO, and that the
  naive packed mesh equals the reference mesher face for face.
- **Colour variation in the shader.** The ±5 % per-voxel variation (`MaterialPalette.Variation`) is
  recomputed in `voxel.wgsl` from the voxel under each fragment with the same integer hash, so it
  does not stop faces from merging.
- **Packed vertices.** `PackedVertex` is 8 bytes: position relative to the region origin (8 bits
  per axis), face direction, material, AO level. All quads use the index pattern 0-1-2 / 0-2-3 (the
  mesher rotates the corners to pick the diagonal), so one shared index buffer serves every draw:
  32 bytes per quad instead of 168.
- **Levels of detail.** `LodVolume` downsamples a 128³ region by 2, 4 or 8: a block is solid when at
  least half its voxels are; surface blocks take the material of the real surface, and roads win
  when at least half a block width of columns is road, so the road network stays continuous. Outside
  the region is air, so simplified meshes carry their own side walls ("skirts") that close cracks to
  neighbours drawn at another level.
- **Threading.** Scratch buffers are per thread; meshing only reads the world. Voxel writes inside
  existing chunks while meshing only make a mesh stale (it is rebuilt); creating chunks is not
  allowed while the renderer runs (see `VoxelWorld`).

## Transport network

- `TransportNetwork` is an immutable directed graph. Nodes are junctions or stations with a ground
  position (`GridPoint`, integer units); edges are one-way straight segments whose lengths are
  computed once with an exact integer square root. A two-way road is two edges.
- Adjacency is stored in compressed sparse row (CSR) form: flat arrays, no per-node objects, so
  traversals are cache friendly and allocation free. `TransportNetworkBuilder` assembles it.
- `PathFinder` runs A* with a straight-line heuristic. It reuses its buffers between searches (a
  "visit stamp" avoids clearing them) and is not thread safe: one instance per thread. The heuristic
  of each node is computed once per search and cached (its integer square root was the costliest
  step), and the open set is a small binary heap ordered by (priority, node). Within one search those
  keys are unique, so the expansion order, and therefore every route, is fixed by the algorithm and
  not by the queue implementation.
- `GridNetworkGenerator` builds a synthetic road grid with some roads removed, for tests,
  benchmarks and the prototype. `NetworkTerrainPainter` turns the top voxel under each road into
  road material so the terrain mesher draws it.
- Since feature 007 this immutable network serves only **map-less** scenarios (benchmarks, the CI
  goldens and the windows-reference session, whose fingerprints are unchanged). Games with a map have an
  empty `TransportNetwork` and fleet; their roads are the tile data and incremental graph below.

## Roads (feature 007)

Design: `specs/007-roads/` (clarifications, research R1–R12, data model, contracts).

- **Tile data.** `RoadLayer` (owned by `ConstructionState`, hashed with it) keeps six bytes per tile: link
  mask and exit mask over eight directions (`Dir8`: N, NE, E, SE, S, SW, W, NW — straight and 45° diagonal
  pieces), road type, flags (bridge end, tunnel portal, motorway connector, bridge above / tunnel below
  along X or Z), and for bridge and tunnel ends the long link's direction and span. A one-way link has the
  link bit on both tiles and the exit bit on one. Owners are 006's `TileObjects` (`TileObjectKind.Road`,
  company or town), so terraform and clear rules apply unchanged; the clear tool takes the company's roads
  with `RoadPlanner.PlanRemoval` (playtest 2026-11-29). `TileChange` and `TileSnapshot` carry the road piece,
  so commit and undo restore roads exactly.
- **Rules** (`RoadPlanner`, research R3): straight links climb at most one step; the lower tile is the
  ramp and must be straight; diagonals only between flat tiles at one height whose two cut corners are not
  higher and are not crossed by the other diagonal; bridge and tunnel ends straight. Terraform refuses tiles
  under bridges, above tunnels and corners under diagonal roads.
- **Road tool** (research R4): weighted A* over (tile, arrival direction) states inside the bounding box of
  the two ends plus 48 tiles; costs prefer straight lines, reuse of roads, few turns and ramps; short bridges
  over water are found automatically; when no path exists the first obstacle on the straight line is named
  (too steep, water, a river, industry, motorway...). Buffers are reused: a preview allocates nothing.
- **Structures.** Bridges: straight, ends on land at the same height, a one-tile approach ramp at each end
  up to a deck one step above, anything not higher than the ends below (roads keep working underneath),
  span limited by era (8 / 16 / 32 tiles). A road or track under the span must cross the bridge at a right
  angle, and the same rule applies when building that way under an existing bridge (roads
  under road or rail bridges, and rail under either). Tunnels: straight from a hillside to the first tile
  at the same height, up to 64 tiles. Motorways: two
  one-way carriageways (the line, and its left neighbour for the way back), elevated where the ground cannot
  carry them, continued from existing carriageway ends, joined to other roads only at ends or through exit
  and entry connectors on the outer side. Removal: own pieces; whole bridges and tunnels; town pieces only
  while the town's other pieces stay connected; others skipped. One-way: a straight piece cycles two-way →
  one way → the other way. All costs and limits come from `Roads/Data/roads.json` (validated with field
  names); types: dirt (1850), paved (1920), fast (1960), motorway (1980).
- **Routing graph** (`RoadNetwork`, research R5): junction-contracted. Nodes are road tiles with other than
  two links, a neighbour of another type, or a connector; edges are the chains between them (one per allowed
  direction) with length, speed limit and first direction. Node ids are stable (free list); the out-edges of
  each 64 × 64-tile region are flat CSR arrays owned by the region. After a commit or undo the chains through
  every changed tile and its linked neighbours are walked before and after the change and only the regions
  of their end nodes are rebuilt. `Canonical()` lets tests check that the result equals a full rebuild.
- **Routes** (`RoadRouter`, research R6): A* with an octile heuristic over the contracted graph; ties
  go to the deeper entry, then the node tile, so routes depend only on tile data. A route cache (4 096 entries) is emptied when
  the network's version changes. An exact coarse region graph was rejected (no fewer nodes than the
  junction graph on the reference network and O(portals²) work per region update).
- **Starting roads.** `RoadSeeder` lays a 9 × 9 street grid (three streets each way) on every town site,
  owned by that town, after industries are placed; industry openings skip tiles with objects or bridges.
- **Drawing** (research R10). `RoadMesher` (GPU-free) builds triangles: an octagonal hub plus one arm per
  link, ramps with side wedges, centre or edge markings by type, one-way arrows, bridge decks with approach
  ramps, railings and pillars, tunnel portals, connector acceleration lanes. `RoadRenderer` draws 128 × 128-tile areas: near
  the camera (220 tiles) from detailed 32 × 32-tile block meshes, farther from one simplified mesh (straight
  runs merged); meshes are built within 2 ms per frame, rebuilt only for changed blocks, released after 5 s
  unused, culled by fog and frustum (`roads.wgsl`, lit like the boxes). Voxels are no longer recoloured.
- **Client tools.** Road (R, drag a path), bridge (B, straight line), tunnel (T, click or drag towards the
  hill), one-way (O), motorway (M, straight or 45° line),
  motorway exit (,) and entry (.), road type (Y); the roads column of the toolbar holds them. The road
  information window shows type, speed limit, owner and one-way / bridge / tunnel. Picking uses the road layer.
  Roads are taken away with the clear tool (X), whose preview marks the pieces it demolishes in amber
  (`previewRemove` in theme.json), not in the build green, and does not mark neighbours that only lose a
  link (hand test 2026-11-24). The toolbar shows one construction column at a time (playtest 2026-11-29):
  the buttons of the first column choose it, hidden columns keep their shortcuts and `ConstructionTool.Column`
  says where each tool is drawn.

### Road numbers

BenchmarkDotNet short job, AMD Ryzen 7 160, 2026-11-24 (`RoadNetworkBenchmarks`, `RoadMeshBenchmarks`). The
reference network is a flat 4096 × 4096 map with a two-way road every 16 tiles in both directions (65 536
junctions, about 2 M road tiles); route pairs are at least 1 024 tiles apart.

| Benchmark | Mean | Allocated | Budget |
|---|---|---|---|
| Long route query (A*, no cache) | 1.07 ms | 0 B | < 2 ms (SC-002) |
| Cached route query | 0.001 ms | 0 B | — |
| Incremental update after a 100-tile road (commit + undo record + network), per action | 0.18 ms | 0 B | < 1 ms (SC-003) |
| Full network build, 4096 grid (game creation) | 136 ms | 14 MB once | informational |
| Road tool preview of a 200-tile drag, hilly 1024² map | 0.33 ms | 0 B | < 2 ms (SC-004) |
| Detail mesh of a 32 × 32 block with a road every 8 tiles | 0.17 ms | 0 B | built within 2 ms per frame |
| Simplified mesh of a 128 × 128 area | 0.27 ms | 0 B | built within 2 ms per frame |

The first version used a straight-line heuristic with ties by tile (2.0 ms per long query, right at the
budget) and an unweighted path search (19 ms for the 200-tile preview); the octile heuristic with ties to
the deeper entry, and a ×3/2 weighted path search, gave the numbers above (research R4, R6). The simulation
tick is unchanged: roads only change while commands are processed.

**Hand test (developer, Windows, 2026-11-24,** `--map 1024 --seed 7 --water 35 --start-year 1990 --stats`):
approved ("está superbien"). 60 FPS with 0 B allocated per frame throughout; road meshes 4–13 draws and up to
4 300 triangles near the camera. Requested change: the removal preview was green like building; it is now
amber and marks only the pieces that disappear.

## Simulation loop

`GameSimulation` owns all simulated state and advances it with `Tick()`, the only method that
changes state after creation. Each tick:

1. applies the queued player **commands** in submission order (validate → apply or reject);
2. advances the systems (today, `VehicleFleet`);
3. increments `CurrentTick`;
4. fires **day, month and year events** (in that order) when a boundary was crossed.

- **Time:** 40 ticks per in-game day, 20 ticks per second at normal speed (one day ≈ 2 s).
  `GameClock` derives a Gregorian `GameDate` from the tick counter and the start year (default 1950).
- **Runner:** `SimulationRunner` (in Core, fed with real elapsed time by the client) decides how many
  ticks to run per frame. Standard speeds ×1, ×3 and ×8 multiply ticks per second, never the tick
  size. After a long frame, catch-up is capped at 0.25 s of normal-speed time per frame, so the game
  never freezes. Fast forward runs ticks until a 25 ms budget per frame is spent; it is **locked by
  default**, unlocked through `PlayerSettings`, and toggled with its own key.
- **Threading:** the simulation runs on the main thread; each tick uses worker threads internally
  for vehicle batches. A dedicated simulation thread is deferred until profiling needs it.
- **Smooth motion:** the client snapshots vehicle poses right before the last tick of each frame and
  interpolates previous → current with `PoseInterpolator` (rendering-only floats). Slots whose
  vehicle changed between snapshots are drawn without interpolation.

## Cargo and industries (feature 009)

Industries are the world's freight economy: they produce, accept and process cargo on their own; the
player only transports it. Everything is data-driven (constitution VII).

- **Content** lives in `src/Talt.Core/Content/Data/cargo.json` and `industries.json`, embedded in
  `Talt.Core` and loaded by `GameContent`. Version 1 has 14 cargo types (passengers, mail, coal, wood,
  iron ore, grain, livestock, oil, fish, steel, lumber, fuel, food, goods) and 12 industry kinds (coal
  and iron mines, forest, farm, oil well, fishing bank, power station, sawmill, steel mill, refinery,
  factory, food plant). The factory turns steel or lumber into goods. Validation names the file and
  the offending id/field and stops the game at startup. A cargo's optional `townAcceptance` (`goods` or
  `food`) binds it to a town building acceptance column; `GameContent.TownCargoIndex` is the only way
  station coverage, town demand and the flow diagram find the cargo towns accept (no cargo ids in code).
- **Fishing**: the coastal fishing bank produces the raw `fish` cargo, and the food plant accepts it
  alongside grain and livestock (`4 fish -> 3 food`). The food plant, the fishing bank and the
  fishing boat enter service in 1900, the boat's only cargo is fish, and fresh fish decays faster
  than any other raw material. The client draws both the industry and the boat from the same data
  pipeline as the other content, so the production flow diagram shows the new arrow without code.
- **Placement**: `IndustryFleet.Create` walks the industry sites reserved by feature 004 and places a
  kind compatible with the site kind and era on about 75 % of them, weighted by the data. A quarter of
  the sites stay free for later openings. Positions and kinds are a pure function of map settings and
  the industry random stream. Each site belongs to the town of its nearest town site
  (`IndustryPlacement.NearestTowns`, ties to the lower index; town ids follow town-site order, feature
  008), and an industry opening on it, at the start or later, takes that town id (`TownIdAt`,
  `IndustryInfo.TownId`, hashed with the other arrays). The client names it with `industry.name`:
  "{town} {kind}" in English, "{kind} de {town}" in Spanish; the town name is never translated.
- **Storage** is structure-of-arrays: scalar arrays per industry plus flat `int[]` tables indexed
  `slot * cargoCount + cargoIndex` for available cargo, pending recipe input, and accepted/shipped
  this and last month. Removal swaps the last industry into the free slot; ids never repeat. No
  per-tick allocation.
- **Schedule**: `GameSimulation` registers `AdvanceDay` and `AdvanceMonth` on the existing day/month
  events. Days accumulate a month's production in whole units (the remainder is added on the month's
  last day); months rotate statistics, apply seeded drift, growth from deliveries, decline after 24
  months without deliveries, seeded closures after about five years and seeded openings on free sites.
  Production beyond a cargo's storage cap is discarded.
- **Processing** is immediate and automatic: accepted cargo with a recipe is converted in whole
  batches (`inputAmount` → `outputAmount`); a partial batch waits as pending input and processing
  waits if the output store is full. Accepted cargo without a recipe is consumed (power station coal).
  `Deliver` and `Take` are the public API that feature 010 will call.
- **Replay and fingerprints**: `ScenarioSettings.Map` is optional and recorded as a `"map"` text;
  replay regenerates the same map and industries. `IndustryFleet.AppendTo` writes nothing when the
  fleet is empty, so map-less scenarios keep their pre-009 fingerprints; with industries it hashes all
  arrays, the forked random stream, free sites, the content fingerprint and the next id.
- **Client**: data-driven placeholder boxes are drawn with an instanced pipeline
  (`industries.wgsl`); instances rebuild only when `IndustryFleet.Version` changes. An
  `IndustryPickLayer` (priority 75) picks industries, and the information window shows production,
  acceptance, recipes, waiting/pending cargo, cargo properties and last month's delivered/shipped
  amounts. Final models are feature 018.
- **Production flow diagram**: `MaterialFlow.FromContent` derives a presentation-only graph from
  `cargo.json` and `industries.json`: raw materials from production entries, factories from recipes
  (staged by how many factory layers feed them), final destinations from towns (the cargo with a `townAcceptance` column) and
  industries that accept cargo without a recipe, and the closed passenger and mail cycles inside
  towns. Edges carry the cargo id, so the client can colour them and mark factory outputs nothing
  accepts. `Screens/FlowWindow.cs` draws the three columns with a cached layout and cached localized
  text (no allocation per frame): raw materials are ordered to face their factories, each arrow has
  its own lane and entry point, and raw-to-destination arrows go around the outside of the diagram so
  they cross nothing. The pause menu and the F6 action open it. It has no simulation state, so
  recorded sessions and fingerprints are unaffected.

Measured on the development machine (AMD Ryzen 7 160, 8 cores / 16 threads, 4096 × 4096 map, about
1 000 industries, `IndustryBenchmarks`, short job, 2026-11-23):

| Benchmark | Mean | Budget |
|---|---|---|
| Day update, all industries | 20.3 µs | < 1 ms (SC-001) |
| Month update, all industries | 51.7 µs | < 5 ms (SC-002) |
| Initial placement on the 4096 map | 424 µs | informational (1.4 MB allocated once) |

Both updates report no managed allocation per operation.

## Towns (feature 008)

Towns are the source and destination of passengers and mail and accept goods and food. Spec and design:
`specs/008-towns/` (research R1–R15).

- **State**: `TownRegistry` (namespace `Talt.Core.Towns`) is created by `GameSimulation` only for games with a
  map, after industries, and attached to `ConstructionState.Towns`. Towns are
  structure-of-arrays with town id = slot = `TileOwner.Town(id).Index` (site order; towns are never removed):
  centre, street pattern (grid/organic), the street lattice (block size on each axis and its phase), name,
  population, building count, per-month production and acceptance
  totals, growth points, last month's generated/transported passengers and mail, service per mille, and a
  flat rating table `town × company` (0–1 000, start 500). Buildings live in `TownBuildings` (SoA, stable ids,
  swap-with-last removal, tile → id dictionary for rare queries). Every footprint tile is a tile object
  `TileObjectKind.TownBuilding` owned by the town, so the feature 006/007/009 rules (terraform and road
  blocking, industry openings) treat buildings without new checks.
- **Data** (constitution VII): `Towns/Data/town-buildings.json` (14 original types in 5 categories: footprint
  1–2 tiles, storeys, residents, passengers/mail per month, goods/food acceptance in eighths, era, minimum
  town population, zones, weight, level, procedural model), `towns.json` (growth, street lattice, starting size
  distribution and Small/Normal/Large scale, ratings) and `town-names.json` (original English- and Spanish-style
  name parts). `TownRules` and `TownNames` validate everything at load and name the file and field.
- **Founding**: each town gets a unique generated name (style from `TownSettings.NameStyle`: mixed, English
  or Spanish), a pattern, its target population (70 % villages 100–500, 25 % towns 1 000–3 000, 5 % cities
  5 000–12 000, scaled 50/100/200 % by the size option) and its street lattice, and is grown to that
  population with the same growth code used later; network updates are deferred to one `RebuildNetwork`. The
  target population is drawn before the lattice, so how many draws the lattice takes never changes a town's
  size.
- **Street lattice** (playtest review, town street layout): every town picks, from `towns.json` and its own
  random stream, a block size on each axis (`blockSize` + 0..`blockSizeVariation`; organic towns stretch their
  blocks by up to `blockStretch` along one axis, which is their orientation; grid towns keep square blocks) and
  the phase of its lines. `TownGrid` answers the lattice questions (a line, a block, the next crossing, the
  distance to it), the phase is chosen to put as few crossings as possible on a slope step, water or an
  industry in the town core, and a phase range of at least one tile means a block is never narrower than four
  tiles. A new town lays the edges of a square patch of blocks around its centre (`foundingBlocks`, one more
  per side from `foundingTownPopulation` and two more from `foundingCityPopulation`), middle lines first, so
  its core is one connected network.
- **Growth** (month event, `AdvanceMonth(date, parallel)`): phase 1 runs per town, in parallel when allowed (it
  touches only that town's slots): rotate statistics, apply the debug service share, compute service =
  transported ÷ generated, move ratings toward `500 + service × 400 / 1000` by at most 20, add growth points
  (`(1 + buildings × 30‰) × service`). Without service a town does not grow (clarification). Phase 2 runs
  sequentially in town-id order: each 1 000 points is one action, either a replacement by a higher-level
  building of the same footprint in larger towns, or a new building on a sampled plot (centre-biased; zones
  centre/inner/outer by distance ÷ radius, with taller types weighted up in the centre; plots must be free
  buildable land within one height step with access from a street: the plot touches a town road or a town
  building that does, so blocks fill from their streets inward; the lattice lines stay free for streets).
  When plots run out the town lays **one block edge** more: a crossing of its lattice with a missing link is
  extended along its line to the next crossing, all at once or not at all, preferring edges whose far crossing
  already holds a street (they close a block and make junctions). A street segment is exactly one block long,
  so there are no 1-tile stubs, the lattice spacing means no two streets are parallel and adjacent, and a
  segment is never a 2 × 2 all-road square. Segments follow the feature 007 ramp rules and stop at the first
  road they meet (a player's, another town's), adding only their link; towns never build bridges or tunnels,
  never terraform and never replace another piece. A block that water, a cliff or an industry cuts in two is
  not opened and the town grows elsewhere. Street changes only mark the road network
  (`RoadNetwork.MarkChanged`); the touched regions are rebuilt once per month (`RebuildChanged`). Each town
  draws from its own stream forked by town id, so parallel and sequential runs are identical.
- **Ratings and construction**: the clear tool demolishes a whole town building (cost
  `demolishCosts.townBuilding` per footprint tile) and road removal takes town pieces, only while the
  company's rating is at least 400 (above "poor"); otherwise `town-refuses`. `ConstructionState.Commit` hands
  the plan to `TownRegistry.ApplyConstruction` first: demolished buildings leave the store and penalties
  apply (building −60, town road −25, tree in a town zone −8, at most −250 per action and town). Actions that
  remove town buildings clear the undo record; undo never restores ratings. Previews show the rating change
  (`ConstructionPlan.RatingChange`). `MayBuildStation` (rating ≥ 200), `RecordTransported` and `Accepts` are
  feature 010's entry points.
- **Settings and replays**: `ScenarioSettings.Towns` (`TownSettings`); recorded sessions write a `towns` object
  only for map games. Client options `--town-names`, `--town-size`, `--town-service` and new-game choosers
  "Town names" and "Town size"; the headless runner takes the same options and prints a town summary.
- **Saves** (feature 014): the `TOWN` section is version 2 since the street lattice; version 1 saves (any save
  from before the playtest review) are migrated on load by deriving the lattice phase from each town centre
  and using the default block size, so their old streets stay and the town can keep growing in blocks. The
  stored fingerprint of such a save no longer matches the migrated state, so those continuations pin new
  values (the fixtures keep their old sections to test the migration).
- **Fingerprint**: `GameSimulation` hashes the registry (settings, rules fingerprint, all arrays including the
  lattice, names, streams, buildings) after construction state, only when it exists: map-less goldens are
  unchanged; the map goldens of every replay test and the replay and save goldens of CI changed on purpose
  with the street lattice.
- **Layout tests** (`tests/Talt.Core.Tests/Towns/TownLayoutTests.cs`): over six seed × size combinations and
  after ten years of growth, every town's own streets are measured (`TownLayoutProbe`): no 2 × 2 all-road
  squares, no adjacent parallel streets, no 1-tile stubs, a junction share between 3 % and 30 % of the street
  tiles, and every building reachable from a street through streets and buildings. The same seed must lay the
  same streets and the same lattice, and parallel ticks must equal sequential ones.
- **Client**: `TownRenderer` keeps one instance buffer per 128 × 128-tile area (walls first, roofs after),
  rebuilt within 2 ms per frame only when visible and changed (`TownBuildings.TrackChanges` →
  `TryTakeChangedTiles`); fog and frustum culling; areas farther than 320 tiles draw walls only.
  `towns.wgsl` draws window rows per storey from the world position. `TownLabels` projects town centres and
  draws up to 64 non-overlapping name/population plates, largest towns first (texts cached per population).
  `TownPickLayer` walks the ray's ground track over building boxes; a plate or a building opens the town
  window (`TownWindow`: population, buildings, passengers/mail generated and transported, acceptance, rating,
  growth).

### Town numbers

`TownBenchmarks` (2026-11-29, AMD Ryzen 7 160, 8 cores / 16 threads; one invocation per iteration and 10
iterations, so each measured month follows the previous one) on a 4096 × 4096 map with 534 towns:

| Benchmark | Mean | Allocated | Budget |
|---|---|---|---|
| `MonthlyUpdateServed` (every town at 100 % service: growth, streets, network) | 10.5 ms | 14 KB | < 50 ms (SC-002) |
| `MonthlyUpdateUnserved` (statistics and ratings only) | 122 µs | 3.2 KB | informational |
| `CreateGameWithTowns` (industries, streets, founding 534 towns, road network) | 135 ms | 394 MB once | informational |

The street lattice made the served month cheaper (18.6 ms → 10.5 ms on the same machine) and game creation
faster (187 ms → 135 ms): a month now lays fewer, longer segments and the grid hands each building a plot
next to a street instead of resampling the whole radius. The served month allocates only when building
storage, the tile → building dictionary or network regions grow; the unserved month's 3 KB is `Parallel.For`
bookkeeping and its time is within noise of before (115 µs → 122 µs). The creation allocation is the
generated map and the road network of 534 towns, the same as before the change. Towns run only on month
boundaries, so the tick budget is unchanged. Headless, 1024 × 1024 map, 44 towns, ten years at 60 % service:
58 296 → 172 969 population with a 0.003 ms average tick (before the review).

## Stations and cargo handling (feature 010)

Stations collect cargo from their surroundings, keep it waiting and hand it to vehicles; delivered cargo goes to
the consumers around them. Spec and design: `specs/010-stations-cargo/` (research R1–R14).

- **State**: `StationRegistry` (namespace `Talt.Core.Stations`) is created by `GameSimulation` for games with a
  map, after towns, and attached to `ConstructionState.Stations`. Stations (road stations and warehouses share
  one id space) are structure-of-arrays by slot with stable ids and swap-with-last removal: owner, kind,
  bounding box, name parts (town, kind, place, number) or a custom name, handled cargo categories, catchment
  radius and group. Station tiles are in a tile → piece dictionary (type, direction). Groups (research R4) are
  connected components of warehouses and the road stations with a piece inside their influence square
  (warehouses link when their squares overlap), and of docks and the road or rail stations of the company that
  touch them, corners included (they stay separate stations, so removing the dock removes only the dock);
  otherwise every station is its own group (fast path, appended on creation). Groups are saved, so a game saved
  before the dock rule regroups at its next full recomputation (any station removed, or built where it groups). Per group × cargo flat tables hold the served flag, rating (0–1 000), waiting total,
  FIFO packet list, last pickup day and speed and this/last month's received, picked-up, delivered and lost
  figures. Waiting cargo is a pool of aggregated packets (amount, origin station, source town, destination
  — "any" until feature 013 — and pickup day) with a free list; nothing is stored per unit.
- **Placement** (`StationPlanner`, also used by the tool previews): a *bay* is an empty, flat, dry tile beside a
  road (first of N, E, S, W at the same height) and becomes `TileObjectKind.Station` with a one-link road piece
  plus the reverse link on the road, so the routing graph gets a dead-end node vehicles (012) can reach; a
  *drive-through* stop sits on a straight two-link road tile of the company or of a town that allows stations,
  and leaves the road untouched (one unchanged `TileChange`). Pieces touching one company station join it (two
  → `adjacent-two-stations`; bounding box > 12 → `station-too-spread`). Warehouses (2×2, 3×3, 4×4) need flat
  empty land touching a road. Inside a town zone the town's rating must allow stations (`town-refuses`). The
  road under a drive-through stop and the link into a bay are protected (`RoadPlanner` refuses with
  `station-road`; town streets skip station tiles); the clear tool demolishes stations and warehouses with
  `StationPlanner.PlanRemoval`. Station
  commands (`buildStation`, `buildWarehouse`, `removeStation`; `renameStation` is a plain command) record their
  pieces in the registry through `ConstructionCommand.Committed` and clear the undo record.
- **Coverage** (derived, never hashed; research R5): per station the industries and town buildings with a tile
  in its catchment (union of the pieces' squares, radius 3 bus / 4 truck), acceptance in eighths (industry 8;
  buildings: goods/food from `town-buildings.json`, mapped to cargo by `townAcceptance`, passengers and mail from their production), the received
  and accepted cargo masks (only handled categories), and a CSR producer table (producer → covering stations).
  It is rebuilt at the start of a day only when construction, industry openings/closings (`IndustryFleet.Version`,
  through a 16-tile station grid) or town building changes (`TownBuildings.StationWatch`, only the stations whose
  catchment holds a changed tile) made it stale.
- **Daily flow** (research R6, R7, R14): `BeginDay` (coverage, debug served marks) → `IndustryFleet.AdvanceDay(date,
  sink)` offers each daily amount to the registry (`IProductionSink`) before the industry's stock → town
  buildings' passengers and mail (spread evenly over the month, exact) → for each producer and cargo the moved
  amount is `(amount × best rating + carry) / 1000` with the remainder carried per producer, split among the two
  best serving groups by rating; the waiting cap (4 000) loses the excess and penalises the rating → ratings move
  toward `base + pickup-days points + last-speed points + waiting points` by at most 10 a day (per group, in
  parallel above 1 024 groups) → neglected cargo (rating < 350, waiting > 200) is lost → the debug service
  (`--station-service`) collects its share every five days. Monthly: statistics rotate. No randomness.
- **Vehicle API** (feature 012) and **payments** (feature 011): `MarkServed`, `Load(station, cargo, max, hold,
  speedKmh)` (oldest first; counts passengers and mail as transported for their town), `Unload(station, hold,
  Normal | Transfer)` (accepted cargo to industries via `IndustryFleet.Deliver` and to towns, never at its origin
  group; one `CargoDelivery` per consumer part to `IDeliveryListener`; the rest stays on board or waits with its
  origin and pickup day). Conservation is tested over 1 000 days of random operations.
- **Fingerprint**: hashed after towns, only once a station was ever built, so every earlier golden (map-less and
  map) is unchanged. Data: `Stations/Data/stations.json` (`StationRules`, validated, fingerprinted).
- **Client**: the stations column of the toolbar (bus stop, truck stop, warehouse with a size option; the clear
  tool demolishes them); the
  preview adds the catchment tiles (`PreviewBoxes.AppendArea`) and "Receives … / Accepts …" to the cursor label;
  placeholder boxes (`StationPlaceholders`) are appended to the industry placeholder instances (no new renderer;
  feature 018 replaces them); `StationPickLayer` (priority 80) and `StationWindow` (cargo table, catchment toggle
  through `GameSession.ToggleCatchment`, rename field). `StationLabels` projects the player's stations and draws up
  to 64 name plates, yielding to town plates and to one another; the Map layers panel toggles the names and an
  optional waiting-cargo line ("24 Passengers · 3 Mail", one group figure at the group's key station). Both texts
  are cached per day and language, and clicking a plate opens the station window. Before the name, a plate shows
  one font-sized icon per piece kind joined into the station (`StationRegistry.PieceKindsAt`: bus stop, truck stop,
  rail, dock, airport; warehouses show the warehouse icon), cached with the texts.
  `DepotLabels` draws the same kind of plate over the player's road and rail depots (up to 64, yielding to town and
  station plates), with its own toggle in the Map layers panel; clicking one opens the depot window, except while a
  click picks destinations or a vehicle. `DepotNames` derives the name, also used as the window title, from the
  nearest town, plus the depot id when the company has several of that kind there. Nothing is stored in the
  simulation, so saves and fingerprints are unaffected. Names are cached until a depot or the language changes.

### Station numbers

`StationBenchmarks` (2026-11-25, AMD Ryzen 7 160, 8 cores / 16 threads, default job) on a 4096 × 4096 map with
5 000 bays seeded beside industries and town roads (`StationSeeder`), every cargo served and the debug service
at 50 %, after a month of play; the grouped game adds 130 small warehouses (5 130 stations in 4 343 groups):

| Benchmark | Mean | Allocated | Budget |
|---|---|---|---|
| `DailyUpdate` (coverage check, industries through the sink, town passengers/mail, ratings, losses) | 0.40 ms | 3.3 KB | < 2 ms (SC-001) |
| `DailyUpdateWithGroups` | 0.33 ms | 3.2 KB | < 2 ms (SC-001) |
| `MonthlyUpdate` (statistics rotation) | 35 µs | 0 B | < 2 ms (SC-001) |
| `CatchmentPreview` (one bus bay, cursor moved to another tile) | 3.9 µs | 0 B | same frame (SC-002) |

The daily allocation is `Parallel.For` bookkeeping of the rating phase (above 1 024 groups); the sequential path
allocates nothing (`StationAllocationTests`). A first version allocated 417 KB a day: `foreach` over the rating
tables' `IReadOnlyList` boxed an enumerator per cell; the tables are arrays now. Stations run only on day and
month boundaries, so the tick budget is unchanged. Headless, 1024 × 1024 map, 200 seeded stations, 60 %
debug service, 4 000 ticks: 24 144 units supplied, 22 392 collected, 1 752 waiting, none lost; 0.05 ms average
tick.

## Economy and finance (feature 011)

Money, loans, recurring costs, delivery income and the ledger. Spec and design: `specs/011-economy-finance/`
(research R1–R16).

- **Money**: whole internal units (1 = one US dollar) in `long`; products that can overflow (payment, inflation,
  value) use one `Int128` intermediate and saturate at ±2⁶² (`Money`). No `float`, `double` or `decimal`.
- **State**: `FinanceSystem` (namespace `Talt.Core.Finance`) is created by `GameSimulation` for games with a map,
  after the stations, and becomes their `DeliveryListener`. `Company` (feature 006) is the account: cash (the old
  `Balance`), `Loan`, a `Ledger`, `Value`, `BankruptMonths`, `IsGameOver` and three accrual remainders. Every change
  of cash goes through `Company.Book(category, amount, cargo)` (construction's `Spend`/`Refund` book
  `construction`); loan movements change cash and loan only. `Ledger` keeps one signed total per slot (six fixed
  categories, then one income slot per cargo) for the last 24 months (ring) and for every game year, so the ledger
  always equals the change of cash, loan movements apart (property-tested over 30 months).
- **Payments** (research R2, R3, R12): `PaymentCalculator.Quote` = `floor(rate × units × distance × timeFactor‰ ×
  paymentLevel / 10¹²)`; `rate` and `freeDays` per cargo in `finance.json`, decay and minimum share from
  `cargo.json`; distance is the Manhattan distance between the origin and destination stations' centres (removed
  stations keep their centre in `StationRegistry`, hashed once one is removed), at least `minDistance`. The debug
  service reports its pickups as `DeliveryConsumer.DebugService`, paid over `debug.serviceDistance` only with
  `--station-service-pays`. Each payment books `income:<cargo>` and writes a `MoneyEvent` to a fixed 512-entry
  feed (not state) that the client drains into floating texts.
- **Costs** (research R4, R5): daily, the running costs registered in `RunningCosts` (feature 012 registers its
  vehicles with a yearly cost and a value) are charged as `(yearly × costLevel + carry) / daysInYear`; at each month
  end, property maintenance (owned road tiles by road type, station pieces by type, warehouses by size, yearly
  values in `finance.json`) and loan interest (`loan × perMille / 12 000`) are charged with their remainders
  carried, so twelve months sum exactly to the yearly figure. Owned road tiles are counted incrementally by
  `ConstructionState` around every tile mutation path (`Commit`, undo, town roads and objects, initial roads) and
  tested against a full scan; station property is counted from the registry (O(stations)). Recurring costs may
  take cash below zero; construction still needs the cash.
- **Month end** (order): maintenance → interest → inflation → company value (cash − loan + property at
  `propertyValuePercent` of its build cost × cost level + vehicle values) → bankruptcy (negative cash with the
  maximum loan: 3 months → warning event, 6 → game over unless sandbox) → ledger month rotation. Year end (after
  the month handlers): ledger year rotation. Handlers run after the stations', so a day's deliveries and debug
  pickups book into the period that just ended.
- **Inflation** (research R7, new-game option, off by default): cost and payment levels in parts per million grow
  each month by `level × basisPoints / 120 000` for `inflation.years`; the cost level scales construction (applied
  once per plan in `ConstructionCommand.Check`, so previews and commands agree), maintenance, running costs, the
  loan step and the maximum loan (rounded down to whole steps); the payment level scales payments.
- **Infinite money** (research R17): `Company.HasInfiniteMoney` / `InfiniteMoneySinceTick`, set by
  `FinanceSettings.InfiniteMoney` at creation or the recorded `enableInfiniteMoney` command, never cleared and hashed.
  `Company.Book` then updates only the ledger (cash frozen, figures still listed), `ConstructionCommand.Check` skips
  the money check, `changeLoan` is refused (`infinite-money`) and bankruptcy never counts.
  `FinanceSystem.UsedInfiniteMoney` is the flag for goals and scores (feature 020). The client asks for confirmation
  in an overlay before sending the command and shows "Infinite money" in the HUD instead of the cash (no symbol: the bundled font has no ∞ glyph).
- **Commands**: `changeLoan` (`borrow`, `repay`, `borrowMax`, `repayMax`; reasons `max-loan`, `no-loan`,
  `not-enough-cash`). After game over `GameSimulation` refuses every command with `game-over`.
- **Settings**: `ScenarioSettings.Finance` (`FinanceSettings`: sandbox, inflation, debug paid service), written to
  recorded sessions as `settings.finance` only when not default.
- **Fingerprint** (research R11): hashed after the stations, only once something was borrowed, paid, registered
  or bankrupt, the settings are not default, or a ledger holds a non-zero total (an action undone in the same
  month leaves none). Map-less goldens, untouched map games and the industry/town goldens are unchanged; the
  construction, road and station replay goldens changed on purpose (their ledgers are hashed). New golden:
  `FinanceReplayTests`.
- **Data**: `Finance/Data/finance.json` (`FinanceRules`, strict, checked against the cargo, road and station ids,
  fingerprinted). Starting cash stays `construction.json`'s `startingBalance` (500 000).
- **Client**: the HUD coin (or `F2`) opens `FinanceWindow` (table by category for the current and two previous years
  with totals, cash/loan/limits/interest/value line, bankruptcy line, borrow/repay buttons, a `BarChart` of the last
  24 months); negative cash is drawn in the theme's `negative` colour; `MoneyTexts` shows "+amount" above the
  unloading station for 2.5 s (projected like the town plates, at most 64); a bankruptcy warning message; a
  game-over overlay with the final figures. New-game options: sandbox, inflation and infinite money. Headless: `--sandbox`,
  `--inflation`, `--station-service-pays` and a finance summary.

### Finance numbers

`FinanceBenchmarks` (2026-11-25, AMD Ryzen 7 160, 8 cores / 16 threads) on a 4096 × 4096 map with 5 000 bays
seeded beside industries and town roads, the maximum loan, inflation on and 50 000 registered running costs:

| Benchmark | Mean | Allocated | Budget |
|---|---|---|---|
| `DailyUpdate` (running costs of 50 000 registrations: one total per company) | 13 ns | 0 B | < 1 ms (SC-003) |
| `MonthlyUpdate` (maintenance from 5 000 stations and the road counts, interest, inflation, value, bankruptcy, ledger rotation) | 0.14 ms | 0 B | < 1 ms (SC-003) |
| `PayDelivery` (distance, time factor, ledger, money event) | 36 ns | 0 B | — |

`FinanceAllocationTests` checks the same paths with `AllocationAssert`; a first version allocated 120 B a month
end (`foreach` over `IReadOnlyList<Company>` boxed its enumerator). Finance runs only on deliveries and day/month
boundaries, so the tick budget is unchanged. Headless, 512 × 512 map, 40 seeded stations, `--station-service 60
--station-service-pays`, 20 000 ticks: 2 542 deliveries paid, income 2 089 504, expenses −91 480 (construction
and maintenance), the same fingerprint on two runs.

## Road vehicles, depots and lines (feature 012)

> Feature 023 replaced shared lines with per-vehicle destination lists: `LineRegistry`, the line commands and the
> line windows below no longer exist. See "Per-vehicle destination lists (feature 023)".

Buses and trucks bought in depots run on lines between the company's stations, drive lane by lane on the road tiles
and earn money through features 010 and 011. Spec and design: `specs/012-road-vehicles/` (research R1–R14).

- **Where it lives.** `Talt.Core.Vehicles`: `RoadVehicleSystem` (partial files per tick phase), `DepotRegistry`,
  `LineRegistry`, `VehicleRules` (+ `Data/vehicles.json`), `DepotPlanner` and the commands, `VehicleSeeder` (debug).
  `GameSimulation.RoadVehicles` exists only for games with a map; it ticks after the prototype fleet. The synthetic
  `VehicleFleet`/`SyntheticTraffic` stay for map-less scenarios only (benchmarks of feature 001, the CI goldens and the
  windows-reference session), so their fingerprints are unchanged (research R1).
- **Data** (`vehicles.json`, validated with file, model and field names, fingerprinted): km/h per tile per second (40),
  braking 2.5 tiles/s², minimum gap 0.05 tile, junction box radius 0.22, dead-end extent 0.49, look-ahead margin 0.3,
  curve and ramp speed shares, bay places (2), dwell and loading step, route search work per tick (40 000 nodes),
  stuck turnaround (4 days, retried every 2) and notice (10 days), reliability and breakdowns, service interval (150 days), value floor, depot cost, removal and
  maintenance, the truck cargo categories (bulk, tanker, box) and five starter models (two buses, one of them electric,
  three trucks, all 0.45 tile long). Vehicle lengths must fit between two adjacent junction boxes (and two in a bay tile).
- **Lanes and positions** (R2). A lane is a directed road link, key `tile × 8 + direction`; a vehicle has its lane and
  `S`, the front's distance from the lane tile's centre in units (negative or past the link at dead ends). Two-way
  roads give two opposite lanes, one-way links and motorway carriageways one. Per lane a doubly linked list keeps the
  vehicles front first (no overtaking, so the order only changes when vehicles enter or leave); lanes get a dense index
  on first use (open-addressing `LaneIndexMap`) and keep it. Lists, holders, the lane index and the per-vehicle
  `LaneCache` (the lane's to-tile, length, road speed cap, link masks, and the same for the lane after it) are derived
  and never hashed.
- **The tick** (R7): **(1) drive, parallel** in batches of 1 024: each vehicle reads only the previous tick (the
  double-buffered `RoadVehicleState`, 56 bytes) and writes its own slot: speed from four candidates (accelerate, hold,
  brake half, brake fully) under a *hard* rule — the front never passes the previous tick's rear of the vehicle or
  obstacle ahead minus the gap, which alone guarantees that no two vehicles in a lane overlap, whatever the order of
  updates — and a *soft* safe-distance rule `v + B(v) ≤ d + B(v_ahead)` with the exact discrete stopping distance `B`
  (R3); obstacles are the vehicle ahead in the lane or the rear-most of the next lanes along the path, the stop line of a
  junction it does not hold, its stop place, a dead end's turning point, or a link its route no longer matches. It moves
  through the lanes it scanned and raises events (lane changed, junction wanted or released, arrived, dead end, route
  mismatch, breakdown over). Batches record their lane changers and vehicles with work for phase 3 in slot order.
  **(2) lane lists, sequential**: all leavers are unlinked, then all arrivals linked (sorted insert by `S` and id, so the
  result does not depend on the order). **(3) events, sequential in slot order**: junction releases and grants, then per
  active vehicle: breakdown over, depot exit, arrival (unload through `StationRegistry.Unload`, paid by finance, then
  loading steps through `Load`), departure (next stop, route), dead-end turnaround, urgent routes, stuck notices and
  turnarounds. Station cargo and money are only touched here. Parallel and sequential ticks are identical by
  construction (tests compare fingerprints tick by tick).
- **Junctions** (R4): tiles with three or more links. Only the holder may cross the stop line (0.22 tile + gap before the
  centre). A vehicle close to the stop line that has room on the lane it will leave by (`r + length + gap` from its
  start, previous tick) requests the junction with key (waiting since, id); after the drive step each free junction goes
  to its smallest key (first come, first served, ties to the lower id); the holder releases it when its rear has left
  the box. Lanes out of a junction are entered only through it, so a holder can always leave and simple junctions cannot
  deadlock; waiting vehicles keep their key (no starvation). U-turns at junctions are allowed (the router does not track
  arrival direction), never in the middle of a road.
- **Stops and depots** (R5): bays and depots are dead ends; vehicles turn round at the dead end's turning point when the
  other lane has room. A bay has two places (front at the turning point, second behind it with its body inside the bay
  tile); a drive-through stop's place is the tile centre in either direction. A vehicle at its depot's turning point goes
  inside (off the lanes). At a stop: unload (rule "unload only" transfers what is not accepted), then load steps of the
  model's amount every `loadIntervalTicks` after a minimum dwell; "load if available" leaves when nothing more is
  loaded, "full load" waits, "no loading" only stops.
- **Routes** (R6): `RoadRouter` (feature 007) from the node ahead of the vehicle (end of its lane's chain) to the goal
  node; a drive-through stop is reached through either end of its chain (a tail step from that node). Routes are planned
  at departures and when a route no longer matches the road at a junction, through a system cache keyed by (from node,
  goal) holding the route arrays, which vehicles reference without copying. Budget: 40 000 expanded nodes per tick
  (`RoadRouter` got an optional expansion limit), a tenth of it for refreshing routes made stale by a network change
  (stale routes stay safe because they are checked at every junction), and a union-find of the road graph's weakly
  connected parts answers "no route" without searching. Vehicles without a route wait and retry every five days.
- **Ageing, reliability, breakdowns, servicing** (R9): daily ageing and reliability decay (faster past the model's life);
  the breakdown roll is a stateless hash of (forked game seed, vehicle id, day number), so nothing shared is consumed in
  parallel. A broken-down vehicle's speed cap alternates between ½ and ¼ of its model speed and it heads for the nearest
  reachable depot (three nearest by a region index, nearest reachable first); it recovers in the depot (serviced) or
  after `breakdownDays`. Service due → the nearest depot after the current stop.
- **Stuck vehicles** (R8): standing still while wanting to move (not queueing for its own stop) for the notice time
  raises a notice; after twice that the vehicle turns round in place when the other lane has room ahead and behind (the
  follower must still be able to stop) and plans a new route, which breaks circular jams.
- **Money** (R11): purchase `−price × cost level` in the vehicle purchase row, refused without cash (not with infinite
  money); sale `+value` in the same row (value falls linearly to 10 % over the model's life; `RunningCosts.SetValue`
  updates it monthly for the company value); running costs through feature 011's `RunningCosts`; depot maintenance booked
  monthly as property maintenance (depots are not counted in the company value: known limit). Each vehicle's profit is
  the sum of its payments (`FinanceSystem.TotalPaid` around its unloads) minus a daily share of its running cost;
  `MoneyEvent.VehicleId` lets the client place the income text above the vehicle.
- **Protection** (R12): `ConstructionState.Occupancy` (the vehicle system) refuses, in `ConstructionCommand.Check`, plans
  that remove road links, station pieces or depots on a tile under a vehicle (`vehicle-in-the-way`); road planning
  refuses to cut a depot's link (`depot-road`); the clear tool demolishes an empty depot with
  `DepotPlanner.PlanRemoval` (a vehicle in it still refuses the action).
- **Commands** (registered in `CommandSerializer`): `buildDepot`, `removeDepot`, `buyVehicle`, `sellVehicle`,
  `cloneVehicle`, `startVehicle`, `sendToDepot`, `setVehicleCargo`, `setServiceInterval`, `createLine`, `deleteLine`,
  `renameLine`, `editLineStops`, `assignLine` (the last five replaced by `editDestinations` and `copyDestinations` in
  feature 023). A vehicle given a line while in a depot starts.
- **Fingerprint**: hashed after finance only once a depot, line or vehicle ever existed: hot state, cold arrays, holds,
  route steps, lines, depots, rules fingerprint. Every earlier golden (map-less, windows-reference, construction, roads,
  towns, stations, finance) is unchanged; new golden `RoadVehicleReplayTests`.
- **Client**: `GameSession` draws the road vehicles from `RoadVehicleSystem.CopyPoses` (position, direction, bridge
  height, hidden in depots and tunnels, broken-down and electric flags) with the existing snapshot interpolation (no
  interpolation over a jump of a tile or more), the model `vehicle:<model id>` or the generic `vehicle` model tinted
  with the model colour (compact models of half a tile, `road-*.vox`, generated by `tools/Talt.ModelGen`); smoke (grey) or sparks (yellow) boxes rise from broken-down vehicles; depots are placeholder
  boxes (`DepotPlaceholders`). Tools: depot (J) in the stations column (the clear tool demolishes it when
  empty); lines window (F4 or
  its toolbar button). Windows: `VehicleWindow` (state, load, speed, age, reliability, value, profits; start/stop, go
  to depot, clone, sell in a depot, line choice, "New line", service interval), `DepotWindow` (vehicles inside, models
  of the year with cargo choice and Buy), `LineWindow` (stops with loading rule, up, remove, add stops, rename, delete,
  vehicles), `LinesWindow`; `RebuildingPanel` rebuilds lists only when their version changes. Line mode: clicked
  stations are added in order, Esc ends (a new line is created then). Stuck, no-route and skipped-stop notices become
  messages; picking: `DepotPickLayer`, vehicle picks open the vehicle window. Debug: `--seed-vehicles <n>` and
  `--check-overlaps` in client and headless (`--road-grid` in headless too; a road grid is not a command, so such runs do
  not replay), headless prints a vehicle summary and `second-half-avg-tick-ms`. `VehicleSeeder` samples a lattice of
  bays every 40 tiles and pairs neighbouring bays of the same road component; since the street lattice made towns
  more compact, a bay left alone in its component gets a partner bay in the same road component, so a seeded line
  exists on every map.

### Road vehicle numbers

BenchmarkDotNet (2026-11-25, AMD Ryzen 7 160, 8 cores / 16 threads; `RoadVehicleBenchmarks`, `RouteBenchmarks`): the
generated 4096 × 4096 map `T2-4096x4096-s7-r50-h28-w25-l7` with the debug road grid every 16 tiles, 8 422 bus bays with a
depot each, 7 722 lines between neighbouring connected bays, vehicles seeded by `VehicleSeeder` (at most eight per line)
and driven 2 400 ticks first. Each invocation is one full `GameSimulation.Tick` (vehicles plus every other system and the
day events every 40th tick).

| Benchmark | Vehicles | Mean | Allocated | Budget |
|---|---|---|---|---|
| `Tick` (parallel) | 10 000 | 0.55 ms | 5.0 KB | — |
| `Tick` (parallel) | 50 000 | **3.35 ms** | 6.7 KB | ≤ 4 ms (SC-001) |
| `Tick` (parallel) | 61 776 (the "100 000" row: the seeder's cap of eight per line) | 4.64 ms | 7.2 KB | — |
| `TickSequential` | 10 000 / 50 000 / 61 776 | 1.66 / 15.1 / 18.5 ms | 1.3–2.1 KB | — |
| `LongRoute` (A*, no cache, ≥ 1 000 tiles) | — | 2.61 ms | 0 B | < 2 ms (SC-006): **not met** on this map |
| `DepartureRoute` (A*, no cache, 30–60 tiles) | — | 0.010 ms | 0 B | — |

The tick's allocation is `Parallel.For` bookkeeping and the occasional new cached route; driving, junctions, queues and
loading allocate nothing (`RoadVehicleReplayTests.SteadyTicks_AllocateNothing`). Long uncached routes take 2.6 ms here
(1.07 ms on feature 007's flat grid) because water gaps in the grid force detours; vehicles rarely need them (routes
between stops are cached, and searches are budgeted at 40 000 nodes per tick, so a long search never stalls a tick).

How the 50 000-vehicle tick got there (headless, same scenario, steady second half): 41 ms in the first working version →
the junction release scanned the holder dictionary (O(holders) per release), unreachable lines searched their whole road
component every month, and vehicles waiting for a route retried every tick → union-find "no route", a node budget with a
small share for stale routes, staggered retries, a region index for the nearest depot, an open-addressing lane index,
lane caches for the vehicle's lane and the next one, and per-batch lists of active vehicles for the sequential phases.
Parallel and sequential runs give the same fingerprints throughout. Earlier goldens: all unchanged; new
`RoadVehicleReplayTests` golden `91E0F1189491671C`.

### Pose copy numbers (bridge surface lookup)

The bridge ramps (c9dc54c) made every road vehicle and train part look up the bridge surface under its interpolated
position each frame (`BridgeRules.TryRoadSurfaceHeight` / `TryRailSurfaceHeight`). `PoseCopyBenchmarks` measures the
render-only pose copy: `RoadVehicleSystem.CopyPoses` for 20 000 and 50 000 buses of the reference game above (sequential,
and on all cores as `GameSession` calls it) and `TrainSystem.CopyPoses` for the 1 000 racetrack trains of
`TrainBenchmarks` (3 000 parts). BenchmarkDotNet, 2026-12-05, AMD Ryzen 5 3600 (6 cores / 12 threads), Windows 11,
.NET 10.0.15; "without lookup" is HEAD with the pose code of a6e69cb, run back to back with "now" (other work on the
machine made some runs noisy, hence the ranges).

| Benchmark | Vehicles | Without lookup | c9dc54c (ramps) | Now |
|---|---|---|---|---|
| `RoadSequential` | 20 000 | 249 µs | 438–599 µs | 325 µs |
| `RoadParallel` | 20 000 | 70 µs | 115–125 µs | 67 µs |
| `RoadSequential` | 50 000 | 735 µs | 1 628–2 267 µs | 901–1 058 µs |
| `RoadParallel` | 50 000 | 169 µs | 385–659 µs | 214 µs |
| `Trains` | 3 000 parts | 427 µs | 459–471 µs | 436–458 µs |

The sequential copies allocate nothing; the parallel one allocates about 4 KB per call (`Parallel.For` bookkeeping, as
before). The cost was not the bridge query itself but memory: vehicles are in slot order, not map order, so each tile
read is likely a cache miss, and c9dc54c read the whole `RoadPiece` (six 16 MB arrays) for every vehicle where only the
flag byte was needed. Now an ordinary vehicle reads its lane tile's flag byte, plus the next tile's byte once past the
tile's edge; the full piece and the bridge query run only on tiles with long-link or bridge flags (the train pose
checks the flags of the piece it already reads for ramps). The rest of the sequential gap is that neighbour byte, needed
to start the ramp at the right place. Poses and the fingerprint are unchanged.

Ordinary road ramps (a tile whose straight link leads to a tile one step higher) also give a pose height, so a vehicle
climbs along the slope the road mesh draws instead of stepping up a whole height at a tile edge. Reading the heights of
the tile under the vehicle and its two neighbours on every copy cost about 70 % (20 000 buses: 532–573 µs sequential,
117–121 µs parallel), so each slot keeps a render-only `PoseRamp` (lane key, network version, packed profile of the
lane's two halves), computed once when the vehicle enters a lane; the copy then reads only that sequential array. Same
machine, short job: `RoadSequential` 312 µs / 978 µs and `RoadParallel` 78 µs / 282 µs for 20 000 / 50 000 buses.

## Destination demand and cargo routing (feature 013)

Passengers, mail and goods want a specific destination **town** and travel there over the player's lines, changing
line at shared stations; raw and processed cargo (and food) keep feature 010's "any accepting station". Destination
cargo is aggregated in packets, never simulated per passenger. Everything lives in `Talt.Core.Demand` plus a partial of
`StationRegistry`; all balancing is in `Demand/Data/demand.json` (`DemandRules`, validated with file and field names).

- **Destination tables** (`DestinationTables`): one per source and destination cargo. Town buildings (passengers,
  mail): an own-town share (50 %) plus the top 32 other towns within 1 500 tiles weighted
  population^a × 2^24 / distance^k (passengers a = 1, k = 1; mail a = 2, k = 2). Goods: one table per producing industry
  over goods-accepting towns. Shares are parts per million from cumulative floors (they sum exactly); a slice of
  sources is refreshed every day so each table is refreshed monthly. `IDemandWorld` (`GameDemandWorld`) is what they
  read, so tests use hand-made worlds.
- **Supply split** (`StationRegistry.Destinations.cs`): feature 010's `Distribute` hands each group's share to
  `SupplyPart`. Building cargo is gathered per (group, town, cargo) for the day and split once with `Apportion.Split`
  (exact integer apportionment with a carry per table entry: every call hands out exactly the amount, long-run shares
  within one unit, no randomness). Units whose destination has no route from the group never reach the station and
  count as unserved (industry goods stay at the industry: `TakeProduction` returns less). Groups on none of the
  company's lines keep the 010 behaviour (any destination), so the debug service and earlier goldens are unchanged.
- **Destination stock**: buckets keyed by (group key, cargo, next group key) in a dictionary, each a FIFO list in a
  separate packet pool (amount, origin, source town, destination, pickup day, waiting-since day, transfer credit).
  `_waiting` counts both kinds, so the 4 000 cap and ratings are unchanged. Packets waiting 60 days expire (bucket
  heads, daily). Group recomputation moves buckets to the old group's lowest surviving station's group.
- **Link graph** (`ILinkSource`, `LinkCollector`, `RoutingProblem`): mode-agnostic. A source reports its lines (company,
  cargo, ticks per tile of its slowest vehicle, units per round) and their stops (loads / unloads). `RoadVehicleSystem`
  implements it, and so does `TrainSystem` (feature 015, `TrainSystem.Links.cs`), registered with `Router.AddSource`. Nodes are station groups by key; an edge goes
  from each loading stop to the next stop of another group where cargo may leave, with travel ticks from Manhattan
  distance and monthly capacity = units per round × ticks per month / round-trip ticks. Parallel edges merge.
- **Assignment** (`RouteAssignment`, a pure function): per destination town with demand and a serving group, a
  multi-source Dijkstra on the reversed graph keeping the two best labels with distinct serving sources, so own-town
  cargo can be sent from one stop of a town to another. Labels compare as (cost, source), so the result does not depend
  on the priority queue. The search is pruned to the bounding box of the destination's origins and serving groups
  widened by 400 tiles (a route that would need a longer detour is not found: a documented limit) and at 90 days of
  travel. Two passes (method of successive averages): pass 1 loads the estimated monthly flows on its hops, edges over
  capacity get up to 4× dearer, pass 2's choice takes half of the cargo where it differs. Destinations are searched in
  parallel with one `Searcher` per thread; loads are summed and the output sorted, so any thread count gives the same
  `RouteTable` (test). A table is sorted by (group, town) with hop 1, hop 2, share and split carry.
- **Router** (`CargoRouter`): every 4 days, or as soon as lines, vehicles or stations change, it builds the problems on
  the main thread **over four consecutive ticks** (collect → nodes and edges → served towns and flows → seal), then runs
  the assignment on the thread pool (inline when the tick is sequential) and applies it at exactly start + 2 days,
  waiting for the worker if it is late. Waiting packets are then re-routed a slice per tick. Schedule, tables and stage
  are hashed once a job ever started, so games without lines keep their fingerprints.
- **Vehicles**: `Load` / `Unload` take the vehicle's next stop (`nextStationId`, any mode). Loading takes the bucket
  whose next group is the next stop's group. Unloading delivers where the group serves the destination town (only
  that town's buildings, never at the group the cargo started from), keeps cargo whose route continues with the
  vehicle, and leaves the rest to change line. The route is chosen again at every station. Payment is feature 011's,
  once, by the distance from the first pickup; a transfer records a leg credit (quote so far − credits carried) in the
  vehicle's profit only, and the delivering vehicle books payment − credits carried.
- **Client**: station window (waiting by destination with the next stop), vehicle window (on board by destination),
  town window (top destinations, monthly demand, share carried last month, goods sources) and an unserved-demand
  overlay (`DemandOverlay`, key V / HUD button): dotted screen-space lines between the 40 town pairs with the most
  unserved passengers and mail, refreshed once a day.

### Destination demand numbers

BenchmarkDotNet (2026-11-26, AMD Ryzen 7 160, 8 cores / 16 threads; the machine was noisy, see the standard
deviations; `DemandBenchmarks`, `RoadVehicleBenchmarks`): feature 012's reference game (4096 map, 538 towns, 8 422 bus
bays, 7 722 lines, 50 000 buses) run 40 days so routes were applied: 7 889 graph nodes, 15 444 edges. This network has
little real demand (its bays rarely cover town buildings: 13 routed destinations), so a synthetic dense network
measures the assignment: 4 900 groups on a 70 × 70 lattice, 576 towns, every group producing for 33 towns.

| Benchmark | Mean | Allocated | Notes |
|---|---|---|---|
| `Tick` (parallel, 50 000 buses, routing on) | 3.6–4.0 ms | 6.5–7.6 KB | 012's 3.35 ms before; same `Parallel.For` bookkeeping |
| `BuildProblems` (main-thread part, whole) | 3.1 ms | 0 B | spread over four ticks in the game (≈ 0.5–2 ms each) |
| `Solve` (reference game, build + assignment) | 4.4 ms | 10 KB | worker thread |
| `SolveSynthetic` (dense, parallel) | 167 ms | 25 KB | worker; 1.39 M route entries |
| `SolveSyntheticSequential` (dense, one thread) | 487 ms | 0 B | sequential ticks only |
| `TablesDay` (one day of table refreshes, 538 towns) | 0.29–0.54 ms | 0 B | day boundary |

Worst single ticks over four route periods (four runs): ticks with router work 5.9–7.9 ms; ordinary ticks without
router work reached 5.2–20 ms on the same runs, so the spikes are the machine and 012's vehicles, not routing (SC-001's
8 ms is met by the router's own ticks). At ×20 the 2-day apply window is 200 ms of real time, above the dense case's
167 ms, so the main thread does not wait; a denser network than that would make the apply tick wait for the worker.
Steady-state ticks with routing allocate nothing (`RouterDeterminismTests.SteadyStateTicks_WithRouting_AllocateNothing`,
sequential, a whole route period per window). Goldens: map-less, `ci/golden-fingerprints.json`, windows-reference and
the station, finance, road and construction replays are unchanged; `RoadVehicleReplayTests` changed on purpose
(`91E0F1189491671C` → `396343F72649C68E`: passengers now have destinations), and after merging feature 015
`RailReplayTests` (`051623FE7E98467D` → `51B7F8F782F00DFE`: trains carry destination cargo too).
## Railways (feature 015)

Specs in `specs/015-railways/` (spec with five clarifications, plan, research R1–R15, data model, contracts).

- **Track** is tile data in `ConstructionState.Rails` (`Talt.Core.Rails.RailLayer`): a link mask over `Dir8`, type,
  bridge/tunnel long links and passing flags like roads, and a signal byte (kind in bits 0–1, faces in bits 2–3). A train
  heading `h` may leave a tile only by links `h−1`, `h`, `h+1` (45° per tile, clarification Q1), so the mask alone
  describes switches and diamond crossings; `RailGeometry.IsValidShape` refuses 90° kinks except on a sharp corner (see
  below). Track tiles are
  `TileObjectKind.Rail`, depots `RailDepot`, platforms `Station`; a level crossing is a `Road` tile with a straight rail
  pair at right angles to its straight road. The layer is hashed only once rail ever existed (research R15).
- **Construction** reuses feature 006: `TileChange` and `TileSnapshot` carry the rail piece, so `ConstructionState.Commit`
  and undo write it like roads, and `ConstructionCommand.Check` asks `IRailOccupancy` (the train system) whether the plan
  reshapes track a train covers or reserved (a new type or signal is allowed). `RailPlanner` (one per planner) plans the
  track tool's drag as an A* over (tile, heading) states with turns of at most 45°, the road slope rules and joins into
  existing track; bridges, tunnels, removal, conversion (electrify), signals, stations (`buildRailStation`, P × L platform
  tiles) and depots. Commands: `buildRail`, `buildRailBridge`, `buildRailTunnel`, `removeRail`, `convertRail`,
  `setSignal`, `buildRailStation`, `buildRailDepot`, `removeRailDepot`, plus the train commands `buyRailVehicle`,
  `sellRailVehicle`, `startTrain`, `sendTrainToDepot`, `assignTrainLine`, `setTrainCargo`, `setTrainServiceInterval`,
  `cloneTrain`, all in `CommandSerializer`. A drag that only overlaps existing track of the requested type is accepted as
  a free no-op (playtest 2026-12-05: it joins the previous track and changes no tile); track of another type is not
  accepted this way, and the no-op does not replace the undo record of the previous action.
- **Automatic depot access** (playtest review, group D): a depot has one link and the switch rule forbids 90° kinks, so a
  depot beside a through line could not join the tile its entrance points at and stayed unusable. `RailDepotAccess`
  (public, shared by the command and the tool) looks for the depot's access in this order:
  1. the tile in front of the entrance, when it can take the link (a track end, a platform along its axis: the old
     behaviour);
  2. **both directions** (`TryFindWye`): when the front tile is free level land, it becomes a fork that joins the
     company's track diagonally on both sides, so trains reach the depot from either direction of the line. It costs the
     same one track tile as the one-way connector and needs one free tile between the depot and the line;
  3. **one direction** (`TryFind`): a search of at most two new level tiles leaving the depot by its entrance and turning
     at most 45° per step, ending on the nearest plain track or platform along its axis. The cheapest wins, ties go to
     the lower entrance direction (N, E, S, W) and then to the search order. A depot glued to a through line can only
     serve one direction this way: serving both would need a loop of six tiles round the shed.
  `ChooseDirection` ranks a two-way access first, then cost, and the client's depot tool uses it, so the preview and the
  recorded command carry the same direction. `RailPlanner.PlanDepot` joins or builds the connector with the track tool's
  primitives: same tile changes, same cost (track and cleared trees) and one atomic, charged action whose preview shows
  the total. Connectors are level and keep the track tool's slope and diagonal-crossing rules: a depot on a slope still
  needs the player's ramp. Removing the depot takes the fork with it when it would otherwise be a 90° kink (a two-way
  access leaves no leftover); a one-way stub stays as track. Depots remain outside undo (the registry is not tile data,
  as for stations and road depots). No golden scenario, session or save builds a depot through this path, so every
  fingerprint golden is unchanged.
- **Train part poses** (playtest 2026-12-01): `TrainSystem.PartAtPlace` orders the parts from the head. A reversed train
  runs its leading locomotives round: they stay in front facing the way it runs, and the wagons follow in reverse order
  (a train of only locomotives, or with none in front, simply runs backwards). Loading (`TileUnderPart`) uses the same
  order, so the parts drawn over a platform are the ones that load; no golden changed. `TrainPartPose.Slope` is the rise
  per tile along the track, and the client tilts each part by `atan(slope)` through `ModelInstance.Pitch` (36-byte
  instances, `rotate_x` before the yaw in `models.wgsl`; every other model passes 0)). Heights follow the drawn track
  (`TrainSystem.TrackHeight`: a ramp tile rises from its low edge to its high edge), the tilt comes from the track under
  both ends of the part, and the body rests on the higher of its centre's track and the line between its ends.

- **Sharp 90° corners** (playtest 2026-11-30): two close track ends at right angles (one heading south, the other east,
  a tile or two apart) could not be joined with 45° per tile. A *corner* is a tile whose only two links are 90° apart
  (`RailGeometry.IsCorner`); on it, and only on it, `Exits` also allows `h ± 2`, so the link mask still describes
  everything and a corner is never a switch (a third link makes the shape invalid again) nor a signal tile (signals need
  an opposite pair). No tile of an older game or save can be a corner (it was an invalid shape), so trains, routes,
  saves (link masks are already bytes; no new section version) and every golden are unchanged.
  - `rail.json` `sharpCorners`: `allowed` (default true; false is the "realistic" mode where the track tool never makes
    one) and `speedKmh` (40), validated at load.
  - Planner: the search may turn 90° on a free tile or on an existing piece that ends up a plain corner, level on both
    sides (a ramp link would be refused by the shape rule). A corner costs `CornerPenalty` (3 000, three straight tiles),
    also when the drag starts or ends on a track end it bends at a right angle, so gentle curves win where there is room.
    Joins made without a drag (station ends, the depot connectors, a depot fork left by its removal) use
    `IsSmoothShape` and never make a corner the player did not choose.
  - Trains: a step that turns 90° is limited to `speedKmh` (with the curve percentage). Unlike gentle curves, which only
    look one step ahead, every corner in the authority is braked for, with the distance of the current tick taken off
    so the train reaches the corner at the limit; it accelerates again after.
  - Routing: a corner costs one tile of track at the corner speed (`RailRouter`, inverse-speed costs).
  - Client: `RailMesher` draws a corner as a quarter circle tangent to both links (six chords), and
    `TrainSystem.PointAt` puts train parts on the same arc, so they follow the rails instead of the centre lines.
- **Data**: `Rails/Data/rail.json` (`RailRules`): track types with speed, cost and maintenance, signals, bridges, tunnels,
  depot, station limits, physics, stop timing, routing budgets and the rolling stock (four locomotives incl. a railcar,
  five wagon categories). `stations.json` has the `rail-platform` piece; its rule fingerprint and finance maintenance
  are left out of the station and finance rule fingerprints (games without rail keep their goldens).
- **Stations**: rail platforms are pieces of feature 010 stations (`StationKind.Rail`, names "town + place + Station"),
  with catchment, acceptance, ratings and warehouse groups like road stations, so feature 013's destination routing sees
  one station abstraction for every mode. Trains used the shared `LineRegistry` of feature 012; since feature 023 each train has its own destination list.
- **Safety** (research R4): every track tile has at most one owner train (`TrainSystem.OwnerOfTile`): the train whose
  body covers it or that reserved it. A train's track is a ring deque of steps (from tile, direction, length) from its tail
  to the end of its authority; it moves only on owned steps, so collisions are impossible by construction
  (`CheckInvariants`, run every tick by the tests and `--check-overlaps`).
- **Signals and blocks** (research R5): a signal facing travel `d` sits on its tile's edge towards `d`; `RailBlocks`
  flood-fills components cut at signal edges (derived, rebuilt when the layer's version changes). Passing a signal (or
  extending from a stop or depot) reserves the route up to the next signal facing the travel direction, the stop or 96
  steps: a block signal also needs the entered block to hold no other train; path signals only need the tiles; one-way
  path signals are never passed against their face. Requests are served in ascending train id.
- **Tick** (research R7), after road vehicles: (1) parallel move over batches of 256 trains: speed from power,
  tractive effort, mass, slope (ramps), rolling resistance, track, curve and corner limits and braking to the end of the
  authority (integer physics, `Approach` uses an exact double square root); each train writes only its speed and head;
  (2) sequential by id: release tail tiles, reserve, arrive, load per wagon, pull forward on short through platforms
  (clarification Q5), depots, routing, stuck notices. Parallel and sequential ticks are identical (test).
- **Routing** (`RailRouter`, research R8, R9): A* over (tile, heading) with an admissible octile heuristic, costs inverse
  to the track speed and a penalty for tiles other trains own, so at a path signal a train takes a free platform or loop
  track. A station goal is the far end of a platform entered along it, so the search runs along the platform and counts
  trains standing there. A halted train may also plan from its tail, reversed (termini, dead ends).
- **Client**: `RoadRenderer` takes an `ITileLayerSource`; `RailMesher` draws ballast, sleepers, rails, ramps, bridge decks
  one step above the ends with an approach ramp on each end tile, and pillars, tunnel mouths, wire posts and signals
  (heads coloured by kind) on the road renderer's blocks and areas.
  A ramp tile also gets an earth fill: one vertical wedge on each side of the bed from the ground at the low edge up to
  the bed at the high edge, so the raised rail does not float over the flat tile it starts on (playtest review, group D;
  `RoadMesher` already closed its ramps the same way). Trains are model instances (`train:<model id>` from
  `tools/Talt.ModelGen/Trains.cs`), interpolated between ticks. The rail column of the toolbar holds the rail tools
  (track, bridge, tunnel, electrify, signal, station and depot; the clear tool demolishes them) and their options
  (track type, signal kind).
  The rail station opens its own window (its data-driven type, platforms, platform length and orientation, all clamped to
  `rail.json`; the rotate-placement key turns it) and its preview is planned again on every change. Windows also cover
  trains, rail depots (the consist editor: new train from a locomotive, add wagons one or five at a time, remove parts)
  and the train list.
- **Path options** (playtest 2026-11-30): the track, road and motorway tools open `PathToolWindow` (same placement and
  coupling as the rail station window: open exactly while such a tool is active, closing it puts the tool away). It
  offers automatic routing or a fixed direction (north–south, east–west and both diagonals, for roads too since road
  links are `Dir8`) and a free 90° turns toggle; `Shift+P` cycles the direction, `Shift+L` toggles the turns (actions
  `pathDirection`, `pathFreeTurns`). The state is `PathToolOptions` (client, not simulation); `ToolController.Shape`
  snaps a fixed drag's end onto its line (`PathOptions.Snap`, nearest tile, kept on the map) for both preview and
  release. `buildRail` and `buildRoad` carry `PathOptions` as optional JSON fields (`direction`, `freeTurns`) written
  only when not default, so recorded sessions and their goldens are unchanged. In the planners a fixed direction allows
  only that step, so the plan is one straight run or is refused (the rail planner names the first obstacle in a fixed
  run, and a free path that finds no route walks the straight line between the ends and names what blocks it, as the
  road planner does; a river becomes its own reason); free turns make a 90° turn cost a 45° one and a diagonal a little more
  than two grid steps, with a plain grid-distance heuristic, so the route is an L instead of a diagonal or staircase.
  The window warns that corners slow trains to `sharpCorners.speedKmh` (or that the rules turned corners off); road
  vehicles already slow on 90° turns (`vehicles.json` `curveSpeedPercent`), so roads needed no new limit. The motorway
  only snaps (its command is already a straight line).
- **Debug**: `--seed-trains <n>` (client and headless) lays clockwise racetrack loops (`TrainSeeder`) with two stations,
  one-way path signals, a depot and up to eight trains each. The commands are previewed one by one on the unbuilt map,
  which only holds on level land: on slopes a corner diagonal could meet a straight ending on a ramp (refused once the
  straight was built) and track could be routed round a slope, leaving the loop open and its trains stuck in the depot
  with no route. So loop corners are searched in row order every two tiles, a footprint with water, objects, industries
  or more than five height steps is skipped, and a sloping one is levelled first (a `terraform` level command), with
  each loop's levelled area kept a tile clear of the others. On level land the loops still form the old lattice. It
  cannot be combined with `--seed-vehicles` (both predict station and line ids from the same unbuilt state); the client
  and headless arguments refuse it. `RailReplayTests`' golden changed on purpose with this (`51B7F8F782F00DFE` →
  `A71D30A0AD70B669`): its seed-41 map had one open loop with eight trains stuck.

Known limits of version 1: signal heads show their kind, not their red/green state; trains reverse only when halted;
blocks are rebuilt in full after a track or signal change (a few milliseconds on a 4096 map, once per action); a train
standing with no route keeps its track until a route appears.

### Rail numbers

BenchmarkDotNet (2026-11-26, AMD Ryzen 7 160, 8 cores / 16 threads; `TrainBenchmarks`, `RailRouteBenchmarks`): a flat
4096 × 4096 map with `TrainSeeder` loops (two stations, one-way path signals every five tiles, a locomotive and two coaches
per train, eight trains per loop), run 2 400 ticks first; each invocation is one full `GameSimulation.Tick`.

| Benchmark | Trains | Mean | Allocated | Budget |
|---|---|---|---|---|
| `Tick` (parallel) | 1 000 | 0.19 ms | 2.1 KB | — |
| `Tick` (parallel) | 5 000 | **1.57 ms** | 4.2 KB | within the 4 ms tick budget (SC-001) |
| `TickSequential` | 1 000 / 5 000 | 0.24 / 1.86 ms | 0 B | — |
| `Route1000` (A*, double-track ladder 1 000 tiles, crossovers every 50) | — | **0.10 ms** | 0 B | ≤ 2 ms (SC-005) |

The parallel tick's allocation is `Parallel.For` bookkeeping; the sequential tick allocates nothing
(`TrainSeederTests.TheTrainTickAllocatesNothingInSteadyState`). Headless on the generated map
`T2-1024x1024-s7-r50-h28-w25-l7` with 400 seeded trains: 0.73 ms per tick and no invariant failure over 8 000 ticks.
Goldens: all earlier ones unchanged (map-less, windows-reference and every map golden).

Automatic depot access (playtest review, 2026-11-29; `RailDepotBenchmarks`, short job, same machine, a depot glued to a
1 001-tile line on a flat 2048² map, i.e. the worst case with no room for the two-way fork): choosing the entrance (four
fork checks plus the connector searches) **0.95 µs** and planning the depot with its connector **0.48 µs**, both **0 B**
allocated — far inside SC-001's 1 ms construction preview budget. The mesher adds two triangles per ramp tile; no
rendering number moves measurably.

Sharp corners (playtest 2026-11-30; `TrainBenchmarks`, same machine and job): the move phase now scans the owned steps
for corners to brake for. 1 000 / 5 000 trains: `Tick` 0.20 / 1.65 ms, `TickSequential` 0.28 / 1.94 ms, the same
allocations (Parallel.For bookkeeping only, 0 B sequential) — within run-to-run noise of the numbers above. Goldens:
all unchanged (no golden builds a corner); the current save fixture was regenerated because `rail.json` changed (its
data hash), with the same fingerprints.

## Determinism

The same settings and the same commands produce the same state at every tick, on every platform.

- **No floating point in simulation state** (`FixedMath`): distances in units (1 tile = 65 536),
  speeds in units per tick, accelerations in units per tick². A reflection test fails if a `float`,
  `double` or vector field appears in simulation types. Floats are allowed only for rendering and
  for one-off conversion of constants.
- **Randomness:** `DeterministicRandom` (xoshiro256**, seeded with SplitMix64). Systems use forked
  streams; the UI never uses the simulation's generator.
- **Commands:** player actions are `ISimulationCommand` records applied at the start of the next
  tick (or at once while paused, feature 006). Commands: `AddVehicleCommand`, `RemoveVehicleCommand`,
  `TerraformCommand`, `ClearAreaCommand`, `UndoConstructionCommand`, and the road commands of feature 007
  (`buildRoad`, `buildBridge`, `buildTunnel`, `removeRoad`, `setOneWay`, `buildMotorway`,
  `buildMotorwayConnector`).
- **Fingerprint:** `GameSimulation.ComputeFingerprint()` hashes the whole state with XxHash3. An
  industry fleet with no industries contributes nothing, so a map-less game keeps the fingerprints it
  had before feature 009; a populated fleet hashes its arrays, random stream and content fingerprint.
  Construction state exists only when the scenario has map settings, and is hashed after the industries.
- **Recorded sessions:** `SessionRecorder` writes settings + commands + checkpoints as JSON
  (`.talt-session.json`); `SessionReplayer` replays them and reports the first diverging tick. Sessions
  with map settings write a `"map"` text; replay regenerates the map and its industries.
- **Golden fingerprints:** `GoldenFingerprintTests` pins the fingerprints of a fixed scenario,
  generated on Windows x64. Linux and macOS must produce exactly the same values. Regenerate only
  when simulation rules change on purpose and say so in the commit message.

## Construction and terraforming (feature 006)

Design: `specs/006-construction-framework/` (research R1–R14, data model, contracts).

- **The simulation owns the map.** `ScenarioSettings.Map` (optional `MapSettings`) gives a game a map;
  `GameSimulation.Create(settings, map)` takes the map the client generated (with progress) or generates
  it (headless replay). `GameSimulation.Construction` (`ConstructionState`) holds the map's tile data,
  a dense object/owner layer (`TileObjects`: kind byte + `TileOwner` ushort per tile; road
  pieces are `Road` objects owned by a company or a town, feature 007), the road layer, the companies (only the player's for now, balance in whole
  US dollars; the full account arrives with feature 011) and the one-level `UndoRecord`. It is hashed into the fingerprint only when a map exists,
  so map-less scenarios (CI goldens, benchmarks) kept their fingerprints. Recorded sessions carry the map
  as its shareable text (`settings.map`, format version unchanged).
- **One planner for preview and command.** `ConstructionPlanner` fills a reusable `ConstructionPlan`
  (changed tiles with before/after, problem tiles with reason codes, total cost). `ConstructionCommand`
  (base of `TerraformCommand`, `ClearAreaCommand`) validates by planning and then `Check` (reason, money);
  `Apply` commits the plan validated in the same tick. The client's `ToolController` plans with its own
  planner and the same `Check`, so the preview's cost and reason always match what applying does. New
  building features subclass `ConstructionCommand` and add a `ConstructionTool`.
- **Terraform rules.** Raise/lower move every area tile one step; level fixes the area at the start
  tile's height. A monotone cascade (raise only raises, lower only lowers; level alternates raise and
  lower passes, then verifies) keeps neighbouring land tiles within one voxel wherever a tile changed;
  untouched cliffs stay. Water tiles never change; land may not end below neighbouring water; tiles under
  any object block (own objects: demolish first; others': owned by someone else); heights 1–`maxHeight`.
  Trees on changed tiles are removed and paid; Rock becomes Grass where dug; Cliff/Buildable flags are
  recomputed around the changes. Terraform actions are all-or-nothing; the clear tool removes trees and
  the company's objects and leaves others' objects standing (shown orange).
- **Demolition.** `ClearAreaCommand` takes away every kind of the company's construction with the planner
  of its own removal (playtest 2026-11-29): station pieces and warehouses, terminals (canals, locks, docks,
  airports), road and rail depots first; then the track of the area in one `RailPlanner` plan and the roads
  in one `RoadPlanner` plan (both take a `TileSet`, so links, signals, bridge and tunnel ends stay
  consistent across the sweep); then trees, town buildings and the other objects. Sub-plans are merged with
  `ConstructionPlanner.MergeRemoval` (their problems become non-blocking) and `Committed` keeps the registries
  that live outside the tiles (station pieces, depots, terminals) in step, clearing the undo record when it
  had to. Each sub-plan starts from the game's state, so the merge drops what would bring back a piece or a link
  demolished by an earlier one. A drive-through stop is not tile data (its tile stays a road, often a town's), so
  its change carries `TileChange.StopRemoved`: clearing just that tile takes the stop and leaves the road, a larger
  area takes both. A bay goes with the road it opens onto, and on a level crossing only the track goes. The
  dedicated removal commands stay in the simulation for recorded sessions but are no longer
  tools of the toolbar.
- **Costs and limits** come from `construction.json` (starting balance 500 000, 250 per tile per step,
  40 per tree, demolish costs by object kind, undo window 200 ticks, max height 120, 16 384 tiles per
  action), validated at load with the field's name in the error.
- **Undo** stores every touched tile's before/after values; undo is valid within the window if every
  tile still equals its after-values, restores exactly and refunds. Any later action replaces the record.
- **While paused** `GameSession` calls `GameSimulation.ProcessPendingCommands()`: commands apply at once
  without advancing time; they are recorded at the current tick and replay identically.
- **Drawing.** `TerrainSync` drains the changed tiles after commands, rewrites their voxel columns with
  `WorldBuilder.RebuildColumn` (creating the chunk above when needed), refreshes the heightmap and
  notifies the renderer. `BoxRenderer` draws instanced boxes: trees (`TreeInstances` gathers up to
  48 000 trees within 160 tiles of the camera target, rebuilt every 16 tiles of movement, a 15 % zoom
  change or a scenery change, thinned uniformly by a per-tile hash when the camera is far away) and the
  translucent ghost preview (`PreviewBoxes`: green, red where blocked, orange where skipped; station
  catchments get a dark outline, see "Play-test review" below). A label next to the cursor shows the
  cost in the display currency and the reason.
- **Picking fix.** The terrain ray cast was limited to the first 32 voxels of height, so hills above
  could not be picked; it now covers the world's highest chunk.

### Construction numbers

BenchmarkDotNet short job, AMD Ryzen 7 160, 2026-11-23 (`ConstructionBenchmarks`, hilly 1024² map,
a 25 × 20 drag = 500 tiles, planning as the preview does on every new cursor tile):

| Benchmark | Time | Allocated |
|---|---|---|
| Level preview (with cascade around the area) | 0.081 ms | 0 B |
| Raise preview | 0.029 ms | 0 B |
| Clear preview | 0.001 ms | 0 B |

SC-001's budget (a 500-tile preview under 1 ms) holds with a factor of about 12; a unit test checks
1 000 repeated previews through `ToolController` allocate nothing (SC-007).

**Hand test (developer, Windows, 2026-11-23,** `--map 1024 --seed 11 --roughness 80 --max-height 64 --stats`):
raise, lower, level, clear, cancel, undo and building while paused all work. From the log: 17 edits on
screen after 23–33 ms (average 31 ms; SC-005 asks < 100 ms), 0 B allocated per frame and 60 FPS in every
one-second sample while building. Found and fixed, each with a regression test: after cancelling, the
preview marks (on roads) stayed on screen, because the controller did not report a preview that
disappeared; and the player asked to see the whole dragged area, so tiles of the rectangle that do not
change are now drawn in a neutral colour; on the retest, the "Not possible: …" notifications were hard to
read straight over bright terrain, so notifications now sit on a panel. Open: about 3 s at 6 FPS shortly after the game started, before
any tool was used, with every render phase under 2 ms (the time went outside the measured phases, as in
feature 003's long frames caused by other processes); not seen again in the session.

Meshing after the concurrent chunk dictionary (`ChunkMeshingBenchmarks`, short job, same day): greedy
full detail 0.62–0.65 ms per chunk, region LOD 1/2/3 0.23/0.11/0.10 ms — the feature 003 numbers
(0.62/0.22/0.12/0.10 ms). To keep it so, `GreedyMesher` now looks the 26 neighbour chunks up once per
chunk instead of once per border voxel (output unchanged; the greedy-vs-naive tests cover it). A same-session
"before" run could not be made: BenchmarkDotNet again failed to build from a temporary worktree.

## Headless runner

`tools/Talt.Headless` references only `Talt.Core`:

```
dotnet run -c Release --project tools/Talt.Headless -- run --map 4096 --vehicles 50000 --ticks 10000
dotnet run -c Release --project tools/Talt.Headless -- run --ticks 10000 --record session.json
dotnet run -c Release --project tools/Talt.Headless -- run --ticks 4000 --map-text T2-512x512-s7-r50-h28-w25-l7
dotnet run -c Release --project tools/Talt.Headless -- replay session.json --checkpoint-every 1000
```

`--map-text` generates the map and places its industries before ticking; without it a run has no
industries (and keeps the pre-009 fingerprints). The summary includes `industries: <count>`.

It prints stable `key: value` lines (`date`, `fingerprint`, `avg-tick-ms`, ...). Exit codes: 0 success,
1 determinism failure, 2 invalid arguments or file, 3 unexpected error.

## Vehicle simulation

Since feature 012 this prototype fleet runs only in map-less scenarios (benchmarks, the CI goldens); the player's
vehicles are the road vehicles above.

`VehicleFleet` simulates vehicles running on **lines**. A line is a closed loop of edges with two
stops: the start of the route and the start of the way back. Vehicles accelerate, cruise, brake so
they stop exactly at the next stop (the remaining distance to each stop is precomputed per line
edge), wait three seconds and continue.

Design choices for performance:

- **Structure of arrays:** one integer array per field (id, line, route index, distance, speed,
  max speed, dwell ticks) instead of one object per vehicle. Vehicles have stable ids; removal moves
  the last vehicle into the free slot.
- **No allocations per tick:** verified by a unit test and by the benchmark's memory diagnoser
  (only `Parallel.For` itself allocates a few kilobytes per tick, independent of vehicle count).
- **Parallel batches:** vehicles are updated in batches of 4096 with `Parallel.For`. Parallel and
  sequential ticks give identical results (unit test).

**Not modeled yet:** vehicles do not interact. They overlap on roads, ignore each other at
junctions and there are no signals or blocks. Interactions are the next big step and the main
threat to parallelism, because neighbouring vehicles depend on each other.

`SyntheticTraffic` creates random lines between junctions and spreads vehicles evenly along them.
Pairs are drawn in batches no larger than the number of lines still missing, so no batch draws a pair
the sequential loop would not have drawn and the random state afterwards is the same. The routes of
a batch are searched in parallel (one `PathFinder` per worker, each route written to its own slot)
and accepted in attempt order, so the fleet is identical with `parallel: false` (unit test).

## Benchmarks

`benchmarks/Talt.Benchmarks` uses BenchmarkDotNet on a 4096 × 4096 tile network
(257 × 257 junctions, one every 16 tiles, ~220 000 one-way edges, 2 000 lines).

```
dotnet run -c Release --project benchmarks/Talt.Benchmarks -- --filter * --job short
```

Results on the development machine (AMD Ryzen 7 160, 8 cores / 16 threads), feature 001:

| Benchmark (short job) | Sequential | Parallel | Before 001 (parallel) |
|---|---|---|---|
| Full `GameSimulation.Tick`, 10 000 vehicles | 0.16 ms | 0.09 ms | — |
| Full `GameSimulation.Tick`, 50 000 vehicles (reference load) | 0.96 ms | 0.19 ms | — |
| Full `GameSimulation.Tick`, 100 000 vehicles | 2.8 ms | 0.33 ms | 0.35 ms (vehicles only) |
| Full `GameSimulation.Tick`, 1 000 000 vehicles | 23 ms | 5.5 ms | 6.0 ms (vehicles only) |
| A* across the whole map (random pairs) | 1.27 ms per search | — | — |

Scenario setup speed-up (same machine, 2026-11-22). `ScenarioSetupBenchmarks` builds
the reference network and its 5 000 lines (10 000 A* routes) and 50 000 vehicles:

| Measurement | Before | After |
|---|---|---|
| `PathFinderBenchmarks` A* across the whole map (in-process job) | 2.49 ms per search | 1.68 ms per search |
| `ScenarioSetupBenchmarks.CreateSyntheticTraffic`, sequential | — | 22.6 s |
| `ScenarioSetupBenchmarks.CreateSyntheticTraffic`, parallel | — | 2.0 s (92 MB allocated) |
| `ScenarioSetupBenchmarks.GenerateNetwork` | — | 52 ms |
| Headless reference run, `setup-ms` | 38.6 s and 56.7 s (two runs) | 2.4–2.7 s |

Fingerprints are unchanged (`C0C656C5AB2D3302`, `C9F573FD7DE5CBE3`; `ci/check-fingerprints.ps1`
passes, replay included). Timings on this laptop vary a lot between runs (the same A* benchmark gave
1.27 ms in feature 001), so compare only numbers measured in the same session. Before and after the
change were measured back to back. The "before" setup benchmark could not run: BenchmarkDotNet
failed to build its boilerplate from a temporary folder, so the headless `setup-ms` is the "before"
reference.

No regression against the previous float prototype (constitution II): the integer simulation is as
fast or faster. The full tick allocates only what `Parallel.For` itself needs (~2–5 KB per tick,
independent of vehicle count).

**Headless reference run:** `Talt.Headless run --map 4096 --vehicles 50000 --ticks 10000` simulates
10 000 ticks in 2.7 s (0.27 ms per tick) with identical fingerprints in parallel and sequential mode.
Scenario setup takes ~2.5 s (it took 26–57 s before the synthetic lines' 10 000 A* routes were
searched in parallel with a faster A*); real games will build lines from player actions, and cached
hierarchical pathfinding (feature 007) will cut this further. Total run time stays under the 60 s target (SC-008).

### Industry economy (feature 009)

`IndustryBenchmarks` (short job, 2026-11-23) generates a 4096 × 4096 map once and places industries on
all its sites (about 1 000), then measures the economy:

| Benchmark | Mean | Allocated | Budget |
|---|---|---|---|
| `AdvanceDay` for every industry | 20.3 µs | 0 B | < 1 ms |
| `AdvanceMonth` for every industry | 51.7 µs | 0 B | < 5 ms |
| `PlaceOnMap` (initial placement) | 424 µs | 1.4 MB once | informational |

After the town–industry rule (2026-11-24, same machine and job): `AdvanceDay` 26.4 µs, `AdvanceMonth`
56.9 µs (both 0 B, within noise), `PlaceOnMap` 1.32 ms (1.5 MB once; the nearest-town search is
industry sites × town sites, about 1 000 × 700 on a 4096 map). `MapGenerationBenchmarks.Generate`:
7.2 ms / 100 ms / 408 ms / 2.1 s for 256 / 1024 / 2048 / 4096, unchanged within noise.

The full simulation tick budget is unaffected: industries only work on day and month boundaries.

### Entity storage decision (research R5)

The same vehicle tick was implemented on the Arch ECS (`ArchComparisonBenchmarks`, single-threaded,
default statistical job):

| Vehicles | Own storage | Arch ECS |
|---|---|---|
| 100 000 | 2.49 ms ± 0.31 | 2.05 ms ± 0.17 |
| 1 000 000 | 19.2 ms ± 2.2 | 18.4 ms ± 2.3 |

- The first comparison (seven separate arrays) showed Arch ~25 % faster. The cause was data layout:
  Arch keeps a vehicle's fields together. Packing the hot fields into one `VehicleState` struct
  closed most of the gap (the reference tick at 50 000 vehicles went from 0.26 to 0.19 ms).
- With 1 000 000 vehicles both are equal within noise; with 100 000 Arch is still ~16 % faster
  single-threaded.
- **Decision: keep our own storage** (flat arrays + packed hot structs) for now, because the game runs
  the tick in parallel (5× faster than sequential, measured, deterministic and allocation-free),
  Arch's parallel queries need its job scheduler and were not measured, and the single-threaded gap
  does not justify a new dependency in `Talt.Core`. **Pattern for later features:** one dense array
  of packed hot-state structs per system, plus separate arrays for cold data.
- Re-evaluate with a parallel Arch benchmark when vehicle interactions arrive (feature 012).

## Rendering

- **Silk.NET** creates the window (GLFW) and provides the WebGPU bindings.
- **WebGPU** through wgpu-native, which uses Vulkan, Metal or DirectX 12 depending on the platform.
  On the development machine (Windows, AMD) it runs on Vulkan.
- `WebGpuRenderer` owns the device, the pipelines, the uniform buffer (camera, sun, ambient light, fog,
  shadow cascades, material palette) and runs the frame; feature 018 changed the frame (see
  "Visual quality" below).
- `voxel.wgsl`: unpacks `PackedVertex`, adds the region origin (per-instance attribute), applies
  palette colour × per-voxel variation × interpolated AO, the shared lighting of `lighting.wgsl`, and
  the animated water of feature 018.
- **GPU failures.** WebGPU's uncaptured-error callback, the device-lost callback and failed surface
  acquisitions feed `GpuFaultMonitor` (thread-safe: the callbacks may run on driver threads; the native
  user data is a never-freed `GCHandle` to it). Out-of-memory and device-lost acquisitions report at
  once; other acquisition failures only after `SurfaceFailureLimit` frames in a row, since a few are
  normal while resizing. After each frame `GameWindow` opens one warning window per failure kind and
  run (texts `gpu.failed.*`, with the native message shortened as details) and logs it to stderr. A
  device lost on exit (`Destroyed`) is ignored. Failures the driver does not report (a frame that
  comes out blank without an error) cannot be detected this way.
- **Blank world after a resize** (diagnosed 2026-12-05 on a T1000). On wgpu-native 2.23 + NVIDIA
  528.24 (Vulkan), resizing the window could leave the 3D world invisible: only the interface and the
  clear colour (the tone-mapped sky) were drawn, the statistics still reported every draw and triangle,
  and nothing reached the error callback. Reading the main pass depth target back proved the cause:
  the depth buffer held 0 everywhere (a good frame: 0.9766–1.0), so `DepthCompare.Less` rejected every
  world fragment and only the clear survived; switching the pipelines to `Always` made the world
  reappear. Not the cause: attachment size mismatch (surface, depth and MSAA all matched), frames in
  flight or an idle GPU (draining the queue first did not help), the default view descriptor, or
  `wgpuTextureDestroy` of the old targets. The depth/colour pair created **right after
  `wgpuSurfaceConfigure`** can be unusable; creating it a second time is reliable. `Resize` now only
  records the size and `Draw` applies it once per frame (`ApplyPendingResize`, so a window drag does
  not reconfigure per event), and `RecreateTargets` performs the deliberate double creation when the
  size or anti-aliasing changes at runtime. Remove that workaround once wgpu-native is updated; the
  renderer still cannot detect a silent blank frame (`GpuFaultMonitor` has nothing to report).

### Visual quality (feature 018)

Specs in `specs/018-visual-quality/` (research R1–R13). Nothing here touches the simulation: goldens
and recorded sessions are unchanged.

- **Frame.** (1) CPU: terrain regions, roads and town areas are culled; the frame's `ModelBatch` is
  filled (vehicles, town buildings, industries, trees, bushes and rocks), culled, levelled and sorted;
  the shadow cascades are fitted. (2) One depth-only pass per cascade into a `Depth32Float` array
  texture: terrain (regions chosen against the cascade's light volume, so off-screen hills shade the
  screen), roads, town boxes, placeholders and models (not in the third cascade, where their shadows are
  a few texels). (3) The world pass into a 4× multisampled target when anti-aliasing is on, resolved into
  the surface. (4) The interface, unchanged.
- **Bind groups and pipelines.** Group 0: `Uniforms` (camera or cascade matrix; the shadow pass reuses
  every vertex shader unchanged with a per-cascade buffer). Group 1 (`FrameResources`, fragment only):
  shadow map array with a comparison sampler, water texture with a linear sampler, model palettes. The
  world layout has groups 0 and 1, the shadow layout group 0 only. Each renderer keeps a `WorldPipeline`
  (pipelines per MSAA sample count, created on first use, plus a depth-only shadow variant with
  slope-scaled bias) built from a managed `PipelineSpec`; renderers receive a `WorldPassContext`.
- **Lighting** (`lighting.wgsl`, inserted by the `// #include` line that `WebGpuShaders.ExpandIncludes`
  expands): sun colour × shadow, sky/ground hemispheric ambient × AO strength, fog, then Narkowicz's
  ACES fit with exposure; the sRGB surface encodes gamma. The clear colour is the tone-mapped sky
  (`Lighting.ToneMap`). The default sun shines over the default camera's left shoulder, so the two
  visible walls differ and shadows fall where they show.
- **Shadows** (`ShadowCascades`, `ShadowRenderer`): 1–3 cascades by preset, practical splits
  (λ = 0.75) up to the shadow distance (capped by the fog), orthographic light projection around each
  slice's bounding sphere, centre snapped to whole texels (no shimmering), 1/4/9 hardware-filtered taps,
  normal-offset lookups, fade over the last tenth.
- **Water**: water top faces get two scrolling value-noise normals (real-time clock, also when paused),
  Fresnel towards the sky, a sun highlight and a colour from depth; at the shore the shallow edge takes
  the wet colour of the nearest land tile and a thin, faint foam line breaks a little further out. Data
  from `WaterTexture` (RGBA8, per tile up to 4096 per side: distance to land by a two-pass chamfer
  transform that also carries the nearest land tile's material, water depth; rebuilt around terraformed
  tiles).
- **Voxel models.** `Talt.Core.Meshing.Models`: `VoxReader`/`VoxWriter` (MagicaVoxel `.vox`, written
  from the format description, contracts/vox-format.md; Z-up file axes become Y-up), `ModelMesher`
  (greedy quads merged by colour and corner AO, ground below the model darkens wall feet, levels 0–3 at
  1, 2, 4 and 8 voxels per cell). Client: `ModelLibrary` reads `Rendering/Data/models.json` and the
  embedded `models/*.vox`, builds one vertex array (12-byte `ModelVertex`: half-voxel position relative
  to the base centre, face, AO, palette index and row) and a palette texture whose alpha marks paint
  (instance colour) and glow (lit windows at night). `ModelBatch` culls (frustum enlarged by each
  object's shadow reach, fog), picks the level by distance (`modelDetail` distances) and counting-sorts
  instances into (variant, level) buckets; `ModelRenderer` draws each bucket with one indexed instanced
  call (base vertex = level start, first instance = bucket start); shadows use one level coarser. 8 model
  voxels per tile.
- **Model keys** (contracts/model-pipeline.md): `vehicle` (variant by vehicle id, paint = vehicle
  colour), `town-building:<id>` (variant by building id, half or quarter turns), `industry:<id>`,
  `tree:broadleaf|conifer|birch`, `bush`, `rock`; keys without an entry keep their box placeholders.
  **Stations and depots (feature 010)** get models by adding `.vox` files and `station:<id>` /
  `depot:<id>` entries, then calling `ModelBatch.Add(entry.Variant(id), position, yaw, tint, variation)`
  from their instance source; no renderer, shader or pipeline change. The first 57 models (vehicles,
  14 building types × 2, 11 industries, trees, bushes, rocks) are original and generated by
  `tools/Talt.ModelGen` (deterministic; regenerate after data changes; editable in MagicaVoxel).
- **Decoration** (`DecorScatter`): at most one bush or rock per free tile from a hash of tile and map
  seed (never on water, beaches, roads, buildings, industries or under trees), ring-gathered around the
  camera, density by preset; presentation only.
- **Day/night** (`TimeOfDay`, off by default): 12 real minutes per cycle, advances only while the game
  runs, keyframed sun/ambient/sky/exposure, the moon at night, windows glow by night factor.
- **Settings** (`GraphicsSettings`, saved as `graphics` in the player settings, version 4): preset
  Low/Medium/High/Custom plus shadows, shadow quality, anti-aliasing, water effects, scenery density,
  model detail, ambient occlusion and day/night; numbers in `Rendering/Data/graphics-presets.json`.
  `--graphics <preset>` for one run, `--measure-effects [s]` for the A/B cost table, `--day-night`,
  `--time-of-day <0-1>`, `--camera x,z`.

### Visual quality numbers (feature 018, Windows, AMD Radeon integrated GPU, Vulkan, 1600 × 900)

Measured with `--measure-effects 3` (vertical sync off, camera still, 3 000 synthetic vehicles; each
configuration turns one effect off from the full preset; "cost" = full preset minus that row, or the
row minus full preset for "day/night on"). Run-to-run noise is about ±0.5 ms.

| Scenario | Full preset avg / p99 (ms) | FPS |
|---|---|---|
| High, 2048 map, camera distance 40 (town) | 7.97 / 9.52 | 126 |
| High, 2048 map, camera distance 350 (default) | 13.93 / 15.24 | 72 |
| High, 2048 map, camera distance 1200 | 10.96 / 12.63 | 91 |
| Medium, 4096 map, camera distance 60 | 6.39 / 7.50 | 156 |
| Medium, 4096 map, camera distance 350 (default) | 14.16 / 15.41 | 71 |
| Medium, 4096 map, camera distance 3000 | 13.38 / 15.04 | 75 |

Both budgets hold at every zoom measured (SC-001, SC-002): High keeps 60 FPS on 2048, Medium on 4096.

Effect costs, Medium on a 4096 map at the default camera distance (350):

| Effect | Cost (ms) |
|---|---|
| Shadows (2 cascades × 2048, 4 taps) | 4.42 |
| Anti-aliasing (MSAA 4×) | 6.52 |
| Water effects | 0.86 |
| Bushes and rocks | 1.43 |
| Ambient occlusion | 0.86 (noise level) |
| Model detail medium vs low | 0.86 |
| All models (vs not drawn) | 8.36 |
| Day/night on | ≈ 0 (−1.02, noise) |

Effect costs, High on a 2048 map at camera distance 70 (town view, before the level-3 and cascade
changes; shadows 3 × 2048 9 taps 5.92, MSAA 2.23, water 0.32, decoration 0.63, AO 0.09, model detail
1.79, models 4.14, day/night 0.62). At the default distance the first High version took 19.6 ms; adding
model level 3 (one cell per tile) and coarser shadow levels brought it to 15.2 ms, and skipping models in
the third cascade and a 420-tile shadow distance to 13.9 ms.

CPU (BenchmarkDotNet, `ModelBenchmarks`, short job): loading and meshing all 57 models 27.5 ms (20 MB
allocated once at start; the client logs about 80 ms including file reads, SC-005 < 1 s); batching
60 000 instances 1.35 ms, 0 B allocated; scattering decoration around the camera on a 1024 map
0.32 ms, 0 B. In game the model batch takes about 2.4 ms per frame at the default zoom on a 2048 map
(26 000 instances); the frame still allocates 0 B.

### Play-test review: distant forests, visual options and catchments

Play-test fixes that touch presentation only: no simulation state, save data or fingerprint changes.

- **Forest floor.** Trees are scenery, not voxels, so far away only the 160-tile ring of tree models
  showed and forests read as one dense patch next to bare areas. The top voxel of a grass tile with a
  tree now uses `VoxelMaterial.ForestFloor` (a dark green, in `MaterialPalette`), so the whole forest
  is tinted at every distance: the terrain LOD's most-frequent-material vote keeps the forest dark
  further out, and the material is just another palette entry. `WorldBuilder` sets it from the map's
  scenery in both the initial build and `RebuildColumn`; `TerrainSync` rebuilds a column when a tree
  is removed from a tile whose floor still shows it. This changes no simulation data, so goldens and
  save files are untouched.
- **Uniform thinning.** `TreeInstances` used to fill up ring by ring and drop the outermost rings at
  the 48 000 cap, which left a dense disc around the target. It now keeps a tile with a stable hash of
  the tile and map seed when the camera is farther than 300 tiles: the keep ratio is
  (300 / distance)², at least 1.2 %. Trees stay evenly spread over the whole forest instead of one
  patch, and their count falls as the camera pulls back: on the 1024² test map at maximum zoom the
  tree instances drop from about 30 000 to about 600 (the forest colour then comes from the floor,
  and the thinned trees still give it texture). A zoom change of 15 % or a 16-tile move rebuilds the
  set; nothing allocates.
- **Visual options.** An eye button next to "Map layers" opens a section (same top-right panel) with
  three rows: trees, buildings and industries, bushes and rocks. Each cycles normal → see-through →
  hidden. The choices live in `PlayerSettings` (`trees`, `buildings`, `decor`, version 7) and are
  saved with `ApplySettings` like the rest. "See-through" is a screen-door dither: `ModelBatch.Add`
  takes a `ghost` flag that stores a negative variation, `models.wgsl` drops a checkerboard of
  fragments for those instances (no sorting, no new pipeline, no shader change beyond the fragment
  test) and the ground shows through. Hidden scenery is not added to the batch at all.
- **Ghost trees while building.** `InGameScreen` marks the bounds of the active tool's preview (the
  dragged area, or the bounds of its planned changes, plus a two-tile margin) as `GhostArea`; the
  frame's model batch adds trees inside it with the ghost flag. The ground under a road, rail,
  station or terraform preview is always visible, whatever the visual options say, and nothing is
  rebuilt when the tool's preview changes.
- **Catchments.** The catchment overlay was white at 22 % alpha, invisible on snow. `Theme` gains
  `catchmentFill` (saturated blue) and `catchmentEdge` (dark navy); `PreviewBoxes.AppendArea` fills the
  tiles and draws a dark strip on every side that leaves the catchment, which also makes the boundary
  read on sand, rock and snow. The network overlay's "Station catchments" layer alternates two blue
  tones per tile (a pattern) instead of the old faint white.
- **Path previews.** Road, bridge, tunnel, motorway, one-way and every rail tool draw the planned path
  with the same blue (`theme.pathFill`) and a dark outline (`theme.pathEdge`, every side that leaves the
  marked tiles), because green over grass was easy to lose; blocked tiles stay red, skipped ones orange
  and removal tools keep the removal colour. Only these tools pass `path: true` to
  `PreviewBoxes.Build`, so terraform and station footprints are unchanged.
- **Numbers** (Windows, AMD Radeon integrated GPU, Vulkan, 1024² map, seed 7, Medium preset, window
  1600 × 900 requested and 1294 × 758 on this 1536 × 960 screen, `--measure-effects 2`, vertical sync
  off, camera still; run-to-run noise about ±1 ms): at maximum zoom the full preset goes from
  9.5–14.6 ms (about 105 FPS in the cleanest run) without the thinning to 5.1–6.0 ms (167–197 FPS)
  with it, and the stats drop from 29 789 model instances (1 148 658 triangles, 2.5 ms batch) to 5 922
  (121 310 triangles, 0.4 ms batch; most of the rest are bushes and rocks within 120 tiles). At the
  default camera distance the keep ratio is 73 %, so the frame stays close (14.7 → 13.5 ms); at close
  zoom every tree is still drawn. The forest floor costs no extra geometry or draw calls.

### World rendering (feature 003)

- **Regions.** `WorldRenderer` groups chunks into regions of 4 × 4 × 4 chunks (128³ voxels): 1 024
  regions on a 4096 map, 16 on a 512 map. Each region has one GPU vertex buffer per level of detail;
  each visible region is one `DrawIndexed` (`firstInstance` = region slot selects its origin).
- **Full-detail buffers** are the concatenation of the region's chunk meshes. When chunks change, a
  new buffer is assembled on the GPU: unchanged chunk ranges are copied buffer-to-buffer from the
  old one and only rebuilt chunks are uploaded, so no mesh copy stays in main memory.
- **Releasing full detail.** Full-detail buffers are the bulk of world memory, so a region's LOD 0
  buffer is released (and its chunk bookkeeping reset) once the region has not chosen LOD 0 for 5 s
  and is farther than 1.5 × the nearer of the farthest LOD 0 distance (`LodSelector.FullDetailDistance`)
  and the full-fog distance (`Lod0Eviction`). LOD 0 is only rebuilt inside both, so hovering near the
  threshold does not thrash. If no simplified level is built yet, one is built first and the release
  waits for it, so a region never drops to nothing; it also waits while a chunk mesh of the region is
  in flight. Simplified levels (LOD 1–3) are small and kept. Edits keep working: a released region
  rebuilds every chunk at its current version when it wants full detail again.
- **Culling** per frame on the CPU: regions beyond the full-fog distance are skipped (they would be
  drawn in sky colour), then a frustum test on the region box and on the mesh bounds.
- **Level of detail** per region from the screen-space error of its nearest point
  (`LodSelector`: the coarsest level whose cells stay under 2 px, 10 % hysteresis). While a level is
  not built yet the nearest built level is drawn (coarser first); a region with nothing built is
  not drawn (the map fills in at start).
- **Background meshing.** `ChunkMeshScheduler` runs dedicated below-normal-priority workers
  (processor count − 2). Each frame the render thread lists missing or stale meshes for regions
  within the fog distance, sorts them by distance (visible first; simplified levels first because
  they are cheap and fill the view), and keeps at most two jobs per worker in flight. Finished meshes
  are uploaded within 4 MB or 2 ms per frame. Nothing is meshed before the window opens.
- **Edits.** `NotifyVoxelsChanged` bumps the version of every chunk within one voxel of a change
  (`ChunkCoord.TouchedBy`) and of their regions' simplified levels; stale meshes are drawn until
  their replacement arrives. The client reports when an edit is on screen (construction edits print
  "Edit visible after … ms"). Chunks created after setup (a column raised into the chunk above, feature
  006) are registered by `NotifyVoxelsChanged`; `VoxelWorld` uses a concurrent dictionary so the main
  thread may create them while mesh workers read.
- **Statistics.** F3 (or `--stats`) shows frame time average/worst, FPS, draw calls, triangles,
  regions per level, world GPU memory (and full-detail buffers released so far), pending mesh jobs
  and managed bytes allocated per frame by the draw path (0 in steady state) in the title bar and the console.
- `vehicles.wgsl`: **instancing**. A single unit cube is drawn once per vehicle in one draw call;
  each instance carries position, heading and color, uploaded every frame.
- Colors are linear. The renderer prefers an sRGB surface format so the GPU converts them.
- GPU resources are released after the window loop has finished, never inside window events.
- **At most two frames in flight.** Each frame is submitted with `wgpuQueueSubmitForIndex`, and before
  submitting a new frame the renderer waits (`wgpuDevicePoll`) for the frame two submissions back.
  Vertical sync alone does not throttle when the window is hidden behind others: during the first
  hand test of feature 003 the client ran at ~480 FPS, queued uploads faster than the integrated GPU
  finished them, and exhausted shared memory until wgpu-native aborted. Vehicle instances are also
  uploaded only in frames that are drawn (never while minimized).

## Camera and controls

`OrbitCamera` orbits a target point on the ground. The target follows the terrain height and stays
inside the map, and the camera tilts up automatically so it never goes inside a hill.

Default controls (feature 005 makes every key rebindable in Settings → Key bindings; the defaults
live in `src/Talt.Client/Input/Data/actions.json`):

| Input | Action |
|---|---|
| Left mouse drag on the map | Rotate |
| Right mouse drag, WASD, arrows | Pan |
| Mouse wheel, `=` / `-` | Zoom (the farthest zoom shows the whole map: up to 2 × the map side) |
| Q / E | Rotate |
| Left click on the map (no drag) | Select the object under the cursor and open its information window |
| Space | Pause / resume |
| 1 / 2 / 3 | Speed ×1 / ×3 / ×8 |
| F | Fast forward on / off (only when unlocked in Settings or with `--unlock-fast-forward`) |
| N | Add a vehicle to a random line |
| Delete | Remove the last vehicle you added |
| Shift+Delete | Close all windows except pinned ones |
| F10 | Settings |
| F3 | Render statistics in the title bar and console (on / off) |
| PageUp / PageDown / L / X | Construction tools: raise, lower, level, clear (feature 006) |
| Backspace | Undo the last construction (within 10 s of game time) |
| R / B / T / O | Road tools: road, bridge, tunnel, one-way (feature 007) |
| G / H / K / Shift+K | Station tools: bus stop, truck stop, warehouse, warehouse size (feature 010) |
| J / F4 | Depot, lines window (feature 012); Esc ends the line-building mode |
| M / , / . / Y | Motorway, motorway exit, motorway entry, next road type (feature 007) |
| Left drag with a tool | Preview and build over the rectangle; release builds, Esc or right button cancels |
| Esc | Close the front window; then clear the selection; then open / close the pause menu |

Options for measurements: `--stats` shows the statistics from the start, `--zoom <distance|max>` sets
the initial camera distance, `--ui-test-windows <n>` opens n sample windows.

The date, money and speed are in the top bar (feature 005); the window title shows the game name, or
the render statistics with `--stats`/F3, including the interface time per frame and the window count.

## User interface (feature 005)

The client draws its own interface on top of the world (research in `specs/005-ui-foundation/research.md`).

- **Framework (`Ui/`)**: a retained widget tree with two-pass layout (measure, arrange) in logical
  pixels multiplied by the interface scale (75–200 %). `UiContext` holds the layers drawn back to front
  (screen, overlay such as the pause menu, windows, popup such as an open drop-down, tooltip), hover,
  mouse capture, keyboard focus and the tooltip timer. Widgets: panel, stack, spacer, label, button,
  icon, check box, drop-down, text input, slider, scroll area, list, tabs, window. The scroll area scrolls
  with the wheel, by dragging its thumb and by clicking its track (playtest 2026-11-29; thumb geometry in
  `ThumbIn`/`OffsetForThumbTop`, unit-tested). Widgets only take
  `TextRef` (a localization key, or a dynamic text composed from localized formats), never literals.
  `WindowManager` keeps z-order, cascades windows of the same kind, focuses an open window with the same
  key (one window per map object), pins, closes all unpinned, keeps title bars on screen, at most 64.
- **Drawing**: `UiContext.Draw` fills a `UiDrawList` (44-byte vertices, four per quad, a draw command
  per clip rectangle) with no allocations in steady frames. `UiRenderer` uploads it and draws it in a
  second render pass (`LoadOp.Load`, premultiplied alpha) with one pipeline and one 1024 × 1024 atlas:
  rounded rectangles are exact signed-distance shapes in the shader, text is an SDF font atlas generated
  at startup from the bundled Noto Sans (OFL) with StbTrueTypeSharp (494 glyphs in ~100 ms: Latin-1,
  Latin Extended-A, Cyrillic, typography and currency symbols), icons are original 16 × 16 pixel art from
  `Ui/Data/icons.json`. Theme colours and sizes are in `Ui/Data/theme.json`. Every action button with
  a label shows an icon before it (`Button.Icon`, or `Button.IconSelector` when the action changes, such
  as start/stop), drawn at the whole multiple of 16 closest to the label's font size so pixel art stays
  crisp; `ButtonIconTests` checks the icons exist and that no labelled button in the screens it builds lacks one.
- **Input (`Input/`)**: `InputRouter` gives each event to the owner of the current drag, then the
  interface (front to back), then the focused text input, then the key bindings, then the world (camera
  and picking). A press and release within 4 logical pixels on the map is a click; a drag that started
  on the map never clicks the interface.
- **Picking (`Picking/`)**: CPU ray from the cursor each frame. The terrain is a 2D walk over the tile
  columns the ray crosses (exact for voxel columns at any zoom), roads are tiles whose top voxel is road,
  and vehicles are ray/box tests against the instances drawn this frame, pre-filtered by their distance
  to the ray's ground footprint. `IPickLayer` lets later features add stations or buildings with a
  priority. Hits behind the terrain are ignored. `HighlightRenderer` outlines the hovered and selected
  objects with wire boxes in the world pass.
- **Screens (`Screens/`)**: the window opens on the main menu with no world; a new game is generated on
  a background task while the new-game screen shows "Generating…", then the renderer receives the world
  (`SetWorld`; `ClearWorld` when going back to the menu). Game arguments on the command line skip the
  menu, so the CI smoke test is unchanged.
- **Localization**: `LanguageCatalog` reads the 17 interface languages from
  `Localization/Data/languages.json` (own name, number culture, default currency, plural rule and the system
  languages that select it: `pt-PT` gets Brazilian Portuguese, `nn` gets Bokmål). `Strings` loads one table per
  language (`Strings.<code>.json`, English fallback, culture numbers and dates); plurals are `key.<form>` with
  the forms of the language's `PluralRule` (one/other, Czech, Polish and East Slavic rules). A new language is a
  catalog entry and a table, plus its characters in `FontAtlas.RequestedCodePoints` when it needs another script
  (the bundled Noto Sans has Latin, Greek and Cyrillic only). `MoneyFormatter` has 25 display currencies with fixed
  rates from `Localization/Data/currencies.json`; the internal unit is one US dollar. The top bar shows the player company's balance from the simulation (feature 006; the
  starting balance is in `Talt.Core/Construction/Data/construction.json`). Tests check, for every
  language, that its table has the English keys and placeholders, every key in the code exists, every character is
  in the font, every text of every screen resolves, and window texts and fixed-width labels are never cut.
- **Settings**: `PlayerSettings` reads each property on its own (invalid values fall back alone and are
  reported once), saves after every change through a temporary file, and keeps the feature 001 file.
  Version 7 adds the visual options (trees, buildings and decoration: normal, see-through or hidden).
- **Credits**: the main menu's Credits entry shows `CreditsScreen` (`Screens/CreditsScreen.cs`): the
  music (`Audio/Data/music-credits.json`, `MusicCredits`), the recorded engine and ambient loops
  (`Audio/Data/sound-credits.json`, generated by `tools/audio/import_recordings.py`, `SoundCredits`,
  validated to cover every looped file in `audio.json` exactly once) and the shipped third-party
  software and fonts (`Screens/Data/software-credits.json`, `SoftwareCredits`), each with author, licence and a
  button that opens its page through `IScreenHost.OpenInBrowser`. Titles, names and licences are
  proper nouns shown as they are; headings and labels are localized. The list scrolls and shrinks
  on short windows so Back stays visible; the main menu column is centred above the footer so six
  buttons fit at interface scale 2 on a 900 px window (both checked by layout tests).
- **Bug reports**: the main menu and the pause menu open `BugReportWindow`
  (`Screens/BugReportWindow.cs`). `BugReportText` builds a localized Markdown body from the summary
  and from the technical details `GameWindow.BugReportDetails` collects (build version, OS and
  runtime, GPU adapter, window and interface scale, language, graphics preset, map code and in-game
  date and tick; never player names, save paths or save files). The game sends nothing: **Open GitHub
  issue** launches `https://github.com/rasputino/talt/issues/new` with the title, body and `bug` label
  prefilled, and **Copy report** is the fallback when the browser or the clipboard is unavailable.
  There is no token, HTTP client or telemetry in the client; the player reviews the report in the
  window and submits it on GitHub. `.github/ISSUE_TEMPLATE/bug_report.yml` is the same form for
  reports filed outside the game.

**New-game screen and map generation (T069, after feature 004):** `DefaultNewGameOptionsSource` is bound
to 004's `MapSettings`: width and depth (256–4096), roughness, maximum height, water and sea level as
sliders, the seed, plus vehicles and start year; the sea level is kept at least 2 below the maximum height.
The screen shows the shareable map code (`MapSettings.ToText`) as the values change. While generating,
`GenerationProgress` receives 004's `MapGenerationProgress` (reported from parallel workers, so it is
locked and only moves forward) and the screen shows the localized stage and a progress bar: map
generation fills 0–80 % and building the voxel world 80–100 % (`GameSetup` scales each step). Before
the first map stage the screen says the roads and traffic are being prepared.

**Hand test (developer, Windows, 2026-11-23):** main menu, settings in both languages (live switch, currency
following the language, settings kept after restarting), new game, top bar and toolbar, hover outlines,
one information window per tile, road and vehicle, pinning and closing all windows, tooltips with
shortcuts, pause menu and rebinding a key all work. Found and fixed during the test, each with a
regression test: the menu title and the Spanish subtitle were cut with an ellipsis; the menu background
was almost black because this driver stores clear colours without the sRGB conversion (menus now draw
their background as an interface rectangle); clicking the map selected nothing, because picking pauses
while a button is held and the click looked at the cursor on release instead of at the press.

**Graphical info windows (after features 013 and 015):** the station, town, road vehicle, train and line
windows show figures as small drawings instead of wrapped text. New widgets in `Ui/Widgets/Meters.cs`
draw only rectangles, icons and cached digit strings, and read their values through delegates every
frame: `Meter` (a 0–1 gauge coloured with the accent, a cargo colour or the theme's negative →
`warning` → positive ramp, with an optional threshold mark), `SegmentBar` (stacked segments against a
total), `CargoBadge` (the cargo's 16 × 16 icon `cargo.<id>` from `icons.json` on a tile tinted with its
`cargo.json` colour; a plain colour square if the icon is missing) and `StopStrip` (a line's stops as
numbered dots, the first repeated faded at the end because lines are circular, and a mark per vehicle:
on a dot while it loads there, half-way to the next dot while it drives). `Screens/InfoRows.cs` lays out
the "label · gauge · value" rows in fixed columns. Figures that cost something to gather are refreshed
into small views only when the window's version changes: `WaitingView` (station and town waiting cargo,
feature 013, daily), `TownDemandView` (the town's largest destinations with the share carried, daily),
`HoldSegments` (a vehicle's or train's cargo on board summed by destination town, every tick; the
largest six get their own shade of the cargo colour) and the stop strip's markers (every 10 ticks).
The station window keeps feature 013's + / − destination rows under each cargo's header row; the town
window shows passengers, mail, the company's rating (marked at the rating needed to build stations) and
growth as gauges, then a gauge row per destination; the line window lists its trains too (it listed only
road vehicles). Making the windows allocation-free exposed two old per-frame allocations, now fixed with
regression tests: the ellipsis of a cut text was a `[c]` span literal (now a static string), and the line
drop-downs found their selection with a `FindIndex` lambda (now a loop). Graphs over past months need
monthly history the simulation does not keep yet; they come with the statistics ring buffers of
feature 017.

**Depot catalogs and vehicle thumbnails (playtest review E):** the road and rail depots and the dock and
airport windows sell vehicles from a grid of tiles instead of a drop-down (`Screens/CatalogGrid.cs`,
`DepotCatalog.cs`). Each `CatalogTile` shows a three-quarter picture of the model, its name and a short
caption (price with speed or capacity); the full figures are in the tooltip and, for the selected tile, in
the details under the grid with the buy buttons and (depots) the replacement rule. The rail grid has
"Locomotives" and "Wagons" tabs. Models are listed again only when the year changes (era availability);
retired depot models stay at the end, dimmed, so their replacement rule can still be set. The rail depot
lists the trains inside in a framed panel: a header row (name, open, start, sell, remove the selected
vehicle) over a strip of side-view pictures of the locomotive and wagons, front first, wrapped by a
`WrapPanel` and bottom-aligned so wheels line up; clicking a picture selects that vehicle. The road depot
shows the same side picture next to each vehicle.

The pictures come from the shipped voxel models, never hand-drawn images:

1. `Rendering/VoxelThumbnail` draws a `VoxModel` on the CPU: the long axis across the picture with the
   model's front (+Z) on the left, every voxel painted back to front as a front square, a roof strip and,
   in the three-quarter angle, a right-hand side (an oblique projection with half a voxel of offset per
   voxel of depth; the side angle only lifts the roof a third of a voxel). Faces are shaded 1.22 / 1.0 /
   0.68 like the sun from above, paint voxels (role alpha of the `ModelLibrary` palette row) are multiplied
   by the vehicle colour as `models.wgsl` does, and a dark outline is added so the picture reads on any panel.
2. `Ui/VehicleThumbnails` (one per `UiAtlas`) caches pictures by model key, colour, angle and voxel size,
   and copies each new one into its own area of the interface atlas. Drawing is then one icon quad,
   sampled with the nearest filter so voxels stay crisp. When the atlas is full it returns nothing and
   the widget draws a box in the vehicle colour.
3. `Ui/Widgets/VehicleImage` resolves its picture once per interface scale (a field read afterwards):
   catalog tiles fit the largest whole voxel size into the tile, strips use 4 logical pixels per voxel so
   vehicles keep their true relative lengths.

Pictures are made the first time a window shows them (a few dozen models at most per scale), never in
steady frames: the depot window frame test and the depot-strip test run under `AllocationAssert`.
Measured on the Windows Ryzen 7 160 host (Debug test build, warm): all 33 shipped vehicle models at both
angles (66 pictures, at scale 100 %) take 10.5 ms in total, about 0.16 ms each, and 141 000 texels of
the 1024 × 1024 atlas; after the font (with Cyrillic), the icons and every picture the atlas is filled to row 678 of 1024,
so a second interface scale still fits.
The ship and aircraft catalog shows the same grid without tabs. `CatalogPreview` (the side elevation drawn
as one rectangle per voxel every frame) is gone.

### Interface cost (feature 005)

BenchmarkDotNet, short job, AMD Ryzen 7 160, 2026-11-23 (`UiFrameBenchmarks`, `PickingBenchmarks`):

| Benchmark | Time | Allocated |
|---|---|---|
| Interface frame (layout + draw list), in-game HUD, 0 windows | 0.002 ms | 0 B |
| Interface frame, HUD + 20 sample windows (every widget kind) | 0.076 ms | 0 B |
| Same, 2026-11-27, sample windows with the info-window gauges (meter, segment bar, cargo badge, stop strip) | 0.086 ms | 0 B |
| Terrain pick, grazing ray across a 4096 map | 0.030 ms | 0 B |
| Full pick with 50 000 vehicles, ray straight down | 0.073 ms | 0 B |
| Full pick with 50 000 vehicles, default camera view | 0.076 ms (0.45 ms before the footprint rectangle test) | 0 B |

The vehicle test first rejects vehicles outside the bounding rectangle of the ray's ground footprint
with four comparisons combined with a non-short-circuit `&` (one well-predicted branch; with `||` the
random positions mispredicted and cost 0.2 ms), then measures the distance to the footprint, and only
then tests the box.

**In the client** (`--stats`, 4096 × 4096 map, 50 000 vehicles, normal speed, 1600 × 900, 2026-11-23),
"interface" = picking + layout + draw list + GPU upload and encoding:

| Case | FPS | Worst frame per second | Interface per frame |
|---|---|---|---|
| Cursor over the map, 0 windows | 60 | 17.5–18.7 ms | 0.17–0.20 ms |
| 20 sample windows open (`--ui-test-windows 20`) | 60 | 17.9–19.4 ms | 0.25–0.34 ms |

SC-001 (20 windows add less than 1 ms) and SC-005 (4096 at 60 FPS with the interface, 0 B allocated per
frame in steady state) hold. The main menu costs 0.1 ms per frame. The first in-game frame takes about
9 ms of interface time once (texts and layouts are created).

## Audio (feature 019)

Sound lives only in `Talt.Client/Audio`; `Talt.Core` has no audio reference and the simulation is
unchanged. The client reads `GameSimulation.CommandProcessed`, the terrain-edit result, UI button
activation and the per-frame camera/vehicle snapshot, and turns them into cues. No player action
or state crosses back into the simulation.

- **Data**: `Audio/Data/audio.json` (embedded and validated at startup) defines the five cue
  sounds, the three ambient beds, the music playlist, four bus assignments, gains, priorities, the
  eight-voice budget and the distance/zoom/pan curves. Invalid data logs one clear error and starts
  the game silently instead of stopping it.
- **Engine sounds per model** (feature 016 follow-up): `audio.json` has an `engines` table of
  streamed loops on the effects bus, and every road model (`vehicles.json`) and rolling-stock
  entry (`rail.json`) names one by `soundId` (exact, case-sensitive id). Eight original loops
  cover the catalog by power and size: `roadPetrol` (early buses and trucks), `roadDiesel`
  (diesel bus), `roadHeavy` (later heavy trucks), `roadElectric` (electric buses), `railSteam`,
  `railDiesel`, `railElectric` and `railcarDiesel`. The reserved id `none` means no engine of its
  own and is what every wagon uses; validation rejects an unknown id, an `engines.none` entry, a
  locomotive with `none`, and engines that are not streamed effects loops. The `vehicleEngine`
  cue stays the generic engine for fleets without a model catalog. Trains are heard too: once per
  simulation tick `GameSession.TrainSounds` reduces the captured train part poses
  (`TrainAudioSources.Build`) to one source per train at its leading part with a sound, so a
  consist plays its front locomotive and wagons never take a voice. Trains share the eight-voice
  budget with road vehicles through voice keys (`AudioMixer.TrainKey`: road ids are ≥ 0, train
  keys ≤ −2, so the empty slot id −1 never clashes). Sound ids are client data only: the
  simulation, saves and fingerprints are unchanged.
- **Sound variants**: an engine, the generic `vehicleEngine` cue or an ambient bed may list
  several recordings in `files` instead of one `file` (validation rejects both, repeats and missing
  files; `SoundDefinition.FullPaths` holds the resolved paths). `AudioSystem` picks one per vehicle
  by hashing its voice key with a per-game random salt, so each vehicle keeps its own recording
  when its voice is reassigned while a fleet of one model still sounds varied; the pick is a
  precomputed string, so the hot path stays allocation-free. An ambient bed starts on a random
  recording and, every `ambientVariantSeconds` (90 s), cross-fades over
  `ambientVariantFadeSeconds` (6 s) to another one, never the same twice in a row. The generator
  is a client-only `Random` (presentation, never the simulation's); tests pass a seed.
- **Native boundary**: `MiniAudioBackend` is the only file that uses `JAJ.Packages.MiniAudioEx`
  (miniaudio 0.11.26). It creates one engine and four `MaSoundGroup` buses (master → music,
  effects, ambient), a fixed pool of voices, and streams the music tracks. The wrapper is
  MIT/Unlicense and ships native libraries for win-x64/arm64, linux-x64/arm64 and osx-x64/arm64.
  If the engine cannot initialize (no device, container, missing library) `TryCreate` returns null,
  `AudioSystem` uses `NullAudioBackend`, prints one reason and the game keeps running in silence.
  `--no-audio` forces the silent path for CI and manual tests.
- **Mixer**: `AudioMixer` is pure managed and benchmarked. It applies master/music/effects/ambient
  gains and mute, distance attenuation (full volume at 18 tiles, 1.4 rolloff), a zoom gain that
  falls to 20 % at the reference distance, a behind-camera gain and stereo pan from the camera
  basis. It keeps the eight nearest vehicles within 220 tiles, gives the selected and hovered
  vehicle priority and a 4-tile hysteresis, keeps each selected vehicle on the same voice slot even
  when its rank changes, and drops the lowest-priority one-shot when the four one-shot voices are
  busy. Volume and pan are ramped per voice (30 ms in, 80 ms out, 50 ms pan) so a vehicle entering
  or leaving the eight-voice set never clicks. Pausing the game fades every vehicle voice out over
  `vehicle.pauseFadeSeconds` (0.6 s) and then stops them; resuming restarts them from silence and
  fades them back in over the same time (ambience, music and interface cues keep playing). No LINQ, strings or objects are created in the
  update path; the scene is a `readonly ref struct` pointing at the session's existing arrays.
- **When engines are heard**: `PlayerSettings.VehicleSounds` (settings version 8, "Vehicle sounds" in the
  Settings window) is `startStopAndApproach` (default), `startStop` or `continuous`. In the first two
  `VehicleSoundTriggers` gives a vehicle a *burst* of its engine loop and the mixer only considers
  vehicles with one, scaling their gain by its fade level; `continuous` skips it and keeps every nearby
  engine running. Every 0.1 s of real time it compares the speed of vehicles within 60 tiles of the
  camera target with the previous scan: leaving 0 is a start, and falling below 35 % of the top speed
  since the last start is braking to a stop (there are no brake recordings; the engine is heard). A
  vehicle that appears in view of a still camera left a depot and counts as starting. By default a burst
  also starts when the *camera* comes within 12 tiles while zoomed in to 45 or less (a vehicle driving
  past a still camera does not count) and when the player opens a road vehicle's or train's window
  (`AudioSystem.PlayVehicleOpened`). Bursts last 2.5 s with 0.3 s in and 0.8 s out, and a vehicle waits
  8 s before the next one except for a click. All values are in `vehicle.burst` of `audio.json`. Time
  is real, so game speed does not shorten bursts, and it stops while the game is paused. Speeds are only
  read; nothing reaches the simulation.
- **Ambience and music**: a 128 × 128 per-game environment grid built once from `MapData` selects
  country, water or town and cross-fades two ambient voices over 1.5 s. Music starts in the main
  menu, survives screen changes, streams one track at a time and loops a playlist; missing
  tracks are skipped and all-failed music disables itself with one warning.
- **Settings**: `PlayerSettings` version 3 adds master/music/effects/ambient volumes (defaults
  0.8/0.5/0.8/0.65) and mute. The Settings window shows four focusable sliders (mouse and arrow
  keys) with percentages and a mute check box; changes apply and save immediately, and mute never
  overwrites the stored volumes.
- **Assets**: the interface and construction cues are original, generated
  deterministically by `tools/audio/generate-audio.cs` (plain .NET, no packages). Engine loops
  (21, 8 s, two or three per engine id) and ambient beds (10, 24 s) are CC0 field recordings from freesound.org listed in `tools/audio/recordings.json`;
  `tools/audio/import_recordings.py` (dev-only Python with numpy, scipy, soundfile and soxr, see
  `tools/audio/requirements.txt`; nothing ships) decodes each source, sums engines to mono,
  resamples to 44.1 kHz, removes rumble, picks the steadiest excerpt (or a pinned `start`),
  crossfades the excerpt's tail into its head so the loop is seamless, levels it (engines −16 dBFS,
  ambience −20 dBFS RMS, soft limiter at 0.95) and writes 16-bit stereo FLAC, plus
  `Audio/Data/sound-credits.json` for the credits screen. `ShippedAudioAssetTests` checks formats,
  lengths, sizes (engines ≤ 1 MiB, ambience ≤ 4 MiB) and that no effect or ambient file is
  orphaned. The loops add about 32 MB to the client. Assets are listed in `README.md`. The shipped
  miniaudio build decodes WAV and FLAC but not Vorbis, so loops use FLAC instead of OGG; the
  streamed-from-disk design is unchanged.
- **Music (follow-up, 2026-12-06)**: the two generated one-minute tracks were replaced by eight
  third-party CC0 tracks from OpenGameArt (about 24 minutes, 59 MB): seven 320 kbps MP3s shipped
  as downloaded (miniaudio's built-in MP3 decoder plays them; re-encoding to FLAC would have
  roughly doubled the size without improving them) and one FLAC. A generated catalogue of eight
  composed tracks was tried first and rejected after a listening test. `music-credits.json`
  (embedded data, loaded by `MusicCredits`) records title, author, licence and source page for
  every track, for the credits screen; validation requires exactly one credit per playlist track.
  `MusicCatalogueTests` checks the playlist, the credits (CC0 or CC BY only), and that every track
  decodes with the bundled native miniaudio and lasts 1.5–6 minutes, 20 minutes in total.
- **Cost**: `AudioBenchmarks` (50 000 vehicles, 8 voices, short job, Windows, AMD Ryzen 7 160,
  2026-11-23) takes **0.285 ms** per update and allocates **0 B**; the in-client F3 title shows the
  live audio milliseconds and active voice count. The allocation test runs 1 000 updates after
  warm-up and asserts zero managed bytes. After per-model engines and train voices (2026-11-29,
  same machine): `UpdateVehicles` **0.315 ms**, `UpdateVehiclesAndTrains` (plus 1 000 trains)
  **0.320 ms**, both **0 B**; `EngineSoundTests` also asserts zero allocations for the mixer with
  trains and for `TrainAudioSources.Build`. With short vehicle sounds (2026-12-28, same benchmark on the
  developer's Windows PC): `UpdateVehicleBursts` (a scan in every update, without the road speed lookup)
  **0.157 ms** against **0.300 ms** for `UpdateVehiclesAndTrains` in the same run, **0 B**.
- **Hand test (developer, Windows, 2026-11-23)**: music and clicks in the menu, music continues in
  the game, ambience and engines follow the camera, construction and all four volume controls plus
  mute work. The first version crackled when vehicle ranks changed; each vehicle now keeps its
  voice slot, volume/pan ramp, and sample loops cross-fade correctly. The developer confirmed the
  result is much better and acceptable; a faint background residue was left for a later mixing pass.

## Rendering performance (feature 003)

Windows, AMD Ryzen 7 160 with integrated Radeon GPU over Vulkan, 1600 × 900 window, vertical sync
(60 Hz), 50 000 vehicles at normal speed, Release build, 2026-11-22. Numbers from the client's render
statistics (`--stats`): FPS and worst frame over one second, world GPU memory = vertex, index and
origin buffers of the terrain.

| Map | Zoom (camera distance) | FPS | Worst frame | Draws | Triangles | Regions by LOD 0/1/2/3 | World memory |
|---|---|---|---|---|---|---|---|
| 512 × 512 (`-- 16`) | 350 (default) | 60 | 20 ms | 15 | 268 k | 15/0/0/0 | 4 MB |
| 512 × 512 | 2 000 (max) | 60 | 20 ms | 16 | 78 k | 0/16/0/0 | 1 MB |
| 2048 × 2048 (`-- 64`) | 350 | 60 | 22 ms | 21 | 386 k | 21/0/0/0 | 66 MB |
| 2048 × 2048 | 4 096 (max) | 60 | 21 ms | 256 | 366 k | 0/0/256/0 | 5 MB |
| 4096 × 4096 (`-- 128`) | 350 | 60 | 20 ms | 21 | 379 k | 21/0/0/0 | 96 MB |
| 4096 × 4096 | 1 000 | 60 | 21 ms | 94 | 1.6 M | 92/2/0/0 | 157 MB |
| 4096 × 4096 | 2 500 | 60 | 22 ms | 472 | 1.7 M | 0/313/159/0 | 56 MB |
| 4096 × 4096 | 4 500 | 60 | 21 ms | 906 | 1.3 M | 0/0/897/9 | 22 MB |
| 4096 × 4096 | 8 192 (max, whole map) | 60 | 22 ms | 1 023 | 509 k | 0/0/0/1 023 | 8 MB |

Before feature 003: 1024 map 4.8 M triangles at 36 FPS in fast forward, 2048 map 19.1 M triangles at
14 FPS, 4096 map blank window (6.4 GB of buffers, out of GPU memory).

**Hand test on the 4096 map** (developer, ~8 minutes of panning, rotating and zooming between the
closest and the farthest zoom, with edits and fast forward; console log of the statistics):

- Normal speed: 490 one-second samples, average FPS 56–60 in all of them (60 in 486). In 475 of them
  no frame exceeded 33 ms; 15 had one longer frame (34–56 ms, typically 36–42 ms), also while the
  camera was still and no meshing was pending, so they are not caused by mesh uploads. Up to
  2.75 M triangles and 430 draws at medium zoom; world memory peaked at 292 MB after visiting much of
  the map (all built levels were kept then; full-detail buffers are now released, see below).
  SC-001 is met on average frame rate; the occasional single long frame is a follow-up (see below).
- Edits (PageUp/PageDown): every single-tile edit was on screen after 29–34 ms (two frames; 1 or 4
  chunks rebuilt), well under the 100 ms target (SC-002). 32 × 32 area edits also showed within a few
  frames.
- Startup: the window opens right after terrain generation (~4.7 s) and the view fills in within
  ~3 s, nearest first. Creating the synthetic traffic before that still takes ~26–38 s (feature 001).
- Managed allocations of the draw path: 0 B per frame in steady state.

Meshing benchmark (`ChunkMeshingBenchmarks`, BenchmarkDotNet default job, terrain with roads, per
chunk of 32³ voxels):

| Benchmark | Mean | Allocated |
|---|---|---|
| Reference naive mesher (`ChunkMesher`) | 1.25 ms | 1 933 KB |
| Greedy mesher, full detail | 0.62 ms | 19 KB |
| Region LOD 1 (per chunk of the region) | 0.22 ms | 154 KB |
| Region LOD 2 | 0.12 ms | 20 KB |
| Region LOD 3 | 0.10 ms | 3 KB |

Memory per face: 168 bytes before (36-byte vertices + 32-bit indices) vs 32 bytes per merged quad now
(8-byte vertices, shared index buffer), and far fewer quads after merging.

**Long frames.** While statistics are shown, every frame over 33.4 ms prints where its time went:
`Long frame … ms: update (simulation, ticks), vehicles, acquire, prepare, encode, wait GPU, submit; GC
gen0/gen1/gen2 (pause)`. First diagnosis (2026-11-22), measured while two other Claude sessions were
running builds, tests and 4096 headless runs on the same machine: the render phases (prepare,
encode, wait GPU, submit) stayed under 1 ms almost always; the long frames came from the simulation
tick (normally ~1.6 ms, here 20–290 ms) and from building vehicle instances (normally ~2–4 ms, here
up to 85 ms), both `Parallel.For` work on the shared thread pool that is starved when other
processes load the CPU. No garbage collection happened in any long frame. The hand test above also
ran while another session was benchmarking, so the isolated 34–56 ms frames are most likely the same
CPU contention.

**Confirmed on an idle machine** (same day, no other session running, 4096 map, 50 000 vehicles,
default zoom, 226 one-second samples): 60 FPS in 222 samples and 56–59 in 4; worst frame ≤ 29 ms in
223 samples. Simulation ticks took ~1.5 ms and vehicle instances < 2 ms. The only three long frames
(~210 ms, about 200 s into the run) were spent entirely inside `wgpuSurfaceGetCurrentTexture`
(waiting for a swap-chain image from the driver/compositor) with everything else under 2 ms: a
presentation stall outside the game's code, not reproduced in the other runs. Conclusion: simulation
and drawing stay within the frame budget; long frames seen during testing came from other processes
loading the CPU, plus rare presentation stalls.

**Releasing full-detail buffers** (2026-11-22, 4096 map, 50 000 vehicles, `--stats`, hand test
panning across the map and zooming out to the farthest zoom and back): world memory went back down
after moving away, e.g. 245 → 143 MB, 183 → 164 MB and 245 → 223 MB within a few seconds, with 597
full-detail buffers released in about 30 s of movement; peak 245 MB (292 MB before, with all levels
kept). 60 FPS in 593 of 597 one-second samples, 0 B allocated per frame at rest. The
memory that stays is the simplified levels of every region visited (small) plus full detail around
the camera. `--zoom max` without input is unchanged: 1 023 draws, 8 MB, 60 FPS, 0 B per frame.
`--zoom 1000` without input: 94 draws (92 at LOD 0), settles at 157 MB, 60 FPS, 0 B per frame and
nothing released (every region within reach may still want full detail).

**Follow-ups:** watch for presentation stalls on other machines (the long-frame log names them).

## Current numbers (prototype before feature 003, Windows, AMD Radeon integrated GPU)

| Map | Chunks | Generation | Meshing | Triangles | Vehicles | Tick | FPS |
|---|---|---|---|---|---|---|---|
| 512 × 512 | 256 | ~500 ms | ~200 ms | ~1.25 M | 20 000 | ~0.7 ms | 60 (VSync) |
| 1024 × 1024 | 1 024 | ~900 ms | ~600 ms | ~4.8 M | 50 000 | ~1.6 ms | 46–55 |

In the client the tick is slower than in the benchmark (1.6 ms instead of 0.19 ms at 50 000 vehicles)
because at normal speed ticks are 50 ms apart and worker threads go idle between them. Copying poses
for interpolation and building GPU instances run in parallel batches; the pose buffers are swapped
instead of copied when possible.

Known issues reported while testing the 2048 × 2048 map: panning is a bit jerky (about 16 M
terrain triangles are drawn every frame with no culling or level of detail yet).

## Verification status (feature 001)

- Windows x64: all tests pass; headless run and replay verified; the client's fingerprint at a given
  tick equals the headless one; the client exits cleanly.
- Linux x64 (2026-11-22, Ubuntu 26.04 under WSL 2, .NET SDK 10.0.404): all 151 tests pass,
  golden fingerprints included. Headless fingerprints equal the Windows ones (default scenario at
  5000 ticks `C9F573FD7DE5CBE3`, parallel and sequential; reference load at 10 000 ticks
  `C0C656C5AB2D3302`), and a session recorded on Windows replays on Linux with every checkpoint OK.
- Continuous integration (feature 002, GitHub Actions run of 2026-11-22; images ubuntu-26.04,
  windows-2025 and macos-26 arm64; .NET 10 SDK): on **Windows x64, Linux x64 and macOS arm64** all
  151 tests pass and the headless fingerprints equal the golden values (default scenario at 5000
  ticks `C9F573FD7DE5CBE3`, parallel and sequential; reference load `C0C656C5AB2D3302`), and the
  session recorded on Windows replays with every checkpoint OK. The whole matrix took under 3 minutes.
- ARM64 (same run, hosted `ubuntu-24.04-arm` and `windows-11-arm` runners, which are available to this
  private repository): **Linux arm64 and Windows arm64** also pass all 151 tests with identical
  fingerprints and replay. macOS Intel (x64) is not covered.
- Keyboard controls (speeds, fast forward, pause, add/remove vehicle): checked by hand in the window
  on Windows (2026-11-22, `-- 32 50000 2026 --unlock-fast-forward`), on top of the unit tests of the
  runner and commands.
- Fast-forward rate (SC-003, ≥ ×20 at ≥ 30 FPS with 50 000 vehicles): the client cannot draw the
  4096 × 4096 reference map yet. Its naive terrain mesh (38 million faces, about 6.4 GB of vertex
  and index buffers) runs the integrated reference GPU out of memory and the window stays blank.
  Measured by hand on Windows (2026-11-22, integrated AMD Radeon GPU over Vulkan, 50 000 vehicles):

  | Map | Terrain triangles | Fast forward | FPS | Result |
  |---|---|---|---|---|
  | 1024 × 1024 (`-- 32`) | 4.8 M | ×205 | 36 | passes |
  | 2048 × 2048 (`-- 64`) | 19.1 M | ×48 | 16 | limited by terrain drawing (14 FPS even at ×8) |
  | 4096 × 4096 (`-- 128`) | 76.1 M | — | — | blank window, out of GPU memory |

  The simulation meets SC-003 with margin. In fast forward the runner spends up to 25 ms of each
  frame simulating, so 30 FPS also needs drawing to take under about 8 ms per frame. The 2048 and
  4096 maps fail on drawing, not on simulation; those checks move to feature 003 (large-map
  rendering), whose budget is 2 GB of rendering memory.

  **Re-checked after feature 003** (2026-11-22, hand test, `-- 128 50000 --unlock-fast-forward
  --stats`): on the 4096 map fast forward ran at **×140–×228 effective speed at 35–36 FPS** while the
  camera moved (frames ~28 ms: up to 25 ms of simulation plus drawing). Seconds in which fast forward
  was switched on or off, or many regions were being loaded at once, dipped to ×34–×110 at 26–31 FPS.
  **SC-003 passes on the 4096 reference map.**

## Continuous integration

GitHub Actions (repository `rasputino/talt`, private). Workflows are thin; the checks are PowerShell
scripts in `ci/` that also run locally (`pwsh ci/check-fingerprints.ps1`).

| Workflow | When | What |
|---|---|---|
| `ci.yml` job `build-and-test` | every push and pull request | On `windows-latest`, `ubuntu-latest` (x64), `macos-latest`, `ubuntu-24.04-arm` and `windows-11-arm` (arm64): restore, build Release with warnings as errors, `dotnet test` (TRX files uploaded), then `ci/check-fingerprints.ps1` |
| `ci.yml` job `ci-result` | after the matrix | Single aggregate check; require this one in branch protection |
| `ci.yml` jobs `publish`, `nightly-release` | push to `main` | Self-contained builds of `src/Talt.Client` for win-x64, linux-x64, osx-arm64, each checked for the wgpu-native and GLFW native libraries (`ci/verify-publish.ps1`); uploaded as artifacts and attached to the prerelease `nightly` (replaced on every run, unsigned, testing only) |
| `benchmarks.yml` | manual and nightly | BenchmarkDotNet on `ubuntu-latest`, compared with `benchmarks/baselines/ubuntu-latest.json`; regressions above 10% are flagged in the run summary and as warnings but never fail the run |

- **Determinism gate:** `ci/golden-fingerprints.json` holds the expected fingerprints (default scenario
  at 5000 ticks, sequential and parallel; reference load 4096 map, 50 000 vehicles, 10 000 ticks).
  `ci/sessions/windows-reference.json` was recorded on Windows and is replayed on every platform, so
  every checkpoint must match. Change the golden values only when simulation rules change on purpose.
- **GPU:** runners have no GPU, so the client is only built. Any future GPU test must carry the trait
  `Category=Gpu`; CI excludes it.
- **Baselines:** updated by hand (see `benchmarks/baselines/README.md`), never by the workflow.
- **Client smoke test:** job `client-smoke` publishes the client for the runner's RID, starts the
  published executable (`ci/smoke-client.ps1`, option `--exit-after-fingerprint`), lets it simulate 20
  ticks and requires exit code 0. On Linux it uses a virtual display (xvfb) and the software Vulkan
  driver llvmpipe; on macOS the runner's Metal device. It passed on Linux x64, Linux arm64 and macOS
  arm64 with the same fingerprint as Windows (`1475835573081C3A`, tick 20 of `4 1000 1`; since feature 006
  the client's games include the map in the simulation state and the value is `578FD3BEDBF498BC`), so the
  downloaded builds start there. It is informational (not part of `ci-result`). Windows runners have no
  usable GPU (the renderer crashes creating its pipeline), so Windows is checked by hand.
  Finding: on Ubuntu 26.04, `dotnet run` of the client (not self-contained) cannot find the GLFW
  library under `runtimes/`; the published build, which carries it next to the executable, works.
- **Not covered:** macOS Intel (x64), the Windows client under CI, and any real GPU (all rendering in
  CI is software or virtualised).
- **Merge blocking:** the repository is public (since 2026-11-22), so branch protection on `main`
  requires the `ci-result` check. The owner can still push directly (administrators are not
  enforced), which is how direct merges are done.
- **Benchmark noise:** two runs of the same code on `ubuntu-latest` with the quick job differed by up to
  13% on one benchmark (3 rows flagged out of 12 with no code change), which is why regressions only
  warn and benchmarks do not run on every push. The baseline was recorded with the precise `default`
  job (about 14 minutes); a later `default` run showed no regression over it. Treat a single flagged
  row as a hint and repeat the run.
- **Verified on GitHub (2026-11-22):** the `publish` jobs produce self-contained builds that pass
  `verify-publish.ps1` for win-x64, linux-x64 and osx-arm64 (about 35-40 MB each), and the release
  step replaces the prerelease `nightly` assets.

## Vehicle catalog and eras (016)

The validated road and rolling-stock catalogs span 1950–2050 with ten road models, twelve powered rail models and seven wagons. Each permanent model ID identifies a localized purchase entry and an original voxel body. The client draws catalog and depot pictures from that body (see "Depot catalogs and vehicle thumbnails"). A calendar-year change refreshes the selection and announces introductions. The rail planner checks track availability for track, bridges, tunnels and conversions.

Companies own separate road and rail replacement policies keyed by stable model IDs. `ReplacementCompatibility` is the one rule for which model may replace which: a newer model on sale this year, with the same cargo category on roads (categories partition the cargo, so this also fixes kind and cargo) and the same kind with a common cargo on rails. `SetReplacementCommand` validates with it and the depot catalog lists its targets from it, so the interface never offers a target the command rejects. The command serializer records settings and timing. A depot visit prices the trade against current resale value and validates capacity and company funds before booking it. Trains check the combined cost and length before changing any part. Parts keep their positions, running-cost registrations and cargo holds. The rail purchase day and road age determine end of life. The one-shot missing-successor flag is part of the vehicle fingerprint. Feature 014's serialization fields and compatibility defaults are described in [the persistence contract](../specs/016-vehicle-catalog-eras/contracts/persistence.md).

On the Windows Ryzen 7 160 host, .NET 10.0.15, BenchmarkDotNet ShortRun measured the 29-model availability scan at 45.27 ns (1.085 ns standard deviation), with no managed allocation. AllocationAssert also exercises depot rule evaluation. Introducing models and changing their sale windows changes the road-rules hash included by the active road and rail fixtures. The tick-4000 road replay now yields `B5F11DB067C4CF95` and the tick-3000 rail replay yields `91DDF5576E65F633`; the headless CI reference inputs retain their prior fingerprints.
The CI headless reference (50,000 independent vehicles, 10,000 ticks, zero road tiles) averaged 1.901 ms per tick and produced C0C656C5AB2D3302. This run measures the reference fleet loop; depot behavior is exercised separately by the road and rail replay fixtures.

## Save and load (014)

`Talt.Core/Saves` captures a simulation between ticks. A save has a little-endian `TALTSAVE` header, JSON listing details, a 256 × 256 RGB map overview, separately compressed 4 MiB blocks, and a section directory. XxHash3 covers the header, details, compressed thumbnail, directory and every compressed block. Listing reads the header, details and thumbnail. Loading verifies the payloads, constructs the simulation on the saved map without generating a new world, then restores system state in registry order. The client builds render voxels and restores the optional camera after loading succeeds. Headless can resume client saves.

The partial `*.Save.cs` files next to each system own its binary layout. They preserve IDs, queued commands, financial periods, PRNG streams, ordering and route work already in progress. Stable content IDs in `CNTN` resolve indices against the installed catalogs. Unknown sections and newer versions produce an explicit load status. `RAIL` and `TRAI` v2 encode uniform track, signal-block and ownership pages compactly and read dense v1 pages. The field-manifest test requires a persistence classification when a subsystem gains a field.

`RawLayout` rejects unmanaged types with padding bytes before their raw bytes reach a fingerprint or a save: padding is not initialized state and changes between runs and platforms. Types that need padding (`TileSnapshot`, `StationPiece`, `LineStop` and the `(long, int)` junction requests) are written field by field, with zero padding where the older layout had a byte, so earlier saves still read and new saves keep the same section layout.

The client's `SaveController` owns a reusable snapshot. Large games reserve capture buffers during setup. The next tick waits only for capture, including any pending routing job. Large maps copy independent sections on workers into separate buffers while the caller copies the map. Once capture joins, a background writer compresses, flushes and atomically replaces the destination from a unique temporary file in the same directory. Real unpaused time drives autosave. The load screen keeps the active simulation until its replacement is ready.

**Feature integration.** The catalog section introduced with 016 carries each company's two replacement policies in permanent model-ID order and each rail part's one-shot renewal flag. Purchase dates, rail consist order and road renewal bits travel with the units. A pre-catalog save starts with empty policies and clear flags. Era announcements derive from the restored date. CI resumes both the pre-016 and catalog fixtures for 1,000 ticks on each platform. The unchanged-data round trip also checks every section byte and continues for 10,000 ticks.

Feature 017 statistics use the `LSTA` section for posted line totals, both modal dispatch clocks, dated station and town histories, and sorted traffic counts by endpoints and mode. Loading restores open and closed traffic into sparse maps and starts per-lane counts at zero. `RVEH` v2 stores unposted road distance alongside vehicle slots and their stable IDs. `CNST` v2 stores the ledger's aligned delivery and valuation columns. Earlier saves start with unavailable historical samples and unregulated dispatch. The fixture gate loads all three save generations and advances each by 1,000 ticks; the continuation suite also covers first-stop hold and the year boundary.


**Reference measurements before feature 017 integration.** BenchmarkDotNet 0.15.8 on Windows x64, Ryzen 7 160, .NET 10.0.15. The 4096² reference seeder produced 50,000 buses, 100 trains, 8,448 stations, 538 towns and 1,378 industries. The capture contained 320,336,240 section bytes and wrote a 32,782,866-byte Deflate file. Budget comparison uses a warmed simulation and filesystem. Client voxel generation is outside the Core load time.

| Operation | Mean |
|---|---:|
| Capture at the tick boundary | 67.28 ms, 0 B allocated (five measured iterations, maximum 71.18 ms) |
| Deflate write including flush | 125.48 ms |
| Brotli quality 1 write including flush | 129.90 ms |
| Full Core load | 348.22 ms |
| Parallel tick, original game | 3.727 ms |
| Parallel tick, restored game | 4.725 ms |

Capture plus write averaged 193 ms against the 3 s target. A cold setup sample took 69.8 ms to read, verify and decompress and 420.5 ms to restore. The independent tick jobs differed by 26.8%. To control for process and calendar differences, `--compare-save-ticks` alternates original and restored days in one process after eight warmup days. Over 1,600 ticks each, the means were 3.897 ms original and 3.990 ms restored (+2.4%), with identical final fingerprints. The client listed and drew 200 saves in 339 ms, reading metadata in parallel and fetching the thumbnail on selection. The sequential steady-state allocation regression also runs on a loaded game. See the [section contract](../specs/014-save-and-load/contracts/save-sections.md) and [verification commands](../specs/014-save-and-load/quickstart.md).
## Line management and statistics (feature 017)

> Feature 023 superseded the line index, line statistics and departure intervals described here: statistics are kept
> per vehicle and summed per route, and the interval is replaced by automatic spacing. See "Per-vehicle destination
> lists (feature 023)".

F4 opens one directory with line and fleet tabs. The line index aggregates assignments for both modes, filters by mode and operating profit, and sorts with a stable ID tie-break. Fleet rows identify a vehicle by mode and stable ID. Operating status, loss and age remain independent. Selecting a row resolves that ID again before opening its individual window and moving the camera. Directory controls belong to 017; vehicle inspection, model eligibility and replacement remain with the individual vehicle and catalog features.

The retained table binds ten physical rows to the visible slice. The wheel and the scrollbar move over the full logical index. Numeric cells format into stack storage. A press followed by a row rebind cannot activate the replacement vehicle. Index refreshes follow structural changes and a one-second simulation reporting cadence.

### Simulation and reporting

- LineRegistry owns this year's and last year's operating profit, boardings and two occupancy accumulators. Each service movement contributes actual fixed-point distance multiplied by load and capacity before the stop can change its load. Road vehicles accumulate only fixed-point service distance while moving. Before a load, assignment or year change the serial phase posts the distance products to the original line. A query or fingerprint includes open journeys through one cached pass per revision across the fleet. Train movement posts the head distance once for the whole consist. Annual rotation preserves attribution across reassignment and sale.
- A replayable line command sets the target interval in game days. A ready vehicle at the first stop checks its mode's last release tick. A train and a road vehicle may leave together. Physical road occupancy, reservations and signals still govern departure movement.
- Company reporting uses the finance ledger's 24 monthly periods and all annual periods. Deliveries count final units by cargo, including deliveries with zero payment. Transfers keep their existing per-leg vehicle credits. Company value is a closing observation. Town and station charts show the latest twelve completed months, with a dated value available for each bar.
- Traffic collection counts actual completed road links and train-head traversals in canonical endpoint order, separately by mode. Road passages use compact counters indexed by lane, preserving the old endpoints when infrastructure changes. A month boundary advances the reporting period and exchanges the sparse maps. The first heatmap read combines the completed road and rail counts into canonical segments and caches the result. It computes route geometry from directed road links and rail routing with independent search state, marks interruptions at the endpoints, and draws the station simulation's catchment tiles. These layers draw under the HUD and cull geometry in 32-tile groups. The map panel shows off-screen and missing-data states and can centre a routed segment or the busiest segment. When both layers are enabled, a narrow route stripe runs over a wider heat ribbon.
- [Persistence contract for 014](../specs/017-line-management-statistics/contracts/persistence.md) lists the open and closed reporting state, dispatch clocks and stable segment identities. Render geometry, widget rows and sorting indices are derived.

### Measurements

BenchmarkDotNet, Windows x64, AMD Ryzen 7 160, .NET 10.0.15, Release. Fleet, traffic and 32-station measurements use ShortRun. The 5,000-station benchmark uses its configured 10 measured iterations. The table timings measure layout and draw-list construction on the CPU.

| Operation | Scale | Mean | Managed allocation |
| --- | --- | ---: | ---: |
| Open fleet tab and draw first frame | 50,000 service vehicles | 0.532 ms | 1.07 MiB per opening |
| Scroll, lay out and draw fleet tab | 50,000 service vehicles | 12.08 µs | 0 B |
| Collect station month | 32 station groups, 512² | 246.7 ns | 0 B |
| Collect station month | 5,000 stations and groups, 4096² | 122.4 µs | 0 B |
| Record mixed road/rail passages and close month | 50,000 links | 117.3 µs | 0 B |
| Record, close and first read of heatmap | 50,000 links | 585.2 µs | 0 B |

Station history stores group membership and five group-by-cargo columns in contiguous monthly blocks. A close uses bulk copies, so grouped stations share their observations and a later membership change preserves their past. The previous 5,000-station close rotated counters in 35 µs. The latest measurement including all observations fits the 2 ms station budget.

The six command-driven map replay fixtures include new authoritative history. Projecting those fields out of the fingerprint reproduced each old golden under both sequential and parallel ticking. The default, sequential, reference-load and Windows replay checks in the CI gate kept their existing values.

On the 4096² road reference network (50,000 buses, 7,722 lines and 8,422 depots), the pre-optimization feature measured 5.738 ms per tick with the client closed. The starting revision before feature 017 measured 5.259 ms on the same machine. A subsequent instrumented run of 2,400 ticks after 2,400 warm-up ticks attributed 2.53 ms to driving, 0.82 ms to lane removals and insertions, and 1.03 ms to serial vehicle events.

The drive phase passes a known stable lane index to the sequential insertion phase when a vehicle crosses into the lane it inspected. Each used directed lane has a 24-byte geometry record indexed by that same index. Insertion publishes its endpoint, length, speed cap, connection masks, and the index of a permitted plain continuation. A worker can copy this geometry and its successor into its vehicle-local cache while the shared records are read-only. The road-network version invalidates stale records, and an unknown successor falls back to the normal lookup. An explicit route or tail instruction still takes precedence. Occupancy, junction grants and level-crossing ownership are read live. These caches are derived and excluded from fingerprints. Since `RVEH` v2 (feature 014 integration) saves store the per-vehicle `LaneCache` and the shared `LaneGeometry` records verbatim, so a loaded game resumes with the same warm caches; v1 saves rebuild them from the road network on load.

To separate the changes from variation between BenchmarkDotNet processes, each stage also ran the identical reference world from tick 2,400 through tick 4,800 in a fresh process. The six launches used reverse orders (both, index only, baseline, then baseline, index only, both). Times are elapsed milliseconds per tick over the full 2,400-tick window, including day and month boundaries.

| Stage | First window | Second window | Mean |
| --- | ---: | ---: | ---: |
| Before the lane changes | 4.445 ms | 4.400 ms | 4.423 ms |
| Carry the stable arrival lane index | 4.250 ms | 4.523 ms | 4.386 ms |
| Also share geometry and cache the plain successor index | 3.636 ms | 3.529 ms | 3.583 ms |

The small observed change from index reuse alone is within run-to-run variation. Adding the geometry and continuation cache reduced the two-run mean by 0.804 ms relative to index reuse alone. All six runs ended with the same full-state fingerprint at tick 4,800 (`5BF55B9EC4F1DF19`).

The official Release road benchmark uses 40 ticks per iteration after warming the fleet. Its successive means were 7.632 ms before these changes, 4.149 ms with index reuse, and 6.829 ms with an initial geometry implementation that still read the shared continuation during look-ahead. Copying the continuation into the private vehicle cache on entry gave 3.514 ms. The final confirmation measured 3.921 ms (0.406 ms standard deviation, 7.62 KiB managed per tick including parallel scheduling). Both final means met the 4 ms average budget on this host. The confirmation has 0.079 ms of headroom. Neither the long-window timings nor the benchmark's iteration averages establish a worst-case per-tick bound.

## Per-vehicle destination lists (feature 023)

Every vehicle (road, rail, ship, aircraft) has its own ordered list of destinations, each a station and a stop rule;
shared lines are gone. Spec and design: `specs/023-vehicle-orders/` (research R1–R16).

- **Storage** (R1–R3). `DestinationListRegistry` (`Talt.Core.Vehicles`) interns immutable lists keyed by (owner,
  `ServiceMode`, rows), looked up by a 64-bit XxHash3 with content comparison on collisions. A vehicle holds a list id
  (−1 for none); lists are reference counted, removed at zero, and their ids reused lowest first, so the per-(list ×
  cargo) link arrays stay bounded and deterministic. At most 64 destinations per list. Editing builds the new rows and
  calls `Replace` (copy on write); a copy acquires the source's list. The hot paths keep the `StopCount(id)` /
  `StopAt(id, i)` reads of the old line registry.
- **Routes.** Vehicles of one owner and mode with exactly the same destinations share one list id, which is the
  derived *route*: it carries a number (lowest free per owner, R8) and a colour from the overlay palette by hash (R9).
  The route is what the routes window, the network overlay, cargo links and spacing group by.
- **Keeping the target** (R5). `DestinationSequence.Retarget` keeps the vehicle heading to the same station after an
  edit when that station is still in the list (the occurrence at or after the old index), otherwise the row now at its
  index; a vehicle at a stop finishes the visit only while the row still names that station.
- **Spacing** (R7). Per list the registry keeps the last departure from destination 0, a moving-average round trip
  (`(3 × rt + loop) / 4`) and an in-service vehicle count updated at every state change. A vehicle ready to leave
  destination 0 waits while `tick − lastDeparture < rt / n` (`DestinationListRegistry.Spacing.cs`), checked in the
  sequential event phase before signals, reservations and airport or lock queues. No tunables.
- **Statistics** (R6). Each system keeps `VehicleYearStatistics` (profit, passengers, freight, occupied and capacity
  distance) for this and last year per vehicle. `RouteSummaries` sums them per list off the tick path when the routes
  window refreshes (at most twice a second).
- **Cargo routing** (R10). `CollectLinks` in the three vehicle systems reports one link per (list × cargo) with the
  summed capacity and slowest speed of its vehicles, exactly as lines did; the router (feature 013) is unchanged. A
  test (`RouterDeterminismTests.AMigratedSave_BuildsTheSameLinksAndRoutes_AsBeforeTheMigration`) checks that the three
  pre-023 fixtures build the same edges and solve the same routes as the pre-023 build (`Fixtures/route-links.txt`).
- **Commands** (R4, registered in `CommandSerializer`): `editDestinations` (Add, Remove, Move, Rule, Clear) and
  `copyDestinations` (from any vehicle of the company, any kind; stations the target cannot serve are left out and
  reported). They replace the eight line commands of features 012, 015, 017 and 021 (create, delete, rename, edit
  stops, assign for each fleet, departure interval). New refusals: `no-destinations`, `nothing-to-copy`,
  `adjacent-duplicate`; the `NoOrders` status became `NoDestinations`.
- **Saves** (R11). Sections `RVEH` 3, `TRAI` 3, `IMFL` 2 (registry, per-vehicle list id, loop start and statistics)
  and `LSTA` 2 (line statistics removed). Older versions are migrated: each vehicle's old line becomes
  `Intern(owner, mode, the line's stops)` with the same stop index, so identical lines merge into one route and
  numbers are assigned in restore order; statistics start over. `LineMigrationTests` checks every vehicle of the three
  previous-version fixtures against `Fixtures/line-migration.txt`. Recorded sessions moved to format 2; a format 1
  session with commands is refused with a clear message.
- **Client** (R13). A shared `DestinationsSection` in the vehicle, train and terminal windows: numbered rows with the
  current-target marker and a rule dropdown, up/down/remove, Add (map pick mode, Esc ends), "Copy from…" (picker of
  compatible vehicles or pick on the map), Clear (click twice) and the spacing wait. While Add is on,
  `DestinationPickOverlay` rings with a plus every station of the company that `VehicleDestinations.StationProblem`
  accepts for that vehicle and that the current insertion point would not merge as an adjacent repeat (the ring under
  the cursor also shows the station's name), so only clickable stations are marked. `RoutesWindow` (F4) lists routes
  and the fleet in virtualized tables; `RouteWindow` shows one route's vehicles. The network overlay draws routes
  (`LineOverlayRouter`) with their colour and number.
- **Seeders** (R14). `VehicleSeeder` and `TrainSeeder` give the first vehicle of each pair a list with
  `editDestinations` and copy it to the rest, so the reference scenario keeps 7 722 routes. Goldens were regenerated
  on purpose (R12).

### Destination list numbers

BenchmarkDotNet (2026-12-02, AMD Ryzen 7 160, 8 cores / 16 threads, default out-of-process toolchain). "Before" is
research R15's baseline (T001, pre-023 build); the road and train ticks were also re-measured back to back against the
pre-023 build (commit 82962cf) on the same machine, alternating builds twice: road ticks at 50 000 vehicles
3.33–3.36 ms before against 5.12–5.19 ms after, trains at 5 000 1.29–1.31 ms before against 1.26–1.35 ms after.

| Benchmark | Size | Before | After | Allocated (after) |
|---|---|---:|---:|---:|
| `DemandBenchmarks.BuildProblems` (link rebuild, budget ≤ +10 %) | 50 000 buses | 3 246 µs | 2 843 µs (−12 %) | 0 |
| `DemandBenchmarks.Solve` | 50 000 | 9 831 µs | 9 657 µs | 9.8 KB |
| `DemandBenchmarks.TablesDay` | 50 000 | 280 µs | 282 µs | 0 |
| `DemandBenchmarks.Tick` | 50 000 | 3 777 µs | 5 492 µs | 12.7 KB |
| `RoadVehicleBenchmarks.Tick` (parallel) | 10 000 / 50 000 / 51 016 | 629 / 3 705 / 3 556 µs | 705 / **5 151** / 5 153 µs | 5.0 / 7.1 / 6.9 KB |
| `RoadVehicleBenchmarks.TickSequential` | 10 000 / 50 000 / 51 016 | 1 524 / 12 210 / 12 186 µs | 1 466 / 12 702 / 13 125 µs | 0.6 / 1.3 / 1.4 KB |
| `TrainBenchmarks.Tick` | 1 000 / 5 000 trains | 204 / 1 444 µs | 233 / 1 765 µs (back-to-back re-run: unchanged) | 2.0 / 3.4 KB |
| `SaveLoadBenchmarks.Capture` / `Write` / `Load` | reference | 81.8 / 136.1 / 241.0 ms | 78.5 / 105.0 / 246.1 ms | 0 / 358 KB / 645 MB |
| `DestinationBenchmarks.EditIntern` (one edit, two interns) | 200 lists | — | 0.21 µs | 84 B |
| `DestinationBenchmarks.CopyIntern` | 200 lists | — | 0.03 µs | 0 |
| `DestinationBenchmarks.RouteSummaries20000` | 20 000 buses | — | 0.28 ms | 0 |
| `DestinationBenchmarks.SpacingWait` | — | — | < 1 ns | 0 |
| `RoutesWindowBenchmarks.Open` (T052) | 20 000 buses / 200 routes | — | 0.27 ms | 122 KB |
| `RoutesWindowBenchmarks.ScrollFrame` (T052, frame budget 16.6 ms) | 20 000 / 200 | — | 0.019 ms | 70 B |

**Spacing fix after these measurements.** The 5.15 ms road tick above was traced to vehicles held for spacing: they
tried to load and leave on every tick (a station `Load` call per waiting vehicle per tick), which tripled the event
phase. They now keep the normal loading step rate while they wait (`loadIntervalTicks` for road and rail; ships and
aircraft load once more when the wait ends), covered by
`SpacingTests.AVehicleWaitingForSpacing_LoadsAtTheStepRate_AndShowsTheWaitThroughout`; goldens changed on purpose
(road and rail replays, `rich-v1` continuation, the six save continuations in `ci/golden-fingerprints.json`).
Back-to-back against the pre-023 build afterwards (alternating twice, a busier machine than the table): parallel road
tick at 50 000 vehicles 3.90–3.99 ms before against 4.49–4.52 ms after (+12–16 %, was +54 %); at 10 000 and 51 016
within noise to +15 %. The rest comes from traffic, not code: buses held at their first destination fill the bays
and queue, so with spacing about 1 750 vehicles are stuck after the warm-up instead of about 130, and emergency
turnarounds rise from 7.5 to 45 per tick. SC-001 (≤ 4 ms at 50 000) is therefore not met on this machine today
either before or after. Decision (2026-12-02): held vehicles keep waiting even when others queue behind them;
spacing stays strict and the queues are accepted. Still open as well: the 70 B a routes-window scroll frame allocates (frames should allocate nothing).
`benchmarks/baselines/` holds CI (ubuntu-latest) numbers and was not changed; the nightly job will report the change.

## Game modes, goals and settings (020)

New free games map Sandbox to the existing irreversible infinite-money flag. Career uses the normal finance rules. Recorded games and 014 saves retain their original independent finance flags. The free-game controls scale starting capital, loan limit, loan interest, running costs, construction costs and town growth. Breakdowns, inflation and industry changes can be switched individually. `Finance/Data/difficulty.json` supplies the supported percentage choices. Preview, accounting and service statistics use the effective game settings.

The two authored scenarios in `Scenarios/Data/scenarios.json` fix map parameters, seed, year and difficulty. Coal Corridor uses seed 2026 and a production-to-consumption delivery goal. Town Exchange uses seed 7. At month end, it counts distinct towns above the population threshold that actually received a passenger from another qualifying town in that month. A packed bit matrix preserves both endpoints so a population change before month end is accounted for. Road and rail final deliveries share the same hook. Transfers and debug station service earn no objective credit.

Finance rotates the ledger before the monthly evaluator and annual assessor run. Each year the assessor adds cargo income, running costs and property maintenance to determine operating profit, and reads the volume delivered to final destinations. The data file sets each target and points cap. Each result records eligibility at the time it closes. Activating infinite money cannot alter earlier assessments. Sandbox games, including no-bankruptcy Sandbox games with finite money from older recordings and saves, only earn practice results. The finance window exposes the objective and assessment history.

The optional GOAL v1 section stores effective scenario and rating rules, the open month, terminal status and annual assessments. NEWS v1 stores a 128-entry chronological ring, the publication count, the first recorded arrival flag and the delivery record. The older format initializes empty histories. Four player-level category filters control the archive and on-screen notifications. Priority selects which message to show when several events occur in one frame.

### Integration with feature 021

Preserve the additive section registrations, field manifest entries, finance hooks, locale keys and player-settings migration. Report new modes' final deliveries through the existing station/finance path and publish service arrivals and catalog introductions to the news feed. The two shipped scenarios require only road or rail. Feature 020 adds its own data resources and leaves the vehicle and rail catalog indices intact.

The pinned road and rail replay fingerprints change because news becomes simulation state. In the road replay the first recorded service arrives at tick 56 and monthly records follow at ticks 1240 and 2360. The rail replay records its first arrival at tick 524. On the 014 rich saves the first post-load arrival is at tick 413. A diagnostic hash omitting only NEWS exactly reproduced the old road, rail and all three old save continuation fingerprints.

### Feature 020 measurements

Local Windows x64 Release BenchmarkDotNet ShortRun (three measured iterations). The populated service world is measured separately from the prototype fleet.

| Operation | Mean | Managed allocation |
| --- | ---: | ---: |
| Observe a passenger arrival and evaluate the shipped town objective at month end | 37.34 ns | 0 B |
| Publish and read a news item | 7.98 ns | 0 B |
| Prototype tick, 50,000 vehicles, parallel | 1.059 ms | 3,218 B |
| Prototype tick, 50,000 vehicles, sequential | 7.241 ms | 0 B |

The matching pre-feature worktree at `bb4701d` measured 0.981 ms parallel and 7.084 ms sequential, differences of +7.9% and +2.2%. Both are within the 10% comparison threshold. The parallel prototype uses the existing parallel scheduler. The scenario and news measurement paths allocate zero bytes after warmup, independently checked with AllocationAssert.

A separate 4096 × 4096 generated world used exactly 50,000 buses, 100 trains, 538 towns, 1,378 industries and 8,448 stations on both revisions. The 020 map stage took 5.562 s and Core creation another 1.905 s. Five independent loads each restored the expected fingerprint. Mean load time was 0.710 s, maximum 0.941 s. Peak working set with one populated game and a save snapshot was 1.19 GB. These measurements exclude the client's voxel build, GPU resources and background meshing.

| Populated save, warmed | Pre-feature median | 020 median | 020 range |
| --- | ---: | ---: | ---: |
| Capture | 216 ms | 180 ms | 141–375 ms |
| Write | 258 ms | 232 ms | 159–487 ms |
| Capture and write | 494 ms | 417 ms | 300–752 ms |

Twelve samples per revision alternated execution order in four blocks. The 020 save grew by 87 uncompressed section bytes. Total save and load stayed inside the 3 s and 5 s budgets. Capture alone exceeded the separate 100 ms autosave target on both revisions.

For 2,400 ticks after 2,400 warmup ticks, 020 measured 8.560 ms mean, 35.096 ms p99 and 103.538 ms maximum. Bracketing pre-feature runs averaged 26.977 and 23.606 ms; their maxima were 203.188 and 324.022 ms. Concurrent machine load varied markedly, including a threefold change in the unmodified map-generation time. These runs exceeded the 4 ms mean and 8 ms worst-case budgets on both revisions. They establish neither an idle-machine speedup nor compliance with the tick budget.

The native client loaded the same 401-tick reference save on the integrated AMD Radeon Vulkan adapter with the medium graphics preset. The interactive check recorded a median of 29 FPS at normal speed (15 one-second samples) and 19 FPS in fast forward (29 samples). Mean reported frame times were 36.85 ms and 59.65 ms. A separate automated run drove the existing in-game speed actions on the window thread; its medians were 19 FPS and 20 FPS respectively and process working set peaked at 2.60 GB. These runs missed the 16.6 ms frame and 30 FPS fast-forward budgets. They did not isolate a rendering regression against the parent revision. The automated native client and headless runner both reached tick 2401 with fingerprint `179A391D7A8B040B`, and the client exited normally.

Two additional paired launches ran identical render probes in forward (014, 020) and reverse (020, 014) order. Each loaded its own revision’s generated save of the same world, with a stationary camera and no open UI windows. Values are median FPS across the client’s one-second reports. Both versions missed the normal 60 FPS target in both runs. The variation between launches limits attribution to the feature.

| Revision | Run order | Normal FPS | Fast-forward FPS |
| --- | --- | ---: | ---: |
| 014 | Forward | 33 | 21 |
| 014 | Reverse | 47.5 | 28 |
| 020 | Forward | 28.5 | 18 |
| 020 | Reverse | 45 | 27 |

A subsequent comparison against updated main (`a1426b1`) loaded the exact same 014 reference save in both clients. The run order was main, 020, 020, main. All four selected normal speed at tick 401, selected fast forward at tick 641 and exited at tick 2401. Median normal FPS was 54 and 54 on main, and 55 and 54.5 on 020. All four fast-forward medians were 30 FPS. Under these conditions the normal-speed shortfall against 60 FPS was already present on main, with no observed FPS loss from 020.
## Ships and aircraft (feature 021, version 2)

Water and air services share the station registry, warehouse groups, ordered line stops, cargo holds, destination routing and accounts with road and rail. Dock and airport footprints each have one station ID. A terminal next to a road stop retains its identity. The warehouse grouping rule joins transfer stock across modes, and a road or rail station touching a dock groups with it without a warehouse.

`TerminalPlanner` supplies both construction previews and command validation. A dock or airport never merges into another station (a dock only shares cargo with those touching it), so `StationRegistry.PreviewTerminal` previews its catchment as the footprint grown by the piece's radius, and the client (`ToolCatchment`) draws it while placing it, like a road stop's. A canal drag occupies a straight run of level tiles. A lock drag joins two adjacent tiles exactly one level apart, in either direction; the facility stores its low end first, and the player places each lock. A canal or lock tile that a dock uses as its access cannot be removed while the dock stands. Adding a stop to a line is refused when a ship or aircraft on that line could not use it. `WaterNetwork` overlays those changes on the natural water flags. Navigation collapses fully navigable uniform sectors to coarse nodes and uses exact steps at mixed shorelines and along artificial waterways. A route includes both endpoints. The water cache is derived and drops entries after topology edits.

`IntermodalSystem` stores integer motion in fleet slot order. Runway requests are collected before grants. Each runway alternates eligible landings and departures, ordering requests within each queue by tick and vehicle ID. A landing reserves a gate and a runway together. A take-off releases its gate when granted. Ships request exclusive lock use by arrival tick and ID. The client reads poses, station footprints and catalog data for presentation. Purchases, line assignments and construction enter the simulation command queue.

The client keeps its water overlay search workspace separate from vehicle routing. Ships and aircraft share interpolated poses between model batching and ray picking. Airport presentation places aircraft on their assigned runway and gate. The airport window reads live runway usage and both queue lengths. The line and fleet directories distinguish road, rail, ship and aircraft IDs. Model meshes and purchase previews use the same five original voxel assets (ferry, freighter, fishing boat, courier and airliner) from `Talt.ModelGen`.

**Persistence.** `TERM` holds facilities, waterways and active locks. `IMFL` holds fleet motion, cargo, runway and gate ownership, request times and dispatch clocks. The sections load after stations and lines and before destination routing. A 014 save starts with empty intermodal facilities and fleet. The catalog identity section now includes the intermodal model table. Existing scenario fingerprints omit unused water/air state.

Finance values each built facility at its configured construction price. A canal contributes once per built tile. A dock or airport contributes once for its complete footprint. Annual maintenance uses the station-piece rate per occupied tile, so the 15-tile small airport costs 1,800 per year and the 54-tile large airport costs 6,480 at base prices. The terminal maintenance schedule enters the finance fingerprint after the first terminal construction.

### Water navigation measurements

BenchmarkDotNet 0.15.8 ShortRun, in-process, Windows x64, Ryzen 7 160, .NET 10.0.15, Release. On a 4096 × 4096 sea with three peninsulas and two islands, each invocation routes 256 seeded pairs at least 1,024 tiles apart. Both measurements include writing the full tile path to the caller's reused list.

| Query | Mean | Standard deviation | Managed allocation |
| --- | ---: | ---: | ---: |
| Distinct pairs, route cache disabled | 898.3 µs | 18.9 µs | 0 B |
| Warm route cache | 1.396 µs | 0.145 µs | 0 B |

The distinct-pair mean meets the 2 ms road budget. A seeded test compares reachability with a tile flood fill, and allocation tests exercise both query paths. A client overlay owns its own search workspace and cache. The network revision invalidates both caches after a canal or lock edit.

### Airport capacity

BenchmarkDotNet ShortRun, Ryzen 7 160, Windows x64, .NET 10.0.15. Each invocation operates one airport for 100 game days under continuous mixed demand. The measurement includes runway occupancy and gate turnaround.

| Footprint | Landings / 100 days | Take-offs / 100 days | Mean CPU time / 100 days | Standard deviation | Managed allocation |
| --- | ---: | ---: | ---: | ---: | ---: |
| Small, one runway and one gate | 47 | 46 | 41.25 µs | 0.44 µs | 0 B |
| Large, two runways and four gates | 154 | 154 | 85.23 µs | 1.85 µs | 0 B |

An integration test restores a live queue with simultaneous landing and take-off operations and compares 1,000 subsequent ticks. The ferry transfer test checks destination continuity and pays once at final delivery. The recorded command scenario in `ci/sessions/intermodal-reference.json` exercises both kinds of airport, two ports and five vehicles. The three original feature 014 save fixtures retain their established continuation fingerprints. `SaveTestGames.Rich` builds two connected docks with ferries, a lock with a canal and two airports with aircraft, so every rich save and continuation test (sequential and parallel) carries ship, aircraft, runway, gate and waterway state; `rich-intermodal.talt` is the current fixture and the CI gate replays its 1,000-tick continuation on every platform. Loading refuses overlapping terminal footprints, ships or aircraft of a missing company or on a missing or foreign line, and vehicles whose home terminal is of the other mode.

### Reference generation and persistence budgets

The 4096² procedural map benchmark workload (seed 2026, Release .NET 10.0.15) took 13.542 s for terrain and 3.662 s to build the voxel world, 17.204 s combined against 20 s. The peak process working set was 666,038,272 bytes. This sample covers generation through voxel construction.

The existing SaveLoadBenchmarks fixture generated 538 towns, 1,378 industries, 8,448 stations, 50,000 buses and 100 trains. BenchmarkDotNet used the class's configured five measured iterations in separate Release processes. The 330,367,899-byte capture compressed to 35,131,377 bytes.

| Operation | Mean | Standard deviation | Allocated per operation |
| --- | ---: | ---: | ---: |
| Capture simulation state | 143.601 ms | 17.284 ms | 0 B |
| Write Deflate save and flush | 169.519 ms | 13.198 ms | 8,893,144 B |
| Load and restore simulation | 377.724 ms | 42.667 ms | 665,852,720 B |

Capture and write sum to 313.120 ms against the 3 s save budget. Restore from file is within the 5 s Core load budget. The reference fixture exercises road and rail at scale. The ship and aircraft continuation tests cover active locks, runway reservations and cargo across saves.

The 50,000-bus parallel road benchmark (40 ticks per invocation, 15 iterations) measured 8.287 ms per tick, standard deviation 0.420 ms, and 6.38 KiB allocated per tick. This run overlapped a separate 4096² save-generation process and test hosts. To observe individual tick latency, a separate probe ran the same seeded world (7,722 lines, 8,422 depots), warmed it through tick 2,400, and timed each tick through tick 4,800. Each revision ran in its own Release process.

| Final reference run | Mean per tick | Longest tick | Ticks above 8 ms | Peak process working set |
| --- | ---: | ---: | ---: | ---: |
| Main at bb4701d | 8.689 ms | 71.070 ms | 1,071 / 2,400 | 783,409,152 B |
| Ships and aircraft | 5.489 ms | 21.858 ms | 136 / 2,400 | 1,005,207,552 B |

Both exceed the 4 ms average and 8 ms worst-case tick budgets. The feature process stayed below 4 GB for this headless fixture. Two test hosts were present during baseline setup, and none were observed at the start of the feature run. Earlier reverse-order feature runs measured 9.634 and 5.989 ms per tick, while baseline runs measured 10.975 and 30.062 ms during concurrent tests or GPU reference runs. Timing varied substantially with machine load. These comparisons cannot resolve a 10% performance change between revisions.

**Client frame preparation, 021.** BenchmarkDotNet ShortRun, Windows x64, Ryzen 7 160, .NET 10.0.15. `IntermodalFrameBenchmarks.PrepareAndPick` averaged **5.717 ms** (SD 0.071 ms, **0 B** managed per operation) with 25,000 ship and 25,000 aircraft poses distributed across a 256 × 256 map. The measured CPU work prepares poses and static instances, culls models, sorts model buckets and tests one mouse ray. GPU drawing, terrain rendering and simulation ticks are measured separately.

### Full-client reference sample

The Windows client loaded the populated 4096 x 4096 save above at tick 401. The probe kept the Medium preset, a 90-tile camera distance, the saved window size and VSync setting, and disabled audio. Each speed ran for 20 seconds of warmup followed by 15 seconds of frame intervals. It set the runner speed in the test process. The player's fast-forward setting was preserved.

| Speed | Frames/s | Mean frame | Longest frame | Simulated ticks/s | Peak process working set |
| --- | ---: | ---: | ---: | ---: | ---: |
| Normal | 36.8 | 27.152 ms | 196.978 ms | 19.99 | 2,422,468,608 B |
| Fast forward | 17.5 | 57.281 ms | 118.008 ms | 37.46 | 2,489,827,328 B |

Normal simulation kept its 20 ticks/s rate. The reference client missed both the 16.6 ms normal frame budget and the 30 FPS fast-forward budget. Peak process working set stayed below 4 GB. GPU memory outside the process working set was not measured independently. The manually demonstrated 256 x 256 water/air scenario ran at 60 FPS in the normal-speed screenshot.

A second comparison used one native 014 save at tick 401 with the same 50,000 road vehicles on both revisions. Each client started in a fresh process with the settings and sampling intervals above.

| Revision | Normal FPS | Mean normal frame | Fast-forward FPS | Mean fast-forward frame | Fast-forward ticks/s |
| --- | ---: | ---: | ---: | ---: | ---: |
| 014 base (03dbf99) | 49.0 | 20.419 ms | 26.8 | 37.347 ms | 93.99 |
| 021 worktree | 58.3 | 17.141 ms | 25.8 | 38.716 ms | 95.18 |

Both revisions missed the global frame budgets on this save. The variation between the two 021 samples limits performance comparisons from a single pair of runs.
