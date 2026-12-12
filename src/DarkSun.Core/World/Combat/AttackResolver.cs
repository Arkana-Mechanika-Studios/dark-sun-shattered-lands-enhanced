using DarkSun.Core.Objects;
using DarkSun.Core.Text;
using DarkSun.Core.World;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// An attack: the entry that checks the attacker may attack and hands over to the combat machine afterwards, the resolution that walks
/// the attacker's weapons and blows, and the roll and damage of each blow.
/// </summary>
// orig: do_attack sub_28BF2 exe 0x1DFF2, resolve_attack sub_62639 exe 0x58019, roll_and_damage sub_62E5A exe 0x5883A (mechanical asm);
// tests: AttackTests
public sealed class AttackResolver(GameWorld world)
{
    private const int NoActor = CombatState.NoActor;
    private const int BrokenItemType = 0x6B;
    private const int FirstPromoted = 0x30;
    private const int MaxSwings = 3;
    private const int ExhaustedBlows = 0x63;

    // the damage-mask bits a blow gains from the weapon's (or ammunition's) enchantment: +1, +2 and +3 or more
    private const int PlusOneMask = 0x1000;
    private const int PlusTwoMask = 0x2000;
    private const int PlusThreeMask = 0x8000;
    private const int MeleeDistance = 1;
    private const int MissSound = 7;
    private const int CharmFlag = 0x400;
    private const int ThiefWeight = 0x28;

    /// <summary>The weapon template an unarmed first pass reads: the stale [bp-4] of sub_62639.</summary>
    // orig: sub_28BF2 calls sub_62639 through the overlay stub 41BE:005C; the frame of every party attack in packets fights/gpl049-residue-r1
    // (13 of 13) and fights/gpl104-residue-r1 (62 of 62) holds [bp-4] = 0x005C and [bp-2] = the stub's relocated segment, the far address the
    // overlay manager left at that depth; template 0x5C is not light, so the original never backstabs with an unarmed first pass of a party thief
    internal const int UnarmedTemplateResidue = 0x5C;
    private const int ReflectedFlags = 0x0202;

    private CombatState State => world.CombatState;

    private CombatRecords Records => world.CombatRecords;

    /// <summary>The shared attack list buffer the free attacks and the arrival attack collect into.</summary>
    // orig: the 800-byte buffer 3972:0010 (OrderPath's free attacks, ActorUpdatePass kind 19)
    public AttackList SharedList { get; } = new();

    /// <summary>The script event of an attack (trigger 0x909D); the world update supplies ScriptEvents.Attack.</summary>
    // orig: sub_13C9D exe 0x909D, called by sub_62639 at its end
    public Action<int, int> AttackEvent { get; set; } = (_, _) => { };

    /// <summary>Receives a line per blow (the attacker, the target, the d20, the number needed, the damage) for tests and tracing.</summary>
    public Action<string>? Trace { get; set; }

    /// <summary>The combat state machine (sub_61787) as sub_28BF2 calls it: mode and the actor by reference; the result is the new mode.</summary>
    public delegate int StateMachine(int mode, ref int actor);

    /// <summary>Services the attack entry calls after an attack; the world wires them to the turn machine.</summary>
    public StateMachine? Step { get; set; }

