using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

// The descriptor-specific effect dispatch and its helpers (part "pdispatch"); the item leaves are in PowerEngine.Items.cs.
public sealed partial class PowerEngine
{
    // combat record offsets read by the dispatch (CombatRecords names the ones it knows)
    private const int CombatAbility = CombatRecords.Abilities; // +34: the first ability byte, read as a signed char

    // orig: the raise-dead counters, one in each record: character +29 and combat +36 are both lowered by a raise dead (what the counters count is not traced)
    private const int CombatRaiseCounter = 36;

    // character record offsets
    private const int CharacterRaiseCounter = 29;
    private const int CharacterLevel = CombatRecords.ClassLevels; // +36: the first class level

    // the refresh bits of the dispatch's local flag byte [bp-15h]: set by a branch, run in this order at the end
    private const byte RecalculateTarget = 1;
    private const byte RecalculateSource = 2;
    private const byte RefreshTarget = 8;
    private const byte RefreshSource = 4;

    /// <summary>The dispatch's per-call state: the stack words and the locals the branches share.</summary>
    private struct DispatchFrame
    {
        public short Target;
        public short Source;
        public ActorConditions Snapshot;
        public short Descriptor;
        public byte Saved;
        public byte Level;
        public byte Allegiance;
        public short Duration;

        /// <summary>The ORed result byte (the original ORs through its near pointer).</summary>
        public PowerResult Result;

        /// <summary>[bp-15h]: which recalculations and refreshes to run after the branches.</summary>
        public byte Pending;

        /// <summary>[bp-11h]: the magnitude of branch 157, the auxiliary byte of branches 79, 85 and 89 (never set on their path).</summary>
        // BUG (changed): the original stores the uninitialised stack byte [bp-11h] as the auxiliary of conditions 72/70/71 (powers 79/85/89, exe
        // 0x79729/0x79754/0x7977F); the C# stores 0. The byte is residue of earlier frames: right after the prologue it held 75 in all 14 dispatches
        // of packet fights/gpl049-residue-r1 and 239, 0, 74 or 75 in those of fights/gpl104-residue-r1, varying with the path
        public byte Magnitude;
    }

    /// <summary>The descriptor-specific effects of a power on a target; ORs the result byte.</summary>
    // orig: sub_81576 exe 0x79186 (target, source, far target conditions, descriptor, saved byte, near result pointer, level, allegiance,
    // duration); the primary table of 38 keys at exe 0x79936 / targets 0x79982, the second table of five keys at exe 0x798D2, which
    // runs only when the saved byte is 0
    // C: the doc's "0x7AC91 accepts" of 135 is the predicate at 0x7AEDC (sub_832CC); 108 sets bit 1 (not 2) when the allegiances differ
    public void Dispatch(short target, short source, ActorConditions targetConditions, short descriptor, byte saved, ref PowerResult result,
        byte level, byte allegiance, short duration)
    {
        ArgumentNullException.ThrowIfNull(targetConditions);
        var frame = new DispatchFrame
        {
            Target = target,
            Source = source,
            Snapshot = targetConditions,
            Descriptor = descriptor,
            Saved = saved,
            Level = level,
            Allegiance = allegiance,
            Duration = duration,
        };
        Primary(ref frame);
        if (frame.Saved == 0)
        {
            Secondary(ref frame);
        }
        if ((frame.Pending & RecalculateTarget) != 0)
        {
            World.EffectServices.Recalculate(frame.Target);
        }
        if ((frame.Pending & RecalculateSource) != 0)
        {
            World.EffectServices.Recalculate(frame.Source);
        }
        if ((frame.Pending & RefreshTarget) != 0)
        {
            Refresh(frame.Target);
        }
        if ((frame.Pending & RefreshSource) != 0)
        {
            Refresh(frame.Source);
        }
        result |= frame.Result;
    }

