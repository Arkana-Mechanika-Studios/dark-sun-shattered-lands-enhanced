using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The alignment the classes allow in creation (sub_6E424 and sub_6E467), over a table of allowed alignments (38F0:0252 + 9 * class + alignment) the
/// test sets. The expectations are worked out from the assembly of sub_6E467 (its jump table at overlay 0x18F7) and the matched C of sub_6E424.
/// </summary>
public sealed class FrontAlignmentTests
{
    private const int Alignment = 26;
    private const int Classes = 33;

    private static CharacterCreation Make(params (int Class, int[] Alignments)[] allowed)
    {
        var store = new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
            new byte[ObjectLayout.FieldCount], [21, 58, 1, 71, 1]), new byte[(ObjectStore.ReferenceHandle + 4) * 3], [new byte[21], new byte[8 * 58], null, new byte[8 * 71], null]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { }));
        var exe = new byte[320_000];
        foreach (var (cls, alignments) in allowed)
        {
            foreach (var alignment in alignments)
            {
                exe[CreationTables.Races * 16 + 0x5400 + 0x252 + cls * 9 + alignment] = 1;
            }
        }
        return new CharacterCreation(world, CreationTables.FromExecutable(exe));
    }

    private static void Classes_(CharacterCreation creation, params int[] classes)
    {
        for (var slot = 0; slot < 3; slot++)
        {
            creation.Scratch[Classes + slot] = (byte)(slot < classes.Length ? classes[slot] : 0);
        }
    }

    [Fact]
    public void ACharacterWithNoClassIsTrueNeutral()
    {
        var creation = Make();
        Classes_(creation);
        creation.Scratch[Alignment] = 8;
        creation.RestrictAlignment(1);
        Assert.Equal(5, creation.Scratch[Alignment]);
    }

    [Fact]
    public void AStepStopsAtTheNextAlignmentTheClassAllows()
    {
        var creation = Make((3, [4, 5, 6]));
        Classes_(creation, 3);
        creation.Scratch[Alignment] = 5;
        creation.StepAlignmentBy(1);
        Assert.Equal(6, creation.Scratch[Alignment]);
        // 7, 8 and 9 are refused, 1, 2 and 3 too (the wrap above 9 is to 1): the next allowed one is 4
        creation.StepAlignmentBy(1);
        Assert.Equal(4, creation.Scratch[Alignment]);
    }

    [Fact]
    public void AStepBackwardsWrapsFromOneToEight()
    {
        var creation = Make((3, [6, 7]));
        Classes_(creation, 3);
        creation.Scratch[Alignment] = 7;
        // 6 is allowed; from 6 the step down gives 5, 4, 3, 2, 1, then the wrap to 8, and 7 is the first allowed
        creation.StepAlignmentBy(-1);
        Assert.Equal(6, creation.Scratch[Alignment]);
        creation.StepAlignmentBy(-1);
        Assert.Equal(7, creation.Scratch[Alignment]);
    }

    [Fact]
    public void HoldingCtrlLiftsTheRestriction()
    {
        var creation = Make((3, [4, 5, 6]));
        Classes_(creation, 3);
        creation.ShiftState = () => 4;
        creation.Scratch[Alignment] = 6;
        creation.StepAlignmentBy(1);
        Assert.Equal(7, creation.Scratch[Alignment]);
        // the other shift bits do not lift it
        creation.ShiftState = () => 3;
        creation.StepAlignmentBy(1);
        Assert.Equal(4, creation.Scratch[Alignment]);
    }

    [Fact]
    public void TwoClassesMustBothAllowTheAlignmentTheSecondChecksAfterTheFirstStepped()
    {
        var creation = Make((3, [4, 5, 6]), (7, [5, 6, 7]));
        Classes_(creation, 3, 7);
        creation.Scratch[Alignment] = 6;
        creation.StepAlignmentBy(1);
        // 7 is refused by the first class, which steps on to 4; the second refuses 4 and steps on to 5, which both allow
        Assert.Equal(5, creation.Scratch[Alignment]);
    }

    [Fact]
    public void ThreeClassesAreCheckedInOrder()
    {
        var creation = Make((1, [1, 2, 3, 4, 5, 6, 7, 8, 9]), (2, [3, 4, 5]), (3, [4, 5]));
        Classes_(creation, 1, 2, 3);
        creation.Scratch[Alignment] = 5;
        creation.StepAlignmentBy(1);
        // 6: the first allows, the second refuses and steps to 7, 8, 9, 1, 2, 3 (it allows), then the third refuses 3 and steps to 4
        Assert.Equal(4, creation.Scratch[Alignment]);
    }

    [Fact]
    public void ClassSlotsOtherThanTheFirstOneTwoOrThreeInOrderChangeNothing()
    {
        var creation = Make();
        creation.Scratch[Classes] = 0;
        creation.Scratch[Classes + 1] = 3;
        creation.Scratch[Classes + 2] = 0;
        creation.Scratch[Alignment] = 7;
        creation.RestrictAlignment(1);
        Assert.Equal(7, creation.Scratch[Alignment]);
    }

    [Fact]
    public void AClassThatAllowsNoAlignmentIsAFatalError()
    {
        var creation = Make();
        Classes_(creation, 3);
        creation.Scratch[Alignment] = 5;
        Assert.Throws<ScriptFatalException>(() => creation.StepAlignmentBy(1));
        // the depth count starts again
        creation.Scratch[Alignment] = 5;
        Classes_(creation);
        creation.RestrictAlignment(1);
        Assert.Equal(5, creation.Scratch[Alignment]);
    }
}
