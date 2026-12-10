# Settings

The program (`DarkSun.exe`, `src/DarkSun.Host.Sdl`) takes its options from three places. The strongest
wins: the command line, then the settings file, then the defaults.

## The settings file

`settings.json` beside the program (`DarkSun.exe`). When the program's folder cannot be written to (an installed copy), the file is
`settings.json` in `%LOCALAPPDATA%\DarkSunRewrite` on Windows (`~/.local/share/DarkSunRewrite` on Linux); a settings file
already there is copied beside the program the first time.
`--settings FILE`, or the environment variable `DSUN_SETTINGS`, names another file.

The launcher writes it, every key, when you press Play or Save and quit. You may also write it by hand: it is plain JSON, every key
is optional, a key the program does not know is ignored, and a value that makes no sense is skipped with a
`Settings:` line on the console and in the log; the rest of the file still counts.

```json
{ "game": "C:/Games/Dark Sun", "fullscreen": false, "scale": "fit", "integerScaling": false, "filter": "nearest",
  "aspectCorrect": false, "frameTicks": 4, "smooth": true, "quickSkip": false, "noIntro": false,
  "systemCursor": false, "sound": true, "music": true, "musicDevice": "auto", "musicVolume": 100, "mods": [],
  "newGames": "classic" }
```

## Keys and switches

Each switch that sets something has its opposite, so one run can undo what the file says.