    /// <summary>
    /// The click-to-attack and attack-on-arrival entry: in combat the attacker's status is refreshed and must allow the attack (a ranged
    /// one needs bit 0x20, every one bit 2); the attack is resolved; when the attacker still has a status the combat machine is asked what
    /// comes next (mode 3 in combat, else mode 0), and when combat ended the pre-combat actor leads again.
    /// </summary>
    // orig: sub_28BF2 exe 0x1DFF2 (mechanical asm): the action permission word is read by the handle itself, not the pool index
    //: both tests read the word at 37BD:01D5 + 2 * attacker, so a handle of 42 or more reads past the array
    // (see <see cref="WordAtHandle"/>); the mode test is signed, `cmp si, 1; jle`
    public void Attack(int attacker, int target, int distance)
    {
        var state = State;
        var registers = world.Registers;
        if (registers.InCombat)
        {
            world.CombatMove.Permissions.Refresh(attacker);
            var status = WordAtHandle(attacker);
            if ((short)distance > MeleeDistance && (status & 0x20) == 0)
            {
                return;
            }
            if ((status & CombatState.CanAttack) == 0)
            {
                return;
            }
        }
        var list = new AttackList();
        list.Collect(world, attacker);
        Resolve(attacker, target, list, distance);
        if (state.Actions(attacker) == 0)
        {
            return;
        }
        var actor = attacker;
        var step = Step ?? ((int mode, ref int active) => world.Flow.Step(mode, ref active));
        registers.Mode = (short)step(!registers.InCombat ? registers.Mode : 3, ref actor);
        if (!registers.InCombat)
        {
            world.Flow.RestoreActor();
            var input = world.Engine.Input;
            input.UpdateMode = 1;
            input.Apply(1);
        }
    }

    /// <summary>Applies damage to an actor (sub_62BBA); true when it died outright.</summary>
    public bool ApplyDamage(int actor, int amount) => world.Damage.Apply(actor, amount);

    /// <summary>Queues a death (sub_62D8F).</summary>
    public void Queue(int handle) => world.Deaths.Queue(handle);

    /// <summary>Drains the death queue (sub_62DC1).</summary>
    public void Flush() => world.Deaths.Flush();

    /// <summary>Awards the experience of a hostile creature's death (sub_638D2); the argument is the combat record's pool index.</summary>
    public void AwardDeathExperience(int combatIndex) => world.Deaths.AwardExperience(combatIndex);

    /// <summary>
    /// The word of the combat segment 37BD at <c>01D5 + 2 * handle</c>: the wrapper sub_28BF2 indexes the action permission words by the
    /// handle itself. Handles 0..41 read the words of the pool index of the same number (an alias of the pool, not of the actor); 42 reads
    /// the round scratch actor word 37BD:0229, and 43..84 the movement allowances at 37BD:022B (handle - 43), where a hostile's handle
    /// (46 reads the allowance of pool 3) is not the action word of its own pool.
    /// </summary>
    // orig: sub_28BF2 exe 0x1DFF2: `shl bx, 1; test word ptr es:[bx + 01d5h], 020h` / `2` with bx = the attacker argument
    // UNCERTAIN: what follows the movement allowances (37BD:027F and on) is not modelled; a handle of 85 or more (never a combatant in an
    // active fight: the order promotion puts them below 48) stops with ScriptUnsupportedException
    public ushort WordAtHandle(int handle)
    {
        var state = State;
        var h = (ushort)handle;
        if (h < CombatState.Pool)
        {
            return state.ActionWords[h];
        }
        if (h == CombatState.Pool)
        {
            return state.CycleCursor;
        }
        if (h < 2 * CombatState.Pool + 1)
        {
            return (ushort)state.Moves(h - CombatState.Pool - 1);
        }
        throw new Scripting.ScriptUnsupportedException($"The word at 37BD:01D5 + 2 * {handle} is past the movement allowances, which are not modelled.");
    }