    // the primary table
    private void Primary(ref DispatchFrame frame)
    {
        switch ((PowerId)frame.Descriptor)
        {
            case PowerId.RemoveInvisibility:
                // 0x2AD: remove condition 23
                Effects().RemoveKind(frame.Target, EffectKind.Invisible);
                frame.Result |= PowerResult.Effect;
                break;
            case PowerId.FreeMovement20:
            case PowerId.FreeMovement105:
            case PowerId.FreeMovement117:
                // 0x280: remove 47; remove 34 too unless the snapshot has 35
                Effects().RemoveKind(frame.Target, EffectKind.Slowed);
                if (!frame.Snapshot.Has(EffectKind.Poisoned))
                {
                    Effects().RemoveKind(frame.Target, EffectKind.Paralyzed);
                }
                frame.Result |= PowerResult.Effect;
                break;
            case PowerId.StrengthBonus23:
            case PowerId.StrengthBonus148:
                AddStrengthBonus(ref frame);
                break;
            case PowerId.TakeCondition13AndStrengthBonus:
                // 0x2B8: condition 13 moves from the target to the source, then the branch of 23 (AddStrengthBonus)
                if (frame.Snapshot.Has(EffectKind.Diseased))
                {
                    Effects().ApplyChecked(frame.Source, frame.Target, frame.Descriptor, (sbyte)EffectKind.Diseased, frame.Duration, 0);
                    Effects().RemoveKind(frame.Target, (byte)EffectKind.Diseased);
                    frame.Result |= PowerResult.Effect;
                }
                if (AbsorbDiseaseAddsStrength(World.Fixed))
                {
                    AddStrengthBonus(ref frame);
                }
                break;
            case PowerId.DispelByChance26:
            case PowerId.DispelByChance98:
                DispelByChance(ref frame);
                break;
            case PowerId.ChangeMovement29:
            case PowerId.ChangeMovement37:
                ChangeMovement(ref frame);
                break;
            case PowerId.SiphonLevelDice:
                // 0x4EE: (level / 2) d6 to the target, condition 69 to the source; refresh the source
                SiphonDamage(ref frame, Dice.Roll(World.Random.Next, frame.Level >> 1, 6));
                break;
            case PowerId.SiphonD6:
                SiphonDamage(ref frame, Dice.Roll(World.Random.Next, 1, 6));
                break;
            case PowerId.SlayRace14At60:
            case PowerId.SlayRace14At107:
                SlayRace14(ref frame);
                break;
            case PowerId.HealD8:
                Heal(ref frame, (short)Dice.Roll(World.Random.Next, 1, 8));
                break;
            case PowerId.Heal2D8Plus1:
                Heal(ref frame, (short)(Dice.Roll(World.Random.Next, 2, 8) + 1));
                break;
            case PowerId.Heal3D8Plus3:
                Heal(ref frame, (short)(Dice.Roll(World.Random.Next, 3, 8) + 3));
                break;
            case PowerId.HealTwo:
                Heal(ref frame, 2);
                break;
            case PowerId.GrantItem79:
                GiveItemCondition(ref frame, 30024, 72);
                break;
            case PowerId.GrantItem85:
                GiveItemCondition(ref frame, 30025, 70);
                break;
            case PowerId.GrantItem89:
                GiveItemCondition(ref frame, 30026, 71);
                break;
            case PowerId.TemporaryHitPointsD8:
                // 0x4C9: condition 69 on the target with 1d8, then refresh it
                AddTemporaryHitPoints(frame.Target, frame.Source, (byte)Dice.Roll(World.Random.Next, 1, 8), frame.Descriptor);
                frame.Pending |= RefreshTarget;
                frame.Result |= PowerResult.Effect;
                break;
            case PowerId.RaiseStrengthToBase:
                RaiseStrengthToBase(ref frame);
                break;
            case PowerId.HealOrCurse:
                HealOrCurse(ref frame);
                break;
            case PowerId.Effect50For60:
                // 0x267: condition 50 for 60, auxiliary 0
                Effects().ApplyChecked(frame.Target, frame.Source, frame.Descriptor, 0x32, 60, 0);
                frame.Result |= PowerResult.Effect;
                break;
            case PowerId.RaiseDead:
                RaiseDead(ref frame);
                break;
            case PowerId.QueueFollowUpAndWearItem:
                // 0x670: queue descriptor 195, then the inventory operation (always 1)
                EnqueueCast(frame.Target, frame.Source, (short)PowerId.FollowUpOf138, frame.Level);
                if (WearOutItem(frame.Target))
                {
                    frame.Result |= PowerResult.Effect;
                }
                break;
            case PowerId.RecalculateTarget153:
                // 0x329: only the target's recalculation
                frame.Pending |= RecalculateTarget;
                break;
            case PowerId.DrainToHeal:
                DrainToHeal(ref frame);
                break;
            case PowerId.ShareStrength:
                ShareAbility(ref frame);
                break;
            case PowerId.HalveToTwentyPercent:
                HalveToTwentyPercent(ref frame);
                break;
            case PowerId.StrengthPenalty172:
                // 0x3E0: condition 68, auxiliary -1
                Effects().ApplyChecked(frame.Target, frame.Source, frame.Descriptor, (sbyte)EffectKind.Weakened, frame.Duration, 0xFF);
                frame.Result |= PowerResult.Effect;
                break;
            case PowerId.CorrodeArmor178:
            case PowerId.CorrodeArmor186:
                if (CorrodeArmor(frame.Target))
                {
                    frame.Result |= PowerResult.Effect;
                }
                break;
            case PowerId.CorrodeWeapon:
                if (CorrodeWeapon(frame.Target))
                {
                    frame.Result |= PowerResult.Effect;
                }
                break;
            case PowerId.DeathCheck:
                DeathCheck(frame.Target, frame.Source, ref frame.Result, frame.Level);
                break;
            case PowerId.RemoveListedConditions:
                RemoveListedConditions(ref frame);
                break;
        }
    }

