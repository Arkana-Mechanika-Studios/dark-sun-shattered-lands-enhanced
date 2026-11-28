using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Resting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The World functions of recorded-entry batches 11 and 12. Each handler loads the C# from the typed cells of the entry state,
/// runs the ported method and projects what the C# holds after the call; the original's other writes are named as homeless cells.
/// </summary>
public sealed partial class WorldEntryReplayTests
{
    /// <summary>The power block 3FB9:0000 placed where the executable image holds it (AiTables.FromExecutable reads it there).</summary>
    private static AiTables PowerTables(WorldEntryCase c)
    {
        var image = new byte[300_000];
        c.Bytes(Far.Image(0x3FB9, 0), 1378, "the power block").CopyTo(image, 282512);
        return AiTables.FromExecutable(image);
    }

    /// <summary>The roll modifiers 3971:0000 (32 bytes).</summary>
    private static RollModifiers Modifiers(WorldEntryCase c) => new(c.Bytes(Far.Image(0x3971, 0), 0x20, "the roll modifiers 3971:0000"));

    // orig: sub_291F9 exe 0x1E5F9 (ScreenDirection.Of): (x, y) far; the direction from the screen centre; no cell is written
    private static string? ScreenDirectionOf(WorldEntryCase c, Projection p) =>
        Returned("the direction", c.ReturnedWord, ScreenDirection.Of((short)c.Argument(0, far: true), (short)c.Argument(1, far: true)));

    // orig: sub_2A44A exe 0x1F84A (OrderTable.KindByte): the slot is a signed word; the byte is the low byte of the kind in the record at 3972:08A6 + 19 * slot
    private static string? OrderKind(WorldEntryCase c, Projection p)
    {
        var orders = new OrderTable(c.Bytes(Far.Image(0x3972, 0x8A6), OrderTable.Slots * OrderTable.RecordSize, "the order records"),
            c.Signed(WorldRam.Ds(0x4D78), "the active order head"), c.Bytes(WorldRam.Ds(0x4C4E), OrderTable.Slots * OrderTable.HeaderSize, "the order headers"));
        return Returned("the kind byte", c.ReturnedWord & 0xFF, orders.KindByte((short)c.Argument(0, far: true)));
    }

    // orig: sub_2CDEE exe 0x221EE (PreparedPowers.ClearSyncMarks): (member) far; the member's 34 flag bytes at 37F0:0077 + 34 * member lose bit 1 where the power costs upkeep
    // (3FB9:0002 + 8 * power); the function returns nothing (AX is left over from the loop)
    private static string? ClearSyncMarks(WorldEntryCase c, Projection p)
    {
        var world = c.World();
        world.CombatAi.Tables = PowerTables(c);
        var flagsAt = Far.Image(0x37F0, 0x77);
        c.Bytes(flagsAt, world.CombatState.PowerFlags.Length, "the prepared-power flags").CopyTo(world.CombatState.PowerFlags, 0);
        PreparedPowers.ClearSyncMarks(world, c.Argument(0, far: true));
        p.Cell("the prepared-power flags 37F0:0077", flagsAt, world.CombatState.PowerFlags.ToArray());
        return null;
    }

    // orig: sub_73A90 exe 0x6A700 (PartyMembership.Join) and sub_73AA0 exe 0x6A710 (Leave): each calls the empty far routine sub_res_1a2f1 with the character and
    // returns 0 in AL (the opcode handlers store the answer as an unsigned byte); AH is left over
    private static string? PartyJoinLeave(WorldEntryCase c, bool join)
    {
        var member = c.Argument(0, far: true);
        return Returned("the answer", c.ReturnedWord & 0xFF, join ? PartyMembership.Join(member) : PartyMembership.Leave(member));
    }

    // orig: sub_7440D exe 0x6B07D (PartyAiFlags.Clear): the four party members' combat records lose the AI bit (+33 & 0xDF) unless bit 0x40 is set
    private static string? PartyAiClear(WorldEntryCase c, Projection p)
    {
        var objects = c.ObjectsWithCharacters();
        PartyAiFlags.Clear(objects);
        p.Cell("the combat pool", c.Pointer(WorldRam.Ds(0x1665), "the combat pool pointer"), objects.Pool(ObjectKind.Combatant)!.ToArray());
        return null;
    }

