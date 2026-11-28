namespace DarkSun.Presentation.Tests;

/// <summary>
/// The formatted text (sub_1F92C exe 0x14D2C) and its control handlers (sub_1F9CC exe 0x14DCC, sub_1F9DB exe 0x14DDB, sub_1F9F8 exe 0x14DF8, sub_1FA07 exe 0x14E07,
/// sub_1FA16 exe 0x14E16, sub_1FA27 exe 0x14E27, sub_1FA4E exe 0x14E4E, sub_1FA6E exe 0x14E6E, sub_1FA8E exe 0x14E8E, sub_1FAC2 exe 0x14EC2), worked out by hand from the
/// symbolic assembly; the original has no captured case for them.
/// </summary>
public sealed class TextFormatTests
{
    private static string Drawn(TextRig rig, string format, params object[] arguments)
    {
        rig.Engine.FormatText(0, TextRig.Bytes(format), new FormatArguments(arguments));
        return rig.Sink.Text;
    }

    [Fact]
    public void OrdinaryCharactersGoToTheGlyphSinkAndAPercentPairIsOnePercentSign()
    {
        var rig = new TextRig();
        Assert.Equal("Hi 50% ok", Drawn(rig, "Hi 50%% ok"));
    }

    [Fact]
    public void TheFormatEndsAtAZeroByteOrAtTheEndOfTheSpanAndATrailingPercentEndsIt()
    {
        var rig = new TextRig();
        rig.Engine.FormatText(0, [(byte)'a', 0, (byte)'b']);
        rig.Engine.FormatText(0, TextRig.Bytes("c%"));
        rig.Engine.FormatText(0, [(byte)'d', (byte)'%', 0, (byte)'e']);
        Assert.Equal("acd", rig.Sink.Text);
    }

    [Fact]
    public void AnUnknownControlLetterIsDroppedWithItsPercentSign()
    {
        var rig = new TextRig();
        Assert.Equal("ab", Drawn(rig, "a%qb"));
    }

    [Fact]
    public void ASignedWordPrintsWithAMinusSignAndAnUnsignedWordDoesNot()
    {
        var rig = new TextRig();
        Assert.Equal("-42,65535,-1", Drawn(rig, "%d,%u,%d", (short)-42, (ushort)65535, (short)-1));
    }

    [Fact]
    public void ALongPrintsAsSignedOrUnsigned()
    {
        var rig = new TextRig();
        Assert.Equal("-100000 4000000000 -1 4294967295", Drawn(rig, "%D %U %D %U", -100000, 4000000000u, -1, uint.MaxValue));
    }

    [Fact]
    public void ACharacterWordReachesTheSinkWholeAndATextPrintsUpToItsZero()
    {
        var rig = new TextRig();
        var seen = new List<ushort>();
        rig.Engine.Glyphs = new Recorder(seen);
        rig.Engine.FormatText(0, TextRig.Bytes("%c%s"), new FormatArguments((ushort)0x141, new byte[] { (byte)'x', (byte)'y', 0, (byte)'z' }));
        Assert.Equal(new ushort[] { 0x141, 'x', 'y' }, seen);
        rig.Engine.Glyphs = rig.Sink;
        Assert.Equal("go", Drawn(rig, "%s", "go"));
    }

    [Fact]
    public void TheCursorControlsSetTheContextsXAndY()
    {
        var rig = new TextRig();
        Drawn(rig, "%H%V.", (ushort)77, (ushort)88);
        Assert.Equal((77, 88), (rig.Sink.Drawn[0].X, rig.Sink.Drawn[0].Y));                // the full stop is drawn where the controls put the cursor
        Assert.Equal((82, 88), ((int)rig.Context.X, (int)rig.Context.Y));                  // and the cursor moved on by its width
    }

