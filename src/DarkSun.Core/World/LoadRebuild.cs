using System.Buffers.Binary;
using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>
/// What the original rebuilds after it has read a saved game's blocks: each actor with a visible object is built again (the
/// builder gives it a fresh record, then the saved flags, command, bitmap frame, anchors, state and animation state are put
/// back and the sprite origin is recalculated), the item records' second words are cleared, and the visible actors' bitmap
/// cache index and tick are invalidated.
/// </summary>
// orig: save_restore_bank exe 0x68DDE (the loop over the 320 actor records, actor builder sub_2F087 exe 0x24487, sprite origin
// sub_31885 exe 0x26C85, the item loop) and save_copy_from_disk exe 0x69218 (the invalidation loop); the maintainers' notes (not published);
// tests: LoaderReplayTests (the world at the bank return against every restore contract of oracle/contracts/loader: 320
// actors, 48 orders, 48 paths, the visible list, the catalog and the scalars, ~10,000 cells; the 50 or 4 builder calls) and
// SavedWorldRestoreTests; the post-wrapper state by LoaderEventReplayTests (Host.Tests)
// orig: sub_24638 exe 0x19A38 (ActorPlacer.ResetPartyTile): the loop resets the party slots' recorded tiles (DS:0546+4i and 0548+4i) to
// the constants 0x81 and 0x63 for the first four slots
// DIVERGENCE: not modelled, none of it in the lockstep projection or read by a C# consumer: the guest's collected object graph
// (sub_2BACD) and presence word (DS:17A0; the guest handle DS:179E and joined word 3972:000A are in no save block and keep their
// start values, which the click-scene contracts show at the bank return) and the heap re-allocation of the combat block
// (sub_3FB3C). The dword DS:1654 (the passive regeneration's clock) is set in RestoreTail.
// The scene suspension and rebuild around the restore (sub_27B2A, sub_27F55 twice) belong to the display. With no scene open
// (DS:0BC9 is 0) the calls only keep the region word DS:117C and run the screen routines sub_3988F, sub_1E7EB and sub_1DF23
// (graphics surfaces and palette); with one open they close and reopen the world view (some 40 routines, not read here). The
// evidence of the closed case: the original's state after the whole load (0x69218 returned, then two events) equals the C#'s in
// the 70 cells region02-event-load.json keeps, the free lists, catalog counts and time included. region02-load.json, which was read as showing the rebuild change them, is a main-loop observation
// 40 s later (scripts have run: time 1312, actors created).
// orig: the load with a scene open (the file menu's load in play) is recorded: oracle/contracts/playthrough/cr12-stage4 loads from the running game
// (DS:0BC9, region_session.scene_mode, is 1 before the selector opens, 2 while its callback runs the load, 1 again after it), and its SDL replay
// (SdlPlaythroughTests.Cr12StageFourSaveAndLoadInPlace) is equal at every event, the catalog, the free lists and the game time included; the loader's own
// captures load right after the boot (world_enabled DS:0BB6 is 0 at the copy's entry)
public static class LoadRebuild
{
    private const int PlacementClassMask = 7;

    /// <summary>One call of the actor builder (exe 0x24487): its arguments (template, visible index, actor handle, placement class; the fifth is 0) and its result.</summary>
    public readonly record struct BuilderCall(int Template, int VisibleIndex, int Actor, int PlacementClass, int Result);

    /// <summary>How the rebuild went: the actors built again and those the builder refused (their records are cleared).</summary>
    public readonly record struct Result(int Rebuilt, int Refused);

    /// <summary>Does the whole post-load rebuild on a world whose blocks are read: the bank restore's, then the numbered-save wrapper's.</summary>
    public static Result Run(GameWorld world, ActorBuilder builder)
    {
        var result = RestoreBank(world, builder);
        Invalidate(world);
        return result;
    }

    /// <summary>
    /// What save_restore_bank itself does after its reads, up to its return (exe 0x69287): the actors built again and the item
    /// records' second words cleared. The bitmap cache indices and ticks are still the saved ones here.
    /// </summary>
    /// <param name="calls">receives every builder call in order (the oracle's loader cases record the same), or null</param>
    public static Result RestoreBank(GameWorld world, ActorBuilder builder, List<BuilderCall>? calls = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(builder);
        var result = RebuildActors(world, builder, calls);
        RestoreTail(world);
        return result;
    }

