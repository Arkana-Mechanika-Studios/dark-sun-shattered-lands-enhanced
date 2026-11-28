using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

/// <summary>What the effect visual of a cast draws: the point list and the numbers the original's drawing routines are given.</summary>
/// <param name="Descriptor">the power descriptor</param>
/// <param name="Selector">the descriptor's effect visual row (byte +23, a signed byte)</param>
/// <param name="Style">the row's byte 2, low nibble: 1 is the burst of sub_7F83D, anything else the trail of sub_7DFBA</param>
/// <param name="X">the point the visual is centred on, in pixels (the first output of the area geometry)</param>
/// <param name="Y">the point's y</param>
/// <param name="Points">the generated offsets from that point, nearest the offset point first</param>
/// <param name="Frames">row word +14 (sub_7DFBA's frame limit)</param>
/// <param name="Damage">the 32-bit damage figure of the visual (row word +12 times the visual's own dice and level, or 30000)</param>
/// <param name="Gate">row word +16</param>
/// <param name="Level">the caster's level</param>
/// <param name="Allegiance">the caster's allegiance</param>
public sealed record EffectVisualDrawing(int Descriptor, int Selector, int Style, short X, short Y, IReadOnlyList<(short X, short Y)> Points, int Frames,
    int Damage, int Gate, int Level, int Allegiance);

// The effect visual of a cast (part "pvisual"): the random draws and world state of sub_7DDF7; the pixels stay behind the presentation.
public sealed partial class PowerEngine
{
    private const int EffectPointLimit = 0xFA;

    private EffectOutlines? _outlines;

    /// <summary>The effect marker geometry of overlay 163 (sub_69CB0 and its helpers), with this engine's point turn and random numbers.</summary>
    private EffectOutlines Outlines => _outlines ??= new EffectOutlines(World, RotatePoint, RandomRange);

