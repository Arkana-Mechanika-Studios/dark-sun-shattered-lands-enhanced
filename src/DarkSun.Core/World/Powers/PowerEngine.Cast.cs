using System.Buffers.Binary;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

// The cast dispatcher and the direct cast (part "pcast"); the damage roll is PowerEngine.Roll.cs, the wrappers CastWrappers.cs.
public sealed partial class PowerEngine
{
    private const int FirstPsionicDescriptor = 138;
    private const int FirstDirectDescriptor = 172;
    private const int PowerLimit = 196;
    private const int MapWidthPixels = 0x800;
    private const int MapHeightPixels = 0x620;
    private const int AttackTriggerFlag = 0x4000;

    /// <summary>The byte at DS:0000 a wrapper's null counter offset points at; the wrappers rebuild a far pointer from the near offset.</summary>
    // UNCERTAIN: the original's DS:0000 holds the runtime's own data; a counter that starts at 0 stands for it
    private readonly RepeatCounter _dataSegmentCounter = new();

    /// <summary>The presentation the cast shows through (sound, animations); nothing by default.</summary>
    /// <remarks>The same object serves the per-target engine's own presentation (<see cref="CorePresentation"/>).</remarks>
    public IPowerPresentation Presentation
    {
        get => _presentation;
        set => CorePresentation = _presentation = value ?? NullPowerPresentation.Instance;
    }

    private IPowerPresentation _presentation = NullPowerPresentation.Instance;

    /// <summary>
    /// Takes an effect object off the map (sub_32B8C(handle, 0)), which the follow-up pass of dispel-like powers does to each object it
    /// finds; null leaves them.
    /// </summary>
    // orig: sub_32B8C exe 0x2800C (resident, the timed event queue's group); DIVERGENCE: not ported by any part yet
    public Action<int, int>? EffectObjectRemoval { get; set; }

    /// <summary>The cast dispatcher. Returns AX: nonzero while another application of the power remains.</summary>
    // orig: sub_7F9F5 exe 0x772A5 (source, target, descriptor, level, x1, y1, x2, y2, far repeat counter, auxiliary, display): a descriptor of 196
    // or more (signed) returns 0; auxiliary nonzero or descriptor 172..195 is the direct cast; below 138 the spell wrapper sub_67F95, 138..171 the
    // psionic wrapper sub_66C00 with descriptor - 138. The wrappers get only the counter's near offset
    public short Cast(in CastRequest request)
    {
        var descriptor = (short)request.Descriptor;
        if (descriptor >= PowerLimit)
        {
            return 0;
        }
        var (source, target) = ((short)request.Source, (short)request.Target);
        var (x1, y1, x2, y2) = ((short)request.X1, (short)request.Y1, (short)request.X2, (short)request.Y2);
        if (request.Auxiliary != 0 || descriptor >= FirstDirectDescriptor)
        {
            return DirectCast(source, target, descriptor, request.Level, x1, y1, x2, y2, request.Counter, request.Display);
        }
        return descriptor < FirstPsionicDescriptor
            ? SpellCast(source, target, descriptor, x1, y1, x2, y2, request.Counter, request.Display)
            : PsionicCast(source, target, (short)(descriptor - FirstPsionicDescriptor), x1, y1, x2, y2, request.Counter, request.Display);
    }

    /// <summary>The direct cast and its deferred drain.</summary>
    // orig: sub_7D830 exe 0x750E0 (the dispatcher's words without the auxiliary): the cast, then the deferred stack is drained; the cast's result
    // returns
    public short DirectCast(int source, int target, int descriptor, byte level, int x1, int y1, int x2, int y2, RepeatCounter? counter, int display)
    {
        var result = DirectCastBody(source, target, descriptor, level, x1, y1, x2, y2, counter, display);
        DrainDeferred();
        return result;
    }

