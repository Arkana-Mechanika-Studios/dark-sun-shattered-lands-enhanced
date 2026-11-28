using System.Buffers.Binary;
using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// The combat AI: the automatic turn of one actor. It reads the actor's attack list, keeps or chooses a target, picks the weapon
/// best against it, uses support powers, casts, uses its innate power and special, attacks when in reach and otherwise orders a
/// walk toward the target (or away from it), and answers whether its turn goes on.
/// </summary>
// orig: ai_take_turn sub_61E8D exe 0x5786D (mechanical asm), the weapon choice sub_61532 exe 0x56F12 and its score sub_61630 exe 0x57010
// (matched), the target pick sub_62564 exe 0x57F44 (mechanical asm); the powers are in AiPowers.cs; tests: CombatAiTests
public sealed partial class CombatAi
{
    /// <summary>The answer meaning "the turn goes on".</summary>
    public const int TurnContinues = 2;

    /// <summary>The answer meaning "a move was ordered; wait for it".</summary>
    public const int MoveOrdered = 3;


    /// <summary>The offset of the behaviour code in a combat record (combat+0x1E).</summary>
    public const int CombatBehaviourOffset = CombatRecords.Behaviour;

    internal const int CombatInnate = 0x16;
    internal const int CombatPowerChance = 0x25;
    internal const int NoTarget = ObjectStore.NoObject;

    private const int AttackRadius = 0x18;
    private const int FleeBehaviour = 1;
    private const int ImmobileBehaviour = 8;
    private const ushort BehaviourRefresh = 0x100;
    private const ushort PowerDue = 0x40;
    private const ushort InnateDue = 0x200;
    private const ushort SpecialDue = 0x80;
    private const int CloseRange = 5;
    private const int StepMoves = 10;
    private const int PowerBufferWords = 0x8A;
    private const int ItemKind = 1;
    private const int FleeOrder = 1;
    private const int TileOrder = 15;

    private readonly GameWorld world;
    private IAiLinks? _links;
    private Func<int>? _random;

    public CombatAi(GameWorld world) => this.world = world;

    /// <summary>The links to the parts of combat other batches port; <see cref="AiLinks"/> until they are set.</summary>
    public IAiLinks Links
    {
        get => _links ??= new AiLinks(world);
        set => _links = value;
    }

    /// <summary>The fixed power tables (read from the player's executable); empty until a host sets them.</summary>
    public AiTables Tables { get; set; } = AiTables.Empty;

    /// <summary>The C library's rand.</summary>
    // the world's generator, unless a test sets another
    public Func<int> Random
    {
        get => _random ??= world.Random.Next;
        set => _random = value;
    }

