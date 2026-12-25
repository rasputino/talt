# Transit & Logistics Tycoon (TALT)

[![CI](https://github.com/rasputino/talt/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/rasputino/talt/actions/workflows/ci.yml)

An original transport management game with a voxel art style and support for very large maps.

## Status

Early stage project: a technical prototype renders a voxel terrain with a road grid and
thousands of simulated vehicles, using WebGPU.

- [Vision](docs/VISION.md): goals, scope and technology.
- [Architecture](docs/ARCHITECTURE.md): how the code is organized.
- [Spec Kit guide](docs/SPECKIT_GUIDE.md): roadmap and prompts to implement the full game with Spec Kit.

## Save and load

Open the pause menu with Esc to save or load a named game. F5 writes the quick save and F9 restores it. A loaded game opens paused at the saved camera. Autosaves count real minutes of unpaused play. Set the interval and number of slots in Settings. The load menu lists saves in the player's application data folder under `TALT/saves`.

```sh
dotnet run --project src/Talt.Client -c Release -- --load game.talt
dotnet run --project tools/Talt.Headless -c Release -- run --map-text T2-256x256-s7-r50-h28-w25-l7 --ticks 6000 --save game.talt
dotnet run --project tools/Talt.Headless -c Release -- load game.talt --ticks 1000 --checkpoint-every 100 --save continued.talt
```

## Building and running

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) and a GPU with Vulkan,
Metal or DirectX 12 support.

### Commands

```
dotnet build
dotnet test
dotnet run --project src/Talt.Client -c Release -- [chunks-per-side] [vehicles] [seed] [options]
dotnet run --project tools/Talt.Headless -c Release -- run --ticks 10000
dotnet run --project tools/Talt.Headless -c Release -- run --ticks 4000 --map-text T2-512x512-s7-r50-h28-w25-l7
dotnet run --project benchmarks/Talt.Benchmarks -c Release -- --filter * --job short
dotnet run tools/audio/generate-audio.cs   # regenerate the original audio assets (optional)
```

Example: `dotnet run --project src/Talt.Client -c Release -- 16 20000` shows a 512 × 512 map with
20 000 vehicles.

### Starting the client

- Without game arguments the client opens on the main menu (new game, load game, settings, report a bug,
  credits, quit).
- Any game argument (map size, vehicles, seed, `--record`, `--print-fingerprint-at`, `--play`)
  starts a game straight away.
- New map from the command line (seed, size, roughness, height, water, sea level; the settings
  text is printed so a map can be shared):

  ```
  dotnet run --project src/Talt.Client -c Release -- --map 1024x512 --seed 7 --water 35
  ```

- New Game offers free Career and Sandbox games with customizable difficulty, and two fixed
  scenarios. Open Finance (F2) to see scenario progress and annual rating components. Turning on
  infinite money permanently marks future results as practice. The pause menu opens Company News
  and its category filters.

### Client options

General:

| Option | Effect |
| --- | --- |
| `--start-year <year>` | Starting year |
| `--language <code>` | Language (this run): `en`, `es`, `de`, `fr`, `it`, `pt-BR`, `nl`, `sv`, `da`, `nb`, `fi`, `hu`, `tr`, `pl`, `cs`, `ru` or `uk` |
| `--ui-scale <0.75–2>` | Interface size (this run) |
| `--graphics low\|medium\|high` | Graphics quality (this run) |
| `--unlock-fast-forward` / `--lock-fast-forward` | Unlock or lock fast forward (saved in your settings) |
| `--record [file]` | Record the session |
| `--no-audio` | Start silently, for CI and machines without a sound device |

Camera and time of day:

| Option | Effect |
| --- | --- |
| `--day-night` | Enable the day/night cycle |
| `--time-of-day <0-1>` | Initial time of day |
| `--camera <x,z>` | Initial camera position |
| `--zoom <distance\|max>` | Initial camera distance |

Debugging and measuring:

| Option | Effect |
| --- | --- |
| `--print-fingerprint-at <tick>` | Print the simulation fingerprint at a tick |
| `--stats` | Show render statistics from the start |
| `--measure-effects [seconds]` | Measure graphics effect costs, then exit |
| `--ui-test-windows <n>` | Open sample windows to measure the interface |
| `--road-grid <spacing>` | Lay a full road grid every `<spacing>` tiles, to check the frame rate with a dense network |

Towns (feature 008):

| Option | Effect |
| --- | --- |
| `--town-names mixed\|english\|spanish` | Town name style (also on the new-game screen) |
| `--town-size small\|normal\|large` | Town size (also on the new-game screen) |
| `--town-service <0–100>` | Debug: counts that percentage of every town's passengers and mail as transported each month, so towns grow before stations exist |

Stations (feature 010):

| Option | Effect |
| --- | --- |
| `--station-service <0–100>` | Debug: every station's cargo counts as served and that percentage of the waiting cargo is collected every five days, so cargo flows before vehicles exist |
| `--seed-stations <n>` | Debug: builds up to n bays beside industries and town roads at the start, as recorded commands |
| `--station-service-pays` | Debug: pays the automatic station service for a 40-tile trip |

The headless runner takes `--station-service` and `--seed-stations` too and prints a station summary.

Economy (client and headless runner):

| Option | Effect |
| --- | --- |
| `--sandbox` | Infinite money and no bankruptcy |
| `--inflation` | Rising prices and payments |
| `--infinite-money` | Infinite money |

The headless runner reports cash, loan, company value, income and expenses.

Road vehicles (feature 012):

| Option | Effect |
| --- | --- |
| `--seed-vehicles <n>` | Debug: bus bays on a 40-tile lattice, a depot beside each, routes between neighbouring connected bays and up to n buses, at most eight per route, as recorded commands; turns infinite money on |
| `--check-overlaps` | Debug: checks after every tick that no two vehicles overlap in a lane; the client pauses with a message, the headless runner stops with exit code 1 |

The headless runner also takes `--road-grid <spacing>` and prints a vehicle summary and the
average tick of the run's second half.

Railways (feature 015):

| Option | Effect |
| --- | --- |
| `--seed-trains <n>` | Debug: racetrack loops with two stations, one-way path signals, a depot and up to eight trains each, levelling sloping land under a loop first; turns infinite money on; cannot be combined with `--seed-vehicles`, since both predict station and vehicle ids from the same unbuilt map |
| `--check-overlaps` | Also checks that no two trains share a tile |

## How to play

### Interface

The top bar shows money, date and speed buttons. The toolbar on the left opens settings and the
other tools. Clicking the map selects the tile, road, vehicle, industry or town under the cursor;
industries have their own information window with production, acceptance, recipes and last
month's figures.

The toolbar has one construction column per category (terrain, roads, stations, rail and
terminals). The buttons of the first column show a column and hide the open one, so the left edge
stays narrow, and a key still selects a tool whose column is hidden.

### Construction

Hover to see a green/red preview with the cost, drag over an area, release to build, `Esc` or the
right button to cancel. Building works while paused.

| Key | Tool |
| --- | --- |
| `PageUp` / `PageDown` | Raise / lower land |
| `L` | Level |
| `X` | Clear trees and demolish anything the company built (roads, track and signals, stations, depots and terminals, each with the rules of its own removal) |
| `Backspace` | Undo the last construction for a few seconds |
| `G` / `H` | Bus stop / truck stop (a drive-through stop on a straight road, a bay beside one; the preview shows the catchment and the cargo received and accepted) |
| `K` | Warehouse (`Shift+K` changes its size: small, medium, very large) |
| `4` | Rail station (opens a small options window for platforms, platform length and orientation) |
| `J` | Depot |
| `P` | Rotate the placement 90°; the preview follows at once |
| `I` / `R` / `M` | Track / road / motorway; each opens a path options window: automatic routing (the default) or a fixed direction (north–south, east–west and the two diagonals: the drag's end snaps onto that line and one straight run is built, refused at the first obstacle), and free 90° turns for L-shaped routes |
| `Shift+P` / `Shift+L` | Cycle the path direction / toggle free 90° turns |

Track may turn 90° on a single tile (a sharp corner, used only where a gentle curve does not fit
unless free turns are on); trains slow down on corners (`rail.json` `sharpCorners`), as road vehicles
do on 90° turns.

Clicking a station opens its window with waiting cargo, ratings, last month's figures, the
catchment toggle and renaming.

### Road vehicles and destinations

1. Build a depot (`J`) beside a road and open it to buy a bus or truck.
2. In the vehicle window's Destinations section press "Add" and click your stations in order
   (`Esc` ends), set each stop's loading rule, then start the vehicle. "Copy from…" gives it the
   destinations of another of your vehicles; each vehicle can then be edited on its own.
3. Vehicles with exactly the same destinations form a numbered route, and their departures from
   the first destination are spaced automatically. `F4` opens the routes and fleet directory: sort
   routes by profit or load factor, open a route to see its vehicles, or select a fleet row to
   locate its vehicle.

The Map layers button shows physical routes, station catchments and traffic from the last complete
month. The heatmap first becomes available on February 1 in a new game.

### Ships and aircraft (feature 021, version 2)

- Select a shore tile for a dock or a level area for an airport.
- Open the terminal to buy a vehicle, choose its cargo and give it destinations at compatible
  terminals.
- Trace straight canals on level land. Drag from the low tile to the adjacent high tile to place
  a lock.
- Small airports have one short runway and one gate. Large airports support long-runway aircraft,
  two simultaneous runway operations and four gates.
- Fishing boats carry fish from coastal fishing banks to food plants.

### Default keys

All keys can be changed in Settings → Key bindings.

| Key | Action |
| --- | --- |
| `Space` | Pause |
| `1` / `2` / `3` | Speed ×1 / ×3 / ×8 |
| `F` | Fast forward (once unlocked) |
| `N` | Add a vehicle |
| `Delete` | Remove the last vehicle you added |
| `Shift+Delete` | Close all windows |
| `F10` | Settings |
| `F3` | Render statistics |
| `Esc` | Close window / pause menu |
| Mouse, `WASD` / arrows, `Q` / `E` | Camera |

### Settings and audio

Settings (language, currency, interface size, display, audio volumes and mute) are saved in your
user profile. Audio starts in the main menu, follows the camera with countryside, water and town
ambience plus nearby vehicle engines, and plays a playlist of CC0 music; settings has
separate master, music, effects and ambient volumes.

### Headless runner

`Talt.Headless` runs and replays simulations without a window (`run`, `replay`). `run --map-text
<T2-...>` generates the map and its industries; a run without it stays map-less and keeps the
pre-009 fingerprints. See the [headless contract](specs/001-simulation-foundation/contracts/headless-cli.md).

`showcase` builds a large sandbox save that looks like a long-running game, for testing and demos: a
4096 × 4096 map (by default) with buses in every town, intercity roads with coaches and mail vans, trucks,
passenger and freight trains (some electric), ferries, freighters, fishing boats and aircraft, all built
with ordinary player commands. It then runs the game (`--days`, 240 by default) and saves it:

```sh
dotnet run --project tools/Talt.Headless -c Release -- showcase --save "%APPDATA%/TALT/saves/Big network.talt" --days 365
```

It also takes `--name`, `--start-year` (1985 by default) and the map options of the `map` command.

## Inspiration

The gameplay is inspired by classic transport tycoon games. This project contains no code,
graphics, sounds, music or text from any of those games. Everything is written and created from scratch,
except the third-party components and public-domain music listed below.

## License

This project is **source-available, not open source**. It is licensed under the
[PolyForm Strict License 1.0.0](LICENSE.md):

- You may read the code and use it for personal, noncommercial purposes.
- You may not distribute it, modify it, create derivative works or use it commercially.

All rights not expressly granted are reserved by the author.

Copyright © 2026 Pablo León Manzano. All rights reserved.

### Third-party components

- [Noto Sans](https://github.com/notofonts/noto-fonts) (interface font), Copyright 2018 The Noto
  Project Authors, licensed under the [SIL Open Font License 1.1](src/Talt.Client/Ui/Font/OFL.txt).
  The font is bundled with the game and is not covered by the PolyForm licence above.
- [StbTrueTypeSharp](https://github.com/StbSharp/StbTrueTypeSharp) (font rasterizer), MIT or
  Unlicense.
- [.NET](https://github.com/dotnet/runtime) (runtime and libraries), [Silk.NET](https://github.com/dotnet/Silk.NET)
  (windowing, input and WebGPU bindings), MIT; [wgpu-native](https://github.com/gfx-rs/wgpu-native)
  (WebGPU implementation), MIT or Apache 2.0; [GLFW](https://www.glfw.org) (window and input), zlib.
- [JAJ.Packages.MiniAudioEx](https://github.com/japajoe/MiniAudioExNET) / [miniaudio](https://miniaud.io)
  (audio engine and cross-platform native output), MIT No Attribution / Unlicense. Native binaries
  are bundled for Windows, Linux and macOS, x64 and arm64; no external installation is required.
  The game falls back to silence when no output device is available.
- [NumPy](https://numpy.org) and [SciPy](https://scipy.org) (BSD-3-Clause),
  [python-soundfile](https://github.com/bastibe/python-soundfile) (BSD-3-Clause, bundling
  libsndfile, LGPL-2.1) and [python-soxr](https://github.com/dofuuz/python-soxr) (LGPL-2.1): the
  recording import script only, not shipped with the game.
- **Original audio assets**: the interface and construction sounds (`effects/*.wav`) were
  synthesized for TALT by `tools/audio/generate-audio.cs`; no samples come from another game or
  library. They are covered by the project licence and can be
  regenerated deterministically with `dotnet run tools/audio/generate-audio.cs`.
- **Recorded engine and ambient sounds** (`effects/engine-*.flac`, `ambient/*.flac`): excerpts of
  field recordings published on [Freesound](https://freesound.org) under
  [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) (public domain; no attribution
  required, recordists credited in the game anyway). Each source, its author and its Freesound page
  are listed in `tools/audio/recordings.json` and shown in the game (main menu → Credits; the data
  is in `src/Talt.Client/Audio/Data/sound-credits.json`). `tools/audio/import_recordings.py` turns the downloaded
  recordings into seamless loops (see its header for the steps and `tools/audio/requirements.txt`
  for its dev-only Python packages).
- **Music**: the tracks in `src/Talt.Client/Assets/Audio/music` were downloaded from
  [OpenGameArt](https://opengameart.org) and are dedicated to the public domain under
  [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/). CC0 needs no attribution, but the
  authors are credited in the game (main menu → Credits); the data is in
  `src/Talt.Client/Audio/Data/music-credits.json`.
  The files are shipped unchanged.

  | Track | Author | Length |
  |---|---|---|
  | [Detour](https://opengameart.org/content/detour) | Zane Little Music | 4:11 |
  | [Another August](https://opengameart.org/content/another-august) | cynicmusic | 3:27 |
  | [Freeway Fumes](https://opengameart.org/content/freeway-fumes) | Zane Little Music | 3:20 |
  | [Wednesday Night [Funk Fusion]](https://opengameart.org/content/wednesday-night-funk-fusion) | Zane Little Music | 2:57 |
  | [Midnight Cruiser](https://opengameart.org/content/midnight-cruiser) | Zane Little Music | 2:24 |
  | [Slow Stride](https://opengameart.org/content/slow-stride) | isaiah658 | 2:11 |
  | [Barriers](https://opengameart.org/content/barriers) | Zane Little Music | 2:57 |
  | [Empty Stretch](https://opengameart.org/content/empty-stretch) | Zane Little Music | 2:21 |
