# The original's bugs that are kept

<!-- made by the export from the `// BUG:` comments of the sources; do not edit by hand -->

The original program has bugs, and they are part of the game: the rewrite reproduces them on purpose, so that
it plays as the original does. Each is marked `// BUG:` in the code, on the line above the C# that reproduces
it, next to the coordinate of the original's code in `DSUN.EXE` (`exe 0x...` is a file offset, `sub_...` a
function, `DS:...` a variable of the data segment). This page collects them.

They are kept in the **Classic** mode, the default. The **Fixed** mode (the launcher's **New games**, or
`--fixed`) corrects the confirmed ones that have a clear intended behaviour; they are listed at the end of
this page, and marked `// FIX(id):` in the code beside the `// BUG:` they correct.

Where an entry says what the rewrite does "here", the original's result is not defined (a value left over
in memory or a register), would stop the program, or would damage memory; the rewrite then does the
nearest harmless thing. Everything else the rewrite does differently on purpose is marked
`// DIVERGENCE:` in the code instead.

| Area | Bugs kept |
|---|---|
| Content | 2 |
| Core/Audio | 3 |
| Core/Characters | 2 |
| Core/Frontend | 5 |
| Core/Scripting | 4 |
| Core/Text | 3 |
| Core/World | 48 |
| Presentation | 4 |
| total | 71 |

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
- `PsionicBonusPastTable`, [`DarkSun.Core/Characters/CharacterRules.cs:380`](../src/DarkSun.Core/Characters/CharacterRules.cs#L380)  
  the psionic bonus tables stop short of the highest scores: intelligence 22 gives nothing, intelligence 23-25 and the other scores past their table read the next table's bytes

## Core/Frontend

- `DeleteSaved`, [`DarkSun.Core/Frontend/CharacterRoster.cs:191`](../src/DarkSun.Core/Frontend/CharacterRoster.cs#L191), original: `sub_5F5D1`, `exe 0x54AC1`, `sub_71419`, `DS:0389`  
  the entry is the one at the selected row without the scroll position, so a scrolled list deletes another character; the file is not closed again when no chunk holds the id
- `Labelled`, [`DarkSun.Core/Frontend/CreationSheet.cs:27`](../src/DarkSun.Core/Frontend/CreationSheet.cs#L27), original: `3931:004B`, `3931:004A`  
  the label is copied to 3931:004B (_mechanic_item_49e63f) but the terminator is written at 3931:004A + length (_mechanic_item_e17f53), one byte early, so it replaces the label's last character (a label of one character becomes empty); kept, as the original shows it (differential oracle, contracts/differential/inventory-creation-v1-23, 4,080 cases; the unpublished C reconstruction's symbol tables) / <param name="fixedMode">the Fixed mode (<see cref="GameplayMode.Fixed"/>): the label keeps its last character</param>
- `RedrawWindows`, [`DarkSun.Core/Frontend/GuiManager.Windows.cs:143`](../src/DarkSun.Core/Frontend/GuiManager.Windows.cs#L143), original: `sub_36F13`, `exe 0x2C313`  
  the active window is the bottom window after the chain, not the one that was active before; the original does not restore it.
- `State`, [`DarkSun.Core/Frontend/GuiWindowList.cs:43`](../src/DarkSun.Core/Frontend/GuiWindowList.cs#L43), original: `sub_36AF6`, `exe 0x2BEF6`  
  the call passes a null window to the lookup, which answers null for it at once, so the original always returns 1 and the two other answers are never reached; the branches are kept as the original has them (DORMANT: they would run if the lookup were given a window)
- `MaterialPenalty`, [`DarkSun.Core/Frontend/Sheet/DamageLine.cs:89`](../src/DarkSun.Core/Frontend/Sheet/DamageLine.cs#L89)  
  the line leaves out the damage adjustment of a weapon of a weak material, which the attack and the inventory line both apply

## Core/Scripting

- `All`, [`DarkSun.Core/Scripting/ScriptFixes.cs:23`](../src/DarkSun.Core/Scripting/ScriptFixes.cs#L23)  
  the Lava Rifts ranger's re-armed sight trigger names entry 86 of GPL 100, the hermit's handler, where the region script registers the ranger at entry 445 GPL 100 @0x684 (1668): ClearVisibility of the ranger (-21), then VisibleTrigger 86, 100, -21, 7. Entry 86 is written for the hermit (-81: it clears the hermit's sight trigger and gives the Iron Necklace), and the hermit's own re-arm at 0x68F names the same entry; MAS 27 registers the ranger at GPL 100 entry 445. The re-arm replaces that registration (one sight script per creature), so every later approach to the ranger plays the hermit's scene. FIX(lava-rifts-ranger-hermit): the re-arm names entry 445, the ranger's own handler (the entry operand is the 2-byte form 00 56 -> 01 BD).
- `Menu`, [`DarkSun.Core/Scripting/ScriptMachine.Menu.cs:32`](../src/DarkSun.Core/Scripting/ScriptMachine.Menu.cs#L32), original: `exe 0xB265`, `exe 0xCB5B`  
  the original has this fault too: a menu with no enabled item is asked forever, as no answer is one of its items. The crash run reaches it only by entering GPL 69:1 and 72:1 (the endgame talk) out of their story state; the original's empty menu, polled with no key, was recorded there (recorded-session stages cr16-gpl069-e1-fatal and cr16-gpl072-e1-fatal, 2026-11-22). FIX(ShowMenu-no-enabled-item): a menu with no enabled item is not asked; the script goes on after it
- `SetContext`, [`DarkSun.Core/Scripting/ScriptMachine.cs:423`](../src/DarkSun.Core/Scripting/ScriptMachine.cs#L423), original: `sub_15344`, `exe 0xA744`  
  the original has this fault too (the four stub entries named below recurse without end in the game's own data); its 16 contexts overrun and the run ends in vm_fatal.
- `ReadBytes`, [`DarkSun.Core/Scripting/ScriptText.cs:65`](../src/DarkSun.Core/Scripting/ScriptText.cs#L65), original: `exe 0xC50B`, `exe 0xD13B`  
  the decoder means to rotate each byte left by two but masks the carried bits away, so it shifts instead; no byte decodes to 3 and every such text runs to 299 characters. The installed scripts do not use this encoding. / <param name="code">the script's bytes</param> / <param name="buffer">the text, 300 bytes</param> / <param name="fixedMode">the Fixed mode (<see cref="GameplayMode.Fixed"/>): the decoder rotates</param>

## Core/Text

- `Format`, [`DarkSun.Core/Text/PrintfFormatter.cs:211`](../src/DarkSun.Core/Text/PrintfFormatter.cs#L211)  
  the store jumps back to the test of the current character without stepping past the 'n', so the 'n' is written to the output as if it were ordinary text.
- `Pad`, [`DarkSun.Core/Text/PrintfFormatter.cs:438`](../src/DarkSun.Core/Text/PrintfFormatter.cs#L438)  
  the right-hand padding of a left-justified field is the conversion letter ('d' for "%-5d"), not a space.
- `Pad`, [`DarkSun.Core/Text/PrintfFormatter.cs:439`](../src/DarkSun.Core/Text/PrintfFormatter.cs#L439)  
  a string is copied whole up to its zero byte whatever the precision; the precision only decides how much padding the field gets.

## Core/World

- `UnusedSlot`, [`DarkSun.Core/World/ActorBitmaps.cs:144`](../src/DarkSun.Core/World/ActorBitmaps.cs#L144), original: `sub_30BA6`, `exe 0x25FA6`  
  the 300 slots are given back only when a region is entered, so once a visit has used them all no new picture is drawn
- `Rewrite`, [`DarkSun.Core/World/ActorEffects.cs:139`](../src/DarkSun.Core/World/ActorEffects.cs#L139), original: `exe 0x77336`  
  the loop takes the first record whose owner is not below the old handle without comparing it with the old handle, so every effect of an owner above it is renamed to the new handle too (the recorded cases have no effects: unconfirmed in play)
- `Work`, [`DarkSun.Core/World/ActorUpdatePass.cs:131`](../src/DarkSun.Core/World/ActorUpdatePass.cs#L131), original: `DS:669F`  
  both coordinates are read from the target's Y (cached word +11 at DS:669F), never its X; the distance below is therefore measured to the tile (Y, Y) for orders on a target. Kept as the original has it
- `ShotsLeft`, [`DarkSun.Core/World/AttackReach.cs:57`](../src/DarkSun.Core/World/AttackReach.cs#L57), original: `sub_281AE`, `exe 0x1D5AE`  
  only a count of 0 passes, so after a first shot (one that killed, leaving the pointer on the field) the pointer says the archer cannot shoot although shots remain
- `static`, [`DarkSun.Core/World/Combat/AreaCollectors.cs:196`](../src/DarkSun.Core/World/Combat/AreaCollectors.cs#L196), original: `sub_63F89`, `exe 0x59969`  
  the swap that orders the corners is wrong: when x1 is above x2 the first test leaves x1 in both x slots and puts x2 in the register that holds the top edge (y1), so the rectangle becomes the column x1 and a top edge of x2; the second test swaps the top and bottom edges through that register. Reproduced as the original runs it (it is DS-free, so no flag is needed)
- `Resolve`, [`DarkSun.Core/World/Combat/AttackResolver.cs:149`](../src/DarkSun.Core/World/Combat/AttackResolver.cs#L149), original: `sub_62639`, `exe 0x58019`  
  the weapon template of an unarmed first pass is the stale local [bp-4], the residue UnarmedTemplateResidue of a party attack
- `AmmunitionLimit`, [`DarkSun.Core/World/Combat/AttackResolver.cs:575`](../src/DarkSun.Core/World/Combat/AttackResolver.cs#L575)  
  the round's blow count (which includes the shots already made) is cut to the arrows still left, so an archer with no more arrows than shots who kills with an early shot cannot shoot its remaining arrows: the count is reached and its attacks for the round are over
- `ForgottenEffectOwner`, [`DarkSun.Core/World/Combat/CombatEnd.cs:156`](../src/DarkSun.Core/World/Combat/CombatEnd.cs#L156), original: `sub_66F8D`, `exe 0x5CEBD`  
  the effect is removed from the caster's own list with the carrier's serial, so an effect on another (Share Strength) stays and an unrelated effect of the caster with the same serial may go instead
- `ToHitModifier`, [`DarkSun.Core/World/Combat/CombatRules.cs:251`](../src/DarkSun.Core/World/Combat/CombatRules.cs#L251), original: `sub_6362A`, `DS:1669`  
  the race-6 range clause reads its weapon from the entry before the attack list: for a halfling attacker beyond 0x1C with a list, sub_6362A(-1) answers -1, so the item index is the word at list - 6, the item's word +10 indexes the template rows (DS:1669) and a nonzero word 0 there gives +1
- `SpendMoves`, [`DarkSun.Core/World/Combat/CombatWalk.cs:181`](../src/DarkSun.Core/World/Combat/CombatWalk.cs#L181), original: `sub_63726`, `exe 0x59106`, `DS:055C`  
  the caller passes direction -1 when the route has no direction; the cost is then read from the byte below the local table, the high byte of the saved handle (0 for handles below 256)
- `RightCancelCommits`, [`DarkSun.Core/World/Combat/Targeting.cs:208`](../src/DarkSun.Core/World/Combat/Targeting.cs#L208), original: `sub_25A37`, `exe 0x1AE37`, `sub_7ADE4`, `sub_8BD65`  
  the cancel never commits, so a power of several shots (Hold Person among them) stopped after its first shot keeps its memorised slot
- `EquipsBeforeFirstRound`, [`DarkSun.Core/World/Combat/TurnOrder.cs:138`](../src/DarkSun.Core/World/Combat/TurnOrder.cs#L138)  
  so a creature of the game whose weapons and armour are carried in its pack defends without its armour, at its base armour class (10 for most), until its first turn with a target; the party members (handles 0 to 4) wear what the player put on them
- `TrackAt`, [`DarkSun.Core/World/CombatMusicTable.cs:39`](../src/DarkSun.Core/World/CombatMusicTable.cs#L39), original: `3931:0263`, `3931:0277`, `3931:028B`, `sub_6CA7A`  
  the track bytes are read with the ids' word index (2 * index), so every creature but the first gets another's track or a byte past the list
- `CanHold`, [`DarkSun.Core/World/GameWorld.Items.cs:130`](../src/DarkSun.Core/World/GameWorld.Items.cs#L130)  
  the original has this fault too: it reads the kind of a handle past the catalog from whatever follows it. GPL 62:5749 gives to handle 32766 with no giver, and the original's Give returns 0 there (recorded-session stage cr16-gpl062-e5749-fatal, 2026-11-22); here a handle past the catalog holds nothing.
- `Walk`, [`DarkSun.Core/World/Inventory/ItemScripts.cs:56`](../src/DarkSun.Core/World/Inventory/ItemScripts.cs#L56), original: `sub_14320`, `exe 0x9720`  
  the second key is compared only for the use-with list's first node (the test is "the node is the use-with list's head"), so a later use-with node whose second key is the id is not found
- `Open`, [`DarkSun.Core/World/InventoryParts/ActionMenu.Open.cs:63`](../src/DarkSun.Core/World/InventoryParts/ActionMenu.Open.cs#L63), original: `DS:9CDC`  
  nothing in the original puts a window that is open already back to the position asked for; the tail only shows the cursor and clears DS:9CDC
- `ShowsBlowCount`, [`DarkSun.Core/World/InventoryParts/DiceText.cs:48`](../src/DarkSun.Core/World/InventoryParts/DiceText.cs#L48), original: `sub_7B7A1`, `exe 0x72AB1`, `DS:1D46`, `DS:1D54`  
  only a count above two is told, so a single half blow (a slowed character's one attack in two rounds) reads as a whole attack
- `ShownBlows`, [`DarkSun.Core/World/InventoryParts/DiceText.cs:55`](../src/DarkSun.Core/World/InventoryParts/DiceText.cs#L55), original: `sub_7B7A1`, `exe 0x72AB1`, `DS:1D46`, `DS:1D54`  
  the DAM lines of the inventory and the statistics sheet tell the character's own count, whatever Haste or Slow does to it in a fight
- `CountWeightAt`, [`DarkSun.Core/World/MonsterEncounters.cs:145`](../src/DarkSun.Core/World/MonsterEncounters.cs#L145), original: `exe 0x80DC6`  
  the scan index is one past the match, so the count is worked out from the weight of the next pair of the row (and from a later row's first pair when an earlier row held the monster)
- `CombatReactions`, [`DarkSun.Core/World/OrderPath.cs:412`](../src/DarkSun.Core/World/OrderPath.cs#L412), original: `sub_636D2`  
  sub_636D2 takes a handle, and the original passes the combat record's index for the enemy and the mover; they agree only where the handle and the index are equal
- `Redraw`, [`DarkSun.Core/World/PartyScreens/QuickSpellPanel.cs:90`](../src/DarkSun.Core/World/PartyScreens/QuickSpellPanel.cs#L90), original: `sub_5FFBC`  
  the permission for a psionic power is asked for the index 0xB2E + the power, not the power: the original adds the icon offset to the register before it subtracts 0x8A for the call (sub_5FFBC asks for the power itself). The question is asked as the original asks it
- `Redraw`, [`DarkSun.Core/World/PartyScreens/QuickSpellPanel.cs:123`](../src/DarkSun.Core/World/PartyScreens/QuickSpellPanel.cs#L123)  
  the icon is already added when the permission is asked for (see above)
- `PurchaseCost`, [`DarkSun.Core/World/PartyScreens/SecondaryOwnerCells.Panel.cs:204`](../src/DarkSun.Core/World/PartyScreens/SecondaryOwnerCells.Panel.cs#L204)  
  the product is kept in 16 bits, so a stack worth more than 65,535 costs only what is left over 65,536
- `OfferShown`, [`DarkSun.Core/World/PartyScreens/SecondaryOwnerCells.Panel.cs:211`](../src/DarkSun.Core/World/PartyScreens/SecondaryOwnerCells.Panel.cs#L211)  
  the offer shows the value of one item, while taking it pays for the whole stack
- `CellNodes`, [`DarkSun.Core/World/PartyScreens/SecondaryOwnerCells.cs:40`](../src/DarkSun.Core/World/PartyScreens/SecondaryOwnerCells.cs#L40), original: `DS:9408`, `sub_8AE3A`  
  with such a counterpart the cells name rows of an empty owner graph, so they offer item 0 (or the rows an earlier shop left) for sale (found by screens/cr16-screen-odd-counterpart-cells-c1)
- `Run`, [`DarkSun.Core/World/Powers/AttributeRecalculation.cs:39`](../src/DarkSun.Core/World/Powers/AttributeRecalculation.cs#L39), original: `sub_83B48`, `exe 0x7B758`, `exe 0x7BA84`  
  every item the actor holds is counted whatever its position, so an ability item in the backpack does as much as one worn
- `BeforeRemove`, [`DarkSun.Core/World/Powers/EffectServices.cs:204`](../src/DarkSun.Core/World/Powers/EffectServices.cs#L204), original: `sub_80BCF`, `exe 0x7872F`, `exe 0x78963`  
  kind 69 reads the effect record at position 69, the kind itself, not the record being removed: the original indexes the list by the kind (the record may lie past the list's end, where the bytes are whatever stood there; here a zeroed or stale record)
- `SideRestoredOnEnd`, [`DarkSun.Core/World/Powers/EffectServices.cs:256`](../src/DarkSun.Core/World/Powers/EffectServices.cs#L256)  
  only the end of a charm gives the side back, so a berserk or confused party member keeps the random side its last turn rolled after the condition ends
- `Reachable`, [`DarkSun.Core/World/Powers/EffectTrail.cs:113`](../src/DarkSun.Core/World/Powers/EffectTrail.cs#L113), original: `sub_2443B`, `sub_7DFBA`  
  the original lets a blocked cell through when its occupied flag "is 1" (cmp ax, 1 after sub_2443B), but sub_2443B returns the masked bit, 0 or 0x20, never 1: the exception never applies, so every blocked cell stops the trail (checked against sub_7DFBA's disassembly, 2026-11-21)
- `PowerCondition`, [`DarkSun.Core/World/Powers/PowerEngine.Core.cs:177`](../src/DarkSun.Core/World/Powers/PowerEngine.Core.cs#L177), original: `42F2:0043`, `sub_8A55E`  
  the preserver's Dispel Magic (record 26) gives condition 50 (no spell use), so everyone in its area, the caster's party too, is barred from casting
- `AbsorbDiseaseAddsStrength`, [`DarkSun.Core/World/Powers/PowerEngine.Dispatch.cs:278`](../src/DarkSun.Core/World/Powers/PowerEngine.Dispatch.cs#L278)  
  the branch of 147 runs on into the branch of 23, so Absorb Disease also gives a strength bonus, with or without a disease to take
- `static`, [`DarkSun.Core/World/Powers/PowerEngine.Gates.cs:19`](../src/DarkSun.Core/World/Powers/PowerEngine.Gates.cs#L19), original: `sub_82929`, `exe 0x7A6D5`  
  with a nonzero creature word the stale race word is taken as the target's handle, so a target with handle 8 is "race 8"
- `GateCountsArmorDown`, [`DarkSun.Core/World/Powers/PowerEngine.Gates.cs:31`](../src/DarkSun.Core/World/Powers/PowerEngine.Gates.cs#L31), original: `sub_82929`, `exe 0x7A6D5`  
  Armor loses a charge at the gate for every spell or blow that lands, and another for the damage, so a damaging hit costs two
- `MirrorImagesMayStop`, [`DarkSun.Core/World/Powers/PowerEngine.Gates.cs:38`](../src/DarkSun.Core/World/Powers/PowerEngine.Gates.cs#L38), original: `sub_82929`, `exe 0x7A6D5`  
  the images never stop a weapon blow, and they swallow a single-target power whoever casts it, the target's own side included
- `ArmorCorrodes`, [`DarkSun.Core/World/Powers/PowerEngine.Items.cs:99`](../src/DarkSun.Core/World/Powers/PowerEngine.Items.cs#L99)  
  the armour's test reads its special-power byte where the weapon's and the wear's read the enchantment: armour with no power always goes, armour with one nearly never
- `EnergyContainmentStops`, [`DarkSun.Core/World/Powers/PowerEngine.Resistance.cs:213`](../src/DarkSun.Core/World/Powers/PowerEngine.Resistance.cs#L213)  
  the test only asks that the mask has no other bit, so a power with no damage kind at all (a heal, a blessing) is stopped too
- `ScareSaveFlags`, [`DarkSun.Core/World/Powers/PowerEngine.Saves.cs:64`](../src/DarkSun.Core/World/Powers/PowerEngine.Saves.cs#L64)  
  Scare's record has the save bit clear, so no creature saves and the level-6 immunity of the adjustment never comes into play
- `AskedSaveFlags`, [`DarkSun.Core/World/Powers/PowerEngine.Saves.cs:70`](../src/DarkSun.Core/World/Powers/PowerEngine.Saves.cs#L70)  
  the protection's save is made against the record of descriptor 0x27, whose save bit is clear, so it always fails and the protection never stops an undead's draining blow nor hurts the undead
- `SavePasses`, [`DarkSun.Core/World/Powers/PowerEngine.Saves.cs:85`](../src/DarkSun.Core/World/Powers/PowerEngine.Saves.cs#L85)  
  the sum is kept in a byte and compared unsigned, so a -100 adjustment wraps to a large number and the target always saves
- `FearFlags`, [`DarkSun.Core/World/Powers/PowerEngine.Saves.cs:219`](../src/DarkSun.Core/World/Powers/PowerEngine.Saves.cs#L219)  
  no power's record carries the fear bit 0x100, so Cloak of Bravery's +4 never applies and its effect is never used up
- `ScareDeniesSave`, [`DarkSun.Core/World/Powers/PowerEngine.Saves.cs:226`](../src/DarkSun.Core/World/Powers/PowerEngine.Saves.cs#L226), original: `sub_8440D`  
  the race test is two unequal comparisons joined by "or", so it always holds and no elf or half-elf of the classes the test names keeps a save
- `VisibleBox`, [`DarkSun.Core/World/Powers/PowerEngine.VisibleBox.cs:23`](../src/DarkSun.Core/World/Powers/PowerEngine.VisibleBox.cs#L23), original: `sub_63F89`  
  the swap that orders the corners is wrong, as in AreaCollectors.Rectangle (sub_63F89): when x1 is above x2 the first test leaves x1 in both x slots and puts x2 into the register that holds the top edge, so the box becomes the column x1 with the top edge x2; the second test then orders the top and bottom edges through that register. Reproduced as the original runs it
- `NearbyOthers`, [`DarkSun.Core/World/Powers/PowerPredicates.cs:104`](../src/DarkSun.Core/World/Powers/PowerPredicates.cs#L104), original: `DS:669D`  
  the original passes the x word twice (it reads DS:669D for the y argument too)
- `PoisonKills`, [`DarkSun.Core/World/Resting/Rest.cs:162`](../src/DarkSun.Core/World/Resting/Rest.cs#L162)  
  the poison test reads the conditions copied before the cures, so a member whose poison a 7th-level druid's free Neutralize Poison (or a revival) just removed dies anyway
- `Check`, [`DarkSun.Core/World/Resting/SkillChecks.cs:35`](../src/DarkSun.Core/World/Resting/SkillChecks.cs#L35), original: `sub_87DFD`, `exe 0x801BD`  
  the best score starts at 0 and only a strictly smaller (unsigned) score replaces it, so the best stays unset and the roll is always actor 0's
- `CanUseSkills`, [`DarkSun.Core/World/Resting/SkillChecks.cs:141`](../src/DarkSun.Core/World/Resting/SkillChecks.cs#L141), original: `sub_8804A`, `exe 0x8040A`, `sub_881E2`, `3FB7:0000`  
  only Okay passes, so a member whose status is still New (0) has a chance of 0 in every thief skill
- `AdjustBonus`, [`DarkSun.Core/World/Resting/SkillChecks.cs:148`](../src/DarkSun.Core/World/Resting/SkillChecks.cs#L148), original: `3FB7:000A`, `3FB7:000E`  
  the equipment test is given the scratch words in the order (3FB7:000A, 3FB7:000E): its slot list starts at the item id 0x7D5, which is not below 13, so the test finds nothing unless the words that follow say otherwise; the lists are walked as written
- `Insert`, [`DarkSun.Core/World/TriggerTable.cs:99`](../src/DarkSun.Core/World/TriggerTable.cs#L99), original: `exe 0xCD25`  
  with the pool full nothing is linked, and the packet overwrites the node the walk stopped at (kept)

## Presentation

- `XorLine`, [`DarkSun.Presentation/SurfacePainter.Xor.cs:26`](../src/DarkSun.Presentation/SurfacePainter.Xor.cs#L26), original: `sub_212B5`, `exe 0x166B5`  
  the pixels go through the exclusive-or of XorPixel, so a second drawing does not erase columns 1 to 3 of a group (see XorPixel)
- `XorPixel`, [`DarkSun.Presentation/SurfacePainter.cs:75`](../src/DarkSun.Presentation/SurfacePainter.cs#L75), original: `sub_21758`, `exe 0x16B58`  
  the exclusive-or is a read-modify-write through the video memory with the read map left at plane 0 and only the map mask set to the point's plane, so the byte read is the group's first pixel, not the point: a point in columns 1 to 3 of its group becomes that first pixel exclusive-ored with the value, and drawing the rubber band a second time does not erase it there (the differential campaign vga-v1-1-2 observed this in every such case)
- `DrawWrappedText`, [`DarkSun.Presentation/TextEngine.Wrap.cs:36`](../src/DarkSun.Presentation/TextEngine.Wrap.cs#L36), original: `sub_1FB9B`, `exe 0x14F9B`, `exe 0x1519B`, `exe 0x151DA`  
  when the last word of a text is too wide for a line the break is taken at the terminating zero, and the justify routine then draws on past the text looking for a space; the original runs through whatever memory follows, here the first word ends at the end of the buffer
- `MenuPage`, [`DarkSun.Presentation/TextWindow.cs:125`](../src/DarkSun.Presentation/TextWindow.cs#L125), original: `DS:1F0B`, `sub_85A5A`, `DS:5502`  
  the paging position is never reset, so the first paging of a menu starts from where the previous menu left it (kept)

## Corrected in the Fixed mode

Each of these 47 bugs is corrected when a game plays in the Fixed mode; the Classic mode keeps it.

- `sub_8E922-psionic-wisdom-record`: The wisdom bonus to the psionic points gained at a new level is that of the member who goes up the level, not of the active party member.
- `sub_5F5D1-roster-delete-scroll`: Deleting a saved character from a scrolled roster deletes the character shown on the selected row, not the one at that row before scrolling.
- `sub_6EC37-label-terminator`: Labels with a number on the character sheets keep their last character, so the experience line has its space after EXP:.
- `sub_36F13-active-window-lost`: Redrawing all windows leaves the window that was active before as the active one.
- `ShowMenu-no-enabled-item`: A conversation menu with no choice left to offer is passed over instead of waiting for an answer for ever.
- `exe-D13B-decoder-shift`: Script text in the byte-encoded form is decoded as the original meant (each byte rotated), so it ends where it should.
- `actor_rewrite_effect_references-overmatch`: When a creature moves to a new handle only its own spell effects follow it, not those of every creature after it.
- `actor-update-target-y-twice`: A creature with an order aimed at another creature measures its distance to that creature's tile, not to a tile on the diagonal.
- `sub_14320-use-with-second-key`: An object counts as usable with another when any of the scripts' use-with entries names it, not only the first.
- `actor_run_order_path-reaction-index`: The free attack against a creature that walks away from an adjacent enemy checks the actions of the right creatures.
- `sub_6088F-psionic-permission-index`: A psionic power in a quick-spell slot is shown usable or dimmed by the power's own rules, not by unrelated data.
- `sub_7DFBA-occupied-exception-never`: Area spells that spread over the ground (webs, clouds, walls and the like) cover cells where a creature stands instead of stopping there.
- `sub_8342D-ring-x-twice`: Whether Bless or Aid may be cast on an ally looks for enemies around the creature it tests, not around a wrong point of the map.
- `sub_87DFD-party-check-actor-0`: A skill check for the whole party rolls for the member with the best chance, not always for the first member.
- `sub_88065-equipment-words-order`: The item test behind a skill bonus looks for the item in the slot it names (no item of the original game is concerned).
- `trigger_insert-pool-full`: A script trigger registered when no room is left is dropped instead of overwriting another trigger.
- `sub_1FB9B-justify-past-text`: Justified text stops at its end instead of drawing what follows it in memory.
- `sub_84F23-paging-not-reset`: Each conversation menu starts paging from its first page, not from where the previous menu was left.
- `acid-armour-reads-power-byte`: Acid corroding armour lets it save on its enchantment, as weapons do, instead of always destroying plain armour and sparing any with a power.
- `save-unsigned-compare`: A power that allows no saving throw is no longer always saved against.
- `mirror-image-rules`: Mirror Image stops weapon blows too, and no longer swallows the powers the target's own side casts on it.
- `armor-charge-any-hit`: The Armor spell loses one charge per damaging hit, not one more for every power or blow that reaches its wearer.
- `energy-containment-blocks-all`: Energy Containment holds back only fire, cold and lightning, and lets heals and blessings through.
- `maintained-power-end-wrong-owner`: A psionicist's maintained power that ends (Share Strength among them) ends on whoever it was on, and no other effect ends instead.
- `random-monster-count-next-slot`: How many monsters a random encounter sends follows the strength of the monster that comes, not of the next one in the region's list.
- `fight-music-wrong-stride`: A fight starts with the music the region gives the creature that starts it.
- `rest-poison-before-cure`: A poisoned member whose poison the rest's free cure removes survives the rest.
- `ability-items-count-when-carried`: Items that raise or lower an ability score do so only while worn or held in a hand, not from the backpack.
- `archer-pointer-cant-shoot`: An archer's pointer shows that it can shoot while the archer has shots left this round, not only before the first.
- `shop-stack-sell-offer`: Selling a stack in a shop offers the price of the whole stack, which is what the sale pays.
- `psp-score-tables-short`: Constitution, intelligence and wisdom above 21 add the psionic points the tables' own steps give, not nothing or another table's numbers.
- `picture-cache-300`: When all 300 picture slots are taken, a slot whose picture nothing shows now is reused, so new figures and items are still drawn in a busy area.
- `scare-no-save`: Scare allows a saving throw: creatures of level 6 and above resist it, and an elf or half-elf of the classes its rule names saves normally.
- `negative-plane-protection-no-save`: Negative Plane Protection can stop an undead's draining blow, since the saving throw it asks for is made.
- `cloak-of-bravery-dead`: Cloak of Bravery gives its +4 to saves against fear powers (Scare, Fear, Cause Fear, Insect Plague).
- `absorb-disease-gives-str`: Absorb Disease only takes the disease; it no longer also raises strength.
- `preserver-dispel-no-spell-use`: The preserver's Dispel Magic no longer bars the creatures it reaches, the party included, from casting spells.
- `multishot-cancel-free`: Cancelling a spell of several shots (Hold Person and the like) after its first shot spends the spell, as finishing the shots would.
- `side-not-restored-berserk-confused`: A party member whose berserk or confused state ends is back on the party's side.
- `quiver-empty-ends-turn`: An archer with few arrows left can shoot each of them after a kill, as long as it has shots left that round.
- `dam-line-ignores-haste-slow`: The DAM lines count the attacks of a hasted or slowed character as the fight does, half an attack included.
- `view-character-dam-material`: The statistics sheet's DAM line includes the damage penalty of a weapon of a weak material.
- `shop-stack-buy-16bit`: Buying a stack in a shop charges its whole price, even past 65,535.
- `new-status-thief-skills-zero`: A thief whose status is still New uses the thief skills as one marked Okay does.
- `sub_63F89-rectangle-corner-swap`: A rectangular area given with its corners in the other order covers the same rectangle, not a single column (no area of the original game is given that way).
- `npc-gear-unworn-until-action`: The game's creatures put on the weapons and armour they carry before a fight's first round, instead of defending without them until their first turn.
- `lava-rifts-ranger-hermit`: Coming back to the Lava Rifts ranger after the ranger's scene runs the ranger's own script, not the hermit's.