    /// <summary>
    /// The automatic turn of an actor. Returns 2 when the turn goes on (the actor may be called again) or 3 when a move was
    /// ordered and the actor should walk it first.
    /// </summary>
    // orig: sub_61E8D exe 0x5786D; the stack bytes the original reads when no weapon was chosen (index -1) are read as zero
    // C: the target is compared as unsigned (9999 and above is "none"); the attack and power flags are bytes of the combat scratch
    public int TakeTurn(int actor)
    {
        var state = world.CombatState;
        var links = Links;
        var weapon = -1;
        if (!Combatant(actor, out var pool, out _))
        {
            return TurnContinues;
        }
        if ((state.ActionWords[pool] & BehaviourRefresh) != 0)
        {
            state.AiMode = (short)(byte)links.AiMode(actor);
        }
        if (state.AiMode == ImmobileBehaviour)
        {
            links.EndTurn(actor);
            return TurnContinues;
        }
        int target = state.PlannedTarget[pool];
        if (target >= 0)
        {
            if (Combatant(target, out var targetPool, out _) && (sbyte)CombatByte(world, targetPool, CombatRecords.Status) <= 2)
            {
                state.TargetFound[pool] = 1;
            }
            else
            {
                target = -1;
                state.PlannedTarget[pool] = -1;
            }
        }
        var list = new byte[ObjectGraphs.BufferSize];
        var count = world.Contents.Gather(actor, list).Count;
        if (state.TargetFound[pool] == 0xFF)
        {
            do
            {
                weapon = ChooseAttack(actor, list, count, weapon, false);
            }
            while (PickTarget(actor, pool, ref target, ItemOf(list, weapon), AttackRadius, false) == 0);
            if (target >= 0)
            {
                state.PlannedTarget[pool] = (short)target;
            }
        }
        var distance = 0;
        var range = 0;
        var powers = new short[PowerBufferWords];
        if (state.TargetFound[pool] == 0xFF || (ushort)target >= NoTarget)
        {
            return NoWeaponTarget(actor, pool, count, list);
        }
        if ((state.ActionWords[pool] & PowerDue) != 0)
        {
            SupportPowers(actor, weapon, count, list);
            state.ActionWords[pool] &= unchecked((ushort)~PowerDue);
        }
        weapon = ChooseAttack(actor, list, count, -1, true);
        if (state.TargetFound[pool] != 1 || (ushort)target >= NoTarget)
        {
            return TurnContinues;
        }
        range = weapon == -1 ? 1 : (sbyte)TypeByte(ItemType(ItemOf(list, weapon)), CombatRecords.TypeRange);
        distance = world.PathService.FootprintDistance(actor, target);
        if (distance > AttackRadius)
        {
            return EndTurn(actor);
        }
        var powerCount = 0;
        if (state.Acted[pool] == 0 && (sbyte)CombatByte(world, pool, CombatPowerChance) > 9
            && (powerCount = links.UsablePowers(actor, powers, 3, 0xFF)) > 0 && state.AiMode != FleeBehaviour)
        {
            if (distance < CloseRange && (state.ActionWords[pool] & CombatState.HasMoves) != 0 && state.Moves(pool) > StepMoves)
            {
                links.BeginTurn(actor);
                Order(actor, target, null, FleeOrder);
                world.PathService.Run(actor, true);
                if (world.Paths.Direction(actor) != 0xFF)
                {
                    return MoveOrdered;
                }
            }
            if (CastBest(actor, powerCount, powers))
            {
                return EndTurn(actor);
            }
            state.PlannedTarget[pool] = -1;
            state.Acted[pool] = 1;
        }
        if ((state.ActionWords[pool] & InnateDue) != 0 && state.AiMode != FleeBehaviour && CombatWord(world, pool, CombatInnate) != 0
            && InnatePower(actor))
        {
            links.EndTurn(actor);
            state.PlannedTarget[pool] = -1;
            return TurnContinues;
        }
        state.ActionWords[pool] &= unchecked((ushort)~InnateDue);
        if (state.Acted[pool] == 0 && state.AiMode != FleeBehaviour && (state.ActionWords[pool] & SpecialDue) != 0
            && SpecialAttack(actor, target))
        {
            state.PlannedTarget[pool] = -1;
            return EndTurn(actor);
        }
        state.ActionWords[pool] &= unchecked((ushort)~SpecialDue);
        if (range >= distance && !world.Obstructed(TileX(actor), TileY(actor), TileX(target), TileY(target)) && state.AiMode != FleeBehaviour)
        {
            return Attack(actor, pool, target, list, distance);
        }
        // out of reach, or in the way: look for an enemy next to the actor, else walk
        var adjacent = -1;
        if (state.AiMode != FleeBehaviour && PickTarget(actor, pool, ref adjacent, ItemOf(list, weapon), 1, true) != 0 && adjacent >= 0)
        {
            target = adjacent;
            distance = 1;
            return Attack(actor, pool, target, list, distance);
        }
        if ((state.ActionWords[pool] & CombatState.HasMoves) == 0)
        {
            return NoWeaponTarget(actor, pool, count, list);
        }
        if (state.AiMode == FleeBehaviour)
        {
            Order(actor, target, null, FleeOrder);
            goto Planned;
        }
    Walk:
        if (!world.PathService.BestTileNear(target, actor, out var tileX, out var tileY))
        {
            return NoWeaponTarget(actor, pool, count, list);
        }
        Order(actor, tileX, tileY, TileOrder);
    Planned:
        world.PathService.Run(actor, true);
        if (world.Paths.Direction(actor) != 0xFF)
        {
            links.BeginTurn(actor);
            return MoveOrdered;
        }
        if (state.AiMode == FleeBehaviour)
        {
            return NoWeaponTarget(actor, pool, count, list);
        }
        var near = world.Combat.Nearby(TileX(actor), TileY(actor), (ushort)(3 - (sbyte)CombatByte(world, pool, CombatRecords.Allegiance)), AttackRadius, true);
        if (near.Count > 0 && target != near[0].Handle)
        {
            target = near[0].Handle;
            goto Walk;
        }
        return NoWeaponTarget(actor, pool, count, list);
    }

    // orig: the attack exit of sub_61E8D (the turn begins, the order is cleared and the attack resolved; a turn with actions left walks on)
    private int Attack(int actor, int pool, int target, byte[] list, int distance)
    {
        var state = world.CombatState;
        Links.BeginTurn(actor);
        world.Orders.SetKind(actor, 0);
        Links.Resolve(actor, target, list, distance);
        if (state.Actions(actor) == 0)
        {
            return TurnContinues;
        }
        world.Paths.SetDirection(actor, 0xFF);
        state.TargetFound[pool] = 0xFF;
        return MoveOrdered;
    }

