using System.Buffers.Binary;
using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>
/// Builds the actor record of a new object: a handle, the object definition's fields on the record, the creature's records (when
/// asked), the visible object's owner and the first animation.
/// </summary>
// orig: actor_build_record sub_2F087 exe 0x24487 and actor_initialize_from_objf sub_2EFA3 exe 0x243A3 (named symbolic assembly);
// the maintainers' notes (not published); tests: ActorCreationReplayTests
public sealed class ActorBuilder(ObjectStore store, ActorTable actors, VisibleObjects visible, CatalogFreeLists freeLists,
    OrderSlotResolver resolver, IResourceSource resources, RdffInstantiator instantiator, ActorAnimationBinding binding,
    ActorAnimations animations, AnimationCache cache, RecordPools pools, IReclaimer reclaimer)
{
    /// <summary>Make the creature's records too (flag 4 of the build flags).</summary>
    public const int WithRecords = 4;

    private const int Failed = -1;
    private const byte ReleasedFill = 0xFF;
    private const byte NoCommand = 0xFF;
    private const byte PendingNewFlag = 0x20;
    private const int FacingStates = 8;

    // the object definition (OJFF) fields
    private const int DefinitionFlags = 0;
    private const int DefinitionOffsetX = 2;
    private const int DefinitionOffsetY = 4;
    private const int DefinitionHeight = 10;
    private const int DefinitionState = 11;
    private const int DefinitionBitmap = 12;
    private const int DefinitionAnimation = 14;

    // orig: the byte table at DS:118C, indexed by a creature's facing: the entry of its animation selectors it starts with
    private static readonly byte[] FacingEntries = [0, 8, 8, 8, 16, 24, 24, 24];

    /// <summary>The bitmap id an object definition names (its word +12), or null when the definition cannot be read.</summary>
    // orig: sub_31735 exe 0x26B35: vm_resource_read('OJFF', template) into 16 bytes, the word at +12
    public int? TemplateBitmap(int template) =>
        resources.Read(ResourceKind.Definition, template) is { Length: > DefinitionBitmap + 1 } definition
            ? BinaryPrimitives.ReadUInt16LittleEndian(definition.AsSpan(DefinitionBitmap)) : null;

    /// <summary>
    /// Builds an actor record for a template at a visible record. Returns the actor's handle, or -1 (the animation is off, no
    /// handle is free even after reclaiming, the definition is missing or the creature cannot be made; a handle that was taken
    /// is given back and its record filled with 0xFF).
    /// </summary>
    /// <param name="template">the object definition number (an RDFF template for creatures)</param>
    /// <param name="visibleIndex">the visible record that shows the actor</param>
    /// <param name="handle">the handle to build under, or -1 for the next free actor handle</param>
    /// <param name="placementClass">the class that decides what may be dropped to make room, and the creature's pool priority</param>
    /// <param name="flags">bit 4: build the creature's records; bits 1 and 2: how the animation binds (see <see cref="ActorAnimationBinding"/>)</param>
    // orig: sub_2F087 exe 0x24487
    // C: only an RDFF failure of -2 undoes the build; -1 (no bytes) goes on. A record whose visible index is still -1 is filled
    // without giving its handle back
    public int Build(int template, int visibleIndex, int handle, int placementClass, int flags)
    {
        if (!animations.CommandsEnabled)
        {
            return Failed;
        }
        if ((short)handle == -1)
        {
            handle = freeLists.Pop(CatalogList.Actors);
            if (handle == ObjectStore.NoObject)
            {
                reclaimer.DropVisible((byte)placementClass, 0, 0);
                handle = freeLists.Pop(CatalogList.Actors);
                if (handle == ObjectStore.NoObject)
                {
                    return Failed;
                }
            }
        }
        if (resources.Read(ResourceKind.Definition, template) is not { } definition)
        {
            return Abandon(handle, release: true);
        }
        Initialize(definition, handle, visibleIndex);
        if ((flags & WithRecords) != 0
            && instantiator.Instantiate(handle, template, (byte)placementClass) is RdffInstantiator.Failed)
        {
            return Abandon(handle, release: true);
        }
        var record = actors.RecordBytes(handle);
        if (BinaryPrimitives.ReadInt16LittleEndian(record[ActorRecordLayout.VisibleIndex..]) == -1)
        {
            return Abandon(handle, release: false);
        }
        visible.SetOwner(visibleIndex, (short)handle);
        if ((short)handle < PartyRoster.Size)
        {
            resolver.Orders.Prepend(handle);
        }
        actors.SetTemplate(handle, (short)template);
        var command = record[ActorRecordLayout.Command] == NoCommand ? (byte)0 : record[ActorRecordLayout.Command];
        binding.Bind(handle, BinaryPrimitives.ReadUInt16LittleEndian(definition.AsSpan(DefinitionAnimation)), command, (byte)flags);
        record[ActorRecordLayout.Flags] &= unchecked((byte)~PendingNewFlag);
        if (store.Entry(handle) is (ObjectKind.Combatant, var slot) && actors.Animation(handle) > -1)
        {
            var facing = pools.Facing(slot);
            var entry = FacingEntries[(uint)facing < FacingStates ? facing : 0];
            animations.SetCommand(handle, (byte)cache.Selector(actors.Animation(handle), entry));
        }
        return handle;
    }

    /// <summary>
    /// Fills the actor's fields from the object definition and the visible record it shows: flags, state, bitmap, anchors, the
    /// sprite's origin, the world position and height, the visible index; the bitmap frame, animation state and tick start at 0.
    /// </summary>
    // orig: sub_2EFA3 exe 0x243A3; nothing happens while the animation is off. Other fields of the record are left as they were
    // C: the anchors keep the low bytes of the definition's offset words, the sprite origin uses the whole words
    public void Initialize(ReadOnlySpan<byte> definition, int actor, int visibleIndex)
    {
        if (!animations.CommandsEnabled)
        {
            return;
        }
        var shown = visible.Get(visibleIndex);
        var offsetX = BinaryPrimitives.ReadInt16LittleEndian(definition[DefinitionOffsetX..]);
        var offsetY = BinaryPrimitives.ReadInt16LittleEndian(definition[DefinitionOffsetY..]);
        var record = actors.RecordBytes(actor);
        record[ActorRecordLayout.Flags] = definition[DefinitionFlags];
        record[ActorRecordLayout.State] = definition[DefinitionState];
        BinaryPrimitives.WriteUInt16LittleEndian(record[ActorRecordLayout.BitmapId..], BinaryPrimitives.ReadUInt16LittleEndian(definition[DefinitionBitmap..]));
        BinaryPrimitives.WriteInt16LittleEndian(record[ActorRecordLayout.SpriteX..], unchecked((short)(shown.X - offsetX)));
        BinaryPrimitives.WriteInt16LittleEndian(record[ActorRecordLayout.SpriteY..], unchecked((short)(shown.Y - offsetY - (sbyte)definition[DefinitionHeight])));
        record[ActorRecordLayout.AnchorX] = (byte)offsetX;
        record[ActorRecordLayout.AnchorY] = (byte)offsetY;
        BinaryPrimitives.WriteUInt16LittleEndian(record[ActorRecordLayout.CachedX..], shown.X);
        BinaryPrimitives.WriteUInt16LittleEndian(record[ActorRecordLayout.CachedY..], shown.Y);
        record[ActorRecordLayout.Height] = (byte)shown.Z;
        record[ActorRecordLayout.BitmapFrame] = 0;
        BinaryPrimitives.WriteInt16LittleEndian(record[ActorRecordLayout.VisibleIndex..], (short)visibleIndex);
        record[ActorRecordLayout.AnimationState] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(record[ActorRecordLayout.Tick..], 0);
    }

    // a build that cannot go on: the handle goes back (unless the record shows no visible object) and the record is filled
    private int Abandon(int handle, bool release)
    {
        if (release)
        {
            resolver.Release(handle);
        }
        actors.Fill(handle, ReleasedFill);
        return Failed;
    }
}
