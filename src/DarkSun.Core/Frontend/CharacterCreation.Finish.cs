using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Frontend;

public sealed partial class CharacterCreation
{
    // ---- DONE

    /// <summary>
    /// Whether DONE may be pressed: a class is chosen with a sphere mask, a cleric or druid has a school, a psionicist has the full mask; the DONE button
    /// is enabled (state 0) or dimmed (1) accordingly.
    /// </summary>
    // orig: sub_6FC53 exe 0x66403: ok = class 1 chosen and DS:4980 != 0; the first cleric or druid (creation 1, 2) without DS:4982 clears it; the first
    // psionicist (6) with DS:4980 != 0xE0 clears it; sub_3A8EA(DS:11A4, 0x7D0, ok ? 0 : 1). The returned AX is not the answer (the doc says so)
    public bool DoneGate()
    {
        var ok = Scratch[CombatRecords.ClassIds] != 0 && SphereMask != 0;
        for (var i = 0; i < 3; i++)
        {
            if (Scratch[CombatRecords.ClassIds + i] is (byte)CreationClass.Cleric or (byte)CreationClass.Druid)
            {
                if (SchoolMask == 0)
                {
                    ok = false;
                }
                break;
            }
        }
        for (var i = 0; i < 3; i++)
        {
            if (Scratch[CombatRecords.ClassIds + i] == (byte)CreationClass.Psionicist)
            {
                if (SphereMask != 0xE0)
                {
                    ok = false;
                }
                break;
            }
        }
        SetControl(DoneControl, ok ? GuiButtonState.Enable : GuiButtonState.Disable);
        return ok;
    }

    // ---- finishing

    /// <summary>
    /// Closes the screen. Accepted: the default class is chosen when none was, the final scores are copied from the combat record, the party slot is
    /// brought up to date, the member learns the disciplines of their sphere, takes an external id, has their legal classes, the equipment and (when new)
    /// their place in the world, and the statistics screen of the member opens (or the screen the member was last on). Cancelled: a new character is
    /// taken out of the party again.
    /// </summary>
    // orig: sub_6FCEC exe 0x6649C (slot, accepted): DS:1A58 = 0xFF; accepted: sub_71419, a character of no class takes the default (the experience 0 and the
    // toggle (3, 0, 1)), DS:4980 0 becomes 0x80, the record's +0x1B..0x20 take the combat record's +0x22.., the combat hit points / psionic points / +0x1A take
    // the record's +8 / +12 / +0x27, sub_70314 (slot), sub_70541, sub_70647, sub_70866, sub_68680 (41F1:0020), sub_88F90 (42EB:0020); cancelled and new: the
    // catalog cell 3972:0C36 + 3 * slot = 0 and the record's +0x10 = 0; both: the window and its resources are freed (the host's); accepted: sub_70C51,
    // sub_70113; accepted and new: the member's object (sub_2E48A and the actor tables 3972:0333 / 08AA / 0377, sub_2A793, the visible flag
    // 3781:6694 + 32 * slot bit 7) and the rest counters (sub_6C605); both: sub_7BA9D; a new member's combat +0x1C = 0; the screen the member was on
    // (DS:4971 + 2 * slot: 2 the inventory sub_7536B, 3 sub_8F535, 4 sub_866C7, any other the statistics sub_916D2); DS:0E9C = -1; DS:1196 = sub_68969
    // DIVERGENCE: a host without the spell and effect screens (ICreationServices.OpenSpells / OpenEffects false) gets the statistics screen for 3 and 4
    public void Finish(int slot, bool accepted)
    {
        if (accepted)
        {
            if (Scratch[CombatRecords.ClassIds] == 0)
            {
                BinaryPrimitives.WriteInt32LittleEndian(Scratch, 0);
                ToggleClass((int)CreationClass.Fighter, false, true);
            }
            if (SphereMask == 0)
            {
                SphereMask = 0x80;
            }
            for (var i = 0; i < 6; i++)
            {
                Scratch[Abilities + i] = ScratchCombat[CombatRecords.Abilities + i];
            }
            SetWord(ScratchCombat, CombatRecords.HitPoints, ReadInt16(Scratch, BaseHitPoints));
            SetWord(ScratchCombat, CombatRecords.PsionicPoints, ReadInt16(Scratch, BasePsionicPoints));
            ScratchCombat[CreationRecordLayout.CombatArmorClass] = Scratch[BaseArmorClass];
            PartyCopy(slot);
            DisciplineResult = Disciplines(slot);
            SpellListGear(slot);
            AssignExternalId(slot);
            Rules.SetLegalClasses(slot);
            Services.ClearActionTable(slot);
        }
        else if (EditSlot == NewCharacter)
        {
            _world.Objects.ClearKind(slot);
            SetWord(PartyCharacterArray(), slot * CharacterSize + CombatRecords.CharacterExternalId, 0);
        }
        Screen.WindowClosing();
        IsOpen = false;
        SphereWindowOpen = false;
        ElementWindowOpen = false;
        if (accepted)
        {
            Services.GiveStartingEquipment(slot);
            Services.ExportCharacter(slot);
            if (EditSlot == NewCharacter)
            {
                Services.PlaceMember(slot);
                _world.Rest.Cache.Rebuild(slot);
            }
        }
        if (EditSlot == NewCharacter)
        {
            PartyCombat(Selected)[0x1C] = 0;
        }
        ActiveIsScratch = false;
        EditSlot = NewCharacter;
        PartySize = DarkSun.Core.World.Combat.CombatStats.PartySize(_world.Objects);
        ReturnToScreen(slot);
    }