    // orig: the exit of sub_61E8D when the chosen weapon has no target: the first type-2 weapon's target in its range is attacked, else the
    // planned target is dropped (with moves left) and the turn is held (the actor can still attack) or ended
    private int NoWeaponTarget(int actor, int pool, int count, byte[] list)
    {
        var state = world.CombatState;
        var weapon = FirstTypeTwoWeapon(count, list);
        if (weapon != -1)
        {
            var found = -1;
            if (state.AiMode != FleeBehaviour
                && PickTarget(actor, pool, ref found, ItemOf(list, weapon), (sbyte)TypeByte(ItemType(ItemOf(list, weapon)), CombatRecords.TypeRange), true) != 0
                && found >= 0)
            {
                return Attack(actor, pool, found, list, world.PathService.FootprintDistance(actor, found));
            }
        }
        if (state.Moves(pool) > StepMoves)
        {
            state.PlannedTarget[pool] = -1;
        }
        if ((state.ActionWords[pool] & CombatState.CanAttack) != 0)
        {
            Links.Hold(actor, 1);
        }
        else
        {
            Links.EndTurn(actor);
        }
        return TurnContinues;
    }

    // orig: the common end of sub_61E8D's turn
    private int EndTurn(int actor)
    {
        Links.EndTurn(actor);
        return TurnContinues;
    }