    [Fact]
    public void TheColourControlTakesTheSourceFirstAndRemapsTheFontOfTheContext()
    {
        var rig = new TextRig();
        Drawn(rig, "%C", (ushort)9, (ushort)200);
        Assert.Equal((byte)200, rig.Context.Font!.ColorMap[9]);
        Assert.Equal(1, rig.Context.Font.RemapCount);
        Drawn(rig, "%C", (ushort)9, (ushort)9);                                        // back to the identity
        Assert.Equal(0, rig.Context.Font.RemapCount);
        Assert.Equal(0, rig.Font.RemapCount);                                          // the font of the rig was not touched
    }

    [Fact]
    public void TheWrappedTextControlDrawsTheSourceFromTheFirstLine()
    {
        var rig = new TextRig();
        rig.Context.Source = new TextPointer(TextRig.Bytes("ab cd\0"), 0);
        Assert.Equal("ab cd", Drawn(rig, "%P"));
    }

    [Fact]
    public void AControlThatReadsTheWrongArgumentIsRefused()
    {
        var rig = new TextRig();
        Assert.Throws<InvalidOperationException>(() => Drawn(rig, "%D", (short)1));
        Assert.Throws<InvalidOperationException>(() => Drawn(rig, "%d"));
        Assert.Throws<InvalidOperationException>(() => Drawn(rig, "%s", (short)1));
    }

    [Fact]
    public void ModeOneWritesIntoTheContextsSourceBufferWithAZeroAfterEveryCharacter()
    {
        var rig = new TextRig();
        var buffer = Enumerable.Repeat((byte)0xAA, 16).ToArray();
        rig.Context.Source = new TextPointer(buffer, 2);
        rig.Engine.FormatText(1, TextRig.Bytes("n=%d!"), new FormatArguments((short)-7));
        Assert.Equal(new byte[] { 0xAA, 0xAA, (byte)'n', (byte)'=', (byte)'-', (byte)'7', (byte)'!', 0, 0xAA }, buffer[..9]);
        Assert.Equal(7, rig.Context.Output.Offset);
        Assert.Empty(rig.Sink.Drawn);
    }

    [Fact]
    public void ModeTwoContinuesWhereTheLastWriteStoppedAndModeOneStartsAgain()
    {
        var rig = new TextRig();
        var buffer = new byte[16];
        rig.Context.Source = new TextPointer(buffer, 0);
        rig.Engine.FormatText(1, TextRig.Bytes("ab"));
        rig.Engine.FormatText(2, TextRig.Bytes("cd"));
        Assert.Equal("abcd", System.Text.Encoding.Latin1.GetString(buffer, 0, 4));
        Assert.Equal(0, buffer[4]);
        rig.Engine.FormatText(1, TextRig.Bytes("z"));
        Assert.Equal(new byte[] { (byte)'z', 0, (byte)'c', (byte)'d' }, buffer[..4]);  // from the start again, and the zero written after the character
    }

    [Fact]
    public void TheLowByteOfACharacterWordIsWrittenToTheBuffer()
    {
        var rig = new TextRig();
        var buffer = new byte[4];
        rig.Context.Source = new TextPointer(buffer, 0);
        rig.Engine.FormatText(1, TextRig.Bytes("%c"), new FormatArguments((ushort)0x1F41));
        Assert.Equal((byte)0x41, buffer[0]);
    }

    [Fact]
    public void ABufferTooShortIsRefused()
    {
        var rig = new TextRig();
        rig.Context.Source = new TextPointer(new byte[2], 0);
        Assert.Throws<InvalidOperationException>(() => rig.Engine.FormatText(1, TextRig.Bytes("abc")));
        rig.Context.Source = default;
        Assert.Throws<InvalidOperationException>(() => rig.Engine.FormatText(1, TextRig.Bytes("a")));
    }

    [Fact]
    public void AModeThatDrawsWithoutASinkIsRefused()
    {
        var rig = new TextRig();
        rig.Engine.Glyphs = null;
        Assert.Throws<InvalidOperationException>(() => rig.Engine.FormatText(0, TextRig.Bytes("a")));
    }

    private sealed class Recorder(List<ushort> seen) : IGlyphSink
    {
        public void Draw(ushort character) => seen.Add(character);
    }
}