    // the five-key table: only for a target that did not save
    private void Secondary(ref DispatchFrame frame)
    {
        switch ((PowerId)frame.Descriptor)
        {
            case PowerId.StrengthPenalty3:
                AddStrengthModifier(ref frame, 0xFF);
                break;
            case PowerId.StrengthPenalty183:
                AddStrengthModifier(ref frame, 0xFB);
                break;
            case PowerId.Damage10000:
                // 0x6F6: 10000 damage through the final damage service
                World.Damage.Apply(frame.Target, 10000);
                frame.Result |= PowerResult.Damage;
                break;
            case PowerId.Damage1000:
                World.Damage.Apply(frame.Target, 1000);
                frame.Result |= PowerResult.Damage;
                break;
            case PowerId.RecalculateTarget62:
                // 0x70C: only the target's recalculation
                frame.Pending |= RecalculateTarget;
                break;
        }
    }

    private ActorEffects Effects() => World.Effects ?? throw new ScriptUnsupportedException("The world holds no effects.");

    private Span<byte> TargetCombat(in DispatchFrame frame) => Records.CombatantOf(frame.Target);

    private Span<byte> SourceCombat(in DispatchFrame frame) => Records.CombatantOf(frame.Source);

    private Span<byte> TargetCharacter(in DispatchFrame frame) => Records.CharacterOf(frame.Target);

    /// <summary>Whether Absorb Disease (147) goes on into the strength bonus of descriptor 23 after taking the disease.</summary>
    // BUG: the branch of 147 runs on into the branch of 23, so Absorb Disease also gives a strength bonus, with or without a disease to take
    internal static bool AbsorbDiseaseAddsStrength(bool fixedMode) =>
        // FIX(absorb-disease-gives-str): Absorb Disease only takes the disease
        !fixedMode;

