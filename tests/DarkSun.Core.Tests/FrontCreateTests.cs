using System.Buffers.Binary;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// Individual creation's screen logic over synthetic tables (the executable's creation tables all zero but the few a test sets): the class slots, the
/// kinds, the picture, alignment and score arrows, the DONE gate, the sphere and element windows' flows and the cancel. The numbers the real tables give are the
/// replay's (FrontCreateReplayTests, cold-creation-fighter-accept); the expectations here are worked out from the assembly and matched C of sub_6D6E5,
/// sub_6CCB3, sub_6D1E9, sub_6FC53, sub_6CF0F, sub_6CFD2, sub_6D0E8, sub_6D18F and sub_6FCEC.
/// </summary>
public sealed class FrontCreateTests
{
    private const int CombatStride = 58;
    private const int CharacterStride = 71;

    private sealed class Screen : ICreationScreen
    {
        public List<(int Control, int State)> Events { get; } = [];

        public void ControlState(int control, int state) => Events.Add((control, state));

        public void Changed()
        {
        }
    }

    private sealed class SavedIds(params int[] ids) : ICreationServices
    {
        public int? SavedCharacterId(int chunk) => chunk <= ids.Length ? ids[chunk - 1] : null;
    }

    private static (GameWorld World, CharacterCreation Creation, Screen Screen) Make(Action<byte[]>? tables = null)
    {
        var combat = new byte[8 * CombatStride];
        var characters = new byte[8 * CharacterStride];
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var types = new byte[ObjectLayout.FieldCount];
        var store = new ObjectStore(new ObjectLayout(offsets, types, [21, CombatStride, 1, CharacterStride, 1]), catalog, [new byte[21], combat, null, characters, null]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { }))
        {
            Map = new RegionGrid(new byte[RegionGrid.Cells]),
            Effects = new ActorEffects(new EffectTable(), UnportedEffectServices.Instance),
        };
        var exe = new byte[320_000];
        Classes(exe);
        tables?.Invoke(exe);
        var screen = new Screen();
        var creation = new CharacterCreation(world, CreationTables.FromExecutable(exe)) { Screen = screen };
        return (world, creation, screen);
    }

    // the class tables as the executable has them: the creation id -> game id by sphere (38D4:0xED + 4 * class + sphere), the game id -> school mask and
    // creation id (38D4:0xC9 + 2 * class)
    private static void Classes(byte[] exe)
    {
        byte[] game = [0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 9, 9, 9, 10, 10, 10, 10, 11, 11, 11, 11, 12, 12, 12, 12, 13, 14, 15, 16, 17, 17, 17, 17];
        Put(exe, CreationTables.Creation, 0xED, game);
        byte[] reverse =
        [
            0, 0, 0x80, 1, 0x40, 1, 0x20, 1, 0x10, 1, 0x80, 2, 0x40, 2, 0x20, 2, 0x10, 2, 0, 3, 0, 4, 0, 5, 0, 6, 0x80, 7, 0x40, 7, 0x20, 7, 0x10, 7, 0, 8,
        ];
        Put(exe, CreationTables.Creation, 0xC9, reverse);
        // every class allows every alignment (38F0:0x252 + 9 * class + alignment): the class restriction (sub_6E467) is FrontAlignmentTests'
        for (var at = 0; at < 9 * 9; at++)
        {
            Put(exe, CreationTables.Races, 0x252 + at, 1);
        }
        // the experience a class needs for level 2 (38F0:0x28 * class + 0x27E) and 3 (+ 0x280), in hundreds
        for (var cls = 1; cls <= 8; cls++)
        {
            Put(exe, CreationTables.Races, cls * 0x28 + 0x27E, 0xE8, 0x03, 0xD0, 0x07);
        }
    }

    private static void Put(byte[] exe, int segment, int offset, params byte[] values) => values.CopyTo(exe, segment * 16 + 0x5400 + offset);

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(3, 0, 0, 4)]
    [InlineData(3, 5, 0, 6)]
    [InlineData(3, 5, 8, 7)]
    [InlineData(0, 5, 0, 2)]
    [InlineData(0, 0, 8, 1)]
    [InlineData(0, 5, 8, 3)]
    [InlineData(3, 0, 8, 5)]
    public void TheKindIsTheThreeSlotsFilled(int first, int second, int third, int kind) =>
        Assert.Equal(kind, CharacterCreation.ClassKind(first, second, third));

    [Fact]
    public void ClassesFillTheSlotsInOrderDropOutAndCloseUp()
    {
        var (_, creation, _) = Make();
        creation.Open(0);
        Assert.Equal([3, 0, 0], creation.Scratch[33..36]);
        creation.ToggleClass(8, false, true);
        Assert.Equal([3, 8, 0], creation.Scratch[33..36]);
        creation.ToggleClass(5, false, true);
        Assert.Equal([3, 8, 5], creation.Scratch[33..36]);
        creation.ToggleClass(3, false, true);
        Assert.Equal([8, 5, 0], creation.Scratch[33..36]);
        creation.ToggleClass(5, false, true);
        Assert.Equal([8, 0, 0], creation.Scratch[33..36]);
        creation.ToggleClass(8, false, true);
        Assert.Equal([0, 0, 0], creation.Scratch[33..36]);
    }

    [Fact]
    public void OneClassStartsAtLevelThreeTwoOrThreeAtLevelTwo()
    {
        var (_, creation, _) = Make();
        creation.Open(0);
        Assert.Equal([3, 0, 0], creation.Scratch[36..39]);
        creation.ToggleClass(8, false, true);
        Assert.Equal([2, 2, 0], creation.Scratch[36..39]);
        creation.ToggleClass(5, false, true);
        Assert.Equal([2, 2, 2], creation.Scratch[36..39]);
        creation.ToggleClass(5, false, true);
        creation.ToggleClass(8, false, true);
        creation.ToggleClass(3, false, true);
        Assert.Equal([0, 0, 0], creation.Scratch[36..39]);
        Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(creation.Scratch));
    }

    [Fact]
    public void ThePartyCopyTranslatesTheClassesAndEntersTheCatalog()
    {
        // the creation ids become the game's: fighter (3) -> 9 for a school mask of 0, the thief (8) -> 17
        var (world, creation, _) = Make(exe =>
        {
            Put(exe, CreationTables.Creation, 0xED + 3 * 4, 9, 9, 9, 9);
            Put(exe, CreationTables.Creation, 0xED + 8 * 4, 17, 17, 17, 17);
        });
        creation.Open(0);
        creation.ToggleClass(8, false, true);
        var record = world.Objects.Pool(ObjectKind.Character)!.AsSpan(0, CharacterStride);
        Assert.Equal(9, record[33]);
        Assert.Equal(17, record[34]);
        Assert.Equal(ObjectKind.Combatant, world.Objects.Entry(0).Kind);
        Assert.Equal(0, world.Objects.Entry(0).Index);
        // the scratch record keeps the creation ids
        Assert.Equal(3, creation.Scratch[33]);
    }

    [Fact]
    public void ThePictureArrowStepsRaceAndGenderAndWraps()
    {
        var (_, creation, _) = Make();
        creation.Open(0);
        creation.StepPicture(CharacterCreation.ControlMessage(0x7D1));
        Assert.Equal(1, creation.ScratchCombat[0x18]);
        Assert.Equal(1, creation.Scratch[24]);
        Assert.Equal(2, creation.Scratch[25]);
        creation.StepPicture(CharacterCreation.ControlMessage(0x7D1, secondary: true));
        creation.StepPicture(CharacterCreation.ControlMessage(0x7D1, secondary: true));
        Assert.Equal(0xD, creation.ScratchCombat[0x18]);
        Assert.Equal(8, creation.Scratch[24]);
        Assert.Equal(2, creation.Scratch[25]);
        creation.StepPicture(CharacterCreation.ControlMessage(0x7D1, secondary: true));
        Assert.Equal(0xC, creation.ScratchCombat[0x18]);
        Assert.Equal(7, creation.Scratch[24]);
        Assert.Equal(1, creation.Scratch[25]);
        creation.StepPicture(CharacterCreation.ControlMessage(0x7D1));
        creation.StepPicture(CharacterCreation.ControlMessage(0x7D1));
        Assert.Equal(0, creation.ScratchCombat[0x18]);
        Assert.Equal(1, creation.Scratch[24]);
        // each step starts the default class again and the alignment over
        Assert.Equal([3, 0, 0], creation.Scratch[33..36]);
        Assert.Equal(5, creation.Scratch[26]);
    }

    [Fact]
    public void TheAlignmentArrowsWrapBetweenOneAndNine()
    {
        var (_, creation, _) = Make();
        creation.Open(0);
        creation.Scratch[26] = 9;
        creation.StepAlignment(CharacterCreation.ControlMessage(0x7DB));
        Assert.Equal(1, creation.Scratch[26]);
        creation.StepAlignment(CharacterCreation.ControlMessage(0x7DB, secondary: true));
        // the original's wrap below 1 is to 8, not 9
        Assert.Equal(8, creation.Scratch[26]);
    }

    [Fact]
    public void AScoreWrapsFromItsMaximumToItsMinimum()
    {
        // the racial maximum is 20 + the modifier at 38D4:0x14D + 6 * race + stat (0 here); the minimum is the prime stat's 17 (the table of prime stats is
        // zero: strength is every class's)
        var (_, creation, _) = Make();
        creation.Open(0);
        creation.ScratchCombat[34] = 20;
        creation.StepScore(0, CharacterCreation.ControlMessage(0x7DC));
        Assert.Equal(17, creation.ScratchCombat[34]);
        creation.StepScore(0, CharacterCreation.ControlMessage(0x7DC, secondary: true));
        Assert.Equal(20, creation.ScratchCombat[34]);
        creation.StepScore(0, CharacterCreation.ControlMessage(0x7DC, secondary: true));
        Assert.Equal(19, creation.ScratchCombat[34]);
    }

    [Fact]
    public void TheDoneGateNeedsAClassAndItsSphereOrSchool()
    {
        var (_, creation, screen) = Make();
        creation.Open(0);
        screen.Events.Clear();
        Assert.True(creation.DoneGate());
        Assert.Equal([(2000, 0)], screen.Events);
        creation.SphereMask = 0;
        Assert.False(creation.DoneGate());
        Assert.Equal((2000, 1), screen.Events[^1]);
        creation.SphereMask = 0x80;
        creation.Scratch[34] = 1;
        creation.SchoolMask = 0;
        Assert.False(creation.DoneGate());
        creation.SchoolMask = 0x40;
        Assert.True(creation.DoneGate());
        creation.Scratch[34] = 6;
        Assert.False(creation.DoneGate());
        creation.SphereMask = 0xE0;
        Assert.True(creation.DoneGate());
    }

    [Fact]
    public void AClericAsksForAnElementAndDroppingItShowsTheSpheresAgain()
    {
        var (world, creation, _) = Make();
        creation.Open(0);
        Assert.True(creation.SphereWindowOpen);
        world.Screens.Dialog = true;
        creation.Callback(CharacterCreation.ControlMessage(0x7D2));
        Assert.Equal(1, creation.Scratch[34]);
        Assert.True(creation.ElementWindowOpen);
        Assert.False(creation.SphereWindowOpen);
        Assert.Equal(0x80, creation.SchoolMask);
        // the second element: the first is let go, the second is the only one chosen
        creation.Press(0x7FB);
        Assert.Equal(0x40, creation.SchoolMask);
        // the window's end (0x7FF) shows the sphere window with the school kept
        creation.Press(0x7FF);
        Assert.True(creation.SphereWindowOpen);
        Assert.False(creation.ElementWindowOpen);
        Assert.Equal(0x40, creation.SchoolMask);
        // the cleric button again drops the class: the school is cleared
        creation.Callback(CharacterCreation.ControlMessage(0x7D2));
        Assert.Equal([3, 0, 0], creation.Scratch[33..36]);
        Assert.Equal(0, creation.SchoolMask);
    }

    [Fact]
    public void ASphereIsChosenAloneAndChoosingItAgainClearsTheMask()
    {
        var (_, creation, _) = Make();
        creation.Open(0);
        Assert.Equal(0x80, creation.SphereMask);
        creation.Press(0x7F7);
        Assert.Equal(0x40, creation.SphereMask);
        creation.Press(0x7F7);
        Assert.Equal(0, creation.SphereMask);
        creation.Press(0x7F8);
        Assert.Equal(0x20, creation.SphereMask);
    }

    [Fact]
    public void APsionicistTakesAllThreeSpheres()
    {
        var (_, creation, _) = Make();
        creation.Open(0);
        creation.Callback(CharacterCreation.ControlMessage(0x7D7));
        Assert.Equal(6, creation.Scratch[34]);
        Assert.Equal(0xE0, creation.SphereMask);
        // dropping it goes back to the first sphere
        creation.Callback(CharacterCreation.ControlMessage(0x7D7));
        Assert.Equal(0x80, creation.SphereMask);
    }

    [Fact]
    public void CancellingANewCharacterTakesItOutOfTheParty()
    {
        var (world, creation, _) = Make();
        creation.Open(0);
        creation.Callback([6, 0, 0, 0, 0, 0, 0x011B, 0, 0, 0, 0, 0]);
        Assert.False(creation.IsOpen);
        Assert.Equal(ObjectKind.None, world.Objects.Entry(0).Kind);
        Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(world.Objects.Pool(ObjectKind.Character)!.AsSpan(16)));
        Assert.Equal(CharacterCreation.NewCharacter, creation.EditSlot);
    }

    [Fact]
    public void AnAcceptedCharacterTakesTheFirstExternalIdNobodyHolds()
    {
        var (world, creation, _) = Make();
        // the saved characters hold -32767, -32766 and -32764; a party member holds -32765
        creation.Services = new SavedIds(-32767, -32766, -32764);
        BinaryPrimitives.WriteInt16LittleEndian(world.Objects.Pool(ObjectKind.Combatant)!.AsSpan(CombatStride + 6), -32765);
        creation.Open(0);
        creation.Callback(CharacterCreation.ControlMessage(0x7D0));
        Assert.Equal(-32763, BinaryPrimitives.ReadInt16LittleEndian(world.Objects.Pool(ObjectKind.Character)!.AsSpan(16)));
        Assert.Equal(-32763, BinaryPrimitives.ReadInt16LittleEndian(world.Objects.Pool(ObjectKind.Combatant)!.AsSpan(6)));
        Assert.Equal(CharacterScreen.Statistics, world.Screens.Open);
        Assert.Equal(1, creation.PartySize);
    }

    [Fact]
    public void ADefaultNameFillsAnEmptyOneAndAGeneratedOneFollowsTheRace()
    {
        var (_, creation, _) = Make();
        creation.Open(0);
        // no TEXT resources here: the original's fallback "<id> Default"
        Assert.EndsWith(" Default", creation.Name);
        creation.CommitName("");
        Assert.Equal(OriginalText.Get(OriginalMessage.DefaultName), creation.Name);
        creation.CommitName("Rikus");
        Assert.Equal("Rikus", creation.Name);
        // a name the player changed is kept when the picture changes; the generated one is not
        creation.StepPicture(CharacterCreation.ControlMessage(0x7D1));
        Assert.Equal("Rikus", creation.Name);
    }
}
