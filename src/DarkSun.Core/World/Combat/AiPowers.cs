using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

// The AI's use of powers: support powers (items of the buff classes moved into place), casting the best known power at the best
// tile, a character's special, an innate power, and the target-cycling command. The effect engine is behind IAiLinks.
public sealed partial class CombatAi
{
    private const int SupportCategories = 14;
    private const int SupportClassLimit = 14;
    private const int MaxPackedCost = 2;
    private const int MaxPackedWeight = 30;
    private const int FirstSpecialPower = 0x8A;
    private const int TileSearchRadius = 2;
    private const int MapColumns = 128;
    private const int MapRows = 98;
    private const int InnateChance = 4;
    private const int SpecialField = 70;
    private const int SkillForSpecial = 12;
    private const int CycleMask = 2;
    private const int CycleRadius = 0x18;

    private AiPowerBook? _book;
    private PsionicUpkeep? _upkeep;

    /// <summary>The power book the AI casts from.</summary>
    public AiPowerBook Book => _book ??= new AiPowerBook(world);

    /// <summary>The party's psionic upkeep at the start of a round.</summary>
    public PsionicUpkeep Upkeep => _upkeep ??= new PsionicUpkeep(world);

    /// <summary>
    /// Moves the items of the support classes (buff and heal items, class bytes 0..13 of the attack list's item records, and the
    /// ones the combatant's character may use) into their slots until none is left to move; each pass re-collects the attack list.
    /// </summary>
    // orig: ai_support_powers sub_64EB4 exe 0x5AB74 (matched); the list is the caller's buffer, re-collected in place; the entry count
    // the caller holds is not updated (the original passes it by value)
    // C: the chosen entry of a category is the last whose item shares the weapon's id, or the first found; the slot request of the
    // move is the category number; the 14-word tables are cleared with memset(0) and memset(0xFF)
    public void SupportPowers(int actor, int weapon, int count, byte[] list)
    {
        var owner = weapon > 0 ? ItemId(EntryIndex(list, weapon)) : 0;
        var moved = false;
        do
        {
            var present = new int[SupportCategories];
            var entryOf = new int[SupportCategories];
            Array.Fill(entryOf, -1);
            var cost = 0;
            var weight = 0;
            for (var entry = 0; entry < count; entry++)
            {
                if (EntryKind(list, entry) != ItemKind)
                {
                    continue;
                }
                var item = EntryIndex(list, entry);
                var type = ItemType(item);
                if (type == NoTarget)
                {
                    continue;
                }
                var itemClass = ItemByte(item, 17);
                if (itemClass < SupportClassLimit)
                {
                    present[itemClass] = 1;
                    cost += PackedCost(type);
                    weight += PackedWeight(type);
                    continue;
                }
                Combatant(actor, out _, out var character);
                if ((CharacterWord(character, 18) & TypeWord(type, 16)) == 0)
                {
                    continue;
                }
                if (CharacterByte(character, 24) == 8 && TypeByte(type, 9) != 12)
                {
                    continue;
                }
                for (var category = 0; category < SupportCategories; category++)
                {
                    if (TypeByte(type, 9) == Tables.ItemClass(category) && (ItemId(item) == owner || entryOf[category] < 0))
                    {
                        entryOf[category] = entry;
                    }
                }
            }
            moved = false;
            for (var category = 0; category < SupportCategories && !moved; category++)
            {
                if (present[category] != 0 || entryOf[category] < 0)
                {
                    continue;
                }
                var type = ItemType(EntryIndex(list, entryOf[category]));
                if (cost + PackedCost(type) > MaxPackedCost)
                {
                    continue;
                }
                if (weight > MaxPackedWeight && PackedWeight(type) > MaxPackedWeight)
                {
                    continue;
                }
                var link = category is 2 or 3 or 10 ? 78 : 77;
                var contents = world.Contents.Gather(actor, list);
                moved = world.Contents.Move(contents, entryOf[category], category, contents, link);
                if (moved)
                {
                    world.Contents.Gather(actor, list);
                }
            }
        }
        while (moved);
    }

