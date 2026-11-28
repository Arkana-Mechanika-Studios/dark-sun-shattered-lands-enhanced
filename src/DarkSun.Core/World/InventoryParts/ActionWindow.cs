using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Inventory;

/// <summary>The object action window (the menu of looking, talking and using an object): its lifetime, as far as it is the world's.</summary>
// orig: overlay 162 sub_691AF exe 0x5F26F and sub_691A0 exe 0x5F260 (matched C); tests: ActionWindowTests
// C: the window, its two callbacks (sub_68C10 and sub_691F7) and the menu's buttons are the interface's (GuiInterface.OpenObject, which WorldWindow.ConnectInterface wires to the look
// click); the world's click handling (RegionClicks) offers its own menu only without an interface. This class keeps the two words the window's lifetime owns
public sealed class ActionWindow(GameWorld world)
{
    /// <summary>The target when the window has none.</summary>
    public const int NoTarget = ObjectStore.NoObject;

    /// <summary>The world the window belongs to.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The window while it is open, or null.</summary>
    // orig: the far pointer 3839:0000 (mechanic_item_bd52ca[0])
    public IWindowCanvas? Window { get; set; }

    /// <summary>The object handle the window acts on, or <see cref="NoTarget"/>.</summary>
    // orig: DS:0844 (the callbacks index the catalog with it)
    // UNCERTAIN: the executable's initial value of the word is not read; it starts as NoTarget
    public int Target { get; set; } = NoTarget;

    /// <summary>What the host does when the window is taken away (it closes its window object).</summary>
    // orig: sub_6BC8F exe 0x6213F (replaced.csv: the typed host windows)
    public Action<IWindowCanvas>? Closed { get; set; }

    /// <summary>Takes the window away: when there is one it is closed and forgotten, and the target is cleared.</summary>
    // orig: sub_691AF exe 0x5F26F: the window at 3839:0000 not null: sub_6BC8F(window, 1), DS:11A4 = 0, the pointer = 0; then DS:0844 = 0x270F, sub_29325
    // DIVERGENCE: DS:11A4 (the current window of the interface, HudText.Window) is the host's to set and is not cleared here
    // sub_29325 runs whether or not there was a window (the differential oracle, contracts/differential/inventory-creation-v1-23: 6,478 cases where there was none): the
    // host gives it as FlushInput
    public void Free()
    {
        if (Window is { } window)
        {
            Closed?.Invoke(window);
            Window = null;
        }
        Target = NoTarget;
        FlushInput?.Invoke();
    }

    /// <summary>Empties the keyboard queue (sub_29325, <c>InputQueue.FlushInput</c>); the host's, null for none.</summary>
    // orig: sub_29325 (InputQueue.FlushInput)
    public Action? FlushInput { get; set; }

    /// <summary>Takes the window away and resumes the scene.</summary>
    // orig: sub_691A0 exe 0x5F260: sub_691AF, then sub_27CC9 (GameWorld.ResumeScene)
    public void Close()
    {
        Free();
        World.ResumeScene();
    }
}