    /// <summary>The descriptor's effect visual: its random draws, then the drawing handed to the presentation.</summary>
    /// <param name="present">the presentation</param>
    /// <param name="source">the caster</param>
    /// <param name="descriptor">the descriptor index</param>
    /// <param name="level">the caster's level argument</param>
    /// <param name="allegiance">the caster's allegiance</param>
    /// <param name="sourceX">the caster's pixel x</param>
    /// <param name="sourceY">the caster's pixel y</param>
    /// <param name="x1">the first point's x</param>
    /// <param name="y1">the first point's y</param>
    /// <param name="x2">the second point's x</param>
    /// <param name="y2">the second point's y</param>
    // orig: sub_7DDF7 exe 0x756A7 (overlay 179; descriptor, level, allegiance, source pixel, two points; mechanical asm): nothing for a descriptor without an
    // effect visual; the area geometry sub_8C82D (its outputs replace the first point; the turn is kept) and the offsets sub_8C293 of the descriptor's
    // effect visual row; sub_69CB0 builds the point list from row bytes 5, 6 and 10; the damage figure is 30000 when row word +12 is 30000, else that word
    // times (sub_63272 of the row's dice count (byte +10 >> 2) and sides (byte +11 low nibble), plus the high nibble times the level); DS:2F46 = 8; row
    // byte 2 low nibble 1 draws the burst (sub_7F83D) else the trail (sub_7DFBA)
    // C: the drawing routines draw no random numbers (neither calls sub_2D049 or rand, directly or through the object and sprite services they use);
    // they are the presentation's
    internal void EffectVisualCast(IPowerPresentation present, short source, short descriptor, byte level, byte allegiance, short sourceX, short sourceY,
        short x1, short y1, short x2, short y2)
    {
        var record = World.PowerTable!.Record(descriptor);
        if (record[0x17] == 0xFF)
        {
            return;
        }
        present.EffectVisual(descriptor, level, allegiance, sourceX, sourceY, x1, y1, x2, y2);
        var selector = (sbyte)record[0x17];
        var row = EffectVisualRow(selector);
        var size = AreaGeometry(descriptor, level, source, x1, y1, x2, y2, out var centreX, out var centreY, out var turn);
        var (width, length, offsetX, offsetY) = AreaOffsets(descriptor, size);
        var points = new OutlinePoint[0x100];
        var count = Outlines.ShapePoints((byte)(row[5] >> 2 & 3), (short)((row[5] >> 4 & 0xF) << 6), (short)((((short)(row[6] << 12) >> 12) << 6) + 0x100), (short)turn,
            width, length, offsetX, offsetY, (byte)(row[10] & 3), points, EffectPointLimit);
        int damage;
        if (BinaryPrimitives.ReadInt16LittleEndian(row.AsSpan(0xC)) == 0x7530)
        {
            damage = 0x7530;
        }
        else
        {
            var dice = Dice.Roll(World.Random.Next, row[10] >> 2 & 0x3F, row[11] & 0xF, 0);
            var sum = (short)(dice + (short)((row[11] >> 4 & 0xF) * level));
            damage = BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(0xC)) * (int)sum;
        }
        World.Engine.View.ScrollStep = 8;
        present.EffectDrawn(new EffectVisualDrawing(descriptor, selector, row[2] & 0xF, centreX, centreY, points.AsSpan(0, count).ToArray().Select(p => (p.X, p.Y)).ToArray(),
            BinaryPrimitives.ReadInt16LittleEndian(row.AsSpan(0xE)), damage, BinaryPrimitives.ReadInt16LittleEndian(row.AsSpan(0x10)), level, allegiance));
    }

    /// <summary>
    /// The descriptor's summon (the other visual, for a descriptor without an effect row): unless handle 4 is already taken, a creature of the
    /// descriptor's image appears on the free tile nearest the point, on the party's side, and follows the selected actor.
    /// </summary>
    // orig: sub_83617 exe 0x7B227 (42AB:006B, overlay 183; descriptor, two coordinate words, a word passed to the empty sub_res_1a2f1; mechanical asm):
    // when the catalog kind of handle 4 (3972:0C42) is set, only the notice DS:1EC7 (sub_5FCAE); else the image by descriptor from a table of 16 (35, 42,
    // 49, 59, 65, 66, 83, 90, 91, 92, 93, 106, 123, 124, 125, 126): a fixed image, or sub_6E311 of 1 die with 3 sides (35, 49, 65) or 4 sides (59) picks
    // one of three or four; a descriptor outside the table keeps the register the caller left (the caster); the free tile near (x / 16, y / 16) by
    // sub_74049(tx, ty, &x, &y, 0, 0, 0); on a find, sub_2E48A(image, 4, x, y, 0, 4, 6); when that succeeds, combat record 4 (DS:1665) byte +0x1D = 1,
    // character record 4 (DS:1661) bytes +0x3C = 1 and +0x18 = 0x0E, and sub_2A46A(4, 0xB, 3781:0369, 0) (follow the selected actor)
    internal void FlagVisualCast(IPowerPresentation present, short source, short descriptor, short x1, short y1, byte allegiance)
    {
        present.FlagVisual(descriptor, x1, y1, allegiance);
        if (World.Objects.Entry(SummonHandle).Kind != ObjectKind.None)
        {
            World.Notice(OriginalText.Get(OriginalMessage.SummoningUnanswered));
            return;
        }
        var image = (int)source;
        int Pick(int sides, params int[] images)
        {
            var roll = Dice.Roll(World.Random.Next, 1, sides);
            return roll >= 1 && roll <= images.Length ? images[roll - 1] : image;
        }
        image = descriptor switch
        {
            35 => Pick(3, 0x10D, 0x96, 0x117),
            42 => 0x11E,
            49 => Pick(3, 0x98, 0xA7, 0xA6),
            59 => Pick(4, 0xB0, 0xAF, 0xAD, 0xA4),
            65 => Pick(3, 0x35, 0x9C, 0xA0),
            66 => 0x99,
            83 => 0xEF,
            90 => 0xB0,
            91 => 0xAD,
            92 => 0xA4,
            93 => 0xAF,
            106 => 0xAA,
            123 => 0xB1,
            124 => 0xAC,
            125 => 0xA5,
            126 => 0xAE,
            _ => image,
        };
        present.FlagDrawn(descriptor, image, x1, y1, allegiance);
        if (!new PlacementSearch(() => World.Map, World.Engine.View).Find((short)x1 / 0x10, (short)y1 / 0x10, 0, false, 0, out var x, out var y))
        {
            return;
        }
        if (World.Creation is not { } creation || creation.Create(image, SummonHandle, x, y, 0, SummonClass, SummonFlags) < 0)
        {
            return;
        }
        World.CombatRecords.Combatant(SummonHandle)[CombatRecords.Allegiance] = CombatRecords.PartyAllegiance;
        var character = World.CombatRecords.Character(SummonHandle);
        character[CombatRecords.CharacterAllegiance] = CombatRecords.PartyAllegiance;
        character[CombatRecords.Race] = SummonRace;
        World.IssueOrder(SummonHandle, OrderKind.Follow, World.Registers.SelectedActor, 0);
    }

    private const int SummonHandle = PartyRoster.FirstNonPartyHandle;
    private const int SummonClass = 4;
    private const int SummonFlags = 6;
    private const byte SummonRace = 0x0E;
}