    /// <summary>The support pass of <see cref="SupportPowers"/> run for a creature before the fight's first round, with no weapon chosen.</summary>
    // FIX(npc-gear-unworn-until-action): the pass the creature's first turn makes is made before the first round (TurnOrder.EquipsBeforeFirstRound)
    internal void EquipBeforeFirstRound(int actor)
    {
        var list = new byte[ObjectGraphs.BufferSize];
        var count = world.Contents.Gather(actor, list).Count;
        SupportPowers(actor, -1, count, list);
    }

    /// <summary>Casts the best known power at the best tile; true when something was cast.</summary>
    // orig: ai_cast_spell sub_64660 exe 0x5A320 (matched): the tile is the centre of the chosen tile, the level argument is 0
    public bool CastBest(int actor, int count, short[] powers)
    {
        var power = ChoosePower(actor, count, powers);
        if (power < 0)
        {
            return false;
        }
        if (!TargetTile(actor, power, out var tileX, out var tileY))
        {
            return false;
        }
        Links.BeginTurn(actor);
        FocusOn(actor);
        Links.CastPower(actor, -1, power, 0, (tileX << 4) + 8, (tileY << 4) + 8, (tileX << 4) + 8, (tileY << 4) + 8);
        Links.SpendPowerUse(actor, power);
        return true;
    }

    /// <summary>The usable power with the highest random weight, among those the actor still has uses of; -1 for none.</summary>
    // orig: sub_64718 exe 0x5A3D8 (matched): a power is drawn for only when the actor holds it with uses left
    public int ChoosePower(int actor, int count, short[] powers)
    {
        var best = -1;
        var bestWeight = 0;
        for (var index = 0; index < count; index++)
        {
            var power = powers[index];
            if (Links.PowerUses(actor, power) <= 0)
            {
                continue;
            }
            var weight = PowerWeight(power);
            if (weight <= bestWeight)
            {
                continue;
            }
            bestWeight = weight;
            best = power;
        }
        return best;
    }

    /// <summary>A random weight for a power: rand() times the power's signed table byte over 0x8000.</summary>
    // orig: sub_64787 exe 0x5A447 (matched) over 37E5:power
    // C: a long product divided by 0x8000, truncated to a word
    public int PowerWeight(int power) => (short)((long)Random() * Tables.Weight(power) / BorlandRandom.Range);

    /// <summary>The size of a power's table byte.</summary>
    // orig: sub_647BF exe 0x5A47F (matched)
    public int PowerMagnitude(int power) => Math.Abs(Tables.Weight(power));

    /// <summary>
    /// The tile for an area power: the tile within two of the planned target, in sight and in range of the actor, whose affected
    /// combatants give the best score. A party-side caster (allegiance 1) wants no ally in the area; a monster wants the party's
    /// hit points up and its own side's down. False when no tile scores above zero.
    /// </summary>
    // orig: sub_647D9 exe 0x5A499 (mechanical asm); the area is sub_8C24D (shape 3) through the links
    // C: the score of a side-3 combatant lands in the count word (the sums array is two words long); the strongest-power halving
    // is signed; the planned target is read even when it is -1 (the original indexes the position tables with it)
    public bool TargetTile(int actor, int power, out int bestX, out int bestY)
    {
        (bestX, bestY) = (0, 0);
        var state = world.CombatState;
        var divisor = actor >= PartyRoster.Size ? 0x20 : 2;
        var pool = world.Objects.Entry(actor).Index;
        int allegiance = (sbyte)CombatByte(world, pool, CombatRecords.Allegiance);
        var plan = state.PlannedTarget[pool];
        var (targetX, targetY) = plan >= 0 ? (TileX(plan), TileY(plan)) : (0, 0);
        var (actorX, actorY) = (TileX(actor), TileY(actor));
        var own = SideHitPoints(allegiance);
        var other = SideHitPoints(3 - allegiance);
        if (allegiance == 1 && own / 2 > other)
        {
            return false;
        }
        var best = 0;
        for (var x = targetX - TileSearchRadius; x < targetX + 3; x++)
        {
            for (var y = targetY - TileSearchRadius; y < targetY + 3; y++)
            {
                if (x < 0 || x >= MapColumns || y < 0 || y >= MapRows || world.Obstructed(actorX, actorY, x, y))
                {
                    continue;
                }
                if (Links.PowerRange(actor, power) / 16 < GameWorld.Distance(actorX, actorY, x, y, world.DistanceCells))
                {
                    continue;
                }
                var sums = new int[3];
                var affected = Links.AreaTargets(actor, power, (x << 4) + 8, (y << 4) + 8, 3);
                var visited = affected.Count;
                for (var index = 0; index < visited; index++)
                {
                    var handle = affected[index];
                    if (world.Objects.Entry(handle).Kind != ObjectKind.Combatant)
                    {
                        continue;
                    }
                    var record = world.Objects.Entry(handle).Index;
                    var side = (CombatByte(world, record, CombatRecords.Allegiance) & 3) - 1;
                    if (side < 0)
                    {
                        side = 0;
                    }
                    if (side == 2)
                    {
                        visited += CombatWord(world, record, CombatRecords.HitPoints);
                    }
                    else
                    {
                        sums[side] += CombatWord(world, record, CombatRecords.HitPoints);
                    }
                }
                var score = 0;
                if (allegiance == 1)
                {
                    if (sums[0] == 0 && PowerMagnitude(power) / divisor < sums[1])
                    {
                        score = sums[1];
                    }
                }
                else
                {
                    score = sums[0] - sums[1];
                }
                if (score > best)
                {
                    best = score;
                    (bestX, bestY) = (x, y);
                }
            }
        }
        return best > 0;
    }