    /// <summary>The direct cast without its drain (the deferred stack's own entry, 428F:0084).</summary>
    // orig: sub_7D86B exe 0x7511B: the impact point, the presentation, the target list, per target the distance, the damage roll and the per-target
    // engine sub_81009 (reached through 42AB:0025), the attack trigger, the follow-up pass for descriptors 26, 98, 194 or damage mask bit 1, the
    // event pumps and the repeat counter; sourceHandle and descriptorId are the original's si and di registers
    // C: the 16-bit words wrap; for an explicit target the coordinate words are overwritten as x1 = y2 = X and y1 = x2 = Y (the original's pairs are
    // crossed); the last target's result byte is the one the closing presentation tests, and it is uninitialised (0 here) for an empty list
    public short DirectCastBody(int source, int target, int descriptor, byte level, int x1, int y1, int x2, int y2, RepeatCounter? counter, int display)
    {
        var present = Presentation;
        var table = World.PowerTable ?? throw new Scripting.ScriptUnsupportedException("The power descriptor table is not loaded.");
        var (sourceHandle, descriptorId) = ((short)source, (short)descriptor);
        var (cx1, cy1, cx2, cy2) = ((short)x1, (short)y1, (short)x2, (short)y2);
        ushort auxiliary = 0;
        short impactX, impactY;
        if ((short)target != -1)
        {
            var sprite = World.Actors.RecordBytes(target);
            impactX = (short)(BinaryPrimitives.ReadInt16LittleEndian(sprite[3..]) + (sbyte)sprite[18] / 2);
            impactY = (short)(BinaryPrimitives.ReadInt16LittleEndian(sprite[5..]) + (sbyte)sprite[19] / 2);
            cx1 = cy2 = impactX;
            cy1 = cx2 = impactY;
        }
        else
        {
            impactX = (short)((short)(cx1 + cx2) / 2);
            impactY = (short)((short)(cy1 + cy2) / 2);
        }
        var (px, py) = World.Actors.CachedPosition(source);
        short sourceX = (short)px, sourceY = (short)py;
        var flags = new PowerDescriptor(table.Record(descriptorId)).Flags;
        var sourceAllegiance = source >= 0 ? World.CombatRecords.CombatantOf(source)[CombatRecords.Allegiance] : (byte)7;
        if (display == 0)
        {
            present.Sound(new PowerDescriptor(table.Record(descriptorId)).Sound);
        }
        else
        {
            LaunchPresentation(present, table, descriptorId, source, sourceX, sourceY, impactX, impactY);
            var visual = new PowerDescriptor(table.Record(descriptorId));
            present.Sound(visual.Sound);
            if (visual.EffectVisual != -1)
            {
                EffectVisualCast(present, sourceHandle, descriptorId, level, sourceAllegiance, sourceX, sourceY, cx1, cy1, cx2, cy2);
            }
            else if ((flags & 1) != 0)
            {
                FlagVisualCast(present, sourceHandle, descriptorId, cx1, cy1, sourceAllegiance);
            }
            // orig: an effect visual whose row has a low nibble other than 1 ends the cast here: no target is hit
            if (visual.EffectVisual != -1 && (EffectVisualRow(visual.EffectVisual)[2] & 0xF) != 1)
            {
                return CloseCast(present, sourceHandle, descriptorId, counter, 0);
            }
        }
        List<int> targets;
        if ((short)target != -1)
        {
            targets = [target];
        }
        else
        {
            var mask = World.Targeting.AllegianceMask(descriptorId, (byte)(sourceAllegiance & 7));
            targets = TargetList(sourceHandle, descriptorId, cx1, cy1, mask, followUp: false);
        }
        var result = 0;
        foreach (var t in targets)
        {
            var (tx, ty) = World.Actors.CachedPosition(t);
            var distance = (short)World.Areas.PixelDistance(sourceX, sourceY, (short)tx, (short)ty);
            var damage = RollDamageKeeping(descriptorId, level, ref auxiliary);
            var mask = new PowerDescriptor(table.Record(descriptorId)).DamageMask;
            var hit = new PowerHit((short)t, sourceHandle, descriptorId, mask, auxiliary, 0, 0, distance, 99, level, sourceAllegiance);
            result = (byte)Resolve(hit, ref damage);
            if ((flags & AttackTriggerFlag) != 0)
            {
                // orig: outside a fight (mode 0 or 1) a party member's power hits a non-party creature: it turns hostile and the mode becomes 1
                if (World.Registers.Mode is CombatMode.None or CombatMode.Starting && t > 4 && sourceHandle < 4)
                {
                    World.CombatRecords.CombatantOf(t)[CombatRecords.Allegiance] = 2;
                    World.Registers.Mode = CombatMode.Starting;
                }
                World.Attacks.AttackEvent(sourceHandle, t);
            }
        }
        var damageMask = new PowerDescriptor(table.Record(descriptorId)).DamageMask;
        if (descriptorId is 26 or 98 or 194 || (damageMask & 2) != 0)
        {
            var mask = World.Targeting.AllegianceMask(descriptorId, (byte)(sourceAllegiance & 7));
            foreach (var handle in TargetList(sourceHandle, descriptorId, cx1, cy1, mask, followUp: true))
            {
                EffectObjectRemoval?.Invoke(handle, 0);
            }
        }
        return CloseCast(present, sourceHandle, descriptorId, counter, result);
    }

