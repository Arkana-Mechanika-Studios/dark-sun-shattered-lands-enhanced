# Roadmap

What is left before a first release, from the project's own counts
(`docs/verification/completeness.json`) and the differences marked in the code. There is no release
and no date yet.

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

### Playing the whole story continuously

Every function of the original's game logic is ported, and every script, region, fight, window, scene, sound and
piece of music has been compared with the original in recorded sessions, most of them started from a prepared
point of the game. The story is now being played continuously on the original and in the program, chapter by
chapter, with every difference found fixed: the first three of its sixteen chapters (the arena, the escape and
the sewers) are done. Continuous play reaches states that prepared starts do not, such as values left over in
memory from earlier events. Anything still missing from the recordings is listed here:

* the differences those sessions find, fixed in the C# (a bug of the original is kept).

### Sound and music

* The music is the game's General MIDI music, on Windows' MIDI synthesizer or on the program's own FM (OPL2)
  synthesizer with the game's FM timbres (the default on Linux). The FM synthesizer follows the chip's documented
  behaviour, not its exact circuit, and its volume curve and voice handling are this project's, so it sounds like
  the original's FM music but is not compared with it. The game's Roland MT-32 music plays on an emulated MT-32
  (mt32emu) with the player's own ROMs; the driver's setup and reverb messages match a recording of the original's
  MT-32 driver, but the music on the wire has not yet been compared message by message with the original's.
* The digital samples are resampled to 44.1 kHz; the original's card played them at their own rate.

### Around the game

* Releases: the ready-built program for Windows and Linux, with release notes and checksums, is made by CI and by
  `tools/package_release.py` (self-contained); the first published release waits for the items above.
* A full play-through by hand from the arena to the end; so far the hand checks cover the opening, the title,
  character creation and the arena's fights.

If you find something that is not listed here, please report it ([REPORTING.md](REPORTING.md)).