    // orig: sub_2A145 exe 0x1F545 (GameTime.PassHours): (hours) far, a far wrapper of sub_80F62 which adds the 16-bit product hours * 60 to the game time dword 3781:035B;
    // AX is the product left in the register by the imul (not a result the C# keeps)
    private static string? PassHours(WorldEntryCase c, Projection p)
    {
        var world = c.World();
        var hours = (short)c.Argument(0, far: true);
        world.Time.PassHours(hours);
        WorldEntryCase.RegisterCells(p, world.Registers, 0x29);
        return null;
    }

    // orig: sub_67D61 exe 0x5DD71 (SpellLists.Learnable) and sub_67E78 exe 0x5DE88 (Castable): (member, out far, kinds, group); every state passes a null buffer, so the
    // answer is the count (LearnableCount / CastableCount). The party's spell bytes are 3800:0168 (4 x 0x8A), the unlimited-slots word DS:1164, the region context 377E:0021
    private static string? SpellList(WorldEntryCase c, bool learnable)
    {
        var pc = PowersEntryCase.Load(c.State, 6);
        var (member, buffer, kinds, group) = ((short)pc.Args[0], pc.Args[1] | pc.Args[2] << 16, (short)pc.Args[3], (short)pc.Args[4]);
        if (buffer != 0)
        {
            throw new WorldLoaderLimit($"the state passes a buffer {buffer:X8}, which this replay does not model");
        }
        var world = pc.World(objects: true);
        pc.Bytes(0x3800, 0x168, 4 * 0x8A, "the party spell bytes").CopyTo(world.CombatAi.Book.PartyBytes, 0);
        world.CombatAi.Tables = PowerTables(c);
        world.CombatAi.Book.PartyUnlimited = pc.Word(0x4356, 0x1164, "the unlimited-slots word DS:1164") == 1;
        world.Registers.RegionContext = (short)pc.Word(0x377E, 0x21, "the region context");
        var lists = new SpellLists(world);
        var count = learnable ? lists.LearnableCount(member, kinds, group) : lists.CastableCount(member, kinds, group);
        return Returned("the spell count", c.ReturnedWord, count);
    }

    // orig: sub_73DBD exe 0x6AA2D (GameWorld.StatRoll): (actor, difficulty, ability) far; the draw advances the seed DS:4122 (4 bytes); the modifier table is 3971:0000
    private static string? StatRoll(WorldEntryCase c, Projection p)
    {
        var world = c.World();
        world.RollTable = Modifiers(c);
        world.Random.State = (uint)c.Entry.Integer(WorldRam.Ds(0x4122), 4, false, "the random seed DS:4122");
        var result = world.StatRoll(c.Argument(0, far: true), (short)c.Argument(1, far: true), (short)c.Argument(2, far: true));
        p.Cell("the random seed DS:4122", WorldRam.Ds(0x4122), BitConverter.GetBytes(world.Random.State));
        return Returned("the roll", c.ReturnedWord, result);
    }

    // orig: sub_88F29 exe 0x812E9 (CombatantCensus.Count): (mask) far; the combatant handles 5..319 whose allegiance byte (+29) meets the mask
    private static string? Census(WorldEntryCase c, Projection p) =>
        Returned("the count", c.ReturnedWord, CombatantCensus.Count(c.Objects(c.CombatPool()), (short)c.Argument(0, far: true)));

    // orig: sub_32DC0 exe 0x281C0 (the clock start-up): DS:9B70 = 1 and DS:9B71 = 4 (GameTime.DivisorOf), DS:9B72 = the far pointer to the game time 3781:035B and
    // DS:9B76 = the far pointer to the tick clock DS:11D6, which the C# reaches directly (World.Registers.Time, Animations.Clock) and so has no cells for
    private static string? ClockStart(WorldEntryCase c, Projection p)
    {
        var world = c.World();
        p.Cell("the clock divisors DS:9B70", WorldRam.Ds(0x9B70), [(byte)world.Time.DivisorOf(0), (byte)world.Time.DivisorOf(1)]);
        p.Homeless("the clock pointers DS:9B72 / DS:9B76", WorldRam.Ds(0x9B72), 8);
        return null;
    }

