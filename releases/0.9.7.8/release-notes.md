# Dark Sun Shattered Lands Enhanced 0.9.7.8

Dark Sun Shattered Lands Enhanced 0.9.7.8 is Dark Sun: Shattered Lands in a new program, running natively on today's Windows and Linux, with no DOSBox needed. It plays the whole game, and every part of it has been compared with the original. Please play it and tell us what you find.

**You need your own copy of Dark Sun: Shattered Lands** (the DOS release, version 1.10, with `DSUN.EXE` and its `.GFF` files). Nothing from the game is included: the program reads your installation and never changes it. Dark Sun: Shattered Lands (c) 1993 SSI / TSR. This is an unofficial fan project, not affiliated with, endorsed or supported by the game's rights holders.

## New in 0.9.7.8

* Inventory: picking up, placing or swapping an item in a cell now changes the cursor and the cells' highlight frames at once, as in the original, instead of when the screen is next drawn.
* Inventory: the DROP button works. With an item held, it puts the item on the ground where the character stands and gives back the normal cursor, as in the original. Before, it did nothing.

## New in 0.9.7.7

* Inventory: moving a held item over the other items no longer leaves pieces of the cells' highlight frames behind or damages the items' pictures. Thanks to ViiMaster for the report, the log and the saves.
* Leaving the inventory with the PARTY button or Tab no longer leaves an hourglass cursor over the command bar: the game stays paused under the bar, as in the original, until the bar is closed. Thanks again to ViiMaster.

## New in 0.9.7.6

