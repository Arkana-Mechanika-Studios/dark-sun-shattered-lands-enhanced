using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The party's gaining of levels (overlay 197): a class of a member goes up a level and what follows from it is worked out again, the party is walked for members whose experience
/// has reached the next level, and a key forces one level for every member.
/// </summary>
/// <param name="world">the world whose party, texts and notices the rules use</param>
/// <param name="rules">the character and combat records and the rules recomputed after a level</param>
/// <param name="tables">the executable's creation tables (the experience needed for each level)</param>
/// <param name="pickSpells">runs the spell picker for a member (<see cref="SpellPicker.Run"/>), for the preserver class</param>
/// <param name="pickPowers">runs the power picker for a member (<see cref="PowerPicker.Run"/>), for the psionic class</param>
// orig: overlay 197: sub_8EF25 exe 0x879B5 (GainLevel), sub_8F066 exe 0x87AF6 (Advance) and sub_8F260 exe 0x87CF0 (ForceLevels), all symbolic assembly read against the disassembly; the
// callees are sub_8E7C0 (CharacterRules.RollLevelHitPoints), 41F1:0020 (SetLegalClasses), sub_8EB4F (SetBlows), sub_8EBD6 (ToHitBase), sub_8ED5B (SetSavingThrows), 430A:005C (sub_8CD10,
// SpellPicker.Run), 430A:0057 (sub_8D69C, PowerPicker.Run), sub_8E922 (RaisePsionicPoints), sub_2D532 (PrintfFormatter), sub_5FCAE (GameWorld.Notice) and sub_856F5 (GameWorld.EndDialogs);
// tests: PartyLevelUpTests
public sealed class PartyLevelUp(GameWorld world, CharacterRules rules, CreationTables tables, Action<int> pickSpells, Action<int> pickPowers)
{
    /// <summary>The classes whose gaining of a level opens a picker: the preserver's spells and the psionic class's powers.</summary>
    public const int PreserverClass = 0xB;
    public const int PsionicClass = 0xC;

    // the character record: experience, the race, the class ids, their levels and their highest levels, and the word that says there is a character
    private const int Experience = 0;

    /// <summary>The 58 bytes a read through the null far pointer DS:11A0 finds: the interrupt vector table at 0000:0000 of the recorded machine.</summary>
    // orig: the native regeneration stages read DS:11A0 = 0000:0000 after the cold loads of the region-2 and region-33 saves, and 0000:0000..003F
    // (oracle/contracts/sweeps/regenerations, controlled-entries.json reads ptr_11a0 and ivt, the same in all three); the wisdom byte (+38) is 0x39,
    // the segment's low byte of the INT 9 vector, so the table read is the one for wisdom 57, not 0
    private static readonly byte[] NullRecord = Convert.FromHexString(
        "bc1f24080e0070000e0070000e0070002d202408ca1e24084b1f240860ca00f00c04c93baf00393855ff00f080ce00f080ce00f080ce00f0e0cc");
    private const int HighestLevels = 0x3F;
    private const int Slots = 3;
    private const int TopLevel = 9;

    private const int LastStatus = (int)CombatStatus.Stunned;

    // the tables: the row of each class (a byte every two bytes from 38D4:00CA), the experience of each level (38F0:027C, a word each, a row of 40 bytes a class)
    private const int RowTable = 0xCA;
    private const int ExperienceTable = 0x27C;
    private const int RowBytes = 0x28;
    private const int ExperienceStep = 100;