    // the end of sub_7D86B: pump, the damage presentation when the last result has bit 1, two more pumps, then the repeat counter
    private short CloseCast(IPowerPresentation present, short source, short descriptor, RepeatCounter? counter, int result)
    {
        present.Pump();
        if ((result & 1) != 0)
        {
            // orig: 42A3:0034 = sub_8080E exe 0x7836E: an attacker with effect 0x17 loses it when the power is melee (CombatRules.BreakInvisibility)
            World.Rules.BreakInvisibility(source, descriptor);
            present.AfterDamage(source, descriptor);
        }
        present.Pump();
        present.Pump();
        if (counter is null)
        {
            return 0;
        }
        var limit = (World.PowerTable!.Record(descriptor)[0] >> 2 & 0x3F) - 1;
        if (counter.Value < limit)
        {
            counter.Value++;
            return 1;
        }
        counter.Value = 0;
        return 0;
    }

    // the launch and impact animations of the display branch
    private void LaunchPresentation(IPowerPresentation present, IPowerTable table, short descriptor, int source, short px, short py, short impactX,
        short impactY)
    {
        var record = new PowerDescriptor(table.Record(descriptor));
        var sprite = World.Actors.RecordBytes(source);
        var inside = px >= 0 && px < MapWidthPixels && py >= 0 && py < MapHeightPixels;
        var launch = record.LaunchAnimation;
        if (launch != -1 && present.Mode == 1)
        {
            present.Sound(record.LaunchSound);
            if (inside)
            {
                present.BeginAnimation();
                var handle = present.CreateObject(launch, px, py + 2, sprite[13]);
                if (handle > -1)
                {
                    present.PlayObject(handle);
                }
                present.EndAnimation();
            }
        }
        if (record.Projectile != 0xFF && present.Mode == 1)
        {
            present.Sound(record.ProjectileSound);
            if (inside)
            {
                present.BeginAnimation();
                var lift = (sbyte)sprite[13] + ((sbyte)sprite[19] - 3) / 2;
                var handle = present.CreateObject(table.ProjectileImage((sbyte)record.Projectile), px, py - lift, 0);
                if (handle > -1)
                {
                    present.StartImpact(handle, impactX, impactY);
                    present.PlayObject(handle);
                }
                present.EndAnimation();
            }
        }
    }

    /// <summary>The row of the effect visual table (18 bytes at 3C81:0000 + 18 * selector), read through the gate tables.</summary>
    // orig: 3C81:0000 + 18 * selector (PowerGateTables.VisualByte)
    private byte[] EffectVisualRow(int selector) => [.. Enumerable.Range(0, 18).Select(offset => Gate.VisualByte(selector, offset))];
}
