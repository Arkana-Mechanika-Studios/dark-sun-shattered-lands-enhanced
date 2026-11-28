using DarkSun.Core.Text;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The item details window's content (sub_92BE9, sub_93298 and sub_936B6 matched C; sub_93498 assembly) and the item description window (sub_936D6) over
/// <see cref="PartsWorld"/>, a window that logs what is drawn and a host that gives pictures and texts.
/// </summary>
public sealed class ItemDetailsPanelTests
{
    private sealed class Details(List<string> log, PartsCanvas canvas) : IItemDetailsHost
    {
        public Dictionary<int, (int Width, int Height)> Pictures { get; } = [];

        public string? Text { get; set; } = "A FINE ITEM";

        public IPieceBitmap? ItemPicture(int item) => Pictures.TryGetValue(item, out var size) ? new PartsBitmap($"item{item}", size.Width, size.Height, log) : null;

        public IPieceBitmap? Icon(int id) => new PartsBitmap($"icon{id:X}", 20, 20, log);

        public string? Description(int id)
        {
            log.Add($"nips {id:X}");
            return Text;
        }

        public void SetMode(int mode) => log.Add($"host mode {mode}");

        public IWindowCanvas OpenDescriptionWindow(int x, int y)
        {
            log.Add($"open {x},{y}");
            return canvas;
        }

        public void SetControlCallback(IWindowCanvas window, int control, int mask) => log.Add($"callback {control:X} {mask:X}");
    }