    // 0x2EA: condition 67 (66 for descriptor 148), a strength modifier, with duration d and auxiliary 1d6; recalculate the target
    private void AddStrengthBonus(ref DispatchFrame frame)
    {
        var kind = frame.Descriptor == (short)PowerId.StrengthBonus148 ? EffectKind.AdrenalinControl : EffectKind.Strength;
        var magnitude = (byte)Dice.Roll(World.Random.Next, 1, 6);
        Effects().ApplyChecked(frame.Target, frame.Source, frame.Descriptor, (sbyte)kind, frame.Duration, magnitude);
        frame.Result |= PowerResult.Effect;
        frame.Pending |= RecalculateTarget;
    }

    // 0x158: each present condition (not 4/13/19/30/32/35/49/50/51/54) goes when 1d100 <= 50 + 5 level - 5 strength
    private void DispelByChance(ref DispatchFrame frame)
    {
        ReadOnlySpan<byte> exempt = [4, 13, 19, 30, 32, 35, 49, 50, 51, 54];
        for (var kind = 0; kind < 0x4A; kind++)
        {
            if (!frame.Snapshot.Has(kind) || exempt.Contains((byte)kind))
            {
                continue;
            }
            var strength = World.CombatEffects.EffectStrength(frame.Target, kind);
            var threshold = (short)((short)(frame.Level * 5 + 0x32) - (short)(strength * 5));
            if (threshold < Dice.Roll(World.Random.Next, 1, 100))
            {
                continue;
            }
            Effects().RemoveKind(frame.Target, (byte)kind);
            frame.Result |= PowerResult.Effect;
        }
    }

    // 0x1F2: remove the present conditions 1/3/8/11/12/17/31/33/45/47
    private void RemoveListedConditions(ref DispatchFrame frame)
    {
        ReadOnlySpan<byte> kinds = [1, 3, 8, 11, 12, 17, 31, 33, 45, 47];
        for (var kind = 0; kind < 0x4A; kind++)
        {
            if (frame.Snapshot.Has(kind) && kinds.Contains((byte)kind))
            {
                Effects().RemoveKind(frame.Target, (byte)kind);
                frame.Result |= PowerResult.Effect;
            }
        }
    }

    // 0x8D: a slowed target's round movement is halved toward zero, a hasted one's doubled but capped at 20 times the movement byte
    private void ChangeMovement(ref DispatchFrame frame)
    {
        var pool = World.Objects.Entry(frame.Target).Index;
        var speed = CombatStats.SpeedClass(World, frame.Target);
        var state = World.CombatState;
        if (speed == CombatStats.Slowed)
        {
            state.SetMoves(pool, (short)(state.Moves(pool) / 2));
        }
        else if (speed == CombatStats.Hasted)
        {
            var limit = (short)((short)((sbyte)TargetCombat(frame)[CombatRecords.Movement] << 1) * 10);
            var doubled = (short)(state.Moves(pool) * 2);
            state.SetMoves(pool, doubled);
            if (limit < doubled)
            {
                state.SetMoves(pool, limit);
            }
        }
    }

    // 0x117: race 14 and 1d20 >= 11 - level + the target's first class level: 1000 damage
    private void SlayRace14(ref DispatchFrame frame)
    {
        var threshold = (short)(11 - frame.Level + (sbyte)TargetCharacter(frame)[CharacterLevel]);
        if (threshold > Dice.Roll(World.Random.Next, 1, 20) || TargetCharacter(frame)[CombatRecords.Race] != 14)
        {
            return;
        }
        PresentDamage(frame.Target, -1, 0xFFFF, 1000);
        frame.Result |= PowerResult.Damage;
    }

    private void Heal(ref DispatchFrame frame, short amount)
    {
        World.EffectServices.Heal(frame.Target, amount);
        frame.Result |= PowerResult.Effect;
    }

    // 0x4EE / 0x51D: the damage to the target and condition 69 to the source (sub_840FE); refresh the source
    private void SiphonDamage(ref DispatchFrame frame, int roll)
    {
        DamageAndTemporaryHitPoints(frame.Target, frame.Source, (byte)roll, (ushort)roll, frame.Descriptor);
        frame.Result |= PowerResult.Damage | PowerResult.Effect;
        frame.Pending |= RefreshSource;
    }

