using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The load and save selector's rules over a fake save folder: the scan, the selection keys and the confirm and cancel flows.</summary>
public sealed class FrontSaveTests
{
    private sealed class Files(params (string Name, string? Caption)[] saves) : ISaveMenuFiles
    {
        public List<string> Written { get; } = [];
        public List<string> Read { get; } = [];
        public string PathPrefix => "C:\\";
        public IEnumerable<string> FindSlotFiles() => saves.Select(s => s.Name);
        public byte[]? ReadCaption(string path) =>
            saves.FirstOrDefault(s => path.EndsWith(s.Name, StringComparison.Ordinal)).Caption is { } c ? System.Text.Encoding.Latin1.GetBytes(c) : null;
        public bool Write(string path, string caption)
        {
            Written.Add(path + "|" + caption);
            return true;
        }
        bool ISaveMenuFiles.Read(string path)
        {
            Read.Add(path);
            return true;
        }

        public void WritePreferences(ReadOnlySpan<byte> frame) => Written.Add("PREF " + Convert.ToHexString(frame));
    }

    private sealed class Services : ISaveMenuServices
    {
        public List<string> Log { get; } = [];
        public void Message(SaveMenuMessage message) => Log.Add(message.ToString());
        public void Left(bool confirmed) => Log.Add(confirmed ? "left:confirmed" : "left:cancelled");
        public void Delay(int ticks) => Log.Add("delay" + ticks);
        public byte[]? Frame { get; set; }
        public byte[]? Preferences() => Frame;
    }

    private static GuiMessage Key(int key) => GuiMessage.KeyPressed(key);

    [Fact]
    public void TheScanFillsTheRecordsTheirNumbersNameAndSkipsWhatItCannotRead()
    {
        var menu = new SaveMenu(new Files(("SAVE01.SAV", "One"), ("SAVE03.SAV", "Three"), ("SAVE04.SAV", null), ("SAVE00.SAV", "Zero"), ("SAVE11.SAV", "Eleven"), ("SAVEXX.SAV", "X")));
        menu.OpenLoad();
        Assert.Equal("C:\\SAVE01.SAV", menu.Filename(0));
        Assert.Equal("Three", menu.Caption(2));
        Assert.Equal("", menu.Filename(3));
        Assert.Equal("", menu.Filename(1));
        Assert.Equal(0, menu.SelectedSlot);
    }

    [Fact]
    public void TheLoadSelectorsKeysSkipEmptySlotsAndWrap()
    {
        var menu = new SaveMenu(new Files(("SAVE02.SAV", "b"), ("SAVE05.SAV", "e")));
        menu.OpenLoad();
        menu.Callback(Key(0x5000));
        Assert.Equal(1, menu.SelectedSlot);
        menu.Callback(Key(0x5000));
        Assert.Equal(4, menu.SelectedSlot);
        // nothing below slot 5: the walk wraps to the first slot, which has no file: nothing is selected, the slot stays 0
        menu.Callback(Key(0x5000));
        Assert.Equal(0, menu.SelectedSlot);
        menu.Callback(Key(0x4800));
        Assert.True(menu.SelectedSlot is 1 or 4);
    }

    [Fact]
    public void TheSaveSelectorsKeysWalkEverySlotAndWrap()
    {
        var menu = new SaveMenu(new Files());
        menu.OpenSave();
        for (var i = 1; i <= 9; i++)
        {
            menu.Callback(Key(0x5000));
            Assert.Equal(i, menu.SelectedSlot);
        }
        menu.Callback(Key(0x5000));
        Assert.Equal(0, menu.SelectedSlot);
        menu.Callback(Key(0x4800));
        Assert.Equal(9, menu.SelectedSlot);
    }

    [Fact]
    public void ConfirmSavesWithTheFieldsCaptionAndEscapeCancels()
    {
        var files = new Files();
        var services = new Services();
        var screen = new NullSaveMenuScreen();
        var menu = new SaveMenu(files, screen, services);
        menu.OpenSave();
        menu.Callback(GuiMessage.ControlPressed(2062));
        screen.SetEditText("Before the arena");
        Assert.Equal(0, menu.Callback(Key(0x1C0D)));
        Assert.Equal(["C:\\SAVE04.SAV|Before the arena"], files.Written);
        Assert.Equal(["Saving", "Saved", "left:confirmed"], services.Log);
        Assert.False(menu.IsOpen);
        services.Log.Clear();
        menu.OpenLoad();
        Assert.Equal(0, menu.Callback(Key(0x011B)));
        Assert.Equal(["delay15", "left:cancelled"], services.Log);
        Assert.Equal(-1, menu.Callback(GuiMessage.Of(1)));
    }

    // orig: sub_7CF7B: after a save that worked, the 11-byte preferences record (PREF/100) is written into CHARSAVE.GFF; after one that failed it is not
    [Fact]
    public void ASavedGameWritesThePreferencesRecordAfterTheGame()
    {
        var files = new Files();
        var services = new Services { Frame = [1, 0, 0x64, 0x3F, 0x64, 0, 0, 0, 0, 1, 0] };
        var menu = new SaveMenu(files, new NullSaveMenuScreen(), services);
        menu.Save(3);
        Assert.Equal(["C:\\SAVE04.SAV|","PREF 0100643F64000000000100"], files.Written);
    }
}
