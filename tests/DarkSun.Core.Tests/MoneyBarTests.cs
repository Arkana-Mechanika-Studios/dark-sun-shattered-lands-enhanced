using DarkSun.Core.World.Inventory;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// The money bar of the inventory window (sub_76BD2) and the widths of the formatter it needs. Expectations are worked out from the matched C of sub_76BD2
/// and the disassembly of its two calls; no original case captured them.
/// </summary>
public sealed class MoneyBarTests
{
    private sealed class Resources(List<string> log, bool present = true) : IPieceBitmapResources
    {
        public IPieceBitmap? Read(int resourceId, bool firstFrameOnly)
        {
            log.Add($"read {resourceId:X} {firstFrameOnly}");
            return present ? new PartsBitmap($"bmp{resourceId:X}", 20, 10, log) : null;
        }

        public int ObjectBitmap(int objectId) => -1;
    }

    private static MoneyBar Bar(PartsWorld w, List<string> log, bool present = true) => new(w.World, new Resources(log, present));

    [Theory]
    [InlineData(0, "           0$")]
    [InlineData(5, "           5$")]
    [InlineData(999, "         999$")]
    [InlineData(1000, "        1,000$")]
    [InlineData(65535, "       65,535$")]
    [InlineData(999999, "      999,999$")]
    [InlineData(1000000, "    1,000,000$")]
    [InlineData(1234567, "    1,234,567$")]
    [InlineData(999999999, "  999,999,999$")]
    [InlineData(1000000000, "1,000,000,000$")]
    [InlineData(1000000001, "1,000,000,001$")]
    [InlineData(2147483647, "2,147,483,647$")]
    public void TheMoneyIsGroupedInThousandsAndPaddedByItsFormat(int money, string expected)
    {
        Assert.Equal(expected, Bar(new PartsWorld(), []).Text(money));
    }

    [Fact]
    public void AMoneyOfTwoToTheThirtyFirstOrMoreIsANegativeLongAndTakesTheLastFormat()
    {
        var bar = Bar(new PartsWorld(), []);
        Assert.Equal("          -5$", bar.Text(-5));
        Assert.Equal("        -234$", bar.Text(-1234));                          // the remainder truncates towards zero, so it keeps the sign
        Assert.Equal("        -648$", bar.Text(unchecked((int)0x80000000u)));    // -2147483648 % 1000
    }

    [Fact]
    public void DrawPutsTheBarAtFiftySevenByOneEightyThreeAndTheMoneyAtSixtyByOneEightyFive()
    {
        var w = new PartsWorld();
        w.World.Inventory.State.Currency = 1234567;
        var log = new List<string>();
        var canvas = new PartsCanvas { Log = log };
        Bar(w, log).Draw(canvas);
        Assert.Equal(["read 32C8 False", "draw bmp32C8 57,183 frame 0", "format 60,185 %C%C%C%s [0,255,254,47,20,18,    1,234,567$]"], log);
    }

    [Fact]
    public void ABarThatCannotBeReadIsNotDrawnButTheMoneyIs()
    {
        var w = new PartsWorld();
        var log = new List<string>();
        Bar(w, log, present: false).Draw(new PartsCanvas { Log = log });
        Assert.Equal(["read 32C8 False", "format 60,185 %C%C%C%s [0,255,254,47,20,18,           0$]"], log);
    }

    [Fact]
    public void TheFormatterPadsWithSpacesOrZerosToAWidth()
    {
        Assert.Equal("   12|007|-05|+07|  ab", PrintfFormatter.Format("%5d|%03d|%03d|%+03d|%4s", 12, 7, -5, 7, "ab"));
        Assert.Equal("100%", PrintfFormatter.Format("%d%%", 100));
        Assert.Equal("65535", PrintfFormatter.Format("%u", -1));
    }
}