    /// <summary>What the disciplines step returned at the last finish: the last table byte it read (-1 for a class with no disciplines).</summary>
    // orig: sub_70541's AX (the case's creation_discipline_return 0xFFFF)
    public int DisciplineResult { get; private set; }

    /// <summary>The number of occupied party slots after the last finish.</summary>
    // orig: DS:1196 = sub_68969
    public int PartySize { get; private set; }

    /// <summary>The screen the creation returned to: the member's remembered one, which opens (None when it is the spell or effect screen the host opened).</summary>
    // orig: the switch at the end of sub_6FCEC on the word DS:4971 + 2 * slot
    public DarkSun.Core.World.Inventory.CharacterScreen Returned { get; private set; }

    private void ReturnToScreen(int slot)
    {
        var screens = _world.Screens;
        switch (screens.RememberedScreen[slot & 3])
        {
            case RememberedScreenKind.Inventory:
                screens.OpenInventory((short)slot);
                Returned = DarkSun.Core.World.Inventory.CharacterScreen.Inventory;
                return;
            case RememberedScreenKind.Spells when Services.OpenSpells(slot):
            case RememberedScreenKind.Effects when Services.OpenEffects(slot):
                Returned = DarkSun.Core.World.Inventory.CharacterScreen.None;
                return;
            default:
                screens.OpenStatistics((short)slot);
                Returned = DarkSun.Core.World.Inventory.CharacterScreen.Statistics;
                return;
        }
    }

    private byte[] PartyCharacterArray() =>
        _world.Objects.Pool(ObjectKind.Character) ?? throw new Scripting.ScriptUnsupportedException("The Character pool is not loaded.");

    // ---- the member's disciplines

    /// <summary>
    /// The sphere flags of the member are set from the sphere mask and the member's powers are reset: every power forgotten, then those of the
    /// psionicist's level (or of the first sphere flagged) learned.
    /// </summary>
    // orig: sub_70541 exe 0x66CF1 (slot): a psionicist class (gameplay 12) gives its level; the flags 37F0:0000 + 7 * slot + 2 * i (i < 3) are 1 for the sphere
    // mask bits 0x80, 0x40, 0x20 (the last set one is kept); sub_671DD (slot, power) for the 34 powers; sub_67145 (slot, power) for each of 11 powers from
    // 38D4:0x1C + 11 * level (a psionicist) or 38D4:6 + 11 * sphere that is not -1. The return value (the last table byte) is ignored
    // C: the powers are the services': both SDL creation paths wire SpellMemory.ForgetPower / LearnPower (PartyCharacters through GuiWorldInterface and CharacterScreensHost,
    // and CreationWindow's own services)
    public int Disciplines(int slot)
    {
        var level = 0;
        var psionicist = false;
        var record = PartyCharacter(slot);
        for (var i = 0; i < 3 && !psionicist; i++)
        {
            if (record[CombatRecords.ClassIds + i] == 0xC)
            {
                psionicist = true;
                level = (sbyte)record[CombatRecords.ClassLevels + i];
            }
        }
        var sphere = 0;
        var bit = 0x80;
        for (var i = 0; i < 3; i++)
        {
            if ((SphereMask & bit) != 0)
            {
                SetWord(SphereFlags, slot * 7 + i * 2, 1);
                sphere = i;
            }
            else
            {
                SetWord(SphereFlags, slot * 7 + i * 2, 0);
            }
            bit >>= 1;
        }
        for (var power = 0; power < 0x22; power++)
        {
            Services.ForgetPower(slot, power);
        }
        var last = 0;
        for (var i = 0; i < 0xB; i++)
        {
            last = psionicist
                ? _tables.SByte(CreationTables.Creation, 0x1C + level * 0xB + i)
                : _tables.SByte(CreationTables.Creation, 0x6 + sphere * 0xB + i);
            if (last != -1)
            {
                Services.LearnPower(slot, last);
            }
        }
        return last;
    }