    /// <summary>
    /// Resolves an attack of an attacker on a target with the weapons of its list: -1 when it cannot be made (no combatant, no target, a
    /// ranged attack without a weapon in range), else 0 after the blows, the attack's script event, the deaths and, outside combat, the
    /// start of combat. A party member that attacks outside combat starts the fight.
    /// </summary>
    // orig: sub_62639 exe 0x58019 (mechanical asm)
    // C: the locals persist across the passes of the loop (the enchantment and the item), as the original's frame does
    // BUG: the weapon template of an unarmed first pass is the stale local [bp-4], the residue UnarmedTemplateResidue of a party attack
    public int Resolve(int attacker, int target, AttackList list, int distance)
    {
        var objects = world.Objects;
        var state = State;
        var records = Records;
        var registers = world.Registers;
        var bonus = 0;
        var enchant = 0;
        var weapon = -2;
        var flank = false;
        var targetIsItem = false;
        var backstab = false;
        var item = -1;
        var type = UnarmedTemplateResidue;
        var flags = 0;
        var count = 0;
        if (ActorFootprint.Character(objects, attacker) is not { } attackerCharacter)
        {
            return -1;
        }
        var attackerCombat = objects.Entry(attacker).Index;
        if (!registers.InCombat)
        {
            target = PromoteAndClear(target);
            state.ActionWords[attackerCombat] = 2;
        }
        if ((ushort)target >= NoActor)
        {
            return -1;
        }
        var targetIndex = objects.Entry(target).Index;
        if (objects.Entry(target).Kind == ObjectKind.Item)
        {
            targetIsItem = true;
        }
        var swing = (sbyte)state.Swings[attackerCombat];
        world.Rules.BreakInvisibility(attacker, -1);
        for (var pass = 0; pass <= swing; pass++)
        {
            weapon = list.NextWeapon(records, weapon, distance, out count);
        }
        var attackerRecord = records.Combatant(attackerCombat);
        var character = records.Character(attackerCharacter);
        var armed = false;
        while (Continues(attackerCombat, targetIndex, swing, distance))
        {
            var thac0 = (int)(sbyte)attackerRecord[CombatRecords.ToHit];
            if (weapon < 0)
            {
                item = -1;
                flags = 8;
                var race = character[CombatRecords.Race];
                if (race == 0 || race >= 9)
                {
                    enchant = ((sbyte)character[CombatRecords.ClassLevels] - 2) / 2;
                }
            }
            else
            {
                item = list.Index(weapon);
                var itemRecord = records.Item(item);
                type = CombatRecords.Word(itemRecord, CombatRecords.ItemType);
                flags = CombatRecords.Word(records.Template(type), CombatRecords.TypeWord2);
                bonus = (sbyte)itemRecord[CombatRecords.ItemEnchant];
                enchant = bonus;
                bonus += CombatStats.HitSizeModifier(objects, item, type);
                if (distance <= MeleeDistance)
                {
                    bonus += world.Rules.DefenceAdjustment(count, attacker);
                }
                else
                {
                    list.Ammunition(world, item, type, false);
                    if ((sbyte)state.AmmunitionEnchant > enchant)
                    {
                        enchant = (sbyte)state.AmmunitionEnchant;
                    }
                }
            }
            flags |= EnchantmentFlags(enchant);
            if (distance > MeleeDistance && (weapon <= -1 || (sbyte)records.Template(type)[CombatRecords.TypeRange] < distance))
            {
                return -1;
            }
            var builder = world.PathService.Builder;
            var (attackerX, attackerY) = world.Actors.CachedPosition(attacker);
            var (targetX, targetY) = world.Actors.CachedPosition(target);
            var direction = builder.Direction(targetX >> 4, targetY >> 4, attackerX >> 4, attackerY >> 4);
            state.AttackDirection = (short)(direction + 4 >= 8 ? direction - 4 : direction + 4);
            CombatRecords.SetWord(attackerRecord, CombatRecords.Facing, state.AttackDirection);
            if (!targetIsItem)
            {
                var previous = (sbyte)state.FirstAttackDirection[targetIndex];
                if (previous >= 0)
                {
                    if (previous == AddDirection(direction, 4))
                    {
                        flank = true;
                        thac0 -= 2;
                        if (Backstabs(records, character, distance, type))
                        {
                            thac0 -= 2;
                            backstab = true;
                        }
                    }
                }
                else
                {
                    state.FirstAttackDirection[targetIndex] = (byte)direction;
                }
            }
            var armorClass = world.Rules.ArmorClass(target, attacker, flank);
            thac0 -= world.Rules.ToHitModifier(target, attacker, distance);
            if (attacker >= PartyRoster.Size)
            {
                bonus += world.Difficulty - 1;
            }
            state.AttackTarget = (short)target;
            int roll;
            do
            {
                roll = RollAndDamage(list, thac0 - bonus, armorClass, attackerCombat, attackerCharacter, item, type, distance, attacker, swing,
                    flags, backstab, flank);
                if (roll < 0)
                {
                    break;
                }
                var again = targetIsItem
                    ? CombatRecords.Word(records.Item(targetIndex), CombatRecords.ItemType) != BrokenItemType
                    : records.Combatant(targetIndex)[CombatRecords.Status] == (byte)CombatStatus.Okay;
                if (!again || state.ActionWords[attackerCombat] == 0)
                {
                    break;
                }
            }
            while (true);
            if (weapon >= 0 && roll > 0)
            {
                BreakWeapon(item, type);
            }
            armed = weapon >= 0;
            if (targetIsItem || records.Combatant(targetIndex)[CombatRecords.Status] == (byte)CombatStatus.Okay || (sbyte)state.BlowsUsed[attackerCombat] >= ExhaustedBlows)
            {
                weapon = list.NextWeapon(records, weapon, distance, out count);
                swing++;
                state.BlowsUsed[attackerCombat] = 0;
            }
        }
        state.Swings[attackerCombat] = (byte)swing;
        if (EndsTurn(swing, targetIsItem, targetIndex, distance, armed, weapon, character))
        {
            state.GrantActions(attacker, 0);
        }
        AttackEvent(attacker, target);
        world.Attacks.Flush();
        if (!registers.InCombat && !targetIsItem && world.Combat.CanStart())
        {
            registers.Mode = CombatMode.Starting;
            world.Combat.SelectMusic(attacker > PartyRoster.Size ? attacker : target);
        }
        return 0;
    }

