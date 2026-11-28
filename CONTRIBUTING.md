# Contributing to Dark Sun Shattered Lands Enhanced

Thank you for wanting to help. This file says what the project is, how to build and test it, where help is
welcome, how a change gets in, and the rules every committed line follows. What is left to do is in
`docs/ROADMAP.md`; how the code is layered is in `ARCHITECTURE.md`.

1. [What the project is](#1-what-the-project-is)
2. [Building and testing](#2-building-and-testing)
3. [Faithfulness](#3-faithfulness)
4. [Where help is welcome](#4-where-help-is-welcome)
5. [How a change gets in](#5-how-a-change-gets-in)
6. [Rules for committed text, and the licence](#6-rules-for-committed-text-and-the-licence)
7. [Getting help](#7-getting-help)

## 1. What the project is

Dark Sun Shattered Lands Enhanced is a C# reimplementation of *Dark Sun: Shattered Lands*, SSI's 1993 role-playing game,
`DSUN.EXE` version 1.10. It is not a remake and not an emulator: the rules of the original program are
rewritten in C# and checked against the original program running.

Two rules follow and apply to every contribution:

* **You need your own copy of the game.** The program reads your installation and never writes to it.
* **Never commit game files, and never commit text or data taken from them** (script texts, item names,
  pictures, palettes, music, sound, tables copied from `DSUN.EXE` or the GFF archives). Nothing from the game
  is in this repository. A test that needs the game reads it from your installation at run time.

## 2. Building and testing

You need the .NET SDK named in `global.json`. The solution is `DarkSun.slnx`.

```
dotnet build DarkSun.slnx
dotnet test DarkSun.slnx
```

Set `DSUN_GAME` to your game folder (or put `{ "game": "C:/Games/Dark Sun" }` in a `dsun.local.json` at the
top of your checkout; it is git-ignored) to run the tests that read the game. Without it they return without
checking anything. The window needs SDL 3 (see `README.md`).

| Project | What it checks |
|---|---|
| `DarkSun.Core.Tests` | the rules, from the code |
| `DarkSun.Content.Tests` | the file formats, the source map; with the game, every installed archive |
| `DarkSun.Persistence.Tests` | saved games, written back byte for byte |
| `DarkSun.Presentation.Tests` | drawing, the GUI stack and the text window |
| `DarkSun.Replay.Tests` | the C# against cases recorded from the original (`oracle/contracts`) |
| `DarkSun.Host.Tests` | the hosts: settings, input, lockstep sessions, whole-game replays |

CI (`.github/workflows/build.yml`) builds and tests in Release on Windows and Linux without game data, so the
tests that need the game or a private recording are not exercised there. The complete check against the
original, with the recordings and the saves they start from, runs on the maintainers' machines.

## 3. Faithfulness

The original program has bugs, and they are part of the game: a bug of the original is reproduced exactly, and a
real difference from the original is a bug in our code. In the code (`docs/TRACEABILITY.md`):

* every ported operation has an `// orig:` comment with the original's coordinates and the tests that check it,
  and a row in `docs/source-map/map.csv`;
* `// DIVERGENCE:` marks a deliberate difference and says what the original does instead;
* `// UNCERTAIN:` marks a guess (a field's meaning, an unread header word);
* `// BUG:` marks an original bug that is reproduced (all of them are listed in `docs/ORIGINAL_BUGS.md`, made
  from these comments). There is no switch to fix them yet: the default game keeps them, and a fix, if one is
  ever offered, will be a choice the player makes;
* `// DORMANT:` marks a branch the original has but nothing reaches; it is kept.

A change of behaviour needs a proof of what the original does: a recorded case the tests replay, or a lockstep
session. If you cannot record one, open an issue with what you saw, and the maintainers will.

In plain words: a pull request that "fixes" a wrong formula or a skipped check of the original is not accepted,
however clearly wrong the original is. A difference from the original is a bug in our code, and making it match
is always welcome.

## 4. Where help is welcome

* **Playing it next to the original.** Play a stretch of the game here and in the original (in DOSBox) from the
  same saved game, and report every difference (`docs/REPORTING.md`). This needs no programming, only the game
  and patience, and it is what the project needs most: `docs/ROADMAP.md` lists the parts of the game no
  compared session has reached yet.
* **The screens and the input still marked `DIVERGENCE`** in the code: each says what the original does instead.
* **Sound and music**: how close the FM synthesizer sounds to the original's FM cards (play both and say where they differ), and the original's other music devices.
* **The program around the game**: a release build, the launcher, problem reports, accessibility. These never
  change what the game decides.

## 5. How a change gets in

1. **Issue first for anything non-trivial.** Say what you want to change and wait for a reply before you spend
   days on it. A typo or an obvious one-line fix may go straight to a pull request.
2. **Branch** from `main`, one branch per change.
3. **Small commits.** One idea per commit; the project builds and the tests pass at each one.
4. **Tests.** A behaviour change comes with a test. Run `dotnet test DarkSun.slnx` before you push, with
   `DSUN_GAME` set if you have the game.
5. **Pull request.** Say what changed and why, how you checked it, and whether you had the game for the tests.
   CI must pass.
6. **Review.** A maintainer reviews; expect questions about faithfulness. Push fixes as new commits.

### Commit messages

One line, starting with the area, then a colon, then what changed, in plain words, no full stop. Say "as the
original" when the point is that the behaviour now matches. Add a body when the reason is not obvious.

```
Combat: a missed swing still spends the attack, as the original
Inventory: the six-cell container scrolls by one row
Launcher: refuse a folder without SEGOBJEX.GFF and say which file is missing
```

## 6. Rules for committed text, and the licence

This applies to code, comments, tests, documents, commit messages and issues.

* **Cite the original only by its own coordinates**, such as `exe 0x2A1A6`, `sub_34DA6`, `1587:1053` or
  `DS:12E2`, and describe what the code does **in your own words**. The coordinates are places in `DSUN.EXE`
  that anyone can check against their own copy.
* **Do not copy names, comments or text from other reverse-engineering or decompilation projects,** and do not
  mention, name or credit such projects, their authors, files or revisions. If you learned something from such
  a source, re-establish it from the original's own code and write it as your own finding with its coordinate.
* **No game content**: no game bytes, text, tables, pictures or sound, in the code, the tests or the recorded
  cases. A recorded case holds numbers, hex values, offsets and hashes; anything it needs from the game is
  rebuilt from the player's files at run time and checked against its hash.
* Names in the C# are readable ordinary descriptions. Mark guesses `UNCERTAIN`, not as facts.
* Write plainly: short sentences, no marketing.

**Licence.** The project is licensed under GPL-3.0-or-later (see `LICENSE`). By sending a contribution you
agree it is published under the project's licence, and you confirm you have the right to send it.

*Dark Sun: Shattered Lands* itself belongs to its owners and is not covered by this licence; third-party
components keep theirs (`THIRD_PARTY_NOTICES.md`).

## 7. Getting help

Open an issue on GitHub for questions, bug reports and proposals. When you are unsure whether a behaviour is a
bug or the original's way, ask there first.
