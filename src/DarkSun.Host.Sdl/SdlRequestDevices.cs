using DarkSun.Core.World;
using DarkSun.Presentation.Gui.Interface;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The SDL game's display devices behind the world's request host (<see cref="WorldRequestHost"/>): a view object's animation holds the display through the interface, plays out through the
/// power presentation's waits, and the release shows the page and draws the cursor again; the input mode's cursor is the stack's cursor selection. The other devices stay the world's null ones
/// (objects are created by the world's own creation).
/// </summary>
/// <param name="ui">the in-game interface, whose display hold this takes</param>
/// <param name="presentation">the power presentation, whose animation wait this runs</param>
/// <param name="stack">the GUI stack whose cursor the input mode selects</param>
// orig: sub_2849C then sub_89FC8 (actor, 2) exe 0x82528 for AnimateView; sub_284FD (1) exe 0x1D8FD then sub_284BD (0) exe 0x1D8BD for ReleaseView (Viewport.CreateAnimateRemove, SpellBurst, CombatBubbles)
internal sealed class SdlRequestDevices(GuiInterface ui, WorldPresentation presentation, DarkSun.Presentation.Gui.GuiStack stack) : IRequestHost
{
    private const int AnimationPasses = 2;

    private static NullRequestHost Null => NullRequestHost.Instance;

    public bool CursorOverrideActive() => Null.CursorOverrideActive();

    public int CursorOverrideResource() => Null.CursorOverrideResource();

    public void ReleaseOverlayBuffer() => Null.ReleaseOverlayBuffer();

    /// <inheritdoc />
    // orig: input_set_control_mode sub_29C89 (InputControl.Apply) ends in sub_6C103(resource, kind) with the kind 1, or 0 for the held item's icon (CursorSelector.Select). The screen
    // witness of oracle/contracts/sweeps/regenerations/regen02-tport04-x2 shows the wait cursor 0x177A that the suspension's mode 0 selects (sub_27B2A: sub_2814C(0))
    // in the frames after a region change, where the window had kept the arrow
    public void SetCursor(int resource, bool service) => stack.CursorImages.Select(resource, service ? 1 : 0);

    public short LoadAnimation(int resource) => Null.LoadAnimation(resource);

    public ushort AnimationSelector(int slot, int entry) => Null.AnimationSelector(slot, entry);

    public int ResolveItemTemplate(int actor) => Null.ResolveItemTemplate(actor);

    public int CreateView(int template, int x, int y) => Null.CreateView(template, x, y);

    public void RedrawView() => Null.RedrawView();

    /// <inheritdoc />
    public void AnimateView(int actor)
    {
        ui.HoldDisplay();
        presentation.WaitAnimation(actor, AnimationPasses);
    }

    /// <inheritdoc />
    public void ReleaseView() => ui.ReleaseDisplay();

    public int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags) => Null.CreateReplacement(template, x, y, z, visibleClass, flags);
}