    // orig: sub_742A5 exe 0x6AF15 (WorldCatalogReset.Run), no arguments: it clears the order and path links, the catalog and the three free lists, puts the party's slots on the
    // active order list and sets the scratch handles. The cells the C# does not model (WorldCatalogReset's DIVERGENCE note) are named: the callback word DS:00AC, the scratch
    // words 3972:000C and DS:5378, the held node DS:17A0 and the guest's collected object graph at 3B6A:0040
    private static string? CatalogReset(WorldEntryCase c, Projection p)
    {
        var world = c.FullWorld();
        world.Statuses = new NpcStatuses(c.Bytes(Far.Image(0x3972, 0x333), NpcStatuses.Size, "the story statuses"));
        world.Objects.Party.GuestHandle = c.Word(WorldRam.Ds(0x179E), "the guest handle DS:179E");
        var result = new WorldCatalogReset(world).Run();
        p.Cell("the story statuses 3972:0333", Far.Image(0x3972, 0x333), world.Statuses.Bytes.ToArray());
        p.Cell("the order records", Far.Image(0x3972, 0x8A6), world.Orders.Records.ToArray());
        p.Cell("the path records", Far.Image(0x3972, 0x366), world.Paths.Records.ToArray());
        p.Cell("the object catalog", WorldRam.Catalog, world.Objects.Catalog.ToArray());
        p.Word("the active order head DS:4D78", WorldRam.Ds(0x4D78), world.Orders.Head);
        var lists = world.Resolver.FreeLists;
        p.Word("the order-slot list head DS:4D70", WorldRam.Ds(0x4D70), lists.Head(CatalogList.OrderSlots));
        p.Word("the reserved list head DS:4D72", WorldRam.Ds(0x4D72), lists.Head(CatalogList.Reserved));
        p.Word("the actors list head DS:4D74", WorldRam.Ds(0x4D74), lists.Head(CatalogList.Actors));
        p.Word("the reserved in-use count DS:4C48", WorldRam.Ds(0x4C48), lists.Count(CatalogList.Reserved));
        p.Word("the actors in-use count DS:4C4A", WorldRam.Ds(0x4C4A), lists.Count(CatalogList.Actors));
        p.Word("the guest handle DS:179E", WorldRam.Ds(0x179E), world.Objects.Party.GuestHandle);
        WorldEntryCase.RegisterCells(p, world.Registers, 0x20, 0x25, 0x2B);
        p.Homeless("the callback word DS:00AC", WorldRam.Ds(0xAC), 4);
        p.Homeless("the scratch word 3972:000C", Far.Image(0x3972, 0xC), 2);
        p.Homeless("the held node DS:17A0", WorldRam.Ds(0x17A0), 2);
        p.Homeless("the scratch handle DS:5378", WorldRam.Ds(0x5378), 2);
        p.Homeless("the guest's object graph 3B6A:0040", Far.Image(0x3B6A, 0x40), 0x20);
        return Returned("the answer", c.ReturnedWord, result);
    }

