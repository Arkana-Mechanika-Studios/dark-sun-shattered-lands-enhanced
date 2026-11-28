# Dark Sun: Shattered Lands, C# rewrite: architecture

A clean, modern C# (.NET 10) implementation of Dark Sun: Shattered Lands (DSUN.EXE 1.10), for today's Windows.
Its rules are worked out from the original program and checked against that program running as an oracle.
No game bytes are copied into the rewrite; the player supplies their own copy.

## Principles

* **Domain first.** Game concepts (characters, party, items, regions, combat, psionics, spells) are typed
  C# models with named fields. No DOS addresses, segments or raw record offsets outside Persistence
  (and the file formats in Content).
* **KISS.** The simplest structure that expresses the rule. Plain classes and records, no frameworks,
  no service locators.
* **DRY.** One implementation per rule. Shared mechanisms are extracted only when the original provably
  uses the same mechanism.
* **Single responsibility.** A type owns one concept; rules are small pure functions over state.
* **Deterministic.** All randomness comes from an injected random source reproducing the original's
  generator; wall-clock behaviour is an explicit injected policy.
* **Faithful by default, fixable by choice.** Original bugs are reproduced and marked `// BUG:`
  (`docs/ORIGINAL_BUGS.md` at the top of the repository); a fix, if one is ever offered, is the player's choice.

## Layers (dependencies point down)

```
Hosts                  DarkSun.Host.Sdl (DarkSun.exe: plays a saved region; also a region viewer)
                       DarkSun.Host.Headless (dsun-headless: verify, image, region)
        │
DarkSun.Presentation   what is drawn: indexed canvases, RegionScene (the whole-region PNG of the headless host), PNG output
DarkSun.Simulation     game flow: regions, encounters, scripts         planned
        │
DarkSun.Content        the game files: the GFF archives (RESOURCE, GPLDATA, CINE, RGNxx, SEGOBJEX)
        │
DarkSun.Core           domain model and rules (no I/O): characters, combatants, items
        ▲
DarkSun.Persistence    saved games (DARKSAVE/DARKRUN banks, CHARSAVE): the only place that knows the
                       original record layouts

DarkSun.Platform       host interfaces (video, input, audio, clock)   planned
DarkSun.Audio          the player's sound drivers in a small emulated PC                         planned
```

A project is added with its first real content, never empty.

The layer, I/O, naming and comment rules are checked by `tests/DarkSun.Architecture.Tests`; see `docs/ARCHITECTURE-RULES.md`
(rules, known exceptions, naming conventions).

## What exists (R1)