    // the data segment: the message formats, the endings of the ordinal numbers and the class names
    private const int Message = 0x30C2;
    private const int ShortMessage = 0x30E1;
    private const int ThirdEnding = 0x30DB;
    private const int SecondEnding = 0x30DE;
    private const int HigherEnding = 0x30D8;
    private const int ClassNames = 0x11FC;
    private const int LongestMessage = 0x1D;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly CharacterRules _rules = rules ?? throw new ArgumentNullException(nameof(rules));
    private readonly CreationTables _tables = tables ?? throw new ArgumentNullException(nameof(tables));
    private readonly Action<int> _pickSpells = pickSpells ?? throw new ArgumentNullException(nameof(pickSpells));
    private readonly Action<int> _pickPowers = pickPowers ?? throw new ArgumentNullException(nameof(pickPowers));

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>
    /// Raises the level of the first class of a member that is the given class: the class level and the highest level it has reached go up, the hit points for the level are rolled, the
    /// legal classes, hit dice, to-hit base and saving throws are worked out again, and the preserver and psionic classes get their pickers.
    /// </summary>
    /// <param name="slot">the party slot</param>
    /// <param name="cls">the class number</param>
    /// <returns>whether the member had the class</returns>
    // orig: sub_8EF25 exe 0x879B5 (a6 the slot, a8 the class): over the three class slots while none has matched, a slot whose class byte (+0x21) is the class: the level byte (+0x24) is raised by 1,
    // the highest level (+0x3F) is kept and raised to the new level for the roll (sub_8E7C0 with the slot, the class and the level) and put back, 41F1:0020, sub_8EB4F, sub_8EBD6 (its low byte
    // is the combat record's to-hit base, +0x1F) and sub_8ED5B, then the class 0xB runs sub_8CD10 (430A:005C) and the class 0xC sub_8D69C (430A:0057), and the highest level is raised to the new
    // level when it is below it
    // C: the class byte, the levels and the highest levels are signed bytes; the class matches as a sign-extended byte against the word argument
    public bool GainLevel(int slot, int cls)
    {
        var character = _rules.Character(slot);
        var found = false;
        for (var index = 0; index < Slots && !found; index++)
        {
            if ((sbyte)character[CombatRecords.ClassIds + index] != cls)
            {
                continue;
            }
            found = true;
            var level = (sbyte)(character[CombatRecords.ClassLevels + index] + 1);
            character[CombatRecords.ClassLevels + index] = (byte)level;
            var highest = (sbyte)character[HighestLevels + index];
            if (highest < level)
            {
                character[HighestLevels + index] = (byte)level;
            }
            _rules.RollLevelHitPoints(slot, cls, level);
            character[HighestLevels + index] = (byte)highest;
            _rules.SetLegalClasses(slot);
            _rules.SetBlows(slot);
            _rules.Combat(slot)[CombatRecords.ToHit] = (byte)_rules.ToHitBase(slot);
            _rules.SetSavingThrows(slot);
            if (cls == PreserverClass)
            {
                _pickSpells(slot);
            }
            if (cls == PsionicClass)
            {
                _pickPowers(slot);
            }
            if ((sbyte)character[HighestLevels + index] < level)
            {
                character[HighestLevels + index] = (byte)level;
            }
        }
        return found;
    }

