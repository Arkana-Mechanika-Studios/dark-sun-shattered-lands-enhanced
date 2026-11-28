# Reporting a problem

A crash, a screen that cannot be left, or anything that plays differently from the original: please report it.
The program sends nothing anywhere; you attach the files yourself to a GitHub issue.

## How to report

1. Right after the problem, press **Ctrl+F12** in the program (any window of it: the launcher, the title, a scene,
   the game). It writes one zip file and a box tells you where (below); close the box and play on. After a crash the
   program has ended: start it again and press Ctrl+F12 on the first screen; the end of the log still holds the
   error.
2. Open a new issue on this repository and choose **Bug report**. Signing in to GitHub is needed to attach files.
3. Say what kind of problem it is (a crash, a difference from the original game, another bug), the version
   (`DarkSun --version`, also the first line of the report) and your system.
4. Say what you did, as exactly as you can: the keys and clicks from the moment you last saved. If you cannot
   make it happen again, say how it started.
5. Attach the report zip, and a screenshot of each side for a difference from the original.

## The report file (Ctrl+F12)

Ctrl+F12 is a key the original does not use. The program writes `DarkSun-report-<date>-<time>.zip` into the
`reports` folder next to the `saves` and `logs` folders (table below) and shows its path. The zip holds only:

| In the zip | What |
|---|---|
| `report.txt` | the version and the commit it was built from, your system, the command line, and the list of what follows |
| `playtest.log` | the end of the log (the last 512 KiB) |
| `settings.json` | your settings file, which includes the path of your game folder |
| `save/NAME.SAV` | the saved game you started from or last loaded or saved |

Nothing of the original game is in it, and nothing is sent anywhere: you attach the file yourself. Open the zip
and look first if you like; take out what you do not want to share (the report works without any of the files).
If no saved game exists yet, the zip has none.

## What else helps

The report holds the log, the settings and the current saved game. Attach more only if it helps: an earlier
saved game from before the problem (`SAVEnn.SAV` from the saves folder), and for a difference from the original a
screenshot of each side at the same moment (the original running in DOSBox, and this program).

Saved games hold your characters' names and nothing else about you. **Never attach files of the original game**
(`DSUN.EXE`, the `.GFF` archives, its other files), and do not paste text copied from them: this repository
may not hold any of it. A screenshot of the moment is fine.

## Where the files are

| What | Windows | Linux |
|---|---|---|
| saved games | `%LOCALAPPDATA%\DarkSunRewrite\saves` | `~/.local/share/DarkSunRewrite/saves` |
| the log | `%LOCALAPPDATA%\DarkSunRewrite\logs\playtest.log` | `~/.local/share/DarkSunRewrite/logs/playtest.log` |
| problem reports | `%LOCALAPPDATA%\DarkSunRewrite\reports` | `~/.local/share/DarkSunRewrite/reports` |

With `--saves FOLDER` the saves are in that folder and the log and the reports in the `logs` and `reports` folders beside it.

Every run with a window appends to `playtest.log`: a line with the date and the command line, a line with the version, the commit and
your system, then everything the program printed. The program never shortens the file; delete it whenever you like. After a crash the program
shows a message with the error and says where the log is; the log then holds the error's full stack.

To watch the messages while you play, start the program from a terminal.