    /// <summary>The total hit points of the living combatants (status 1) whose allegiance byte is the value.</summary>
    // orig: sub_64A6D exe 0x5A72D (matched): all 42 combat records are scanned; the allegiance byte is compared as a signed char
    public int SideHitPoints(int allegiance)
    {
        var total = 0;
        for (var record = 0; record < CombatState.Pool; record++)
        {
            if (CombatByte(world, record, CombatRecords.Status) == 1 && (sbyte)CombatByte(world, record, CombatRecords.Allegiance) == allegiance)
            {
                total += CombatWord(world, record, CombatRecords.HitPoints);
            }
        }
        return (short)total;
    }

    /// <summary>
    /// A monster's character special: a power drawn from its special's row, cast at the target when it is in sight and in range and
    /// the combatant has the points for it. True when it was cast.
    /// </summary>
    // orig: ai_special_attack sub_64AB3 exe 0x5A773 (matched): party members (handle below 4) have none; the special's psionic cost
    // comes off the combatant's points (combat+2); the cast level is the combatant's skill 12
    public bool SpecialAttack(int actor, int target)
    {
        if (actor < PartyRoster.Size)
        {
            return false;
        }
        var pool = world.Objects.Entry(actor).Index;
        var character = CombatWord(world, pool, 4);
        var special = CharacterByte(character, SpecialField);
        if (special == 0)
        {
            return false;
        }
        var power = Tables.SpecialPower(special - 1, (int)((long)Random() * 10 / BorlandRandom.Range));
        if (world.Obstructed(TileX(actor), TileY(actor), TileX(target), TileY(target)))
        {
            return false;
        }
        var cost = (sbyte)Tables.SpecialCost(power);
        if (GameWorld.Distance(TileX(actor), TileY(actor), TileX(target), TileY(target), world.DistanceCells) > Links.PowerRange(actor, power + FirstSpecialPower)
            || cost > CombatWord(world, pool, CombatRecords.PsionicPoints))
        {
            return false;
        }
        Links.BeginTurn(actor);
        Links.CastPower(actor, target, power + FirstSpecialPower, (sbyte)Links.SkillLevel(actor, SkillForSpecial), 0, 0, 0, 0);
        WriteCombatWord(pool, CombatRecords.PsionicPoints, (short)(CombatWord(world, pool, CombatRecords.PsionicPoints) - cost));
        return true;
    }

    /// <summary>The innate power a creature may use now: with a flag in its record, a one in four chance, the first of 11 it has; -1 for none.</summary>
    // orig: sub_64C4F exe 0x5A90F (matched) over DS:05D0 (ids) and DS:05DB (powers), availability sub_52C90
    public int InnateChoice(int actor)
    {
        var pool = world.Objects.Entry(actor).Index;
        if (CombatWord(world, pool, 22) != 0 && (int)((long)Random() * InnateChance / BorlandRandom.Range) == 0)
        {
            for (var index = 0; index < AiTables.InnateCount; index++)
            {
                if (Links.InnateAvailable(actor, Tables.InnateId(index)))
                {
                    return Tables.InnatePower(index);
                }
            }
        }
        return -1;
    }