    /// <summary>
    /// Walks the party: a member in condition who has a character gains a level in each class whose next level its experience has reached (or in each class once, with the force flag),
    /// told by a notice each time; the psionic points are worked out again for every member.
    /// </summary>
    /// <param name="force">nonzero to give one level in every class regardless of the experience</param>
    // orig: sub_8F066 exe 0x87AF6 (a6 the flag): for each party handle 0 to 3 whose catalog kind is 2 (3972:0C36), whose combat record's status (+0x1C, signed) is 2 or less and whose
    // character record (indexed by the handle, DS:1661 + 0x47 * handle) has the word +0x10 set: over its three class slots (a human only the first), a slot is passed over (the jumps to
    // L_01CD, inc di: the walk goes on with the next slot, it does not end) when its class (+0x21) is 0, when the experience needed (the word 38F0:027C + 0x28 * (the byte 38D4:0CA + 2 * class)
    // + 2 * the class level, times 100) is more than the experience (the dword +0) without the flag, or when its class level is 9 or more; so a multi-class member whose first class is short
    // of its next level still gains in a later class (the native recorded-session stage oracle/contracts/playthrough/cr14-stage02-bout2, event 226: the dwarf fighter/cleric with 3468 experience,
    // fighter 2 short, gains the third cleric level with its notice in the frame the bout ends); otherwise the notice sprintf(DS:30C2, name, level + 1, the ending of the ordinal, the class name DS:11FC + 4 * class), the short DS:30E1 when it is more than
    // 0x1D characters, GainLevel (sub_8EF25); without the flag the same slot is tried again (it may gain more); at the end of the walk sub_8E922 (RaisePsionicPoints)
    // C: the class level, the experience and the thresholds are compared as signed values; the ending is DS:30D8 above the third level, DS:30DB at the third, DS:30DE below
    // C: the record DS:11A0 that RaisePsionicPoints reads for the wisdom (its BUG) is the active member's, the one the screens last made active; before any screen after a load
    // it is the null far pointer (NullRecord)
    // orig: DS:11A0 names creation's scratch record (sub_6F48F) only while the creation window is open: its DONE returns to the statistics screen
    // (sub_916D2), which points it at the member's own party record, so right after creating characters it is the last member created. The native
    // creation stage (oracle/contracts/sweeps/creations/creation-halfling-cleric-c1, cr16_reads active_combat_slot / active_character_slot)
    // reads the scratch during each creation, the accepted slot after each DONE and slot 3 after the title's Start, and the C# Screens.ActiveActor
    // equals it at every event (also recorded-session stage 1: DS:11A0 = the party combat pool + 58 * slot after each accept)
    public void Advance(bool force)
    {
        var records = _world.CombatRecords;
        for (var handle = 0; handle < PartyRoster.Size; handle++)
        {
            var entry = _world.Objects.Entry(handle);
            if (entry.Kind != ObjectKind.Combatant)
            {
                continue;
            }
            var combat = records.Combatant(entry.Index);
            var character = _rules.Character(handle);
            if ((sbyte)combat[CombatRecords.Status] > LastStatus || CombatRecords.Word(character, CombatRecords.CharacterExternalId) == 0)
            {
                continue;
            }
            // orig: exe 0x87AF6 + 0x58 (L_0058) .. 0x1D6: every test that fails jumps to L_01CD (inc di; cmp di, 3; jl L_0058), the next class slot
            for (var index = 0; index < Slots; index++)
            {
                if (character[CombatRecords.Race] == (int)Race.Human && index != 0)
                {
                    continue;
                }
                var cls = (sbyte)character[CombatRecords.ClassIds + index];
                if (cls == 0)
                {
                    continue;
                }
                var level = (sbyte)character[CombatRecords.ClassLevels + index];
                var needed = _tables.Word(CreationTables.Races, ExperienceTable + RowBytes * _tables.Byte(CreationTables.Creation, RowTable + 2 * cls) + 2 * level) * ExperienceStep;
                if (needed > BinaryPrimitives.ReadInt32LittleEndian(character[Experience..]) && !force)
                {
                    continue;
                }
                if (level >= TopLevel)
                {
                    continue;
                }
                var next = level + 1;
                var ending = next > 3 ? HigherEnding : next == 3 ? ThirdEnding : SecondEnding;
                var name = GameText.CString(combat[CombatRecords.NameOffset..]);
                var text = PrintfFormatter.Format(Data.Text(Message), name, (short)next, Data.Text(ending), Data.Text(Data.Word(ClassNames + 4 * cls)));
                if (text.Length > LongestMessage)
                {
                    text = PrintfFormatter.Format(Data.Text(ShortMessage), name);
                }
                _world.Notice(text);
                GainLevel(handle, cls);
                // orig: without the flag dec di before L_01CD: the same slot is tried again
                if (!force)
                {
                    index--;
                }
            }
            var active = _world.Screens.ActiveActor;
            // C: before any member screen opened, DS:11A0 is a null far pointer and the original reads its wisdom byte through it, from the interrupt vector table (NullRecord)
            _rules.RaisePsionicPoints(handle, active >= 0 ? records.Combatant(active) : NullRecord.AsSpan(0, combat.Length));
        }
    }

    /// <summary>Ends the open dialogs, then gives every member in condition one level in each of its classes.</summary>
    // orig: sub_8F260 exe 0x87CF0: sub_856F5 (GameWorld.EndDialogs), then sub_8F066 with the flag 1
    public void ForceLevels()
    {
        _world.EndDialogs();
        (AdvanceAnswer ?? Advance)(true);
    }

    // the advance ForceLevels makes, answered at the boundary by the generated-input differential (contracts/differential/callbacks-v1); null: Advance
    internal Action<bool>? AdvanceAnswer { get; set; }

}
