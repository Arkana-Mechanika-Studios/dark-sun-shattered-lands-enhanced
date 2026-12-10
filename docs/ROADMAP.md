# Roadmap

What is left before version 1.0, from the project's own counts (`docs/verification/completeness.json`) and the
differences marked in the code. The 0.9 releases already play the whole game; there is no date for 1.0 yet.

## Where it stands

As of 2026-12-07: all 1861 functions of the original's game logic are ported (1556) or replaced by the program's own services (305, such as the window, the sound card and the files). Of the ported ones, 1191 are exercised by whole-game sessions that end equal to the original's and 209 more replay cases recorded from the original; 144 are tested from the code only, and 12 have no test yet.

| Part of the game | Reached by whole-game sessions compared with the original |
|---|---|
| regions | 33 of 33 |
| scripts (dialogues, events, the regions' own programs) | 250 of 250 |
| fights | 55 of 55 |
| interface windows | 27 of 27 |
| story scenes | 13 of 13 |
| sounds | 181 of 181 |
| pieces of music | 31 of 31 |

## To be done

### Checking every function against the original

Every function of the original's game logic is ported, and every script, region, fight, window, scene, sound and
piece of music has been compared with the original in recorded sessions, most of them started from a prepared
point of the game. The first three of the story's sixteen chapters (the arena, the escape and the sewers) were also
played continuously on the original and in the program. For 1.0 the remaining functions are checked one by one:
each runs on the original's code and in the program with the same inputs, thousands of times, and the results must
be equal (the drawing routines of the graphics driver are the latest done). Anything still missing from the
recordings is listed here:

* the differences those sessions find, fixed in the C# (a bug of the original is kept).

### Optional fixes

The switch is in place (0.9.4, [SETTINGS.md](SETTINGS.md#classic-and-fixed)): **Classic**, the default, keeps the
original's bugs; **Fixed** corrects the confirmed ones that have a clear intended behaviour (the list is at the end of
`docs/ORIGINAL_BUGS.md`). The Fixed mode can also correct the game's own scripts
(quests and dialogue), changing only scripts that are exactly the original's; one script bug is corrected so far. Left
for 1.0: the other reported script bugs, each checked against the original before it is corrected.

### Mods

The mods folder is in place (0.9.4, [SETTINGS.md](SETTINGS.md#mods)): game files edited with the community's tools
(pictures, text, scripts) are used instead of the installed ones, without touching the installation. Left for 1.0:
checking against the original the code paths only a mod can reach (scene and script operations no shipped file uses).

### Sound and music

* The music is the game's General MIDI music, on Windows' MIDI synthesizer or on the program's own FM (OPL2)
  synthesizer with the game's FM timbres (the default on Linux). The FM synthesizer follows the chip's documented
  behaviour, not its exact circuit, and its volume curve and voice handling are this project's, so it sounds like
  the original's FM music but is not compared with it. The game's Roland MT-32 music plays on an emulated MT-32
  (mt32emu) with the player's own ROMs; the driver's setup and reverb messages match a recording of the original's
  MT-32 driver, but the music on the wire has not yet been compared message by message with the original's.
* The digital samples are resampled to 44.1 kHz; the original's card played them at their own rate.

### Around the game

* A full play-through by hand from the arena to the end; so far the hand checks cover the opening, the title,
  character creation and the arena's fights.

If you find something that is not listed here, please report it ([REPORTING.md](REPORTING.md)).