    /// <summary>The attack flags an enchantment sets: the +1 flag for +1 and more, the +2 flag for +2 and more, the +3 flag for +3 and more.</summary>
    // orig: sub_62639, the enchantment tests before the direction (cmp enchant, 0 / 1 / 2; or flags, mask)
    internal static int EnchantmentFlags(int enchant) =>
        (enchant > 0 ? PlusOneMask : 0) | (enchant > 1 ? PlusTwoMask : 0) | (enchant > 2 ? PlusThreeMask : 0);

    /// <summary>A flanking blow is a backstab: a thief (class flag 0x400) in melee with a weapon template of weight 0x28 or less.</summary>
    // orig: sub_62639 after a flank: `test word ptr es:[bx+12h], 400h`, `cmp word ptr [bp+0Eh], 1`, then at exe 0x58322 the weight of template
    // [bp-4], `cmp word ptr es:[bx+4], 28h; jg`
    internal static bool Backstabs(CombatRecords records, ReadOnlySpan<byte> character, int distance, int type) =>
        (CombatRecords.Word(character, CombatRecords.ClassFlags) & CharmFlag) != 0 && distance == MeleeDistance
        && CombatRecords.Word(records.Template(type), CombatRecords.TypeWeight) <= ThiefWeight;

    // the target's handle after the tables are cleared and every combatant is given an order slot (sub_619A2, which returns sub_74EA3(handle))
    private int PromoteAndClear(int target)
    {
        var promoted = target;
        for (var handle = FirstPromoted; handle < ObjectStore.SearchedHandles; handle++)
        {
            if (world.Objects.Entry(handle).Kind == ObjectKind.Combatant)
            {
                var slot = world.Resolver.Resolve(handle);
                if (handle == target)
                {
                    promoted = slot;
                }
            }
        }
        world.Flow.Order.Clear();
        return promoted;
    }

    // orig: the loop test at exe 0x58479..0x584C0 (L_0467): another pass while swings are left, the attacker has an action permission word, the
    // target is still standing, a ranged attack only on its first swing, and the attack bit is set
    // C: the status read is the combat record at [bp-10h], the target's pool index, an item target's index too (the original reads the combat
    // record of that number, CombatRecords.StatusAt; a number past the pool, as many items have, makes no swing)
    private bool Continues(int attackerCombat, int targetIndex, int swing, int distance)
    {
        var state = State;
        return swing < MaxSwings && state.ActionWords[attackerCombat] != 0
            && Records.StatusAt(targetIndex) == (byte)CombatStatus.Okay
            && (distance <= MeleeDistance || swing == 0) && (state.ActionWords[attackerCombat] & CombatState.CanAttack) != 0;
    }