    // 0x587 / 0x5B2 / 0x5DD: the item the power makes (sub_81DBE); when given, condition 72 / 70 / 71 on the source, attributed to the target
    private void GiveItemCondition(ref DispatchFrame frame, short item, sbyte kind)
    {
        if (!CreateItemInSlot(1, item, frame.Target, 3))
        {
            return;
        }
        Effects().ApplyChecked(frame.Source, frame.Target, frame.Descriptor, kind, frame.Duration, frame.Magnitude);
        frame.Result |= PowerResult.Effect;
    }

    // 0x3BF: the target's combat byte 34 rises to its character's byte 27
    private void RaiseStrengthToBase(ref DispatchFrame frame)
    {
        var combat = TargetCombat(frame);
        var floor = (sbyte)TargetCharacter(frame)[CombatRecords.BaseStrength];
        if ((sbyte)combat[CombatAbility] >= floor)
        {
            return;
        }
        combat[CombatAbility] = (byte)floor;
        frame.Result |= PowerResult.Effect;
    }

    // 0x477: an ally of the caster's allegiance heals 2d6; otherwise a failed save gives condition 34 (duration d, auxiliary 0), and both
    // paths of the second kind then OR bit 1 into the result
    private void HealOrCurse(ref DispatchFrame frame)
    {
        if (TargetCombat(frame)[CombatRecords.Allegiance] == frame.Allegiance)
        {
            Heal(ref frame, (short)Dice.Roll(World.Random.Next, 2, 6));
            return;
        }
        if (frame.Saved == 0)
        {
            Effects().ApplyChecked(frame.Target, frame.Source, frame.Descriptor, (sbyte)EffectKind.Paralyzed, frame.Duration, 0);
        }
        frame.Result |= PowerResult.Damage;
    }

    // 0x610: the revival (sub_832CC): a counter of the character and of the combat record go down, the target is at 1 hit point in
    // condition 1 and its sprite loses flag 0x10; otherwise its status is 8
    private void RaiseDead(ref DispatchFrame frame)
    {
        if (!CanRevive(frame.Target))
        {
            return;
        }
        var character = TargetCharacter(frame);
        var combat = TargetCombat(frame);
        if (character[CharacterRaiseCounter] != 0 && combat[CombatRaiseCounter] != 0)
        {
            character[CharacterRaiseCounter]--;
            combat[CombatRaiseCounter]--;
            CombatRecords.SetWord(combat, CombatRecords.HitPoints, 1);
            combat[CombatRecords.Status] = (byte)CombatStatus.Okay;
            frame.Result |= PowerResult.Effect;
            var visible = World.Resolver.Visible;
            var index = World.Actors.VisibleIndex(frame.Target);
            var record = visible.Get(index);
            visible.Set(index, record with { Flags = (byte)(record.Flags & 0xEF) });
        }
        else
        {
            combat[CombatRecords.Status] = (byte)CombatStatus.Gone;
        }
    }

    // 0x420: the smaller of the target's missing hit points and the source's hit points - 5 passes from source to target (sub_8400D)
    // C: the amount is tested as an unsigned word, so a negative one still heals and costs the source that many
    private void DrainToHeal(ref DispatchFrame frame)
    {
        var room = (short)(CombatRecords.Word(TargetCharacter(frame), CombatRecords.BaseHitPoints) - CombatRecords.Word(TargetCombat(frame), CombatRecords.HitPoints));
        var spare = (short)(CombatRecords.Word(SourceCombat(frame), CombatRecords.HitPoints) - 5);
        var amount = room < spare ? room : spare;
        if ((ushort)amount == 0)
        {
            return;
        }
        World.EffectServices.Heal(frame.Target, amount);
        var source = SourceCombat(frame);
        CombatRecords.SetWord(source, CombatRecords.HitPoints, CombatRecords.Word(source, CombatRecords.HitPoints) - amount);
        frame.Result |= PowerResult.Effect;
    }