    /// <summary>
    /// The end of save_restore_bank, which runs whether or not the bank was read (a region entered for the first time has none): every item
    /// record's second word cleared and the guest's (held) graph gathered again.
    /// </summary>
    // orig: save_restore_bank (the unpublished byte-exact C reconstruction): after the reads, DS:1654 = the game time (the passive regeneration's clock),
    // `for(i=0;i<400;i++) item[i]+12 = 0` and sub_2BACD(DS:179E, 3B6A:0040)
    public static void RestoreTail(GameWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        world.Regeneration.LastTime = world.Registers.Time;
        new RecordPools(world.Objects).ClearItemSecondWords();
        var state = world.Inventory.State;
        world.Contents.Gather(state.HeldOwner, state.HeldGraph);
    }

    // the visible count is the records up to the first without the in-use flag; VisibleObjects counts them when it is made
    private static Result RebuildActors(GameWorld world, ActorBuilder builder, List<BuilderCall>? calls)
    {
        var (rebuilt, refused) = (0, 0);
        for (var actor = 0; actor < ActorTable.Capacity; actor++)
        {
            // orig: the loop's first statement, before the actor is looked at: if (i < 4) sub_24638(i)
            world.Placer.ResetPartyTile(actor);
            var visibleIndex = world.Actors.VisibleIndex(actor);
            if (visibleIndex == -1)
            {
                continue;
            }
            var saved = Saved(world.Actors.RecordBytes(actor));
            var template = world.Actors.Template(actor);
            var placementClass = saved.Flags & PlacementClassMask;
            var built = builder.Build(template, visibleIndex, actor, placementClass, 0);
            calls?.Add(new BuilderCall(template, visibleIndex, actor, placementClass, built));
            if (built == -1)
            {
                refused++;
                continue;
            }
            rebuilt++;
            Put(world.Actors.RecordBytes(actor), saved);
        }
        return new Result(rebuilt, refused);
    }

    // the bytes the original keeps across the rebuild: +0, +23, +17, +7, +8, +14 and +20
    private readonly record struct Kept(byte Flags, byte Command, byte Frame, byte AnchorX, byte AnchorY, byte State, byte AnimationState);

    private static Kept Saved(ReadOnlySpan<byte> record) => new(record[ActorRecordLayout.Flags], record[ActorRecordLayout.Command], record[ActorRecordLayout.BitmapFrame],
        record[ActorRecordLayout.AnchorX], record[ActorRecordLayout.AnchorY], record[ActorRecordLayout.State], record[ActorRecordLayout.AnimationState]);

    private static void Put(Span<byte> record, Kept kept)
    {
        (record[ActorRecordLayout.Flags], record[ActorRecordLayout.Command], record[ActorRecordLayout.BitmapFrame]) = (kept.Flags, kept.Command, kept.Frame);
        (record[ActorRecordLayout.AnchorX], record[ActorRecordLayout.AnchorY], record[ActorRecordLayout.State], record[ActorRecordLayout.AnimationState]) =
            (kept.AnchorX, kept.AnchorY, kept.State, kept.AnimationState);
        ActorCreation.RecalculateSpriteOrigin(record);
    }

    /// <summary>
    /// The numbered-save wrapper's pass after the bank restore: each visible record's actor loses its bitmap cache index (-1) and
    /// tick (0), and DS:1168 (<see cref="GameWorld.PlaceFollowers"/>), set to 1 first, becomes 0 when one of those actors has
    /// the flag 0x80.
    /// </summary>
    // orig: save_copy_from_disk exe 0x69218 matched (the unpublished byte-exact C reconstruction): the loop runs over the records up to the first
    // without the in-use flag, takes +6 as a signed actor index and tests nonnegative ones (the original has no upper bound)
    public static void Invalidate(GameWorld world)
    {
        var visible = world.Resolver.Visible;
        var placeFollowers = true;
        for (var index = 0; index < VisibleObjects.Capacity && (visible.Get(index).Flags & VisibleObjects.InUse) != 0; index++)
        {
            var owner = visible.Owner(index);
            if ((uint)owner >= ActorTable.Capacity)
            {
                continue;
            }
            var record = world.Actors.RecordBytes(owner);
            BinaryPrimitives.WriteInt16LittleEndian(record[ActorRecordLayout.BitmapIndex..], -1);
            BinaryPrimitives.WriteUInt32LittleEndian(record[ActorRecordLayout.Tick..], 0);
            if ((record[ActorRecordLayout.Flags] & ActorFlags.Hidden) != 0)
            {
                placeFollowers = false;
            }
        }
        world.PlaceFollowers = placeFollowers;
    }
}
