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
  "systemCursor": false, "sound": true, "music": true, "musicDevice": "auto", "musicVolume": 100 }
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