    // 0x330: the smaller positive of 24 - the target's byte 34 and (the source's byte 34 - 3) / 2 goes to the target as condition 64 and,
    // doubled and negated, to the source as condition 65; both recalculate
    private void ShareAbility(ref DispatchFrame frame)
    {
        var gap = (short)(0x18 - (sbyte)TargetCombat(frame)[CombatAbility]);
        var half = (short)((short)((sbyte)SourceCombat(frame)[CombatAbility] - 3) / 2);
        var magnitude = (sbyte)(gap < half ? (byte)(0x18 - TargetCombat(frame)[CombatAbility]) : (byte)half);
        frame.Magnitude = (byte)magnitude;
        if (magnitude <= 0)
        {
            return;
        }
        Effects().ApplyChecked(frame.Target, frame.Source, frame.Descriptor, (sbyte)EffectKind.StrengthBorrowed, frame.Duration, frame.Magnitude);
        Effects().ApplyChecked(frame.Source, frame.Source, frame.Descriptor, (sbyte)EffectKind.StrengthLent, frame.Duration, (byte)-(byte)(frame.Magnitude << 1));
        frame.Result |= PowerResult.Effect;
        frame.Pending |= RecalculateTarget | RecalculateSource;
    }

    // 0x545: a failed save takes the target down to 20% of its base hit points when it is above that
    private void HalveToTwentyPercent(ref DispatchFrame frame)
    {
        if (frame.Saved != 0)
        {
            return;
        }
        var limit = (short)((short)(CombatRecords.Word(TargetCharacter(frame), CombatRecords.BaseHitPoints) << 1) / 10);
        var damage = (short)(CombatRecords.Word(TargetCombat(frame), CombatRecords.HitPoints) - limit);
        if (damage <= 0)
        {
            return;
        }
        PresentDamage(frame.Target, -1, 0, (ushort)damage);
        frame.Result |= PowerResult.Damage;
    }

    // 0x6CF / 0x6F2 (second table): condition 68, a strength modifier (the auxiliary is negative), for the duration; recalculate the target
    private void AddStrengthModifier(ref DispatchFrame frame, byte auxiliary)
    {
        Effects().ApplyChecked(frame.Target, frame.Source, frame.Descriptor, (sbyte)EffectKind.Weakened, frame.Duration, auxiliary);
        frame.Pending |= RecalculateTarget;
        frame.Result |= PowerResult.Effect;
    }

    /// <summary>Refreshes an actor's hit points and temporary hit points.</summary>
    // orig: sub_83F1E exe 0x7BB2E: for a combatant, the sum of the auxiliaries (signed bytes) of its effects of kind 69; when not zero, hit
    // points are below the base maximum: they become the base plus the sum, else they gain the sum
    public void Refresh(short actor)
    {
        if (World.Objects.Entry(actor).Kind != ObjectKind.Combatant)
        {
            return;
        }
        var table = Effects().Table;
        var sum = 0;
        for (var index = table.LowerBound(actor); table.Owner(index) == actor && index < table.Count; index++)
        {
            if (table.Kind(index) == (byte)EffectKind.ExtraHitpoints)
            {
                sum = (short)(sum + (sbyte)table.Auxiliary(index));
            }
        }
        if (sum == 0)
        {
            return;
        }
        var combat = Records.CombatantOf(actor);
        var baseHitPoints = CombatRecords.Word(Records.Character(CombatRecords.Word(combat, CombatRecords.CharacterIndex)), CombatRecords.BaseHitPoints);
        if ((short)(baseHitPoints - CombatRecords.Word(combat, CombatRecords.HitPoints)) < 0)
        {
            CombatRecords.SetWord(combat, CombatRecords.HitPoints, baseHitPoints + sum);
            return;
        }
        CombatRecords.SetWord(combat, CombatRecords.HitPoints, CombatRecords.Word(combat, CombatRecords.HitPoints) + sum);
    }
}