* With a body's or a chest's loot window open, a click on the playfield works as in the original: holding an item and clicking a party member gives the item to that character, and any other click closes the loot window and goes on to walk or act. Before, the click was ignored. Thanks to ViiMaster, whose report (#14) led to this.

## New in 0.9.7.5

* The cursor no longer stays an hourglass: while the command bar was open, moving the pointer over the Dark Sun icon at the top left and off again left the hourglass in place. While the game is paused the icon now ignores the pointer and clicks, as in the original. This also closes a way to open a screen underneath the command bar, which could leave the party unable to move after the bar was closed. Thanks to ViiMaster for the report, the log and the saves.
* The Load and Save screens draw their list in the original's colours again: light grey text, with the selected slot in red. Thanks again to ViiMaster.
* An item picked up from a body or a chest keeps its cursor when the pointer moves onto the playfield, instead of turning back into the arrow. Thanks to ViiMaster.
* A screen opened while a body's or a chest's loot window is open now stays on top of the loot window, as in the original.

## New in 0.9.7.4

* The title music no longer plays on over the opening scene and the first fight: the next music now stops it, as in the original.
* At Create Characters, right-clicking a party portrait opens the original's menus again: EDIT, NAME, REMOVE and CLASSES for a character, NEW, ADD and CANCEL for an empty slot. NAME puts the character's name in the name box.
* The music slider in the options opens at the volume of the music that is playing, instead of at 0.
* The buttons along the bottom of the statistics and inventory screens close the screen before they open the next one, so no buttons or fields from the old screen are left on top, and the game menu opens in front of the other windows.
* On the inventory screen, Tab, the F-keys and the letter keys work as in the original.
* Pressing Escape while the character view is open no longer stops the game with an error ("The main window is not set").
* Thanks to cygnastudios-dev for the report, the log and the save.

## New in 0.9.7.3

* Creating a second character no longer stops the game with an error ("GFF directory offsets out of range"). With some installations the saved-characters file was left unreadable after the first character was saved; it is now written correctly after every change. If you hit this before, delete CHARSAVE.GFF from the saves folder (not the game folder) once: the program makes a fresh copy, and the characters saved in the broken file cannot be recovered. Thanks to cygnastudios-dev for the report, the log and the file.

## New in 0.9.7.2

* Closing the statistics or inventory screen no longer leaves its help line active: before, a fight after the screen was closed could stop the game with an error ("The main window is not set") when the mouse moved. Thanks to ViiMaster for the report, the log and the saves.

## New in 0.9.7.1

* Going back into the sewers from the arena no longer leaves the game stuck behind the question "Do you go into the sewers?": the question now closes when the party arrives, as in the original. The same applies wherever a question or text is still open when the party is moved, a fight ends or a level is gained. Thanks to ViiMaster for the report and the saves.

## New in 0.9.7

* The game menu's Collapse Party button no longer stops the game with an error. Thanks to ViiMaster for the report.
* Pointing at a button in the game menu or the USE screen shows its name on the text line at the bottom again, as in the original. Thanks again to ViiMaster.
* Inventory: EXIT also closes an item's details window opened with the right mouse button, and closing a chest while holding an item leaves the game in the same mode as the original.
* Statistics screen: clicking a weapon line opens its details beside the line instead of in the corner of the screen.
* The game over screen and the text entry dialogs behave exactly as in the original.
* Cutscenes: a scrolling picture stays inside its window, a scene that changes the screen mode keeps its colour cycling, and a wipe with no previous edge draws as in the original.
* Music: when two instrument records match, the first one is used, as in the original, and the previous music is released before the default music is loaded.
* A game script that does not finish starting no longer stops later scripts from starting.
* Behind these fixes: 99.7% of the game routines the program carries over have now been run side by side with the original on test cases, and most of the fixes above are differences those checks turned up.

## New in 0.9.6

* Loading a saved game from the title screen stops the title music, instead of playing it under the music of the area you load into. Thanks to ViiMaster for the report.

## New in 0.9.5

* Attacking an object such as a wheel, rather than a creature, no longer stops the game with an error. Thanks to ViiMaster for the report and the saves.
* Fixed mode corrects its first bug in the game's own scripts: coming back to the Lava Rifts ranger after the ranger's scene ran the hermit's script instead of the ranger's. The correction is made in memory only, never in your files, and is skipped when a mod has changed that script. Fixed now corrects 47 of the original's bugs; Classic still plays the original exactly.

## New in 0.9.4

* Mods: a `mods` folder beside the program. Each mod is a folder of game files (edited with the community's GFF tools: pictures, text, scripts) that the game reads instead of your installed ones, which are never changed. A `.GFF` file in a mod replaces only the parts it holds; a later mod wins over an earlier one. The launcher's new **Mods** page turns them on and off and sets their order (also `--mod NAME` and `--no-mods`); the log and the problem report list the mods in use. With no mod turned on, nothing changes.
* Classic or Fixed: the launcher's **New games** choice (also `--classic` and `--fixed`). Classic, the default, plays the original exactly. Fixed corrects 46 of the original's confirmed bugs, such as saving throws that were never allowed and an item bonus that never applied. Each game keeps the mode it was started in; saves keep the original's format.
* A picture in a mod that cannot be decoded is left out and named in the log, instead of stopping the game.
* Cancelling a target with the right mouse button no longer uses up the spell or item, as in the original.

## New in 0.9.3

* Shops: the MORE button turns to the shop's next page of goods, and SELL sells the item you hold (neither worked before). Clicking one of the shop's goods keeps the shop panel open, as in the original.
* The inventory and statistics screens are shown again when a pop-up over them closes.
* The fan Russian translation of the game is recognised: its `DSUN.EXE` changes only text, in place, so the program reads it as version 1.10. No version warning, and the interface messages come from the translated file.

## New in 0.9.2

* Character creation works on a player's computer: the creation screen and the game's interface text looked for the game folder only where a developer's machine names it, not in the folder chosen in the launcher, so clicking an empty slot did nothing and some labels showed placeholders in square brackets. If creation still cannot open, the log says why.
* The character roster no longer keeps pieces of the creation screen around its edges after you leave creation.
* The black screen between the arena's opening scene and the arena is about 2.5 seconds instead of about 7 (the music change waited for the scene's music to fade out with nothing on screen).

## New in 0.9.1

* The mouse cursor shows again on the character roster and the character creation screen reached from the title (it was drawn and then covered every frame, so creation looked unresponsive).
* The launcher fills its window when you enlarge or maximise it.
* The log names what plays the music and the sound effects, and notes when Windows refuses the MIDI synthesizer, so a report says why the music is silent.
* The program reads the game's rules and tables out of `DSUN.EXE`, so it needs version 1.10 (the GOG copy). It now checks that file: with another version the launcher's game line says "Other version.", and every start shows a warning (the game still starts). If you see the warning, please tell us where your copy comes from.
* The log and the problem report (Ctrl+F12) record the size and SHA-256 of your `DSUN.EXE`.
* The `.sha256` files now end their line with a plain line feed, so `sha256sum -c` reads them on Linux.

## What it is

The game's program rewritten in C#. It is not a remake and not an emulator: each rule is rewritten from the original's code and checked against recordings of the original, and the screens, sounds and music are the original's, read from your copy. The original's own bugs are kept (listed in `docs/ORIGINAL_BUGS.md` of the repository), so the game plays as it did.

## What works

* The opening, the title, character creation, the arena and the world: walking, talking, scripts and story scenes, the inventory, psionics and spells, combat, saving and loading.
* The original's in-game menu (save, load, quit), its keys and its mouse, its windows and pop-ups.
* Sound effects, and the music on an emulated Roland MT-32 (with your own MT-32 ROM files), on Windows' General MIDI synthesizer, or on the program's own FM (Sound Blaster) synthesizer, which plays the game's FM instruments and works on every system.
* Smooth movement (on by default), full screen and enlarging options; with smooth movement off the figures step as they did in the original.

## How far it is checked

* Every one of the original's 1861 game functions is ported or replaced by the program's own services (the window, the files, the sound card). Most are checked against recordings of the original: whole-game sessions that must end exactly as the original's did, and single functions replayed with the original's inputs.
* Every part of the game has been compared with the original in recorded sessions: all 250 scripts, all 33 regions, all 55 fights, the 27 windows, the 13 story scenes, the 181 sounds and the 31 pieces of music. Most of these sessions start from a prepared point of the game rather than from continuous play.
* The first three of the story's sixteen chapters (the arena, the escape and the sewers) have also been played continuously on the original and in the program, and end in the same state.
* So far the opening, the title, character creation and the arena have been played by hand.

## Not yet the original's

* The MT-32 music is set up as the original's driver does (checked against a recording of it), but the music itself has not yet been compared message by message with the original's. The FM music is the program's own synthesizer, made from the chip's documentation; it has not been compared with a recording of a real Sound Blaster.
* Digital sounds are resampled to 44.1 kHz; the original's card played them at their own rate.
* The Linux package is experimental: it has been built but not yet played on Linux.

The full list is `docs/ROADMAP.md` in the repository.

## Getting started

1. Download `DarkSunShatteredLandsEnhanced-0.9.7.8-win-x64.zip` (Windows) or `DarkSunShatteredLandsEnhanced-0.9.7.8-linux-x64.tar.gz` (Linux, experimental) and unpack it into a folder of its own. On Linux, unpack with `tar xzf DarkSunShatteredLandsEnhanced-0.9.7.8-linux-x64.tar.gz` so that `DarkSun` stays executable.
2. Start `DarkSun Launcher.exe` (`./DarkSun-Launcher` on Linux). The launcher asks for your game folder (the one with `DSUN.EXE`), the display and sound settings and, on its Sound page, the folder of your MT-32 ROM files if you have them (no ROM comes with the program; `MT32_ROMS/README.txt` says which files); press Play. The settings are kept for the next start, and `DarkSun.exe` started directly goes straight to the game. On Linux, `./install-desktop-entries` adds the launcher to your application menu.
3. If you like, check the download against its `.sha256` file.

You do not need to install .NET. On Linux the program needs the SDL 3 library (`libsdl3-0` where the distribution has it) if the package does not carry it. Your saved games go to a folder of their own, never into the game folder.

## Music

`musicDevice` in the settings (or `--music-device` on the command line) chooses what plays the music: `midi` (Windows' General MIDI synthesizer), `fm` (the FM synthesizer, every system) or `auto` (MIDI on Windows, FM on Linux). `docs/SETTINGS.md` lists every setting and key.

## Reporting a problem

Tell us about a crash, something that looks or sounds wrong, or anything that plays differently from the game you remember. Press **Ctrl+F12** in the program: it packs a report (version, log, settings and your current saved game) into one zip and says where it is. Nothing is sent by itself; attach the zip to an issue on the repository. `docs/problems.md` in the package has the details, and `DarkSun --version` prints the version.

## Files

| File | |
|---|---|
| `DarkSunShatteredLandsEnhanced-0.9.7.8-win-x64.zip` | Windows x64: `DarkSun Launcher.exe`, `DarkSun.exe` (one file: the .NET runtime is inside) and `SDL3.dll`, `LICENSE`, `THIRD_PARTY_NOTICES.md`, `docs/SETTINGS.md`, `docs/problems.md`, these notes |
| `DarkSunShatteredLandsEnhanced-0.9.7.8-linux-x64.tar.gz` | Linux x64 (experimental): `DarkSun-Launcher`, `install-desktop-entries`, `DarkSun`, the SDL 3 library when the build carries it, the same documents |
| `*.sha256` | the SHA-256 checksum of each package |

The program is free software under the GPL-3.0-or-later (`LICENSE`); the components it carries and their licences are in `THIRD_PARTY_NOTICES.md`.