    // ---- the spell lists

    /// <summary>
    /// Whether the member's preserver level or priest class and levels differ from those the equipment was last given at, and the spell lists then set
    /// up again.
    /// </summary>
    // orig: sub_70647 exe 0x66DF7 (slot): a preserver (gameplay 11) level differing from 38D4:0000 sets the arcane flag; the first priest, druid or ranger
    // class (1..8, 13..16) with a level differing from 38D4:0002 or the combat +0x26 from 38D4:0004 sets the divine flag; a flagged list clears the 69
    // (arcane) or 69 (divine) list bytes and grants the spells of the level (sub_4239_0034, sub_41E8_0043)
    // the flags are computed here, the lists are the services' (SpellMemory.SetUpSpellLists)
    public (bool Arcane, bool Divine) SpellListGear(int slot)
    {
        var record = PartyCharacter(slot);
        var arcane = false;
        var divine = false;
        var found = false;
        var preserverLevel = 0;
        var priestClass = 0;
        for (var i = 0; i < 3 && !found; i++)
        {
            if (record[CombatRecords.ClassIds + i] == 0xB)
            {
                found = true;
                preserverLevel = (sbyte)record[CombatRecords.ClassLevels + i];
                if (_gearPreserver != (sbyte)record[CombatRecords.ClassLevels + i])
                {
                    arcane = true;
                }
            }
        }
        found = false;
        for (var i = 0; i < 3 && !found; i++)
        {
            var cls = (sbyte)record[CombatRecords.ClassIds + i];
            if (cls is >= 0xD and <= 0x10 or >= 1 and <= 4 or >= 5 and <= 8)
            {
                found = true;
                priestClass = cls;
                if (_gearPriest != (sbyte)record[CombatRecords.ClassLevels + i] || _gearPriestSecond != (sbyte)PartyCombat(slot)[CreationRecordLayout.Wisdom])
                {
                    divine = true;
                }
            }
        }
        if (arcane || divine)
        {
            Services.SetUpSpellLists(slot, preserverLevel, priestClass, arcane, divine);
        }
        return (arcane, divine);
    }

    // ---- the external id

    /// <summary>
    /// A new character takes the first external id from -32767 that no party combat record holds and no saved character has.
    /// </summary>
    // orig: sub_70866 exe 0x67016 (slot): sub_71419 opens the character file; for id from -32767 while below -32000: the four combat records' +6 are searched,
    // then the saved characters' ids (CACT 1..19, a missing one leaves the last value read); the first free id goes to 38D4:0058 (the scratch +16), 38D4:0095
    // (the scratch combat +6), the record's +16 and the combat record's +6; sub_71455 closes the file. Only for a new character
    public void AssignExternalId(int slot)
    {
        if (EditSlot != NewCharacter)
        {
            return;
        }
        var combatPool = _world.Objects.Pool(ObjectKind.Combatant)!;
        for (var id = -32767; id < -32000; id++)
        {
            var used = false;
            for (var i = 0; i < 4 && !used; i++)
            {
                used = BinaryPrimitives.ReadInt16LittleEndian(combatPool.AsSpan(i * CombatSize + CombatRecords.ExternalId)) == id;
            }
            var read = 0;
            for (var chunk = 1; chunk < 0x14 && !used; chunk++)
            {
                if (Services.SavedCharacterId(chunk) is { } saved)
                {
                    read = (short)saved;
                }
                used = read == id;
            }
            if (!used)
            {
                SetWord(Scratch, CombatRecords.CharacterExternalId, id);
                SetWord(ScratchCombat, CombatRecords.ExternalId, id);
                SetWord(PartyCharacterArray(), slot * CharacterSize + CombatRecords.CharacterExternalId, id);
                SetWord(combatPool, slot * CombatSize + CombatRecords.ExternalId, id);
                return;
            }
        }
    }
}