    // orig: exe 0x584B4..0x58535 (L_04B4): the turn ends after a third swing, against a target still standing (or an unbroken item), after a
    // ranged swing, and when the attacker used a weapon that has no successor and its sheet has no further attack in this slot
    private bool EndsTurn(int swing, bool targetIsItem, int targetIndex, int distance, bool armed, int weapon, Span<byte> character)
    {
        var records = Records;
        if (swing >= MaxSwings)
        {
            return true;
        }
        if (targetIsItem && CombatRecords.Word(records.Item(targetIndex), CombatRecords.ItemType) != BrokenItemType)
        {
            return true;
        }
        if (!targetIsItem && records.Combatant(targetIndex)[CombatRecords.Status] == (byte)CombatStatus.Okay)
        {
            return true;
        }
        if (distance > MeleeDistance && swing > 0)
        {
            return true;
        }
        return armed && weapon < 0 && character[CombatRecords.AttackCounts + swing] == 0;
    }

    /// <summary>The direction added to another, wrapped to 0..7.</summary>
    // orig: sub_62E3E exe 0x5881E (matched)
    public static int AddDirection(int first, int second)
    {
        var sum = first + second;
        if (sum >= 8)
        {
            sum -= 8;
        }
        if (sum < 0)
        {
            sum += 8;
        }
        return sum;
    }

    /// <summary>A struck weapon that is not magical and not special may break: one chance in 160 for the low weapon classes; the item becomes a broken one and a message tells.</summary>
    // orig: sub_64178 exe 0x59B58 (mechanical asm) with sub_644B6 exe 0x59E96 (matched); the class table at exe 0x59C71 makes every class 0..3 breakable
    public void BreakWeapon(int item, int type)
    {
        var records = Records;
        var itemRecord = records.Item(item);
        var chance = 0;
        if ((records.Template(type)[CombatRecords.TypeClass] & 0x80) == 0 && itemRecord[CombatRecords.ItemEnchant] == 0
            && itemRecord[CombatRecords.ItemSpecial] == 0 && (records.Template(type)[CombatRecords.TypeClass] & 0xF) <= 3)
        {
            chance = 1;
        }
        var random = world.Random;
        if (Dice.Scaled(random.Next, 8) < chance && Dice.Scaled(random.Next, 20) < chance)
        {
            var name = CombatRecords.Word(itemRecord, CombatRecords.ItemName);
            var text = (ushort)name < ObjectStore.NoObject ? ReadName(records.Name(name)) : string.Empty;
            ResetItem(item);
            world.Notice($"{text} is broken !");
        }
    }

    private static string ReadName(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        return System.Text.Encoding.Latin1.GetString(end < 0 ? field : field[..end]);
    }

    /// <summary>Resets an item record to the broken template: type 0x6B, id -1210, no charges.</summary>
    // orig: sub_644B6 exe 0x59E96 (matched)
    public void ResetItem(int item)
    {
        var record = Records.Item(item);
        CombatRecords.SetWord(record, CombatRecords.ItemType, 0x6B);
        CombatRecords.SetWord(record, CombatRecords.ItemName, 0xCB);
        CombatRecords.SetWord(record, 12, 0);
        CombatRecords.SetWord(record, CombatRecords.ItemId, -1210);
        record[CombatRecords.ItemSpecial] = 0;
        record[CombatRecords.ItemCooldown] = 0;
        record[CombatRecords.ItemEnchant] = 0;
        CombatRecords.SetWord(record, 6, 0);
        CombatRecords.SetWord(record, CombatRecords.ItemCount, 0);
        record[CombatRecords.ItemPriorityByte] = 1;
    }