    /// <summary>Uses an innate power at the best tile; true when it was used.</summary>
    // orig: ai_innate_power sub_64CDE exe 0x5A99E (mechanical asm): the cast level is the caster level sub_687BF, the target -1
    public bool InnatePower(int actor)
    {
        var power = InnateChoice(actor);
        if (power < 0 || !TargetTile(actor, power, out var tileX, out var tileY))
        {
            return false;
        }
        Links.BeginTurn(actor);
        FocusOn(actor);
        Links.CastPower(actor, -1, power, Links.CasterLevel(actor), (tileX << 4) + 8, (tileY << 4) + 8, (tileX << 4) + 8, (tileY << 4) + 8);
        return true;
    }

    /// <summary>
    /// The Tab command: the next (or previous) hostile around the selected party member after the one last cycled to; the view
    /// centres on it and the cursor remembers it. With none the cursor is cleared.
    /// </summary>
    // orig: cycle_target sub_64D88 exe 0x5AA48 (mechanical asm): hostiles by distance (mask 2, radius 24, no sight test) from name 0x25's tile;
    // the cursor 37BD:0229 holds the last handle, 9999 for none; a cursor not found in the list wraps to the first
    public void CycleTarget(bool forward)
    {
        var state = world.CombatState;
        var selected = world.Registers.SelectedActor;
        var list = world.Combat.Nearby(TileX(selected), TileY(selected), CycleMask, CycleRadius, false);
        var chosen = NoTarget;
        if (list.Count > 0)
        {
            var (start, end) = forward ? (0, list.Count) : (list.Count - 1, -1);
            if (state.CycleCursor == NoTarget)
            {
                chosen = forward ? list[0].Handle : list[^1].Handle;
            }
            else
            {
                var seen = false;
                for (var at = start; at != end && chosen == NoTarget; at += forward ? 1 : -1)
                {
                    if (seen)
                    {
                        chosen = list[at].Handle;
                    }
                    else if (list[at].Handle == state.CycleCursor)
                    {
                        seen = true;
                    }
                }
                if (chosen == NoTarget)
                {
                    // the cursor was cleared and the scan runs again from the start
                    chosen = forward ? list[0].Handle : list[^1].Handle;
                }
            }
        }
        if (chosen != NoTarget)
        {
            world.Engine.View.CenterOn(chosen, 1);
            world.CombatHost.Pump();
        }
        state.CycleCursor = (ushort)chosen;
    }

    // orig: the viewport test sub_2587A exe 0x1AC7A, then sub_293EF(actor, 1) when the actor is outside the window
    private void FocusOn(int actor)
    {
        var (x, y) = world.Actors.CachedPosition(actor);
        if (!world.Engine.View.ContainsStrictly(x, y))
        {
            world.Engine.View.CenterOn(actor, 1);
        }
    }

    // orig: sub_68A23 exe 0x5EAC3 (matched): 1 for a type of class 5, 2 if its flags carry 0x40; 0 for no type
    private int PackedCost(int type)
    {
        if (type == NoTarget || TypeByte(type, 9) != 5)
        {
            return 0;
        }
        return (TypeByte(type, 15) & 0x40) > 0 ? 2 : 1;
    }

    // orig: sub_68A5E exe 0x5EAFE (matched): the type's weight word when its first flag bit is set
    private int PackedWeight(int type) => type == NoTarget || (TypeWord(type, 0) & 1) == 0 ? 0 : TypeWord(type, 4);

    private int ItemId(int item) => System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(
        world.Objects.Pool(ObjectKind.Item)!.AsSpan(item * world.Objects.Layout.Stride(ObjectKind.Item)));

    private int CharacterWord(int character, int offset) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(
        world.Objects.Pool(ObjectKind.Character)!.AsSpan(character * world.Objects.Layout.Stride(ObjectKind.Character) + offset));

    private void WriteCombatWord(int pool, int offset, short value) => System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(
        world.Objects.Pool(ObjectKind.Combatant)!.AsSpan(pool * world.Objects.Layout.Stride(ObjectKind.Combatant) + offset), value);
}
