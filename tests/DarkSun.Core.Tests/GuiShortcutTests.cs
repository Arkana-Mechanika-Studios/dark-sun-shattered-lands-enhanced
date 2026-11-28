using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The button hotkey and accelerator lookups (src/DarkSun.Core/Frontend/GuiShortcuts.cs): sub_3ADC8 from its assembly and sub_3BC4E from its C.</summary>
public sealed class GuiShortcutTests
{
    private static GuiControlRecord Button(int id, char hotkey) => new("BUTN", id, 0, 0, 10, 10, Hotkey: (byte)hotkey);

    private static GuiOpenWindow Window(ushort flags, params GuiControlRecord[] controls) => new(new GuiControls(controls)) { Flags = flags };

    // a key message: event 6, word 6 the BIOS key (scan code high, character low)
    private static GuiMessage Key(char character, int scan = 0) => GuiMessage.Of(GuiEvent.Key, 0, 0, 0, 0, 0, (scan << 8) | character);

    [Fact]
    public void AHotkeyPressesItsButtonAndRecordsTheWindow()
    {
        var window = Window(GuiOpenWindow.HotkeysFlag, Button(2001, 'S'), Button(2002, 'C'));
        var target = new GuiKeyTarget();
        Assert.True(GuiShortcuts.FindButtonHotkey(window, Key('C'), target, out var result));
        Assert.Equal(2002, result[1]);
        Assert.Equal(GuiEvent.Key, result[0]);
        Assert.Same(window, target.Window);
    }

    [Fact]
    public void TheWordWrittenIsTheRecordsOwnWordNotTheEntrysId()
    {
        // differential gui_shortcut_button-012920: entry id 2495595359 (low word 50015), the button record's word at +0x5A is 34323; the original writes 34323
        var window = Window(GuiOpenWindow.HotkeysFlag, Button(unchecked((int)2495595359u), 'Z') with { RecordId = 34323 });
        Assert.True(GuiShortcuts.FindButtonHotkey(window, Key('Z'), new GuiKeyTarget(), out var result));
        Assert.Equal(34323, result[1]);
    }

    [Fact]
    public void TheHotkeyAndTheKeyAreCaseFolded()
    {
        var window = Window(GuiOpenWindow.HotkeysFlag, Button(7, 'q'));
        Assert.True(GuiShortcuts.FindButtonHotkey(window, Key('Q'), new GuiKeyTarget(), out var result));
        Assert.Equal(7, result[1]);
        Assert.True(GuiShortcuts.FindButtonHotkey(window, Key('q'), new GuiKeyTarget(), out result));
        Assert.Equal(7, result[1]);
    }

    [Fact]
    public void TheScanCodeInTheKeyWordIsIgnored()
    {
        var window = Window(GuiOpenWindow.HotkeysFlag, Button(7, 'Q'));
        Assert.True(GuiShortcuts.FindButtonHotkey(window, Key('Q', 0x10), new GuiKeyTarget(), out _));
    }

    [Fact]
    public void WithoutTheHotkeyFlagNothingMatches()
    {
        var window = Window(0, Button(7, 'Q'));
        var target = new GuiKeyTarget();
        var request = Key('Q');
        Assert.False(GuiShortcuts.FindButtonHotkey(window, request, target, out var result));
        Assert.Equal(request, result);
        Assert.Null(target.Window);
    }

    [Fact]
    public void AButtonWithoutAHotkeyNeverMatches()
    {
        var window = Window(GuiOpenWindow.HotkeysFlag, Button(7, '\0'));
        Assert.False(GuiShortcuts.FindButtonHotkey(window, Key('\0'), new GuiKeyTarget(), out _));
        Assert.False(GuiShortcuts.FindButtonHotkey(window, Key('X'), new GuiKeyTarget(), out _));
    }

    [Fact]
    public void OnlyButtonsHaveHotkeys()
    {
        var other = new GuiControlRecord("EBOX", 9, 0, 0, 10, 10, Hotkey: (byte)'E');
        var window = Window(GuiOpenWindow.HotkeysFlag, other);
        Assert.False(GuiShortcuts.FindButtonHotkey(window, Key('E'), new GuiKeyTarget(), out _));
    }

    [Fact]
    public void TheFirstButtonWithTheHotkeyWins()
    {
        var window = Window(GuiOpenWindow.HotkeysFlag, Button(1, 'A'), Button(2, 'A'));
        GuiShortcuts.FindButtonHotkey(window, Key('a'), new GuiKeyTarget(), out var result);
        Assert.Equal(1, result[1]);
    }

    [Fact]
    public void AnAcceleratorWritesItsCommandAndRecordsTheWindow()
    {
        var window = Window(GuiOpenWindow.AcceleratorsFlag);
        window.Accelerators.Add(new GuiAcceleratorTable([new GuiAccelerator('S', 3001), new GuiAccelerator('L', 3002)]));
        var target = new GuiKeyTarget();
        Assert.True(GuiShortcuts.FindAccelerator(window, Key('L'), target, out var result));
        Assert.Equal(3002, result[1]);
        Assert.Same(window, target.Window);
    }

    [Fact]
    public void AnAcceleratorIsNotCaseFolded()
    {
        var window = Window(GuiOpenWindow.AcceleratorsFlag);
        window.Accelerators.Add(new GuiAcceleratorTable([new GuiAccelerator('S', 1)]));
        Assert.False(GuiShortcuts.FindAccelerator(window, Key('s'), new GuiKeyTarget(), out _));
    }

    [Fact]
    public void AnAcceleratorNeedsItsWindowFlag()
    {
        var window = Window(GuiOpenWindow.HotkeysFlag);
        window.Accelerators.Add(new GuiAcceleratorTable([new GuiAccelerator('S', 1)]));
        var target = new GuiKeyTarget();
        Assert.False(GuiShortcuts.FindAccelerator(window, Key('S'), target, out _));
        Assert.Null(target.Window);
    }

    [Fact]
    public void AnAcceleratorKeyAboveTheByteRangeNeverMatches()
    {
        var window = Window(GuiOpenWindow.AcceleratorsFlag);
        window.Accelerators.Add(new GuiAcceleratorTable([new GuiAccelerator(0x153, 1)]));
        // the request's word 6 is masked to its low byte (0x53), which no 9-bit id equals
        Assert.False(GuiShortcuts.FindAccelerator(window, Key('S', 1), new GuiKeyTarget(), out _));
    }

    [Fact]
    public void TheSearchContinuesIntoTheNextTableAndTheCommandKeepsItsSign()
    {
        var window = Window(GuiOpenWindow.AcceleratorsFlag);
        window.Accelerators.Add(new GuiAcceleratorTable([new GuiAccelerator('A', 1)]));
        window.Accelerators.Add(new GuiAcceleratorTable([new GuiAccelerator('B', -2)]));
        Assert.True(GuiShortcuts.FindAccelerator(window, Key('B'), new GuiKeyTarget(), out var result));
        Assert.Equal(unchecked((ushort)-2), result[1]);
    }
}
