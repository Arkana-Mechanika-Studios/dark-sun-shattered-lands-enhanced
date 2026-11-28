# The oracle: what the original program did

<!-- made by the export from tools/public_export/oracle/README.md; the table is generated from the files that are here -->

This folder holds the proof that the rewrite plays like the original. An *oracle* is something that always knows the
right answer. Here it is the original program itself: its functions were run on real game states, and what went in
and what came out was written down. The tests in `tests/` run the C# on the same inputs and demand the same results.

Everything under `oracle/contracts` is a recording, called a *contract*: the C# has to keep it.

## What a recording is

A recording holds numbers and nothing the game could be rebuilt from:

* **Function cases.** One file per original function (`schema: dsun.oracle-function.v1`): the function's place in
  `DSUN.EXE` 1.10 (file offset, size, SHA-256 of its bytes, the SHA-256 of the whole executable), the memory it read
  and wrote described as named fields (type, count, segment and offset), and a list of cases, each with the values
  before the call (the inputs) and after it (the results), as numbers or hexadecimal.
* **Session scripts.** The keys and clicks fed to the original, and the state it showed after each event (a few
  hundred numbers per event, such as the clock, the region and the party), so a whole stretch of play can be replayed.
* **Hashes and offsets.** Where a recording refers to something big (a saved game, a screen), it names it by its
  SHA-256 and does not contain it.

A recording holds no game text, no picture, no sound, no memory image and no part of a game file. The export checks
this before every update of this folder (long hexadecimal values are searched for text, and every file for the
game's own sentences).

## How the tests use them

`DarkSun.Replay.Tests` and `DarkSun.Host.Tests` read the files here, set the C# up in the recorded state, run the
ported function or the recorded keys and clicks, and compare every recorded result. A single difference fails the
test, and the failure names the function and the case. A recording changes only by recording again; a test is never
loosened to fit the C#.

Some cases need the player's game folder (set `DSUN_GAME`, see the README) because the original's state includes game
data that is not in this repository. Without it those tests return with a stated reason instead of passing silently.
A few cases start from a saved game of the maintainers that is not published, named by its hash; those tests also
return with a reason when the saved game is missing. The checks that need no game and no saved game always run, in CI too.

## Why this is the proof

A reading of the original's code can be wrong in ways nobody notices: a value that wraps at 16 bits, the order of two
random numbers, a branch that is never reached in a normal game. The recordings are the original's own answers, so a
passing test means the C# gives the same answer on that input, whatever the code looks like. The more functions and
sessions are recorded, the smaller the room for a difference. `docs/verification/completeness.json` counts what is
covered, and `docs/source-map/map.csv` says which tests cover each function.

## Size

The recordings are 328 files, 78 MB as stored (many are compressed with gzip, `.json.gz`); the whole repository stays well under 150 MB.

| Folder | Files | Size | What it records |
|---|---|---|---|
| (files at the top) | 2 | 0.0 MB | text box wrapping and the text window's pixel rows |
| `actor_creation` | 17 | 11.5 MB | creating actors: the spawn and placement functions |
| `actors` | 21 | 12.5 MB | the actor table: movement, orders, animation steps |
| `allocation` | 2 | 0.0 MB | the original's memory allocator: block sizes and placement |
| `audio` | 2 | 0.1 MB | the sound driver: request sequences and the clock |
| `audio_state` | 1 | 0.1 MB | the sound driver's control state |
| `cinematics` | 4 | 2.1 MB | the story scenes: the operations the movie player performs (no frames, no sound) |
| `combat` | 6 | 3.0 MB | combat: opening, turns, attacks and the fights' recorded sequences |
| `differential` | 14 | 0.9 MB | interface functions run on the same inputs in the original and the C# |
| `entries` | 24 | 2.8 MB | function entry and exit states (indexes of the recorded calls; the memory images are not published) |
| `frontend` | 1 | 0.0 MB | the layout of the front end's records |
| `gui_edit_state` | 1 | 0.0 MB | the text box focus and caret state |
| `loader` | 9 | 3.6 MB | restoring a saved game: the world rebuilt from a save |
| `mt32` | 2 | 0.0 MB | the Roland MT-32 driver's setup and reverb messages, recorded from the original's MPU-401 port |
| `object_opcodes` | 44 | 10.5 MB | the script opcodes that read and write objects |
| `objects` | 6 | 1.1 MB | the script-visible object system: handles, records, fields |
| `playthrough` | 3 | 0.8 MB | a new game from a cold start: the keys and clicks and the state after every event |
| `powers` | 4 | 0.7 MB | spells, psionics and their effects |
| `presentation_gaps` | 2 | 0.0 MB | drawing primitives and surface geometry |
| `requests` | 19 | 9.0 MB | the script engine's world requests |
| `runtime_triggers` | 3 | 0.9 MB | the trigger table: one-key, use-with, tile and box triggers |
| `script_vm` | 97 | 6.6 MB | the script machine: the run loop, calls and opcodes |
| `step6` | 7 | 4.0 MB | inventory, item use, rest and traps |
| `unverified` | 5 | 0.7 MB | boundary cases of numeric and menu functions |
| `world_click` | 4 | 1.2 MB | clicks in the world: the orders and events they make |
| `world_dependencies` | 1 | 0.0 MB | the world's boundary conditions |
| `world_draw` | 6 | 0.0 MB | the world's draw routines (call sequences) |
| `world_frame` | 17 | 3.2 MB | the world's per-frame routines |
| `world_stops` | 4 | 2.5 MB | where actors stop: path and collision cases |

## What is not published

The programs that made the recordings (they run the original under an emulator and capture its memory), the
whole-session recordings that carry memory images, the saved games the sessions start from and the captured frames stay
on the maintainers' machines: they contain game data, and nothing of the game may be published here. What is published
is everything the public tests read. If you hold a copy of the game and want to check a recording yourself, the offsets
and hashes in each file say exactly which bytes of `DSUN.EXE` 1.10 it describes.