| Area | Types | Notes |
| --- | --- | --- |
| GFF archives | `GffArchive`, `GffDirectory`, `GffBuilder`, `GffTag`, `GffType`, `GffChunk` | ordinary and segmented types, index chunks; every installed archive round-trips byte for byte |
| Palettes | `Palette`, `VgaColor` | "PAL " and CPAL chunks: 256 VGA colours, 6-bit; every installed palette round-trips |
| Images | `Bitmap`, `BitmapFrame`, `BitmapSpan`, `IndexedImage` | BMP, ICON, TILE, WALL, PORT, BMA chunks: frames of run-length spans; every installed frame decodes (`dsun-headless image` writes one as PNG) |
| Fonts | `Font`, `Glyph` | FONT/100: 256 glyphs, colour remapping with transparency |
| Regions | `RegionMap` (Content), `RegionGrid`, `Placement` (Core) | RMAP tile layer, GMAP cell grid with the original flag rules, ETAB placements; `dsun-headless region` renders one |
| Objects and walls | `ObjectDefinition` (OJFF), `Walls` | placements resolve to definitions and sprites; GMAP wall indices to WALL sprites; `dsun-headless region` draws tiles, walls and objects |
| Presentation | `IndexedCanvas`, `RegionScene`, `PngWriter` | a region composed once (tiles, walls, objects) for the headless host's whole-region PNG; the SDL host draws the world with `WorldRenderer` onto the GUI session's page |
| Items and objects | `ItemDefinition` (Core), `ItemTable`, `ItemTableRow`, `ObjectCatalogue` | IT1R base stats, NAME item names, SEGOBJEX's 1,046 RDFF objects (290 creatures); every object round-trips from its typed records |
| Game state | `GameState`, `PartyMember`, `Position`, `PoolItem` (Core), `SavedGameState` (Persistence) | region, party, item pool, global flags restored from a save's bank 0 |
| Scripts (Core, slice 1) | `ScriptVariables`, `ScriptCode`, `VariableResolver`, `ExpressionEvaluator`, `ScriptCell` | the GPL variables, the code reader with its ExitScript sentinel, variable resolution and the expression evaluator, from their matched C |
| Script machine (Core, slice 2) | `ScriptMachine`, `ScriptMemory`, `ScriptLibrary` (Content) | the run loop, the 50-slot IP ring, global calls across 16 contexts, parameters, the control, compare and arithmetic opcodes (writes through result cells at the handler's width) and the GPL/MAS chunks of GPLDATA.GFF; world opcodes raise `ScriptUnsupportedException` |
| Script text and objects (Core, slice 3) | `ScriptText`, `IScriptObjects` | the packed 7-bit and byte text encodings, name strings, and complex operands (an object and a field path) read and written through `IScriptObjects`, the boundary to the object system that is not ported yet |
| Script decoder (Core, slice 4) | `ScriptDecoder`, `ScriptInstruction`, `ScriptLibrary.FieldTypes` | every opcode's operand layout as its handler reads it (Search, SetRecordField and Menu included, Search's values decided by the GPLX/1 field type table); all 250 installed GPL/MAS chunks decode exactly to their end, with every constant jump target on an instruction and every CallGlobal naming a real entry |
| Script text, world services and tools (Core, Headless) | `IScriptText`, `IScriptWorld`, `ScriptHost`, `ScriptOpcodes`, `dsun-headless script list/stats/run/survey` | the print, prompt, picture and menu opcodes through the text window interface; Request, PassTime, Wait, Sound, Music and Fight through the world interface; CopyText and LockDoorFlag; listing any installed chunk, opcode usage, running a chunk with console text, and a survey of what stops each CallGlobal entry |
| Text window (Presentation, SDL host) | `TextWindow`, `NarrationLayout`, `TextWindowRenderer`, `TextWindowArt`, `TextWindowHost`, `DarkSun --script` | the original's script text window (docs/TEXT_WINDOW.md): text gathered until END or a menu, CLOSE, menus of up to ten items paged by five, Continue and yes/no as menus, the original's wrapping, the game's own panels, frame, arrows and portrait at the traced coordinates, and its keys and mouse |
| Objects and the oracle replays (Core, Persistence, tests) | `ObjectLayout`, `ObjectStore`, `SavedObjects`, `DarkSun.Replay.Tests` | the script-visible object system: the handle catalog, five record pools and the GPLX/1 field layout, id lookup, names, field and path reads and writes with the original's side effects, loaded from a save; the original's captured calls replay exactly: 462 VM cases of 28 functions and 60 object cases of 5 functions |
| World (Core, Persistence) | `GameWorld`, `ActorTable`, `SavedWorld` | the world rules ported so far: GetRange with the original's integer distance over the actors' cached positions, the selector scan, Request kinds 19 and 20; the other requests go to the host; loaded from save blocks 1, 3, 5, 6, 7; world_get_range's 16 captured cases replay |
| World on screen (Core, Persistence, Presentation, SDL host) | `SavedWorld.Restore`, `LoadRebuild`, `WorldUpdate`, `ActorUpdatePass`, `NoncombatWalk`, `AnimationStepping`, `ActorBitmaps`, `WorldRenderer`, `GameArt`, `GameSession`, `RegionClicks`, `WorldWindow` | a save restored as the original does (saved lists, registers, triggers, decoded script references, rebuilt actors); the per-frame world update outside combat; the live scene drawn from the visible records; clicks to orders and trigger events; script text over the world (`DarkSun --save`) |
| Script events (Core) | `WorldRegisters`, `TriggerTable`, `ScriptEvents` | the engine cells behind name slots 0x20..0x2C; the trigger table (one-key, use-with, tile and box inserts and matchers, free list) filled by the ten trigger opcodes; events (talk, use, attack, look, door, use-with, move/door tile) that name their actors, bind the event tile and run the first matching trigger's script; 10 captured AttackList inserts replay |
| Actor orders (Core, Persistence) | `OrderTable`, `CatalogFreeLists`, `OrderSlotResolver`, `VisibleObjects`, `IEffectReferences`, `OrderScriptPacket` | the 48 order records and their active list, the catalog free lists, the relocation of an actor into an order slot, and the opcodes ClearVisibility, NoOrdersList, VisibleTrigger and HiddenTrigger; the idle and visibility callbacks run through `ScriptEvents` (the obstruction test and the update pass are not ported, and the effect lists the relocation rewrites are not modelled); loaded from save blocks 2 and 8; the original's captured script writer, resolver, ClearVisibility and NoOrdersList calls replay |
| Save writing (Persistence, Headless) | `SaveGame.ToArchive`, `SavedGameState.Write`, `dsun-headless save check` | a game state written back over its save (records re-encoded over the saved ones, so unmodelled fields keep their bytes; variables, region, positions); unchanged sizes are rewritten in place, so all 19 distinct saves from the oracle runs come back byte for byte; resized blocks are packed (the original's GFF allocator is not ported) |
| Game folder | `GameDirectory` | `DSUN_GAME`, else the `game` key of `dsun.local.json`; only read |
| Powers and effects (Core) | `PowerEngine` (Cast, Core, Saves, Gates, Dispatch, Deferred, Roll), `CastWrappers`, `PowerTargets`, `PowerEffects`, `EffectServices`, `AttributeRecalculation`, `GameTime`, `TimedEventQueue`, `QueuedEffectPool`, `AiPowerBook` | the cast dispatcher and its spell / psionic wrappers, the per-target engine (saves, damage, gates, descriptor effects), the deferred stack, the effect rules, the game clocks and timed events, the AI's power book; tables read from the player's DSUN.EXE (`GameWorld.LoadExecutableTables`) |
| Inventory, item use, rest, traps (Core, SDL host) | `CharacterInventory`, `ContainerInventory`, `ItemUse`, `CharacterScreens`, `InventoryState`, `Rest`, `RestCache`, `Traps`, `SkillChecks`; `CharacterScreensHost`, `GuiArt`, `CharacterScreenRenderer` | the character inventory, the six-cell container, item details and use, the statistics and inventory screens, rest and traps |
| Region travel (Core, Persistence, SDL host) | `RegionTransition`, `PartyTransfer`, `RegionRemovalServices`, `Automap`, `ViewportCaches`, `IRegionBanks`; `SavedBanks`, `RegionBanks`; `AutomapWindow` | the transition between regions with the region banks and the region master script, the party's transfer, the automap and the camera service |
| Front end (Core, Persistence, Presentation, SDL host) | `Gui*`, `TitleScreen`, `NewGame`, `GameOver`, `CharacterCreation`, `CharacterRules`, `SaveMenu`; `NewGameBank`, `SaveSlots`, `GameLoad`; `CreationRenderer`; `AppCommand`, `TitleWindow`, `CreationWindow`, `SaveMenuWindow`, `GameOverWindow` | the title and a new game, individual creation, the load and save selector with the slot files, game over |
| Spell memory, item scripts, object use (Core) | `SpellMemory`, `ItemScripts`, `ActorUse` | the party's spell and psionic memory (save blocks 19..22) and learning, the item-use services, doors and beds |
| Saved state | `SaveBlocks`, `SaveGame`, `SaveBank` | the 60-block table, SAVE chunks 60 * bank + block, the 45-byte caption |
| Characters (Core) | `Character`, `Combatant`, `ItemStack`, `Race`, `Gender`, `CharacterClass`, `Abilities`, `ClassLevel`, `Attack` | the lasting sheet, the state in play, the item pool entry; no I/O |
| Character records | `CharacterRecord` (71), `CombatantRecord` (58), `ItemRecord` (21), `RdffChain`, `RdffObject` (Content), `CharacterSave` | CHARSAVE.GFF's CHAR chains and SEGOBJEX.GFF's RDFF objects; every installed character round-trips byte for byte |

## Verification

* `tests/DarkSun.Content.Tests`: archive format (synthetic archives, segmented lookup), every installed
  archive read and written back byte for byte, the source map (`SourceMapTests`).
* `tests/DarkSun.Persistence.Tests`: the block table, the bank reader, the character records (every installed
  premade character round-trips from its typed records).
* Oracle (`oracle/`, described in `oracle/README.md`): the original program's functions run on real game states and its sessions recorded (inputs and results as numbers, offsets and hashes, never game text or pictures). `DarkSun.Replay.Tests` and `DarkSun.Host.Tests` replay the recordings against the C#, which is the proof that it plays as the original does. The programs that made the recordings and the whole-session recordings are not published.
* Lockstep host: `dsun-headless lockstep REQUEST.json RESPONSE.json` restores a `GameState` from the request's save
  (`SavedGameState`) and writes projection dsun.game-state.v1. Only the `loaded` checkpoint is supported (there is
  no C# game loop yet); other checkpoints fail. First run (2026-10-21, a party created and saved by the original, loaded through the menu): region, the four party members (identity, HP, PSP, base HP,
  XP, position), all 37 occupied item slots and 100 of the 101 global flags agree; global flag 1 is 2 in the
  original and 0 in C#, set by the game in the time it runs after loading (scripts the C# game does not run yet).

The request is written by the recorder, the C# answers it, and the recorder compares the answer with the original's own
recording; the recorder is not published (`docs/LOCKSTEP_HOST.md` has the request and response formats).

Tests that need the player's files read the game folder from `DSUN_GAME` (or `dsun.local.json`); without
them those tests pass without checking anything. Saves the tests replay are made by the original and stay on the maintainers' machines (not published; bound by hash in the contracts, found in the `saves` folder of the build output when you have them); a test that cannot find one says NOT REPLAYABLE. Build output goes to `build/`. Every C# file follows `docs/TRACEABILITY.md`. In its comments `matched C`, `functional C` and `symbolic assembly` name the form of the original's code the author read: the byte-exact C reconstruction of the original, or the named assembly listing, a separate part of the project that is not published.
