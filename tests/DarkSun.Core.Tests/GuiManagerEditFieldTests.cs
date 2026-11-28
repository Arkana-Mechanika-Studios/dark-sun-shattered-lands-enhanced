using System.Text;
using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The text boxes reached by id (src/DarkSun.Core/Frontend/GuiManager.EditFields.cs): sub_3D874, sub_3D896 and sub_3D914 from their matched C.</summary>
public sealed class GuiManagerEditFieldTests
{
    private const int BoxId = 1;

    // a window (10, 20) with a text box of the id 1 whose text is laid out in lines of 9 pixels; the box is selectable
    private static (ManagerRig Rig, GuiEbox Box, GuiOpenWindow Window) Make(string text = "ab\rcd")
    {
        var rig = new ManagerRig();
        var (box, window) = GuiEboxDrawTests.Make(text);
        box.Flags = GuiEbox.SelectableFlag;
        window.Entries.Add(new GuiWindowEntry("EBOX", BoxId) { Resource = box });
        return (rig, box, window);
    }

    private static string Read(GuiManager manager, GuiOpenWindow window, int length)
    {
        var buffer = new byte[length + 1];
        Assert.Equal(0, manager.GetEditText(window, BoxId, buffer, length));
        return Encoding.ASCII.GetString(buffer, 0, Array.IndexOf(buffer, (byte)0) is var end and >= 0 ? end : length);
    }

    [Fact]
    public void FocusingABoxActivatesItAndAnswersZero()
    {
        var (rig, box, window) = Make();
        Assert.Equal(0, rig.Manager.FocusEdit(window, BoxId));
        Assert.Equal(1, rig.Highlight.Mode);
        Assert.Same(box, rig.Highlight.Box);
        Assert.Same(window, rig.Highlight.Target);
        Assert.NotEqual(0, box.Flags & GuiEbox.ActiveFlag);
        Assert.Contains(rig.Log, c => c.StartsWith("line ", StringComparison.Ordinal));          // the caret is drawn
    }

    [Fact]
    public void FocusingAMissingBoxLeavesTheLookupErrorAndAnswersZero()
    {
        var (rig, _, window) = Make();
        Assert.Equal(0, rig.Manager.FocusEdit(window, 7));
        Assert.Equal((GuiErrorState.MissingControlCode, "EBOX 7"), (rig.Errors.Code, rig.Errors.Message));
        Assert.Equal(0, rig.Highlight.Mode);
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void SettingTheTextReplacesItPutsTheCaretAtTheStartAndDrawsTheBox()
    {
        var (rig, box, window) = Make();
        Assert.Equal(0, rig.Manager.SetEditText(window, BoxId, "xyz"u8));
        Assert.Equal("xyz", Read(rig.Manager, window, 9));
        Assert.Equal(0, box.CaretPosition);
        Assert.Contains("text 2,3 ink 253=105 \"xyz\"", rig.Log);
    }

    [Fact]
    public void SettingTheTextTakesTheHighlightOffTheBoxFirst()
    {
        var (rig, box, window) = Make();
        (rig.Highlight.Mode, rig.Highlight.Box, rig.Highlight.Target) = (1, box, window);
        rig.Highlight.SavedPixels = 6;
        rig.Highlight.ScreenArea = 7;
        Assert.Equal(0, rig.Manager.SetEditText(window, BoxId, "xyz"u8));
        Assert.Equal(["cursor-erase", "copy 6>7", "cursor-draw", "delete 7", "delete 6"], rig.Log[..5]);
        // the highlight is still the box's, so the caret is drawn again at the start of the new text
        Assert.Contains(rig.Log, c => c.StartsWith("line ", StringComparison.Ordinal));
        Assert.Contains("text 2,3 ink 253=105 \"xyz\"", rig.Log);
    }

    [Fact]
    public void ATextEndsAtTheFirstZeroByte()
    {
        var (rig, _, window) = Make();
        Assert.Equal(0, rig.Manager.SetEditText(window, BoxId, "ab\0cd"u8));
        Assert.Equal("ab", Read(rig.Manager, window, 9));
    }

    [Fact]
    public void SettingTheTextOfAMissingBoxAnswersMinusOneAndTouchesNothing()
    {
        var (rig, box, window) = Make();
        Assert.Equal(-1, rig.Manager.SetEditText(window, 9, "xyz"u8));
        Assert.Equal((GuiErrorState.MissingControlCode, "EBOX 9"), (rig.Errors.Code, rig.Errors.Message));
        Assert.Equal("ab\rcd", Read(rig.Manager, window, 9));
        Assert.Empty(rig.Log);
        Assert.NotNull(box);
    }

    [Fact]
    public void ABoxWithoutALoadedBoxAnswersMinusOneWithoutAMessage()
    {
        var (rig, _, window) = Make();
        window.Entries.Add(new GuiWindowEntry("EBOX", 5));
        Assert.Equal(-1, rig.Manager.SetEditText(window, 5, "x"u8));
        Assert.Equal(-1, rig.Manager.GetEditText(window, 5, new byte[4], 3));
        Assert.Equal(0, rig.Errors.Code);
    }

    [Fact]
    public void ReadingTheTextCopiesItNulEndedAndAMissingBoxAnswersMinusOne()
    {
        var (rig, _, window) = Make("hello");
        var buffer = new byte[10];
        Array.Fill(buffer, (byte)0xEE);
        Assert.Equal(0, rig.Manager.GetEditText(window, BoxId, buffer, 5));
        Assert.Equal("hello", Encoding.ASCII.GetString(buffer, 0, 5));
        Assert.Equal(0, buffer[5]);
        Assert.Equal(0xEE, buffer[6]);
        Assert.Equal(-1, rig.Manager.GetEditText(window, 3, buffer, 5));
        Assert.Equal("EBOX 3", rig.Errors.Message);
    }

    [Fact]
    public void ReadingFewerCharactersThanThereAreCopiesTheStartOnly()
    {
        var (rig, _, window) = Make("hello");
        Assert.Equal("hel", Read(rig.Manager, window, 3));
    }
}
