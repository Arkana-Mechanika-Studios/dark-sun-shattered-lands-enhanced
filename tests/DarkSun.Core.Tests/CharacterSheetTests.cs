using DarkSun.Core.Text;
using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>
/// The character sheet's drawing routines of overlay 167 (sub_6E5A7, sub_6E648, sub_6EB6F, sub_6DE45 with its thunk, sub_6DE67 with its thunk, sub_6EBB8,
/// sub_6E6BB, sub_6E73D, sub_6E7C0, sub_6EAC1) over the executable's texts and a window that logs what is drawn (text eight pixels wide a character). The
/// expectations are worked out from the matched C and the original has no captured case for them.
/// </summary>
public sealed class CharacterSheetTests
{
    // the canvas's colours are the text colour 0x11 (17) and the shade 0x12 (18)

    private static byte[] Character(int race = 0, int gender = 0, int alignment = 0, params int[] classesAndLevels)
    {
        var record = new byte[71];
        record[24] = (byte)race;
        record[25] = (byte)gender;
        record[26] = (byte)alignment;
        for (var i = 0; i < classesAndLevels.Length; i++)
        {
            record[33 + i] = (byte)classesAndLevels[i];
        }
        return record;
    }

    [Fact]
    public void TheGenderIsFollowedByTheRaceAfterSixPixelsAnEachCharacterAndOne()
    {
        var canvas = new PartsCanvas();
        new SheetNames(SheetExecutable.Data()).GenderAndRace(canvas, Character(race: 4, gender: 2), 10, 20);
        // FEMALE is six characters: the race starts (6 + 1) * 6 = 42 to the right
        Assert.Equal(
            [
                "format 10,20 %C%C%C%s [0,255,254,17,20,18,FEMALE]",
                "format 52,20 %C%C%C%s [0,255,254,17,20,18,HALF-ELF]",
            ],
            canvas.Log);
    }

    [Fact]
    public void AnIndexOutsideTheNamedEntriesReadsTheWordsAroundTheTable()
    {
        var canvas = new PartsCanvas();
        // gender 0 is the table's first entry, which is no pointer: the length of the text at the near offset 0 shifts the race and nothing is drawn for the gender
        new SheetNames(SheetExecutable.Data()).GenderAndRace(canvas, Character(race: 1, gender: 0), 0, 0);
        Assert.Equal("format 0,0 %C%C%C%s [0,255,254,17,20,18,]", canvas.Log[0]);
        Assert.StartsWith("format 6,0 ", canvas.Log[1]);
        Assert.EndsWith("HUMAN]", canvas.Log[1]);
    }

    [Fact]
    public void TheAlignmentIsTheEntryOfTheSignedByte()
    {

        var canvas = new PartsCanvas();
        var names = new SheetNames(SheetExecutable.Data());
        names.Alignment(canvas, Character(alignment: 1), 3, 4);
        names.Alignment(canvas, Character(alignment: 5), 3, 4);
        Assert.Equal(
            [
                ("format 3,4 %C%C%C%s [0,255,254,17,20,18," + OriginalText.Get(OriginalMessage.AlignmentLawfulGood) + "]"),
                ("format 3,4 %C%C%C%s [0,255,254,17,20,18," + OriginalText.Get(OriginalMessage.AlignmentTrueNeutral) + "]"),
            ],
            canvas.Log);
    }

    [Fact]
    public void TheSixAbilityLabelsAreSevenPixelsApart()
    {
        var canvas = new PartsCanvas();
        new SheetNames(SheetExecutable.Data()).AbilityLabels(canvas, 5, 100);
        Assert.Equal(6, canvas.Log.Count);
        Assert.Equal("format 5,100 %C%C%C%s [0,255,254,17,20,18,STR:]", canvas.Log[0]);
        Assert.Equal("format 5,121 %C%C%C%s [0,255,254,17,20,18,INT:]", canvas.Log[3]);
        Assert.Equal("format 5,135 %C%C%C%s [0,255,254,17,20,18,CHR:]", canvas.Log[5]);
    }

    [Fact]
    public void TheClassLevelsFollowTheNumberOfClasses()
    {
        var canvas = new PartsCanvas();
        var classes = new SheetClasses(SheetExecutable.Data());
        // class ids 1, 3 and 4 with levels 5, 6 and 7 (the bytes +33..+38)
        var three = Character(0, 0, 0, 1, 3, 4, 5, 6, 7);
        classes.Levels(canvas, three, 7, 8);
        var one = Character(0, 0, 0, 2, 0, 0, 9);
        classes.Levels(canvas, one, 7, 8);
        Assert.Equal(
            [
                "format 7,8 %C%C%C%d%C/%C%d%C/%C%d [0,255,254,17,20,18,5,254,17,254,17,6,254,17,254,17,7]",
                "format 7,8 %C%C%C%d [0,255,254,17,20,18,9]",
            ],
            canvas.Log);
    }