    private sealed class Tables(List<string> log) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index) => new PartsBitmap($"table{index}", 10, 10, log);
    }

    private static (PartsWorld World, PartsCanvas Canvas, Details Host, ItemDetailsPanel Panel) Panel()
    {
        var w = new PartsWorld();
        var log = new List<string>();
        var canvas = new PartsCanvas { Log = log };
        var host = new Details(log, canvas);
        // item 3: a wooden "Club" of template 4, one of it
        w.Describe(3, 120, 4, 14);
        PartsWorld.Word(w.Items, 3 * 21 + 18, 2);
        w.NameEntry(2, "Club");
        w.Name(0, "Ayla");
        w.Name(1, "Bram");
        return (w, canvas, host, new ItemDetailsPanel(w.World, host) { Pieces = new PieceBitmaps(new Tables(log)) });
    }

    [Fact]
    public void APlainItemShowsItsMaterialAndItsName()
    {

        var (_, canvas, _, panel) = Panel();
        Assert.Equal(1, panel.DrawPanel(canvas, 3));
        Assert.Equal(["mode 6", "text 13,12 129/150 'Wooden'", "text 13,19 129/150 'Club'", "refresh", "mode 4"], canvas.Log);
    }

    [Fact]
    public void AnItemNumberOf0x270FOrMoreDrawsNothing()
    {
        var (_, canvas, _, panel) = Panel();
        Assert.Equal(0, panel.DrawPanel(canvas, 0x270F));
        Assert.Empty(canvas.Log);
    }

    [Fact]
    public void ACountedItemHasItsCountInFrontAndAnEnchantedOneItsBonusAfterTheName()
    {

        var (w, canvas, _, panel) = Panel();
        w.Template(4)[15] = 2;
        PartsWorld.Word(w.Items, 3 * 21 + 2, 3);
        w.Items[3 * 21 + 20] = 2;
        panel.DrawPanel(canvas, 3);
        // the count "3 " is 16 pixels wide: the material row starts after it on the same row; the name row is back at x 13 on the next
        Assert.Equal(["mode 6", "text 13,12 129/150 '3 '", "text 29,12 129/150 'Wooden'", "text 13,19 129/150 'Club+2'", "refresh", "mode 4"], canvas.Log);
    }

    [Fact]
    public void TheTwoHandedRowsAndTheMaterialRowFollowTheClassBytes()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, canvas, _, panel) = Panel();
        w.Template(4)[0] = 1;                                                        // a weapon class bit (0x13)
        w.Template(4)[15] = 0x40;
        panel.DrawPanel(canvas, 3);
        Assert.Equal("text 13,12 129/150 '2 handed Wooden'", canvas.Log[1]);
        canvas.Log.Clear();
        w.Template(4)[8] = 0x40;                                                     // no material
        panel.DrawPanel(canvas, 3);
        Assert.Equal("text 13,12 129/150 '2 handed'", canvas.Log[1]);
        canvas.Log.Clear();
        w.Template(4)[15] = 0;
        panel.DrawPanel(canvas, 3);
        Assert.DoesNotContain("2 handed", string.Join("|", canvas.Log));
        Assert.DoesNotContain("Wooden", string.Join("|", canvas.Log));
    }

    [Fact]
    public void AWeaponsNameAndDamageAreDrawnByTheItemRows()
    {

        var (w, canvas, _, panel) = Panel();
        w.Template(4)[0] = 1;                                                        // a weapon class bit
        w.Template(4)[10] = 1;
        w.Template(4)[12] = 6;
        w.Template(4)[13] = 1;
        panel.DrawPanel(canvas, 3);
        // the material row, then the rows of sub_7B55F (the name, the template's damage with the size modifier -2 of class 0), and the HEAVY test needs weight
        Assert.Equal(["mode 6", "text 13,12 129/150 'Wooden'", "text 13,19 129/150 'Club'", "text 13,26 129/150 '1D6-2'", "refresh", "mode 4"], canvas.Log);
    }

    [Fact]
    public void ThePriceIsTheValueTimesTheCountForACountedItemAndNotShownForOne()
    {
        var (w, canvas, _, panel) = Panel();
        PartsWorld.Word(w.Items, 3 * 21 + 6, 50);
        panel.DrawPanel(canvas, 3);
        Assert.Contains("text 13,26 129/150 '50$'", canvas.Log);
        canvas.Log.Clear();
        w.Template(4)[15] = 2;
        PartsWorld.Word(w.Items, 3 * 21 + 2, 3);
        panel.DrawPanel(canvas, 3);
        Assert.Contains("150$", string.Join("|", canvas.Log));
        canvas.Log.Clear();
        PartsWorld.Word(w.Items, 3 * 21 + 6, 1);
        PartsWorld.Word(w.Items, 3 * 21 + 2, 0);
        panel.DrawPanel(canvas, 3);
        Assert.DoesNotContain("$", string.Join("|", canvas.Log));
        canvas.Log.Clear();
        PartsWorld.Word(w.Items, 3 * 21 + 6, 0x270F);
        panel.DrawPanel(canvas, 3);
        Assert.DoesNotContain("$", string.Join("|", canvas.Log));
    }

    [Fact]
    public void ABulkyItemIsMarkedHeavyAndAnArmouredOneShowsItsBonus()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, canvas, _, panel) = Panel();
        w.Template(4)[0] = 1;                                                        // class bit 1 without 0x12: no damage rows
        PartsWorld.Word(w.Templates, 4 * 20 + 4, 31);
        panel.DrawPanel(canvas, 3);
        Assert.Contains("text 13,19 129/150 'HEAVY'", canvas.Log);
        canvas.Log.Clear();
        PartsWorld.Word(w.Templates, 4 * 20 + 4, 30);
        panel.DrawPanel(canvas, 3);
        Assert.DoesNotContain("HEAVY", string.Join("|", canvas.Log));
        canvas.Log.Clear();
        w.Template(4)[0] = 0;
        w.Template(4)[15] = 0x80;
        w.Template(4)[18] = 3;
        w.Items[3 * 21 + 20] = 1;
        panel.DrawPanel(canvas, 3);
        Assert.Contains("AC BONUS:4", string.Join("|", canvas.Log));
    }

    [Fact]
    public void ALargePictureIsDrawnAtTheCornerAndMovesTheRowsBelowIt()
    {

        var (_, canvas, host, panel) = Panel();
        host.Pictures[3] = (40, 30);
        panel.DrawPanel(canvas, 3);
        Assert.Equal(["mode 6", "draw item3 113,62 frame 0", "text 13,42 129/150 'Wooden'", "text 13,49 129/150 'Club'", "refresh", "mode 4"], canvas.Log);
    }

    [Fact]
    public void ASmallPictureIsCentredOnAFrameAndTheRowsStartBelowIt()
    {

        var (w, canvas, host, panel) = Panel();
        host.Pictures[3] = (10, 10);
        PartsWorld.Word(w.Items, 3 * 21 + 6, 50);
        panel.DrawPanel(canvas, 3);
        Assert.Equal(
            [
                "mode 6",
                "draw icon3B00 112,61 frame 3",
                "draw item3 116,65 frame 0",
                "text 13,28 129/150 'Wooden'",
                "text 13,35 129/150 'Club'",
                "text 33,12 129/150 '50$'",
                "refresh",
                "mode 4",
            ],
            canvas.Log);
    }

    [Fact]
    public void AnOversizedPictureOfABigItemIsDropped()
    {
        var (w, canvas, host, panel) = Panel();
        w.Template(4)[8] = 0x10;                                                     // too big to carry: its picture must fit 85 by 43
        host.Pictures[3] = (86, 20);
        panel.DrawPanel(canvas, 3);
        Assert.DoesNotContain("draw", string.Join("|", canvas.Log));
        Assert.StartsWith("text 13,12", canvas.Log[1], StringComparison.Ordinal);
        canvas.Log.Clear();
        host.Pictures[3] = (85, 44);
        panel.DrawPanel(canvas, 3);
        Assert.DoesNotContain("draw", string.Join("|", canvas.Log));
        canvas.Log.Clear();
        host.Pictures[3] = (85, 43);
        panel.DrawPanel(canvas, 3);
        Assert.Contains("draw item3 113,62 frame 0", canvas.Log);
        canvas.Log.Clear();
        w.Template(4)[8] = 0;                                                        // an ordinary item keeps any picture
        host.Pictures[3] = (200, 100);
        panel.DrawPanel(canvas, 3);
        Assert.Contains("draw item3 113,62 frame 0", canvas.Log);
    }

    private static void MembersWhoCanUse(PartsWorld w, params int[] members)
    {
        w.Template(4)[16] = 0x0F;
        foreach (var member in members)
        {
            PartsWorld.Word(w.Characters, member * 71 + 18, 1);
        }
    }

    [Fact]
    public void TheUsersAreTheMembersTheEquipmentFilterAccepts()
    {

        var (w, canvas, _, panel) = Panel();
        MembersWhoCanUse(w, 0, 1);
        Assert.Equal(2, panel.DrawUsers(canvas, 3));
        Assert.Equal([("text 13,11 129/150 '" + OriginalText.Get(OriginalMessage.UseableBy) + "'"), "text 13,19 129/150 'Ayla'", "text 13,27 129/150 'Bram'"], canvas.Log);
    }

    [Fact]
    public void WhenNoOneCanUseItTheListSaysSo()
    {

        var (w, canvas, _, panel) = Panel();
        PartsWorld.Word(w.Characters, 1 * 71 + 16, 0);
        MembersWhoCanUse(w, 1);
        Assert.Equal(0, panel.DrawUsers(canvas, 3));
        Assert.Equal([("text 13,11 129/150 '" + OriginalText.Get(OriginalMessage.UseableBy) + "'"), "text 13,19 129/150 'NO ONE'"], canvas.Log);
    }

    [Fact]
    public void TheUseButtonIsDimmedWhenTheListIsDrawn()
    {
        var (w, canvas, _, panel) = Panel();
        canvas.Controls = new DarkSun.Core.Frontend.GuiControls([new("BUTN", 0x3BC9, 0, 0, 10, 10, 0, 0)]);
        panel.DrawUsers(canvas, 3);
        Assert.Equal(2, canvas.Controls.Button(0x3BC9)!.Status & 2);
        Assert.Equal(0x4000, canvas.Controls.Button(0x3BC9)!.Flags & 0x4000);
        Assert.NotNull(w);
    }

    [Fact]
    public void RedrawWithNoWindowDoesNothing()
    {
        var (_, _, _, panel) = Panel();
        Assert.Equal(0, panel.Redraw(null));
    }

    [Fact]
    public void RedrawWithTheToggleSetDrawsThePanelAndTheIconOfAScriptedItem()
    {
        var (w, canvas, _, panel) = Panel();
        w.Items[3 * 21 + 15] = 1;                                                    // a special byte: a scripted item
        w.Items[3 * 21 + 2] = 5;                                                     // its counter
        w.World.Inventory.State.DetailsItem = 3;
        Assert.Equal(0, panel.Redraw(canvas));
        Assert.Equal("draw icon520C 176,62 frame 0", canvas.Log[^2]);                // the counter 5: 4 + 0x5208
        Assert.Equal("mode 4", canvas.Log[^1]);
        Assert.Equal("mode 6", canvas.Log[0]);
    }

    [Theory]
    [InlineData(1, 0x5208)]
    [InlineData(138, 0x5208 + 137)]
    [InlineData(139, 0xBB8)]
    [InlineData(172, 0xBB8 + 33)]
    [InlineData(173, 0x2B5F)]
    [InlineData(248, 0x2B5F)]
    [InlineData(249, 0xC1C)]
    [InlineData(255, 0xC1C + 6)]
    [InlineData(0, 0x2B5F)]
    public void TheCounterPicksTheIconOfAScriptedItem(int counter, int icon)
    {
        var (w, canvas, _, panel) = Panel();
        w.Items[3 * 21 + 15] = 1;
        w.Items[3 * 21 + 2] = (byte)counter;
        w.World.Inventory.State.DetailsItem = 3;
        panel.Redraw(canvas);
        Assert.Equal($"draw icon{icon:X} 176,62 frame 0", canvas.Log[^2]);
    }

    [Fact]
    public void ATemplateWithTheQuantityFlagTakesItsCounterFromTheCooldownByte()
    {
        var (w, canvas, _, panel) = Panel();
        w.Template(4)[15] = 2;
        w.Items[3 * 21 + 15] = 1;
        w.Items[3 * 21 + 2] = 5;
        w.Items[3 * 21 + 14] = 1;
        w.World.Inventory.State.DetailsItem = 3;
        panel.Redraw(canvas);
        Assert.Equal("draw icon5208 176,62 frame 0", canvas.Log[^2]);
    }

    [Fact]
    public void AnUnscriptedItemWhoseIdIsInTheRangeGetsTheDefaultIconAndOthersNone()
    {
        var (w, canvas, _, panel) = Panel();
        w.World.Inventory.State.DetailsItem = 3;
        PartsWorld.Word(w.Items, 3 * 21, -0x7600);                                   // stored negated
        panel.Redraw(canvas);
        Assert.Equal("draw icon2B5F 176,62 frame 0", canvas.Log[^2]);
        canvas.Log.Clear();
        PartsWorld.Word(w.Items, 3 * 21, 0x7918);
        panel.Redraw(canvas);
        Assert.DoesNotContain("draw", string.Join("|", canvas.Log));
        canvas.Log.Clear();
        PartsWorld.Word(w.Items, 3 * 21, 0x754C);
        panel.Redraw(canvas);
        Assert.DoesNotContain("draw", string.Join("|", canvas.Log));
    }

    [Fact]
    public void RedrawWithTheToggleClearDrawsTheUsersOrSetsTheToggleForAnItemThatCannotBeUsed()
    {
        var (w, canvas, _, panel) = Panel();
        MembersWhoCanUse(w, 0);
        var state = w.World.Inventory.State;
        state.DetailsItem = 3;
        state.DetailsToggle = 0;
        panel.Redraw(canvas);
        Assert.Contains("text 13,19 129/150 'Ayla'", canvas.Log);
        Assert.Equal(0, state.DetailsToggle);
        canvas.Log.Clear();
        w.Template(4)[8] = 0x20;                                                     // too big to carry
        panel.Redraw(canvas);
        Assert.Equal(1, state.DetailsToggle);
        Assert.Equal(["mode 4"], canvas.Log);
        state.DetailsToggle = 0;
        w.Template(4)[8] = 0;
        PartsWorld.Word(w.Items, 3 * 21 + 10, 0x270F);
        panel.Redraw(canvas);
        Assert.Equal(1, state.DetailsToggle);
    }

    [Fact]
    public void TheWindowDecorationIsTablePicture11AtTheWindowOrigin()
    {
        var (_, canvas, _, panel) = Panel();
        Assert.Equal(0, panel.DrawBackground(canvas));
        Assert.Equal(["draw table11 100,50 frame 0"], canvas.Log);
        Assert.Throws<InvalidOperationException>(() => new ItemDetailsPanel(new PartsWorld().World, new Details([], canvas)).DrawBackground(canvas));
    }

    private static (PartsWorld World, PartsCanvas Canvas, Details Host, ItemDescription Description) Description()
    {
        var (w, canvas, host, _) = Panel();
        return (w, canvas, host, new ItemDescription(w.World, host));
    }

    [Theory]
    [InlineData(1, 0x5208, 1)]
    [InlineData(138, 0x5208 + 137, 138)]
    [InlineData(139, 0xBB8, 139)]
    [InlineData(172, 0xBB8 + 33, 172)]
    [InlineData(173, 0x2B5F, 173)]
    [InlineData(196, 0x2B5F, 196)]
    [InlineData(197, 0xBE4, 1000)]
    [InlineData(248, 0xBE4 + 51, 1000)]
    [InlineData(249, 0xC1C, 249)]
    [InlineData(0, 0x2B5F, 0)]
    public void TheCounterPicksTheIconAndTheTextOfADescription(int counter, int icon, int text)
    {
        Assert.Equal((icon, text), ItemDescription.Pick(counter));
    }

    [Fact]
    public void TheDescriptionWindowOpensDrawsItsPictureAndFillsTheTextBox()
    {
        var (w, canvas, host, description) = Description();
        description.Show(1);
        Assert.Equal(
            [
                "host mode 6",
                "open 86,56",
                "draw icon5208 109,58 frame 0",
                "nips 1",
                "textbox 3C28 '     A FINE ITEM'",
                "callback 3B60 60",
                "refresh",
                "mode 4",
            ],
            canvas.Log);
        Assert.Equal(["prompt 1771 1"], w.Host.Log);
        Assert.Same(canvas, description.Window);
        Assert.NotNull(host);
    }

    [Fact]
    public void ACounterOfTheFarRangeReadsTextNumber1000AndAMissingTextSaysUnknown()
    {
        var (_, canvas, host, description) = Description();
        host.Text = null;
        description.Show(200);
        Assert.Contains("nips 3E8", canvas.Log);
        Assert.Contains("textbox 3C28 '     UNKNOWN'", canvas.Log);
    }

    [Fact]
    public void ALongTextIsCutToTheBufferOf200BytesAfterTheFiveSpaces()
    {
        var (_, canvas, host, description) = Description();
        host.Text = new string('x', 300);
        description.Show(1);
        Assert.Contains($"textbox 3C28 '     {new string('x', 194)}'", canvas.Log);
    }
}