    /// <summary>
    /// The blows of one attack: each blow rolls a d20 against the to-hit threshold (a 20 always hits, a 1 never, a ranged attack hits only
    /// on its first swing), rolls the damage, applies a backstab multiplier, shows the swing, hits the target through the effect engine
    /// (a reflecting target sends it back at a melee attacker), and a weapon with a special power casts it. Stops after the first hit.
    /// Returns the damage done by the hit, -1 when every blow is spent and none hit, 0 when blows remain and none hit.
    /// </summary>
    // orig: sub_62E5A exe 0x5883A (mechanical asm)
    // C: the blow count is halved with a rounding that alternates with the parity of the game time in minutes; the counter 37BD:0181 of the
    // attacker counts the blows used and is set to 0x63 when they are spent
    private int RollAndDamage(AttackList list, int threshold, int armorClass, int attackerCombat, int attackerCharacter, int item, int type,
        int distance, int attacker, int swing, int flags, bool backstab, bool flank)
    {
        var state = State;
        var total = 0;
        var damage = 0;
        var used = (sbyte)state.BlowsUsed[attackerCombat];
        var (blows, diceCount, sides, bonus) = PlanBlows(list, attackerCharacter, item, type, distance, attacker, swing, used);
        var pass = used;
        while (pass < blows && total == 0)
        {
            damage = 0;
            var roll = Dice.Scaled(world.Random.Next, 20) + 1;
            list.Ammunition(world, item, type, true);
            if (roll == 20 || (roll != 1 && !(threshold - armorClass > roll)))
            {
                if (swing != 0 && distance > MeleeDistance)
                {
                    world.CombatHost.Sound(MissSound);
                }
                else
                {
                    damage = Dice.Roll(world.Random.Next, diceCount, sides, bonus);
                    if (damage <= 0)
                    {
                        damage = 1;
                    }
                    if (distance <= MeleeDistance)
                    {
                        damage = world.Rules.SkillDamage(attacker, damage);
                    }
                    total += damage;
                }
            }
            else
            {
                world.CombatHost.Sound(MissSound);
            }
            Trace?.Invoke($"blow {pass + 1}/{blows}: {attacker} -> {state.AttackTarget} d20 {roll} needs {Math.Max(2, Math.Min(20, threshold - armorClass))} " +
                $"(threshold {threshold}, armour class {armorClass}) damage {damage}");
            if (swing != 0 && distance > MeleeDistance)
            {
                state.BlowsUsed[attackerCombat]++;
                pass++;
                continue;
            }
            if (backstab && flank && (sbyte)state.BlowsUsed[attackerCombat] <= 1)
            {
                damage *= world.Rules.BackstabMultiplier(attacker);
            }
            Swing(attacker, distance, item);
            if (damage > 0)
            {
                Hit(attacker, attackerCombat, attackerCharacter, item, type, distance, swing, flags, flank, ref damage);
            }
            state.BlowsUsed[attackerCombat]++;
            pass++;
        }
        if (pass >= blows && total == 0)
        {
            total = -1;
        }
        if (pass >= blows)
        {
            state.BlowsUsed[attackerCombat] = ExhaustedBlows;
        }
        return total;
    }

    // how many blows the attack may make and the dice it rolls: the weapon's (or the creature's own) dice, the speed class doubling or halving the
    // blows, the halving with the rounding that alternates with the parity of the game time in minutes, and the ammunition limiting them
    private (int Blows, int DiceCount, int Sides, int Bonus) PlanBlows(AttackList list, int attackerCharacter, int item, int type, int distance, int attacker, int swing,
        int used)
    {
        var state = State;
        var records = Records;
        var objects = world.Objects;
        int blows;
        int diceCount;
        int sides;
        int bonus;
        var character = records.Character(attackerCharacter);
        if (item >= 0)
        {
            var template = records.Template(type);
            blows = distance > MeleeDistance ? (sbyte)template[CombatRecords.TypeRate] : (sbyte)character[CombatRecords.Blows];
            diceCount = (sbyte)template[CombatRecords.TypeDice];
            sides = (sbyte)template[CombatRecords.TypeSides];
            bonus = (sbyte)template[CombatRecords.TypeDamageBonus] + (sbyte)records.Item(item)[CombatRecords.ItemEnchant]
                + CombatStats.DamageSizeModifier(objects, item, type);
        }
        else
        {
            (blows, diceCount, sides, bonus) = (0, 0, 0, 0);
        }
        if (item < 0)
        {
            (blows, diceCount, sides, bonus) = world.Rules.WeaponDice(attacker, swing);
        }
        var speed = CombatStats.SpeedClass(world, attacker);
        if (speed == CombatStats.Hasted)
        {
            blows = (short)(blows * 2);
        }
        if (speed == CombatStats.Slowed)
        {
            blows /= 2;
        }
        blows = (short)((blows + (int)((world.Registers.Time / 60) & 1)) / 2);
        var ammunition = list.Ammunition(world, item, type, false);
        bonus += (sbyte)state.AmmunitionEnchant;
        var limit = AmmunitionLimit(used, ammunition, world.Fixed);
        if (blows > limit)
        {
            blows = limit;
            if (ammunition == 0)
            {
                world.Notice(OriginalText.Get(OriginalMessage.OutOfAmmo));
            }
        }
        return (blows, diceCount, sides, bonus);
    }