    // orig: sub_73D7C exe 0x6A9EC (GameWorld.SkillRoll): (actor, difficulty, skill) far, over the party skill roll sub_87FF8 (SkillChecks.Roll): the chance reads the
    // skill tables 3FAA:0000 and the equipment lists 3FB6:0000, the actor's conditions (the effect list 3BF6:0106), the combat, character and item pools and the object graph
    // (the catalog); it writes the scratch words 3FB7:000A / 000E of the lists, the seed DS:4122 and the object accessor's latches DS:42C8, DS:42D0 and 377C:0005
    private static string? SkillRoll(WorldEntryCase c, Projection p)
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            throw new WorldLoaderLimit("no game folder: the object layout comes from GPLDATA.GFF");
        }
        var itemAt = c.Pointer(WorldRam.Ds(0x165D), "the item pool pointer");
        var combatAt = c.Pointer(WorldRam.Ds(0x1665), "the combat pool pointer");
        var characterAt = c.Pointer(WorldRam.Ds(0x1661), "the character pool pointer");
        var items = c.Bytes(itemAt, 400 * 21, "the item pool");
        var combat = c.Bytes(combatAt, 42 * 58, "the combat pool");
        var characters = c.Bytes(characterAt, (combatAt - characterAt) / 71 * 71, "the character pool");
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var store = new ObjectStore(library.ReadObjectLayout(), c.Bytes(WorldRam.Catalog, WorldRam.CatalogBytes, "the object catalog"), [items, combat, null, characters, null]);
        var effects = new ActorEffects(new EffectTable(c.Bytes(Far.Image(0x3BF6, 0x106), EffectTable.BlockSize + EffectTable.RecordSize, "the effect list"),
            c.Word(WorldRam.Ds(0x1E24), "the effect count DS:1E24")), UnportedEffectServices.Instance);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { })) { Effects = effects, RollTable = Modifiers(c) };
        world.Traps.Skills.Tables = new SkillTables(c.Bytes(Far.Image(0x3FAA, 0), 0x100, "the skill tables 3FAA:0000"), c.Bytes(Far.Image(0x3FB6, 0), 0x100, "the equipment lists 3FB6:0000"));
        world.Random.State = (uint)c.Entry.Integer(WorldRam.Ds(0x4122), 4, false, "the random seed DS:4122");
        var result = world.SkillRoll(c.Argument(0, far: true), (short)c.Argument(1, far: true), c.Argument(2, far: true));
        p.Cell("the random seed DS:4122", WorldRam.Ds(0x4122), BitConverter.GetBytes(world.Random.State));
        var tables = world.Traps.Skills.Tables!;
        p.Word("the scratch id 3FB7:000A", Far.Image(0x3FB7, 0xA), tables.Word(SkillTables.ScratchId));
        p.Word("the scratch slot 3FB7:000E", Far.Image(0x3FB7, 0xE), tables.Word(SkillTables.ScratchSlot));
        p.Cell("the object catalog", WorldRam.Catalog, store.Catalog.ToArray());
        p.Word("the error word DS:42D0", WorldRam.Ds(0x42D0), store.LastError);
        var field = store.LastField is { } f
            ? f.Kind switch
            {
                ObjectKind.Item => itemAt + f.Index * 21 + f.Offset,
                ObjectKind.Combatant => combatAt + f.Index * 58 + f.Offset,
                ObjectKind.Character => characterAt + f.Index * 71 + f.Offset,
                _ => -1,
            }
            : Far.Linear(c.Entry.Integer(WorldRam.Ds(0x42C8), 4, false, "DS:42C8"));
        // DS:42C8 holds the far address of the field last accessed (compared by its linear address) and 377C:0005 the type code of the field last looked up
        var exitField = Far.Linear(c.State.Exit.Integer(WorldRam.Ds(0x42C8), 4, false, "exit DS:42C8"));
        if (field != exitField)
        {
            return $"the last field DS:42C8: original {exitField:X5}, C# {field:X5}";
        }
        var type = store.LastField is null ? c.Entry.Integer(Far.Image(0x377C, 5), 1, false, "377C:0005") : store.LastType;
        if (type != c.State.Exit.Integer(Far.Image(0x377C, 5), 1, false, "exit 377C:0005"))
        {
            return $"the last field type 377C:0005: original {c.State.Exit.Integer(Far.Image(0x377C, 5), 1, false, "exit 377C:0005"):X2}, C# {type:X2}";
        }
        p.Homeless("the object accessor's field latch DS:42C8 (compared by its linear address)", WorldRam.Ds(0x42C8), 4);
        p.Homeless("the object accessor's type latch 377C:0005 (compared)", Far.Image(0x377C, 5), 1);
        return Returned("the roll", c.ReturnedWord, result);
    }
}
