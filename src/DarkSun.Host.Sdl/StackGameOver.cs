using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The game-over window over the GUI session: WIND 3004 opened through the stack's window opener over the frozen world on the page, the picture BMP 10004 drawn on it, and the
/// modal wait of <see cref="GuiModal"/> (sub_35B4C) polling the stack's input queue; only the window's one button, 2099, which covers the whole screen, ends the wait (the window has no
/// callback, so a key does nothing). The rules are the Core's <see cref="GameOver"/> (sub_862E9).
/// </summary>
// orig: sub_862E9 exe 0x7E459 (WIND 3004 by sub_6BCD2, BMP 10004 at (68, 24), the redraw sub_284FD(1), the modal poll sub_35B4C); the window's own callback sub_863C9 is never registered
// DIVERGENCE: a session that has not got the world's page (the world window still has its own SDL window) is given the frozen world as 0xAARRGGBB words and its palette: the words are
// mapped back to palette indices (exact: they were made from this palette) onto the page and the DAC is loaded with that palette; a hidden window (snapshots) answers with the click at once
internal sealed class StackGameOver : IGameOverHost, IGuiMessageSource
{
    private const int Window = 3004;
    private const int Picture = 10004;
    private const int PictureLeft = 68;
    private const int PictureTop = 24;
    private const int IdleMilliseconds = 16;

    private readonly GuiSession _session;
    private readonly uint[]? _backdrop;
    private readonly Palette? _palette;
    private GuiOpenWindow? _window;

    /// <summary>The window over the session's page (<paramref name="backdrop"/> null: the page already shows the world).</summary>
    /// <param name="session">the GUI session</param>
    /// <param name="palette">the world's palette, loaded into the session's DAC with a backdrop</param>
    /// <param name="backdrop">the frozen world, 320 x 200 0xAARRGGBB words made through <paramref name="palette"/></param>
    public StackGameOver(GuiSession session, Palette? palette = null, uint[]? backdrop = null)
    {
        (_session, _palette, _backdrop) = (session, palette, backdrop);
    }

    /// <summary>The session's page as 0xAARRGGBB words.</summary>
    public uint[] Capture() => _session.Capture();

    /// <summary>The palette indices of 0xAARRGGBB words made through a palette; a word of no colour of the palette is index 0.</summary>
    /// <returns>the indices and how many words matched no colour</returns>
    internal static (byte[] Indices, int Unmatched) Index(uint[] words, Palette palette)
    {
        var table = new Dictionary<uint, byte>();
        for (var index = 0; index < Palette.Colors; index++)
        {
            var color = palette[index];
            table.TryAdd(0xFF00_0000u
                | (uint)IndexedCanvas.Expand((byte)(color.Red & 0x3F)) << 16
                | (uint)IndexedCanvas.Expand((byte)(color.Green & 0x3F)) << 8
                | IndexedCanvas.Expand((byte)(color.Blue & 0x3F)), (byte)index);
        }
        var indices = new byte[words.Length];
        var unmatched = 0;
        for (var i = 0; i < words.Length; i++)
        {
            if (table.TryGetValue(words[i] | 0xFF00_0000u, out var found))
            {
                indices[i] = found;
            }
            else
            {
                unmatched++;
            }
        }
        return (indices, unmatched);
    }

    // orig: sub_862E9: sub_6BCD2(3004, 0, 0), BMP 10004 drawn, sub_284FD(1) redraw
    GuiControls IGameOverHost.OpenWindow()
    {
        var stack = _session.Stack;
        if (_backdrop is not null && _palette is not null)
        {
            for (var index = 0; index < Palette.Colors; index++)
            {
                stack.Dac.Write(index, _palette[index].Red, _palette[index].Green, _palette[index].Blue);
            }
            Array.Copy(Index(_backdrop, _palette).Indices, stack.Screen.Pixels, stack.Screen.Pixels.Length);
        }
        _window = stack.OpenWindow(Window, 0, 0) ?? throw new InvalidDataException("The game-over window could not be opened.");
        if (stack.Resources.LoadGuiBitmap("BMP ", Picture) is { } picture)
        {
            stack.Drawing.DrawBitmap(0, PictureLeft, PictureTop, 0, picture, 0);
        }
        return _window.Controls;
    }

    IGuiMessageSource IGameOverHost.Messages => this;

    void IGameOverHost.CloseWindow()
    {
        if (_window is not null)
        {
            _session.Stack.Manager.CloseWindow(_window);
            _window = null;
        }
    }

    void IGameOverHost.Present()
    {
        _session.Stack.Display.Present();
        _session.Present();
    }

    /// <summary>The next message of the stack's poll that is not idle; the window waits in the SDL event loop as the original's modal poll waits for the queue.</summary>
    // the centre of the window's one button (it covers the screen)
    private const int ButtonCentreX = 159, ButtonCentreY = 99;

    public GuiMessage Next()
    {
        if (!_session.Visible)
        {
            // the hidden answer is a click on the button's centre, as a recording's acknowledgement is: its move record (the queue's own, at the exact point the recorder writes) takes
            // the pointer there through the poll's mouse handling, so the frame after the game over shows the pointer at (159, 99) (sweeps/fights/gpl104-x4 and
            // gpl114-x4, the defeat's last frame)
            var record = new byte[SdlInput.MouseRecordSize];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(record, SdlInput.MouseKind);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(2), SdlInput.MouseRecordSize);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(6), ButtonCentreX);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(8), ButtonCentreY);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(10), SdlInput.Moved);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(12), SdlInput.Moved);
            if (_session.Stack.Input.Append(record) == 0)
            {
                _session.Stack.Poll.Poll(null, out _);
            }
            return GuiMessage.ControlPressed(GameOver.Button, ButtonCentreX, ButtonCentreY);
        }
        while (true)
        {
            if (!_session.Pump())
            {
                throw new OperationCanceledException("The game-over window was closed.");
            }
            _session.Stack.Poll.Poll(null, out var message);
            _session.Stack.Display.Present();
            _session.Present();
            if (message.Event != GuiPoll.Idle)
            {
                return message;
            }
            SDL_Delay(IdleMilliseconds);
        }
    }
}