    /// <summary>The most blows an attack may count to with the ammunition left: the blows of the round already made are counted in the blows.</summary>
    // C: the ammunition limit of PlanBlows
    // BUG: the round's blow count (which includes the shots already made) is cut to the arrows still left, so an archer with no more arrows than
    // shots who kills with an early shot cannot shoot its remaining arrows: the count is reached and its attacks for the round are over
    internal static int AmmunitionLimit(int used, int ammunition, bool fixedMode) =>
        // FIX(quiver-empty-ends-turn): the shots already made are added to the arrows left, so each arrow left can still be shot
        fixedMode ? used + ammunition : ammunition;

    // the attack shown: the direction the attacker faces, the swing or the item that flies, the melee sound (sub_89730, AttackAnimation)
    private void Swing(int attacker, int distance, int item)
    {
        var state = State;
        var itemId = item >= 0 ? -CombatRecords.Word(Records.Item(item), CombatRecords.ItemId) : 0;
        world.AttackPresentation.Swing(attacker, state.AttackTarget, state.AttackDirection, distance, itemId);
    }

    // orig: exe 0x58B2F..0x58BE1: the hit goes through the effect engine, once more against the attacker when the target reflects a melee blow,
    // then the weapon's special power is cast on the target and its charge reset
    private void Hit(int attacker, int attackerCombat, int attackerCharacter, int item, int type, int distance, int swing, int flags, bool flank,
        ref int damage)
    {
        var state = State;
        var records = Records;
        var victim = (int)state.AttackTarget;
        var hitFlags = flags;
        do
        {
            var hit = new HitInfo(victim, attacker, -1, hitFlags, (short)(damage * 2), distance > MeleeDistance, flank ? 4 : 0, distance, (byte)swing,
                (sbyte)records.Character(attackerCharacter)[CombatRecords.ClassLevels], records.Combatant(attackerCombat)[CombatRecords.Allegiance]);
            world.CombatEffects.ApplyHit(hit, ref damage);
            if (attacker != victim && distance == MeleeDistance && world.Rules.HasEffect(state.AttackTarget, (byte)EffectKind.FireShield))
            {
                victim = attacker;
                hitFlags = ReflectedFlags;
                continue;
            }
            break;
        }
        while (true);
        if (item < 0 || records.Item(item)[CombatRecords.ItemSpecial] == 0)
        {
            return;
        }
        var power = (byte)(records.Item(item)[CombatRecords.ItemSpecial] - 1);
        if (power >= 0xC4)
        {
            return;
        }
        if (world.CombatEffects.PowerKind(power) == 1 && (sbyte)records.Item(item)[CombatRecords.ItemEnchant] >= 0)
        {
            return;
        }
        var (targetX, targetY) = world.Actors.CachedPosition(state.AttackTarget);
        // orig: the repeat counter is the stack byte [bp-15h] of sub_62E5A, set to 0 at L_031A (exe 0x58B54, `mov byte ptr [bp-15h], 0`) on every
        // path to this cast (an item record is present); the cast receives its address, so a fresh counter of 0 is the original's
        world.CombatEffects.CastPower(new CastRequest(attacker, state.AttackTarget, power, 6, targetX, targetY, targetX, targetY, new Powers.RepeatCounter(), 1, 1));
        world.Rules.ResetCharge(item);
    }
}
