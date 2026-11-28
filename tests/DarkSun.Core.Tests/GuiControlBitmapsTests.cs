using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The widget initialiser (src/DarkSun.Core/Frontend/GuiControls.Bitmaps.cs): sub_38591 from its matched C.</summary>
public sealed class GuiControlBitmapsTests
{
    private sealed class Resources : IGuiResources
    {
        public HashSet<uint> Missing { get; } = [];

        public int GateAnswer { get; set; }

        public List<string> Calls { get; } = [];

        public object? LoadBitmap(string tag, uint id)
        {
            Calls.Add($"load {tag}#{id}");
            return Missing.Contains(id) ? null : $"bmp{id}";
        }

        public GuiMenu? LoadMenu(uint id) => null;

        public int Prepare(object bitmap)
        {
            Calls.Add($"prepare {bitmap}");
            return GateAnswer;
        }
    }

    private static (GuiControls Window, GuiControlRecord Control) Window(uint first, uint second)
    {
        var control = new GuiControlRecord("APFM", 7, 1, 2, 30, 20, BitmapId: first, SecondBitmapId: second);
        return (new GuiControls([control]), control);
    }

    [Fact]
    public void BothPicturesAreLoadedAsBmpResourcesAndGivenTheGate()
    {
        var (window, control) = Window(40, 41);
        var resources = new Resources();
        Assert.Equal(0, window.InitializeBitmaps(control, resources, new GuiErrorState()));
        Assert.Equal(["load BMP #40", "prepare bmp40", "load BMP #41", "prepare bmp41"], resources.Calls);
        Assert.Equal("bmp40", window.All[0].Bitmap);
        Assert.Equal("bmp41", window.All[0].SecondBitmap);
    }

    [Fact]
    public void AControlWithoutPictureIdsLoadsNothing()
    {
        var (window, control) = Window(0, 0);
        var resources = new Resources();
        Assert.Equal(0, window.InitializeBitmaps(control, resources, new GuiErrorState()));
        Assert.Empty(resources.Calls);
        Assert.Null(window.All[0].Bitmap);
    }

    [Fact]
    public void OnlyTheSecondPictureIsLoadedWhenOnlyItsIdIsSet()
    {
        var (window, control) = Window(0, 41);
        Assert.Equal(0, window.InitializeBitmaps(control, new Resources(), new GuiErrorState()));
        Assert.Null(window.All[0].Bitmap);
        Assert.Equal("bmp41", window.All[0].SecondBitmap);
    }

    [Fact]
    public void AFirstPictureThatDoesNotLoadIsReportedAndTheSecondIsNotTried()
    {
        var (window, control) = Window(40, 41);
        var resources = new Resources();
        resources.Missing.Add(40);
        var errors = new GuiErrorState { Code = 4 };
        Assert.Equal(-1, window.InitializeBitmaps(control, resources, errors));
        Assert.Equal("BMP 40", errors.Message);
        Assert.Equal(4, errors.Code);
        Assert.Equal(["load BMP #40"], resources.Calls);
        Assert.Null(window.All[0].Bitmap);
    }

    [Fact]
    public void ASecondPictureThatDoesNotLoadLeavesTheFirstLoaded()
    {
        var (window, control) = Window(40, 0x10029);
        var resources = new Resources();
        resources.Missing.Add(0x10029);
        var errors = new GuiErrorState();
        Assert.Equal(-1, window.InitializeBitmaps(control, resources, errors));
        Assert.Equal("BMP 41", errors.Message);                  // %u prints the low 16 bits of the dword
        Assert.Equal("bmp40", window.All[0].Bitmap);
        Assert.Null(window.All[0].SecondBitmap);
    }

    [Fact]
    public void AGateThatRefusesAPictureFailsTheInitialiserAndKeepsThePicture()
    {
        var (window, control) = Window(40, 41);
        var resources = new Resources { GateAnswer = -1 };
        Assert.Equal(-1, window.InitializeBitmaps(control, resources, new GuiErrorState()));
        Assert.Equal(["load BMP #40", "prepare bmp40"], resources.Calls);
        Assert.Equal("bmp40", window.All[0].Bitmap);
    }

    [Fact]
    public void ARecordOfAnotherWindowIsRefused()
    {
        var (window, _) = Window(40, 41);
        var stranger = new GuiControlRecord("APFM", 7, 1, 2, 30, 20, BitmapId: 40);
        Assert.Throws<ArgumentException>(() => window.InitializeBitmaps(stranger, new Resources(), new GuiErrorState()));
    }
}