| Key | Default | Command line | What |
|---|---|---|---|
| `game` | none | `--game FOLDER` | the folder of your game (below) |
| `fullscreen` | false | `--fullscreen`, `--windowed` | a borderless window at the desktop's size; Alt+Enter switches in the game |
| `scale` | `"fit"` | `--scale fit` or `--scale N` | `fit`: the picture fills the window; N (1 to 8): at most N times 320x200. The window opens at N times 320x200 (3 times for `fit`) and can be resized |
| `integerScaling` | false | `--integer-scale`, `--no-integer-scale` | enlarge by whole numbers only (even pixels, wider black bars) |
| `filter` | `"nearest"` | `--filter nearest`, `--filter linear` | hard pixels, or smoothed when enlarged |
| `aspectCorrect` | false | `--aspect-correct`, `--square-pixels` | show the 320x200 picture as 320x240, the shape it had on the original's 4:3 monitors |
| `frameTicks` | 4 | `--frame-ticks N` | the pace of the world: ticks of the game's 96 Hz clock between two world frames, 1 to 96 (below) |
| `smooth` | true | `--smooth`, `--no-smooth` | draw moving figures and the scrolling view between the world's frames (below) |
| `quickSkip` | false | `--quick-skip`, `--no-quick-skip` | a key ends a story scene's long hold at once (below) |
| `noIntro` | false | `--no-intro`, `--intro` | skip the opening cinematic |
| `systemCursor` | false | `--system-cursor`, `--no-system-cursor` | keep the system's mouse pointer visible over the window (the game draws its own) |
| `sound` | true | `--no-sound`, `--with-sound` | the sound effects |
| `music` | true | `--no-music`, `--with-music` | the music |
| `musicDevice` | `"auto"` | `--music-device auto`, `--music-device mt32`, `--music-device midi`, `--music-device fm` | what plays the music: `mt32` is an emulated Roland MT-32 (mt32emu) playing the game's MT-32 music, which needs your own MT-32 or CM-32L ROM files (see `mt32Roms`); `midi` is Windows' General MIDI synthesizer; `fm` is the program's own FM (OPL2) synthesizer with the game's FM timbres from `STDPATCH.AD`, which works on every system; `auto` is `mt32` when the ROMs are found, else `midi` on Windows (`fm` when Windows has no MIDI device) and `fm` on Linux. `mt32` without the ROMs plays as `auto` and says why |
| `mt32Roms` | none | `--mt32-roms FOLDER` | the folder of your MT-32 ROM files (the launcher's Sound page chooses it: Change..., or Default): any `.rom` file with `ctrl` or `control` in its name is a control ROM, `pcm` a PCM ROM, `cm32l` a CM-32L file; straight in the folder or in a subfolder `MT32` or `CM32L`, an MT-32 pair first. Without it: the `DSUN_MT32_ROMS` environment variable, else `MT32_ROMS` beside the program |
| `musicVolume` | 100 | `--music-volume N` | the music volume the game starts with, 0 to 127; the game's own options change it from there |
| `mods` | `[]` | `--mod NAME` (once per mod, in order), `--no-mods` | the mods the game plays with, first to last (a later one wins); the names of folders in the mods folder (below). The command line's list replaces the file's for that run |
| `modsFolder` | none | `--mods-folder FOLDER` | where the mods are; without it, the `mods` folder beside the program |
| `newGames` | `"classic"` | `--classic`, `--fixed` | the mode a new game starts in (the launcher's General page, **New games**): `classic` keeps the original's bugs, `fixed` corrects them; a saved game keeps its own mode (see Classic and Fixed, below) |

Options of the command line only:

| Command line | What |
|---|---|
| `--launcher` | open the launcher first (what `DarkSun Launcher.exe` does) |
| `--saves FOLDER` | where the saved games go (also the environment variable `DSUN_SAVES`) |
| `--settings FILE` | another settings file (also `DSUN_SETTINGS`) |
| `--no-cinematics` | play no story scenes |
| `--save FILE.SAV` | play that saved game at once, without the title |

### The game folder

The first of these that names a folder is used: `--game`, the environment variable `DSUN_GAME`, the settings
file's `game`, the `game` key of a `dsun.local.json` in the program's folder or one above it (meant for
developers). The folder must hold `DSUN.EXE`, `GPLDATA.GFF`, `RESOURCE.GFF` and `SEGOBJEX.GFF`; the launcher
and the start-up message say which are missing. The files are only read. The program reads the game's rules and tables
out of `DSUN.EXE`, so it checks that file: version 1.10, or the fan Russian translation of it (which changes only text),
plays; with another version the launcher says so and every start shows a warning (the game still starts).

When none is known and the game would start from its beginning, the launcher opens by itself. Its **Change...**
button opens the Windows folder picker; elsewhere paste the path (**Paste path** or Ctrl+V; a path in quotes
is fine).

### Classic and Fixed

The original has bugs: spells that never allow the saving throw they should, items whose bonus never applies, numbers
that come out wrong. **Classic** (the default) keeps every one of them, exactly as the original plays. **Fixed** corrects
the confirmed ones that have a clear intended behaviour; the list, with what each fix changes, is at the end of
[ORIGINAL_BUGS.md](ORIGINAL_BUGS.md#corrected-in-the-fixed-mode).

* The choice is made per game: the launcher's **New games** (or `--classic` / `--fixed`) sets the mode of the games you
  start from then on. A game keeps the mode it was started in, whatever the setting says later.
* A Fixed game's save gets a small file beside it (`SAVE01.SAV` and `SAVE01.MODE`). The save itself keeps the original's
  format. A save without that file, including every save the original made, plays Classic.
* The log (`playtest.log`) says which mode a game plays in.
* Some fixes correct the game's own scripts (quests and dialogue). They are made in memory, never in the game folder, and only to
  a script that is exactly the original's: if a mod has changed that script, the mod's version is used as it is and the log
  says so.

### Mods

A mod is a folder of game files, inside the `mods` folder beside the program (`DarkSun.exe`). The files keep the game's
own names (any letter case), for example `mods/Better portraits/RESOURCE.GFF`. The game reads them instead of your
installed files; your game folder is never changed, and neither is the mods folder.

* A `.GFF` file in a mod replaces only the parts (chunks) it holds: every part it lacks still comes from your installed
  file. A whole `.GFF` file edited with the community's GFF tools therefore works as it is, and a mod can also hold only
  the parts it changes (a new sprite, a new text), which is smaller and carries nothing else of the game.
* Any other file (`DSUN.EXE`, `STDPATCH.AD`, ...) replaces the installed one whole. A mod's `DSUN.EXE` goes through the
  same version check as the installed one.
* A mod may add a file the game folder lacks.
* With several mods, a later one wins where two hold the same part. The launcher's **Mods** page lists the mods folder's
  folders: click one to turn it on (it goes to the end of the order) or off, **Up** and **Down** change the order,
  **Open folder** opens the mods folder (made if missing) and **Rescan** reads it again. A new folder is off until you turn
  it on. On the command line, `--mod NAME` (repeated, in order) or `--no-mods` sets the list for one run.
* Saved games keep the original's format and go to the same saves folder; nothing in them says which mods were on, so
  they still load in the original game. Things the game copies into a save (a region's data, for example) come from the
  files it read, modded or not.
* The log (`playtest.log`) and the problem report (Ctrl+F12) list the mods that were on, with each file's size and SHA-256
  and, for a `.GFF` file, how many parts it changed or added. A mod or a file that cannot be used (a folder that is gone,
  a `.GFF` file that is not a GFF archive) is left out and named there and on the console.

* A picture in a mod that cannot be decoded (for example a sprite wider than 255 pixels packed as one span per row: the
  format counts a span's pixels in one byte) is left out and named once in the log, and the game goes on. The original
  would draw such a picture as noise.

With no mod turned on (the default), the program reads exactly your installed files.

### The pace of the world

The original's main loop has no speed limit: it draws a world frame as often as the machine allows, at most once
per tick of its 96 Hz clock, and a walking figure moves 4 pixels per frame. On a 1993 PC that was as fast as the
PC was. `frameTicks` fixes it: 4 (the default) gives 24 frames and 6 steps of the party a second; 1 is the
fastest the original's code allows (96 frames, 24 steps); 8 is the pace of the recordings the tests compare
with (3 steps). Game time, animation delays and every check against the original keep the 96 Hz clock, so this
changes only how it feels.

With `smooth` on (the default), the picture shows each figure and the view between their places in the last two
frames, at your display's rate: the game itself moves exactly as without it, one frame period ahead of the
picture. A jump of more than 24 pixels is drawn at once.

### Story scenes

The original's opening and some story scenes hold a picture for a set time during which the keyboard is not read;
a key pressed then ends the scene when the hold is over, not at once. The program does the same. `quickSkip`
ends such a hold at the key.

## Testing switches

These are for checking the program and making screenshots; a player does not need them.

| Command line | What |
|---|---|
| `--snapshot OUT.png` | a run without a window that writes the last screen as a 320x200 PNG (the launcher: 1280x720) |
| `--title start\|create\|load\|exit` | in a snapshot run from the beginning: choose that entry of the title |
| `--click X Y`, `--rclick X Y`, `--key K` | a left or right click at a screen point, a key (`esc`, `enter` or a letter) |
| `--frames N` | let N world frames pass |
| `--scene N[,N...] [--seconds S] [--hidden]` | play story scenes only (`--hidden`: without a window) |
| `--script gpl\|mas ID [ENTRY] [--save FILE] [--palette N]` | run one of the game's scripts in the text window |
| `--audible` | real sound in a snapshot run (a visible window always plays sound) |

For example, the title screen without a window:

```
DarkSun --game "C:/Games/Dark Sun" --no-intro --snapshot title.png
```

The program writes its messages to the console and, in a run with a window, appends them to `playtest.log`
([REPORTING.md](REPORTING.md)).
