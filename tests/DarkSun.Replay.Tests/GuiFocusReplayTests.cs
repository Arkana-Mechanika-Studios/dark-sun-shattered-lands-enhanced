using System.Text.Json;
using DarkSun.Core.Frontend;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the 20 cases of <c>oracle/contracts/gui_edit_state/focus.json</c> (7 release_focus, sub_3D23F exe 0x3263F, against <see cref="GuiEboxHighlight.End"/>; 6 finish_edit_resources, sub_3D610 exe 0x32A10, against <see cref="GuiEboxHighlight.Remove"/>; 7 context thunk, sub_35C3F exe 0x2B03F, against GuiBitmapRecolor.Apply). For the first two the
/// highlight cells (mode DS:A1A3, owner DS:A1A9, work DS:A1AD, the two handles DS:A1B9 / A1BB) and the flag word of the widget are set from the case's inputs, the port is run and
/// the cells compared with the case's after state. The widget and the work buffer are the contract's declared identities.
/// </summary>
public sealed class GuiFocusReplayTests(ITestOutputHelper output)
{
    private sealed class Surfaces : IGuiSurfaceOps
    {
        public short CreateSubSurface(int parent, int left, int top, int right, int bottom) => -1;

        public short CreateSurface(int left, int top, int right, int bottom) => -1;

        public void DeleteSurface(int handle)
        {
        }

        public void CopyPixels(int source, int destination)
        {
        }
    }

    private sealed class Cursor : IGuiCursor
    {
        public void Draw()
        {
        }

        public void Erase()
        {
        }

        public void DrawIfPagesAgree()
        {
        }

        public void EraseIfPagesAgree()
        {
        }
    }

    private static (GuiEboxHighlight Highlight, GuiEbox Widget, GuiEbox Other) Build(JsonElement inputs)
    {
        var widget = new GuiEbox { Flags = (ushort)inputs.GetProperty("widget_flags").GetInt32() };
        var other = new GuiEbox();
        var work = new GuiOpenWindow(new GuiControls([]));
        var highlight = new GuiEboxHighlight(new Surfaces(), new Cursor())
        {
            Mode = (short)inputs.GetProperty("session_state").GetInt32(),
            Box = Identity(inputs.GetProperty("owner").GetString(), widget, other),
            Target = inputs.GetProperty("work").GetString() == "null" ? null : work,
            ScreenArea = (short)inputs.GetProperty("first_handle").GetInt32(),
            SavedPixels = (short)inputs.GetProperty("second_handle").GetInt32(),
        };
        return (highlight, widget, other);
    }

    // every cell of the case's after state: the session state, the owner and work identities, the two handles and the widget flag word
    private static string[] Compare(JsonElement after, GuiEboxHighlight highlight, GuiEbox widget, GuiEbox other) =>
    [
        OriginalCasePacket.Check("session_state", after.GetProperty("session_state").GetInt64(), highlight.Mode),
        OriginalCasePacket.Check("owner", after.GetProperty("owner").GetString()!, Name(highlight.Box, widget, other)),
        OriginalCasePacket.Check("work", after.GetProperty("work").GetString()!, highlight.Target is null ? "null" : "work"),
        OriginalCasePacket.Check("first_handle", after.GetProperty("first_handle").GetInt64(), highlight.ScreenArea),
        OriginalCasePacket.Check("second_handle", after.GetProperty("second_handle").GetInt64(), highlight.SavedPixels),
        OriginalCasePacket.Check("widget_flags", after.GetProperty("widget_flags").GetInt64(), widget.Flags),
    ];

    [Fact]
    public void TheOriginalsReleaseFocusCasesAreReproduced()
    {
        var packet = OriginalCasePacket.Load(output, "gui_edit_state", "focus.json");
        Assert.Equal("complete", packet.Root.GetProperty("status").GetString());
        foreach (var row in packet.CasesAt(0x3263F))
        {
            var (highlight, widget, other) = Build(row.GetProperty("inputs"));
            var argument = Identity(row.GetProperty("inputs").GetProperty("argument").GetString(), widget, other);
            if (argument is null)
            {
                packet.NotReplayable(OriginalCasePacket.Id(row), "a null argument has no port equivalent");
                continue;
            }
            var result = highlight.End(argument);
            packet.Compared(OriginalCasePacket.Id(row), [OriginalCasePacket.Check("return", row.GetProperty("return_value").GetInt64(), result), .. Compare(row.GetProperty("after"), highlight, widget, other)]);
        }
        packet.Finish();
    }

    [Fact]
    public void TheOriginalsFinishEditResourcesCasesAreReproduced()
    {
        // sub_3D610 is GuiEboxHighlight.Remove: the early returns leave every cell, the matching session clears both handles and keeps the state, the owner, the work and the flags
        var packet = OriginalCasePacket.Load(output, "gui_edit_state", "focus.json");
        foreach (var row in packet.CasesAt(0x32A10))
        {
            var (highlight, widget, other) = Build(row.GetProperty("inputs"));
            var result = highlight.Remove(Identity(row.GetProperty("inputs").GetProperty("argument").GetString(), widget, other));
            packet.Compared(OriginalCasePacket.Id(row), [OriginalCasePacket.Check("return", row.GetProperty("return_value").GetInt64(), result), .. Compare(row.GetProperty("after"), highlight, widget, other)]);
        }
        packet.Finish();
    }

    [Fact]
    public void TheOriginalsContextThunkCasesAreReproduced()
    {
        // sub_35C3F is GuiBitmapRecolor.Apply: -1 (raw 65535) for no bitmap, otherwise 0; with context bit 8 clear the bitmap must come back unchanged
        var packet = OriginalCasePacket.Load(output, "gui_edit_state", "focus.json");
        var table = Enumerable.Range(0, 256).Select(i => (byte)(255 - i)).ToArray();
        foreach (var row in packet.CasesAt(0x2B03F))
        {
            var inputs = row.GetProperty("inputs");
            var flags = inputs.GetProperty("context_flags").GetInt64();
            var bitmap = inputs.GetProperty("argument").GetString() == "null" ? null : BitmapBytes();
            var copy = bitmap?.ToArray();
            var result = GuiBitmapRecolor.Apply(bitmap, (int)flags, table);
            var original = row.GetProperty("return_value").GetInt64();
            // the case is only valid while the recolour branch (bit 8) is not taken: the original's child is not run in any recorded case
            var problems = new List<string>
            {
                OriginalCasePacket.Check("return", original, (ushort)(short)result),
                OriginalCasePacket.Check("context_flags", row.GetProperty("after").GetProperty("context_flags").GetInt64(), flags),
                (flags & 8) != 0 && bitmap is not null ? "a case with bit 8 set and a bitmap is not recorded" : "",
                bitmap is null || bitmap.SequenceEqual(copy!) ? "" : "the bitmap changed with context bit 8 clear",
            };
            packet.Compared(OriginalCasePacket.Id(row), [.. problems]);
        }
        packet.Finish();
    }

    private static byte[] BitmapBytes() => [.. Enumerable.Range(0, 64).Select(i => (byte)i)];

    private static GuiEbox? Identity(string? name, GuiEbox widget, GuiEbox other) => name switch
    {
        "widget" => widget,
        "other" => other,
        _ => null,
    };

    private static string Name(GuiEbox? box, GuiEbox widget, GuiEbox other) => ReferenceEquals(box, widget) ? "widget" : ReferenceEquals(box, other) ? "other" : box is null ? "null" : "unrecognized";
}
