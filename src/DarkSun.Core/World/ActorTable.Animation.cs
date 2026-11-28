using System.Buffers.Binary;

namespace DarkSun.Core.World;

// The actor record's animation and placement cells, kept apart
// from the record's other fields so each service names only what it reads.
public sealed partial class ActorTable
{
    // orig: the actor record offsets of the animation cells: flags +0, animation resource +21, command +23, template +26, animation tick +28
    private const int FlagsAt = 0;
    private const int AnimationAt = 21;
    private const int CommandAt = 23;
    private const int TemplateAt = 26;
    private const int AnimationTickAt = 28;

    /// <summary>Actor flags (+0): bit 0 marks a pending animation update, bit 6 (0x40) is the toggle state.</summary>
    public byte Flags(int actor) => Record(actor)[FlagsAt];

    /// <summary>Sets the actor flags (+0).</summary>
    public void SetFlags(int actor, byte flags) => Record(actor)[FlagsAt] = flags;

    /// <summary>The signed animation resource word (+21): a cache slot when nonnegative, a deferred resource when negative, 0x8000 for none.</summary>
    public short Animation(int actor) => BinaryPrimitives.ReadInt16LittleEndian(Record(actor)[AnimationAt..]);

    /// <summary>Sets the animation resource word (+21).</summary>
    public void SetAnimation(int actor, short animation) => BinaryPrimitives.WriteInt16LittleEndian(Record(actor)[AnimationAt..], animation);

    /// <summary>The selected animation command (+23).</summary>
    public byte Command(int actor) => Record(actor)[CommandAt];

    /// <summary>Sets the selected animation command (+23).</summary>
    public void SetCommand(int actor, byte command) => Record(actor)[CommandAt] = command;

    /// <summary>The game clock when the command was selected (+28, a dword).</summary>
    public uint AnimationTick(int actor) => BinaryPrimitives.ReadUInt32LittleEndian(Record(actor)[AnimationTickAt..]);

    /// <summary>Sets the game clock of the command selection (+28).</summary>
    public void SetAnimationTick(int actor, uint tick) => BinaryPrimitives.WriteUInt32LittleEndian(Record(actor)[AnimationTickAt..], tick);

    /// <summary>The actor's template word (+26): the object definition id, or the portal icon.</summary>
    public short Template(int actor) => BinaryPrimitives.ReadInt16LittleEndian(Record(actor)[TemplateAt..]);

    /// <summary>Sets the template word (+26).</summary>
    public void SetTemplate(int actor, short template) => BinaryPrimitives.WriteInt16LittleEndian(Record(actor)[TemplateAt..], template);

    /// <summary>The sprite origin in pixels (+3, +5).</summary>
    public (short X, short Y) SpriteOrigin(int actor) =>
        (BinaryPrimitives.ReadInt16LittleEndian(Record(actor)[3..]), BinaryPrimitives.ReadInt16LittleEndian(Record(actor)[5..]));

    /// <summary>The actor's height (+13), signed.</summary>
    public sbyte Z(int actor) => (sbyte)Record(actor)[13];

    /// <summary>The bitmap-cache slot of the actor's sprite (+15): -1 when none is loaded.</summary>
    public short BitmapSlot(int actor) => BinaryPrimitives.ReadInt16LittleEndian(Record(actor)[15..]);

    /// <summary>Sets the bitmap-cache slot of the sprite (+15).</summary>
    public void SetBitmapSlot(int actor, short slot) => BinaryPrimitives.WriteInt16LittleEndian(Record(actor)[15..], slot);

    /// <summary>The bitmap frame shown (+17).</summary>
    public byte BitmapFrame(int actor) => Record(actor)[17];

    /// <summary>Sets the bitmap frame shown (+17).</summary>
    public void SetBitmapFrame(int actor, byte frame) => Record(actor)[17] = frame;

    /// <summary>The frame's width and height in pixels (+18, +19), narrowed to signed bytes; a negative one asks for a refresh.</summary>
    public (sbyte Width, sbyte Height) BitmapSize(int actor) => ((sbyte)Record(actor)[18], (sbyte)Record(actor)[19]);

    /// <summary>Sets the frame width and height in pixels (+18, +19).</summary>
    public void SetBitmapSize(int actor, byte width, byte height) => (Record(actor)[18], Record(actor)[19]) = (width, height);

    /// <summary>The animation state byte (+20): the delay in ticks before the next command step (above 99 in tens of ticks).</summary>
    public byte AnimationState(int actor) => Record(actor)[20];

    /// <summary>Sets the animation state byte (+20).</summary>
    public void SetAnimationState(int actor, byte state) => Record(actor)[20] = state;

    /// <summary>The base bitmap resource id (+24).</summary>
    public ushort BitmapId(int actor) => BinaryPrimitives.ReadUInt16LittleEndian(Record(actor)[24..]);

    /// <summary>Sets the sprite anchor (+7, +8).</summary>
    public void SetAnchor(int actor, sbyte x, sbyte y) => (Record(actor)[7], Record(actor)[8]) = ((byte)x, (byte)y);
}
