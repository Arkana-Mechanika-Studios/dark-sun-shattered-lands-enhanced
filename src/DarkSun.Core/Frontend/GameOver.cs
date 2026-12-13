using DarkSun.Core.World;

namespace DarkSun.Core.Frontend;

/// <summary>What game over needs from the host: the window and its messages.</summary>
public interface IGameOverHost
{
    /// <summary>Draws WIND3004 with BMP10004 and returns its controls (the one button 2099 covers the screen).</summary>
    // orig: sub_862E9 exe 0x7E459: sub_6BCD2(3004, 0, 0), the bitmap 10004 at (1, 0x44)
    GuiControls OpenWindow();

    /// <summary>The messages the player's input makes while the window waits.</summary>
    IGuiMessageSource Messages { get; }

    /// <summary>Takes the window away.</summary>
    // orig: sub_6BC8F(window, 0)
    void CloseWindow();

    /// <summary>The redraw.</summary>
    void Present();
}

/// <summary>The default game-over host: the window opens and a mouse click on the button is the first message.</summary>
public sealed class NullGameOverHost : IGameOverHost, IGuiMessageSource
{
    /// <inheritdoc />
    public GuiControls OpenWindow() => new([new GuiControlRecord(GuiControlTag.Button, GameOver.Button, 0, 0, 319, 199)]);

    /// <inheritdoc />
    public IGuiMessageSource Messages => this;

    /// <inheritdoc />
    public GuiMessage Next() => GuiMessage.ControlPressed(GameOver.Button, 159, 99);

    /// <inheritdoc />
    public void CloseWindow()
    {
    }

    /// <inheritdoc />
    public void Present()
    {
    }
}

/// <summary>
/// Game over: the window WIND3004 opened when nobody in the party survives, its modal wait and its cleanup. The window has no callback, so only its button (a click) ends the wait; Enter does not.
/// </summary>
// orig: sub_862E9 exe 0x7E459 (matched, ovl_186), callback sub_863C9 exe 0x7E539 (never registered), cleanup sub_863F9 exe 0x7E569, modal wrapper sub_35B4C
// exe 0x2AF4C; tests: FrontTitleTests, FrontTitleReplayTests
public sealed class GameOver(GameWorld world)
{
    /// <summary>The window's one button.</summary>
    public const int Button = 2099;

    /// <summary>The host's window.</summary>
    public IGameOverHost Host { get; set; } = new NullGameOverHost();

    /// <summary>Whether the game-over window is open.</summary>
    // orig: the window pointer 3F8C:0000 (mechanic_item_17b570)
    public bool IsOpen { get; private set; }

    /// <summary>The last message the modal wait polled.</summary>
    public GuiMessage LastMessage { get; private set; }

    /// <summary>Shows game over and waits for its button.</summary>
    // orig: sub_862E9 exe 0x7E459: the scene is suspended (sub_27B2A), the window opened and the bitmap drawn, the redraw sub_284FD(1), the cursor sub_6C103; then
    // while the window pointer is set: sub_35B4C(window, buffer) and, if the window is still there, sub_863F9
    public void Run()
    {
        world.SuspendScene();
        Host.OpenWindow();
        IsOpen = true;
        Host.Present();
        while (IsOpen)
        {
            GuiModal.Run(Host.Messages, null, out var output);
            LastMessage = output;
            if (IsOpen)
            {
                Cleanup();
            }
        }
    }

    /// <summary>Empties the keyboard queue (sub_29325, <c>InputQueue.FlushInput</c>); the host's, null for none.</summary>
    // orig: sub_29325 (InputQueue.FlushInput)
    public Action? FlushInput { get; set; }

    /// <summary>The window's callback: a close request, a key or the button closes it (-1); anything else empties the input queue (0). The original never registers it.</summary>
    // orig: sub_863C9 exe 0x7E539: events 1 and 6 and event 2 with control 0x833 (2099) clean up and return -1; else sub_29325 and 0 (checked by the generated-input
    // differential, contracts/differential/callbacks-v1); the host gives the flush as FlushInput
    public int Callback(GuiMessage message)
    {
        if (message.Event is GuiEvent.Close or GuiEvent.Key || (message.Event == GuiEvent.Control && message.ControlId == Button))
        {
            Cleanup();
            return -1;
        }
        FlushInput?.Invoke();
        return 0;
    }

    /// <summary>Closes the window, returns the scene and refreshes the display.</summary>
    // orig: sub_863F9 exe 0x7E569: a present window is closed (sub_6BC8F) and its pointer cleared, the scene resumes (sub_27CC9), sub_39A8E refreshes the display
    // (the host's Present)
    public void Cleanup()
    {
        if (IsOpen)
        {
            Host.CloseWindow();
            IsOpen = false;
        }
        world.ResumeScene();
        Host.Present();
    }
}
