# The original's bugs that are kept

<!-- made by the export from the `// BUG:` comments of the sources; do not edit by hand -->

The original program has bugs, and they are part of the game: the rewrite reproduces them on purpose, so that
it plays as the original does. Each is marked `// BUG:` in the code, on the line above the C# that reproduces
it, next to the coordinate of the original's code in `DSUN.EXE` (`exe 0x...` is a file offset, `sub_...` a
function, `DS:...` a variable of the data segment). This page collects them.

Where an entry says what the rewrite does "here", the original's result is not defined (a value left over
in memory or a register), would stop the program, or would damage memory; the rewrite then does the
nearest harmless thing. Everything else the rewrite does differently on purpose is marked
`// DIVERGENCE:` in the code instead.

| Area | Bugs kept |
|---|---|
| Content | 2 |
| Core/Audio | 3 |
| Core/Characters | 1 |
| Core/Frontend | 4 |
| Core/Scripting | 3 |
| Core/Text | 3 |
| Core/World | 21 |
| Presentation | 4 |
| total | 41 |

## Content

- `Remove`, [`DarkSun.Content/Graphics/BitmapFrameRemoval.cs:27`](../src/DarkSun.Content/Graphics/BitmapFrameRemoval.cs#L27), original: `sub_5E2AD`  
  the last step subtracts 4 from the size's low word and then subtracts the borrow from that same low word (sbb [si], 0 instead of [si+2]), so a size whose low word is below 4 (a resource of 64 KiB or more) loses one more and keeps its high word
- `Move`, [`DarkSun.Content/Graphics/BitmapFrameRemoval.cs:67`](../src/DarkSun.Content/Graphics/BitmapFrameRemoval.cs#L67), original: `sub_20B8F`, `exe 0x15F8F`, `0980:738F`  
  so a move of a single byte does nothing: removing the last frame when exactly one byte follows its slot leaves that byte where it was (found by the content-v1-3 differential campaign)

## Core/Audio

- `SetVolumes`, [`DarkSun.Core/Audio/SoundEngine.Midi.cs:46`](../src/DarkSun.Core/Audio/SoundEngine.Midi.cs#L46), original: `sub_42393`, `exe 0x37793`  
  a balance other than the default is sent with controller 7 (the volume controller) instead of controller 10, so it overwrites the volume just set and the channel's balance is never changed; the default balance is sent correctly with controller 10.
- `Start`, [`DarkSun.Core/Audio/SoundEngine.Start.cs:23`](../src/DarkSun.Core/Audio/SoundEngine.Start.cs#L23), original: `sub_41C93`, `exe 0x37093`, `sub_421F9`, `sub_42393`  
  the voice, sequence-voice and sequence paths all begin with "the slot is idle, the device type is 0 and the device type is 3", which no device type satisfies (the word at +0x32 of the descriptor is compared with 0 and then with 3), so they never run: a voice sound does nothing at all, and neither does a sequence. The paths are kept as written, behind FmPathOpen.
- `FmPathOpen`, [`DarkSun.Core/Audio/SoundEngine.Start.cs:64`](../src/DarkSun.Core/Audio/SoundEngine.Start.cs#L64)  
  both comparisons read the same word, so the conjunction is false for every device type (the original's source evidently meant "type 0 or type 3").

## Core/Characters

- `RaisePsionicPoints`, [`DarkSun.Core/Characters/CharacterRules.cs:324`](../src/DarkSun.Core/Characters/CharacterRules.cs#L324), original: `DS:11A0`  
  the wisdom byte added from the 0x12C table is read from the record DS:11A0 names, not from the member's (the test of 15 or more is the member's)

## Core/Frontend

- `DeleteSaved`, [`DarkSun.Core/Frontend/CharacterRoster.cs:191`](../src/DarkSun.Core/Frontend/CharacterRoster.cs#L191), original: `sub_5F5D1`, `exe 0x54AC1`, `sub_71419`, `DS:0389`  
  the entry is the one at the selected row without the scroll position, so a scrolled list deletes another character; the file is not closed again when no chunk holds the id
- `Labelled`, [`DarkSun.Core/Frontend/CreationSheet.cs:27`](../src/DarkSun.Core/Frontend/CreationSheet.cs#L27), original: `3931:004B`, `3931:004A`  
  the label is copied to 3931:004B (_mechanic_item_49e63f) but the terminator is written at 3931:004A + length (_mechanic_item_e17f53), one byte early, so it replaces the label's last character (a label of one character becomes empty); kept, as the original shows it (differential oracle, contracts/differential/inventory-creation-v1-23, 4,080 cases; the unpublished C reconstruction's symbol tables)
- `RedrawWindows`, [`DarkSun.Core/Frontend/GuiManager.Windows.cs:143`](../src/DarkSun.Core/Frontend/GuiManager.Windows.cs#L143), original: `sub_36F13`, `exe 0x2C313`  
  the active window is the bottom window after the chain, not the one that was active before; the original does not restore it.
- `State`, [`DarkSun.Core/Frontend/GuiWindowList.cs:43`](../src/DarkSun.Core/Frontend/GuiWindowList.cs#L43), original: `sub_36AF6`, `exe 0x2BEF6`  
  the call passes a null window to the lookup, which answers null for it at once, so the original always returns 1 and the two other answers are never reached; the branches are kept as the original has them (DORMANT: they would run if the lookup were given a window)

## Core/Scripting

- `Menu`, [`DarkSun.Core/Scripting/ScriptMachine.Menu.cs:32`](../src/DarkSun.Core/Scripting/ScriptMachine.Menu.cs#L32), original: `exe 0xB265`, `exe 0xCB5B`  
  the original has this fault too: a menu with no enabled item is asked forever, as no answer is one of its items. The crash run reaches it only by entering GPL 69:1 and 72:1 (the endgame talk) out of their story state; the original's empty menu, polled with no key, was recorded there (recorded-session stages cr16-gpl069-e1-fatal and cr16-gpl072-e1-fatal, 2026-11-22).
- `SetContext`, [`DarkSun.Core/Scripting/ScriptMachine.cs:423`](../src/DarkSun.Core/Scripting/ScriptMachine.cs#L423), original: `sub_15344`, `exe 0xA744`  
  the original has this fault too (the four stub entries named below recurse without end in the game's own data); its 16 contexts overrun and the run ends in vm_fatal.
- `ReadBytes`, [`DarkSun.Core/Scripting/ScriptText.cs:64`](../src/DarkSun.Core/Scripting/ScriptText.cs#L64), original: `exe 0xC50B`, `exe 0xD13B`  
  the decoder means to rotate each byte left by two but masks the carried bits away, so it shifts instead; no byte decodes to 3 and every such text runs to 299 characters. The installed scripts do not use this encoding.

## Core/Text

- `Format`, [`DarkSun.Core/Text/PrintfFormatter.cs:211`](../src/DarkSun.Core/Text/PrintfFormatter.cs#L211)  
  the store jumps back to the test of the current character without stepping past the 'n', so the 'n' is written to the output as if it were ordinary text.
- `Pad`, [`DarkSun.Core/Text/PrintfFormatter.cs:438`](../src/DarkSun.Core/Text/PrintfFormatter.cs#L438)  
  the right-hand padding of a left-justified field is the conversion letter ('d' for "%-5d"), not a space.
- `Pad`, [`DarkSun.Core/Text/PrintfFormatter.cs:439`](../src/DarkSun.Core/Text/PrintfFormatter.cs#L439)  
  a string is copied whole up to its zero byte whatever the precision; the precision only decides how much padding the field gets.

## Core/World

- `Rewrite`, [`DarkSun.Core/World/ActorEffects.cs:139`](../src/DarkSun.Core/World/ActorEffects.cs#L139), original: `exe 0x77336`  
  the loop takes the first record whose owner is not below the old handle without comparing it with the old handle, so every effect of an owner above it is renamed to the new handle too (the recorded cases have no effects: unconfirmed in play)
- `Work`, [`DarkSun.Core/World/ActorUpdatePass.cs:123`](../src/DarkSun.Core/World/ActorUpdatePass.cs#L123), original: `DS:669F`  
  both coordinates are read from the target's Y (cached word +11 at DS:669F), never its X; the distance below is therefore measured to the tile (Y, Y) for orders on a target. Kept as the original has it
- `AreaCollectors`, [`DarkSun.Core/World/Combat/AreaCollectors.cs:168`](../src/DarkSun.Core/World/Combat/AreaCollectors.cs#L168), original: `sub_63F89`, `exe 0x59969`  
  the swap that orders the corners is wrong: when x1 is above x2 the first test leaves x1 in both x slots and puts x2 in the register that holds the top edge (y1), so the rectangle becomes the column x1 and a top edge of x2; the second test swaps the top and bottom edges through that register. Reproduced as the original runs it (it is DS-free, so no flag is needed)
- `Resolve`, [`DarkSun.Core/World/Combat/AttackResolver.cs:149`](../src/DarkSun.Core/World/Combat/AttackResolver.cs#L149), original: `sub_62639`, `exe 0x58019`  
  the weapon template of an unarmed first pass is the stale local [bp-4], the residue UnarmedTemplateResidue of a party attack
- `ToHitModifier`, [`DarkSun.Core/World/Combat/CombatRules.cs:251`](../src/DarkSun.Core/World/Combat/CombatRules.cs#L251), original: `sub_6362A`, `DS:1669`  
  the race-6 range clause reads its weapon from the entry before the attack list: for a halfling attacker beyond 0x1C with a list, sub_6362A(-1) answers -1, so the item index is the word at list - 6, the item's word +10 indexes the template rows (DS:1669) and a nonzero word 0 there gives +1
- `SpendMoves`, [`DarkSun.Core/World/Combat/CombatWalk.cs:181`](../src/DarkSun.Core/World/Combat/CombatWalk.cs#L181), original: `sub_63726`, `exe 0x59106`, `DS:055C`  
  the caller passes direction -1 when the route has no direction; the cost is then read from the byte below the local table, the high byte of the saved handle (0 for handles below 256)
- `CanHold`, [`DarkSun.Core/World/GameWorld.Items.cs:130`](../src/DarkSun.Core/World/GameWorld.Items.cs#L130)  
  the original has this fault too: it reads the kind of a handle past the catalog from whatever follows it. GPL 62:5749 gives to handle 32766 with no giver, and the original's Give returns 0 there (recorded-session stage cr16-gpl062-e5749-fatal, 2026-11-22); here a handle past the catalog holds nothing.
- `Walk`, [`DarkSun.Core/World/Inventory/ItemScripts.cs:56`](../src/DarkSun.Core/World/Inventory/ItemScripts.cs#L56), original: `sub_14320`, `exe 0x9720`  
  the second key is compared only for the use-with list's first node (the test is "the node is the use-with list's head"), so a later use-with node whose second key is the id is not found
- `Open`, [`DarkSun.Core/World/InventoryParts/ActionMenu.Open.cs:63`](../src/DarkSun.Core/World/InventoryParts/ActionMenu.Open.cs#L63), original: `DS:9CDC`  
  nothing in the original puts a window that is open already back to the position asked for; the tail only shows the cursor and clears DS:9CDC
- `CombatReactions`, [`DarkSun.Core/World/OrderPath.cs:412`](../src/DarkSun.Core/World/OrderPath.cs#L412), original: `sub_636D2`  
  sub_636D2 takes a handle, and the original passes the combat record's index for the enemy and the mover; they agree only where the handle and the index are equal
- `Redraw`, [`DarkSun.Core/World/PartyScreens/QuickSpellPanel.cs:90`](../src/DarkSun.Core/World/PartyScreens/QuickSpellPanel.cs#L90), original: `sub_5FFBC`  
  the permission for a psionic power is asked for the index 0xB2E + the power, not the power: the original adds the icon offset to the register before it subtracts 0x8A for the call (sub_5FFBC asks for the power itself). The question is asked as the original asks it
- `Redraw`, [`DarkSun.Core/World/PartyScreens/QuickSpellPanel.cs:123`](../src/DarkSun.Core/World/PartyScreens/QuickSpellPanel.cs#L123)  
  the icon is already added when the permission is asked for (see above)
- `CellNodes`, [`DarkSun.Core/World/PartyScreens/SecondaryOwnerCells.cs:40`](../src/DarkSun.Core/World/PartyScreens/SecondaryOwnerCells.cs#L40), original: `DS:9408`, `sub_8AE3A`  
  with such a counterpart the cells name rows of an empty owner graph, so they offer item 0 (or the rows an earlier shop left) for sale (found by screens/cr16-screen-odd-counterpart-cells-c1)
- `BeforeRemove`, [`DarkSun.Core/World/Powers/EffectServices.cs:201`](../src/DarkSun.Core/World/Powers/EffectServices.cs#L201), original: `sub_80BCF`, `exe 0x7872F`, `exe 0x78963`  
  kind 69 reads the effect record at position 69, the kind itself, not the record being removed: the original indexes the list by the kind (the record may lie past the list's end, where the bytes are whatever stood there; here a zeroed or stale record)
- `Reachable`, [`DarkSun.Core/World/Powers/EffectTrail.cs:113`](../src/DarkSun.Core/World/Powers/EffectTrail.cs#L113), original: `sub_2443B`, `sub_7DFBA`  
  the original lets a blocked cell through when its occupied flag "is 1" (cmp ax, 1 after sub_2443B), but sub_2443B returns the masked bit, 0 or 0x20, never 1: the exception never applies, so every blocked cell stops the trail (checked against sub_7DFBA's disassembly, 2026-11-21)
- `static`, [`DarkSun.Core/World/Powers/PowerEngine.Gates.cs:19`](../src/DarkSun.Core/World/Powers/PowerEngine.Gates.cs#L19), original: `sub_82929`, `exe 0x7A6D5`  
  with a nonzero creature word the stale race word is taken as the target's handle, so a target with handle 8 is "race 8"
- `VisibleBox`, [`DarkSun.Core/World/Powers/PowerEngine.VisibleBox.cs:23`](../src/DarkSun.Core/World/Powers/PowerEngine.VisibleBox.cs#L23), original: `sub_63F89`  
  the swap that orders the corners is wrong, as in AreaCollectors.Rectangle (sub_63F89): when x1 is above x2 the first test leaves x1 in both x slots and puts x2 into the register that holds the top edge, so the box becomes the column x1 with the top edge x2; the second test then orders the top and bottom edges through that register. Reproduced as the original runs it
- `NearbyOthers`, [`DarkSun.Core/World/Powers/PowerPredicates.cs:104`](../src/DarkSun.Core/World/Powers/PowerPredicates.cs#L104), original: `DS:669D`  
  the original passes the x word twice (it reads DS:669D for the y argument too)
- `Check`, [`DarkSun.Core/World/Resting/SkillChecks.cs:35`](../src/DarkSun.Core/World/Resting/SkillChecks.cs#L35), original: `sub_87DFD`, `exe 0x801BD`  
  the best score starts at 0 and only a strictly smaller (unsigned) score replaces it, so the best stays unset and the roll is always actor 0's
- `AdjustBonus`, [`DarkSun.Core/World/Resting/SkillChecks.cs:126`](../src/DarkSun.Core/World/Resting/SkillChecks.cs#L126), original: `3FB7:000A`, `3FB7:000E`  
  the equipment test is given the scratch words in the order (3FB7:000A, 3FB7:000E): its slot list starts at the item id 0x7D5, which is not below 13, so the test finds nothing unless the words that follow say otherwise; the lists are walked as written
- `Insert`, [`DarkSun.Core/World/TriggerTable.cs:96`](../src/DarkSun.Core/World/TriggerTable.cs#L96), original: `exe 0xCD25`  
  with the pool full nothing is linked, and the packet overwrites the node the walk stopped at (kept)

## Presentation

- `XorLine`, [`DarkSun.Presentation/SurfacePainter.Xor.cs:26`](../src/DarkSun.Presentation/SurfacePainter.Xor.cs#L26), original: `sub_212B5`, `exe 0x166B5`  
  the pixels go through the exclusive-or of XorPixel, so a second drawing does not erase columns 1 to 3 of a group (see XorPixel)
- `XorPixel`, [`DarkSun.Presentation/SurfacePainter.cs:75`](../src/DarkSun.Presentation/SurfacePainter.cs#L75), original: `sub_21758`, `exe 0x16B58`  
  the exclusive-or is a read-modify-write through the video memory with the read map left at plane 0 and only the map mask set to the point's plane, so the byte read is the group's first pixel, not the point: a point in columns 1 to 3 of its group becomes that first pixel exclusive-ored with the value, and drawing the rubber band a second time does not erase it there (the differential campaign vga-v1-1-2 observed this in every such case)
- `DrawWrappedText`, [`DarkSun.Presentation/TextEngine.Wrap.cs:36`](../src/DarkSun.Presentation/TextEngine.Wrap.cs#L36), original: `sub_1FB9B`, `exe 0x14F9B`, `exe 0x1519B`, `exe 0x151DA`  
  when the last word of a text is too wide for a line the break is taken at the terminating zero, and the justify routine then draws on past the text looking for a space; the original runs through whatever memory follows, here the first word ends at the end of the buffer
- `MenuPage`, [`DarkSun.Presentation/TextWindow.cs:116`](../src/DarkSun.Presentation/TextWindow.cs#L116), original: `DS:1F0B`, `sub_85A5A`, `DS:5502`  
  the paging position is never reset, so the first paging of a menu starts from where the previous menu left it (kept)