    [Fact]
    public void WithTheColourWindowOpenEachLevelTakesItsClassColour()
    {
        var canvas = new PartsCanvas();
        var classes = new SheetClasses(SheetExecutable.Data()) { Coloured = true };
        classes.Levels(canvas, Character(0, 0, 0, 1, 4, 0, 5, 6), 1, 2);
        // classes 1 and 4 are the colours 0x27 and 0x38
        Assert.Equal(["format 1,2 %C%C%C%d%C/%C%d [0,255,254,39,20,18,5,254,17,254,56,6]"], canvas.Log);
    }

    [Fact]
    public void ACharacterWithNoFirstClassHasNoLevelLine()
    {
        var canvas = new PartsCanvas();
        new SheetClasses(SheetExecutable.Data()).Levels(canvas, Character(0, 0, 0, 0, 2, 3, 5, 6, 7), 1, 2);
        Assert.Empty(canvas.Log);
    }

    [Fact]
    public void TheClassNamesAreTheClassLinesOverTheNameTable()
    {
        var canvas = new PartsCanvas();
        var classes = new SheetClasses(SheetExecutable.Data());
        classes.Names(canvas, Character(0, 0, 0, 3, 8), 4, 5);
        Assert.Equal(["format 4,5 %C%C%C%s%C/%C%s [0,255,254,17,20,18,FIGHTER,254,17,254,17,THIEF]"], canvas.Log);
    }

    [Fact]
    public void TheAbilityRowsRestoreThePageAndPadTheScoresBelowTen()
    {
        var canvas = new PartsCanvas();
        var combat = new byte[58];
        for (var i = 0; i < 6; i++)
        {
            combat[34 + i] = (byte)(i == 2 ? 255 : 8 + i * 2);
        }
        var restored = 0;
        new SheetNumbers(SheetExecutable.Data()).AbilityRows(canvas, combat, () => restored++);
        Assert.Equal(1, restored);
        Assert.Equal(6, canvas.Log.Count);
        // x = DS:0F62 = 26, y = DS:0F64 + 7 * row - 2 = 46 + 7 * row; a score is a signed byte: 255 is -1 (no pad, as the compare is unsigned)
        Assert.Equal("format 26,46 %C%C%C%s [0,255,254,17,20,18, 8]", canvas.Log[0]);
        Assert.Equal("format 26,53 %C%C%C%s [0,255,254,17,20,18,10]", canvas.Log[1]);
        Assert.Equal("format 26,60 %C%C%C%s [0,255,254,17,20,18,-1]", canvas.Log[2]);
        Assert.Equal("format 26,81 %C%C%C%s [0,255,254,17,20,18,18]", canvas.Log[5]);
    }

    [Fact]
    public void HitPointsAreCentredOnTheirText()
    {
        var canvas = new PartsCanvas();
        var character = new byte[71];
        character[8] = 30;
        var combat = new byte[58];
        combat[0] = 12;
        // "12/30" is five characters, 40 pixels: the text starts 20 to the left of the centre
        new SheetNumbers(SheetExecutable.Data()).HitPoints(canvas, character, combat, 100, 9, 0xFF);
        Assert.Equal(["format 80,9 %C%C%C%s [0,255,254,17,20,18,12/30]"], canvas.Log);
    }

    [Fact]
    public void ThePsionicPointsReadTheirOwnWordsAndTheTextStaysInsideTheWindow()
    {
        var canvas = new PartsCanvas();
        var character = new byte[71];
        character[12] = 99;
        var combat = new byte[58];
        combat[2] = 5;
        // "5/99" is 32 pixels wide: a centre at 10 would put the text at -6, which is raised to 1; the font colour 0 is the caller's
        new SheetNumbers(SheetExecutable.Data()).PsionicPoints(canvas, character, combat, 10, 9, 0x77);
        Assert.Equal(["format 1,9 %C%C%C%s [0,119,254,17,20,18,5/99]"], canvas.Log);
    }

    [Fact]
    public void TheArmourClassHasAtLeastTwoCharacters()
    {
        var canvas = new PartsCanvas();
        var numbers = new SheetNumbers(SheetExecutable.Data());
        numbers.ArmourClass(canvas, 7, 3, 4);
        numbers.ArmourClass(canvas, -12, 3, 4);
        Assert.Equal(
            [
                "format 3,4 %C%C%C%s [0,255,254,17,20,18,AC:  7]",
                "format 3,4 %C%C%C%s [0,255,254,17,20,18,AC: -12]",
            ],
            canvas.Log);
    }

    [Fact]
    public void TheMarkersAreFourSquaresEachWithItsShadowAfterIt()
    {
        var canvas = new PartsCanvas();
        SheetMarkers.Draw(canvas, 10, 20, 30, 40, 1);
        Assert.Equal(
            [
                "fill 10,20,13,23 18",
                "fill 11,21,14,24 31",
                "fill 30,40,33,43 18",
                "fill 31,41,34,44 31",
            ],
            canvas.Log);
    }
}