    /// <summary>
    /// The attack list entry whose item scores best: an item entry that can attack (type bits 3) and, when asked to, a melee,
    /// ranged or spare kind; it must beat the previous choice's score by being lower than it, when one is given.
    /// </summary>
    // orig: choose_attack sub_61532 exe 0x56F12 (matched); the item class byte is item+17 (2, 3 and 10 are the kinds a restricted pick takes)
    // C: scores are 16-bit signed; a score equal to the previous one wins only at a later index
    public int ChooseAttack(int actor, byte[] list, int count, int previous, bool restricted)
    {
        var best = -1;
        var bestScore = 0;
        var previousScore = 0;
        if (previous >= 0)
        {
            previousScore = AttackScore(actor, list, previous);
        }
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
            if (restricted && ItemByte(item, 17) is not (3 or 0xA or 2))
            {
                continue;
            }
            if ((TypeWord(type, 0) & 3) == 0)
            {
                continue;
            }
            var score = AttackScore(actor, list, entry);
            if (score > bestScore && (previousScore == 0 || score < previousScore || (score == previousScore && entry > previous)))
            {
                bestScore = score;
                best = entry;
            }
        }
        return best;
    }

    /// <summary>The weighted value of one attack option: dice, ammunition, reach and the combatant's multiplier.</summary>
    // orig: attack_score sub_61630 exe 0x57010 (matched)
    // C: every step is 16-bit signed arithmetic over signed chars; an option with no ammunition left scores 0
    public int AttackScore(int actor, byte[] list, int entry)
    {
        if (!Combatant(actor, out _, out var character))
        {
            return 0;
        }
        var item = EntryIndex(list, entry);
        var type = ItemType(item);
        if (Links.AmmoLeft(list, item, type, false) < 1)
        {
            return 0;
        }
        var score = (short)((sbyte)TypeByte(type, 13) * (sbyte)TypeByte(type, 12) + ((sbyte)TypeByte(type, 14) << 1));
        score += (short)((sbyte)ItemByte(item, 20) << 2);
        if ((sbyte)ItemByte(item, 20) > 0 || ItemByte(item, 15) != 0 || (((sbyte)TypeByte(type, 8)) & 4) > 0)
        {
            score += 10;
        }
        if ((sbyte)TypeByte(type, 10) > 1)
        {
            return (short)(score * (sbyte)TypeByte(type, 11));
        }
        return (short)((score + Links.DamageBonus(actor) + Links.SizeModifier(item, type) * 3) * (sbyte)CharacterByte(character, 42));
    }

    /// <summary>
    /// Keeps a target already chosen, else picks one at random among the enemy combatants in reach (all of them within the radius,
    /// or those within the radius of the actor's footprint when asked) and records in the actor's target flag whether one was found.
    /// Always answers 1.
    /// </summary>
    // orig: pick_target sub_62564 exe 0x57F44 (mechanical asm): the enemy mask is 3 minus the allegiance byte; the draw is rand() * n / 0x8000;
    // its closing call (sub_res_1a2f1, an empty far routine at exe 0x1F6F1 that ignores its argument) does nothing
    // C: the allegiance byte is signed
    public int PickTarget(int actor, int pool, ref int target, int item, int range, bool footprint)
    {
        _ = item;
        if (target != -1)
        {
            return 1;
        }
        var mask = (ushort)(3 - (sbyte)CombatByte(world, pool, CombatRecords.Allegiance));
        var found = footprint
            ? world.Combat.NearbyFootprint(actor, mask, range)
            : world.Combat.Nearby(TileX(actor), TileY(actor), mask, range, false);
        if (found.Count > 0)
        {
            target = found[(int)((long)Random() * found.Count / BorlandRandom.Range)].Handle;
            world.CombatState.TargetFound[pool] = 1;
        }
        else
        {
            target = -1;
            world.CombatState.TargetFound[pool] = 0xFF;
        }
        return 1;
    }

    /// <summary>The first attack list entry that is an item of class 2 (a weapon kept as the last resort), or -1.</summary>
    // orig: sub_65148 exe 0x5AE08 (AttackList.FirstInSlot, item slot 2)
    private int FirstTypeTwoWeapon(int count, byte[] list) => new AttackList(list).FirstInSlot(world.CombatRecords, count, 2);

    // orig: the writes of an order record (target or tile X at 3972:08A6, Y at 08A8, kind at 08AA) the AI makes before sub_2ABAF
    private void Order(int actor, int first, int? second, int kind)
    {
        var y = second ?? BinaryPrimitives.ReadInt16LittleEndian(world.Orders.Record(actor)[2..]);
        world.Orders.SetOrder(actor, (short)first, (short)y, (short)kind);
    }

    private void Order(int actor, short x, short y, int kind) => Order(actor, x, (int?)y, kind);

    /// <summary>The combatant record of a handle and its character: the pool index and the character index; false for a non-combatant.</summary>
    // orig: sub_2D38F exe 0x2278F via ActorFootprint.Character
    private bool Combatant(int handle, out int pool, out int character)
    {
        pool = 0;
        character = 0;
        if (ActorFootprint.Character(world.Objects, handle) is not { } found)
        {
            return false;
        }
        (pool, character) = (world.Objects.Entry(handle).Index, found);
        return true;
    }

    private int TileX(int actor) => world.Actors.CachedPosition(actor).X >> 4;

    private int TileY(int actor) => world.Actors.CachedPosition(actor).Y >> 4;

    // the attack list: entries of 10 bytes, [+2] the pool kind word, [+4] the pool index word
    private static int EntryKind(byte[] list, int entry) => BinaryPrimitives.ReadUInt16LittleEndian(list.AsSpan(entry * RdffHeader.Size + 2));

    private static int EntryIndex(byte[] list, int entry) => BinaryPrimitives.ReadInt16LittleEndian(list.AsSpan(entry * RdffHeader.Size + 4));

    // C: the original reads the list at index -1 (stack bytes) when no weapon was chosen; here that reads as item 0
    private static int ItemOf(byte[] list, int entry) => entry < 0 ? 0 : EntryIndex(list, entry);

    internal static byte CombatByte(GameWorld world, int pool, int offset) =>
        world.Objects.Pool(ObjectKind.Combatant)![pool * world.Objects.Layout.Stride(ObjectKind.Combatant) + offset];

    internal static short CombatWord(GameWorld world, int pool, int offset) =>
        BinaryPrimitives.ReadInt16LittleEndian(world.Objects.Pool(ObjectKind.Combatant)!.AsSpan(
            pool * world.Objects.Layout.Stride(ObjectKind.Combatant) + offset));

    internal byte CharacterByte(int character, int offset) =>
        world.Objects.Pool(ObjectKind.Character)![character * world.Objects.Layout.Stride(ObjectKind.Character) + offset];

    internal byte ItemByte(int item, int offset) =>
        world.Objects.Pool(ObjectKind.Item)![item * world.Objects.Layout.Stride(ObjectKind.Item) + offset];

    /// <summary>The item type (template index) of an item record: the word at +10; 9999 for none.</summary>
    internal int ItemType(int item) =>
        BinaryPrimitives.ReadUInt16LittleEndian(world.Objects.Pool(ObjectKind.Item)!.AsSpan(
            item * world.Objects.Layout.Stride(ObjectKind.Item) + CombatRecords.TypeRange));

    internal byte TypeByte(int type, int offset) =>
        world.Objects.Pool(ObjectKind.ItemTemplate)![type * world.Objects.Layout.Stride(ObjectKind.ItemTemplate) + offset];

    internal int TypeWord(int type, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(world.Objects.Pool(ObjectKind.ItemTemplate)!.AsSpan(
            type * world.Objects.Layout.Stride(ObjectKind.ItemTemplate) + offset));
}
