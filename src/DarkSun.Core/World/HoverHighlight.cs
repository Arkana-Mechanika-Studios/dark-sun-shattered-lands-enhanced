using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>What the hover highlight asks of the host to show a change: the redraw of the view's changed rectangles and the interface panels.</summary>
// orig: sub_2F51A exe 0x2491A (the host's redraw of the changed rectangles; replaced.csv), sub_299CD exe 0x1EDCD (InterfacePanels.RestoreBackground) and sub_29908 exe 0x1ED08
// (InterfacePanelDraw.Draw); the host wires them (Presentation: HoverRedraw)
public interface IHoverHost
{
    /// <summary>Takes the interface panels' background back onto the page 1.</summary>
    // orig: sub_299CD(1, 0L)
    void RestorePanels();

    /// <summary>Redraws the changed rectangles of the view.</summary>
    /// <param name="viewX">the view's origin x</param>
    /// <param name="viewY">the view's origin y</param>
    /// <returns>nonzero when the redraw drew the interface panels itself</returns>
    // orig: sub_2F51A(viewX, viewY, 1, 0x10001L)
    int RedrawView(int viewX, int viewY);

    /// <summary>Draws the interface panels on the page 1 and the other page.</summary>
    // orig: sub_29908(0x10001L)
    void DrawPanels();
}

/// <summary>
/// The highlight of the actor under the pointer: it picks the actor, chooses the colour of the highlight from its side and arranges the redraw, which toggles the highlight on and
/// off with every call that finds the same actor.
/// </summary>
/// <param name="world">the world whose actors, objects and view the pump reads</param>
/// <param name="stepping">the animation stepping, whose rectangle list the pump marks and whose tick word gates it</param>
/// <param name="objectAt">the object under a screen point given the view's origin and the point (<see cref="ObjectAtPoint.Find"/>)</param>
/// <param name="pointer">the pointer's position on the screen (DS:5396F9 and the word after it)</param>
/// <param name="host">the host's redraw</param>
// orig: sub_28D26 exe 0x1E126 matched (seg_1587/sub_28d26.c); the callees are sub_30752 (ObjectAtPoint.Find), sub_30AFF (ActorBitmaps.Prepare), sub_3096A (the bitmap made resident: the
// host's memory, replaced.csv), sub_3176C (AnimationStepping.MarkRectangle) and the host's redraw (IHoverHost); tests: HoverHighlightTests
public sealed class HoverHighlight(GameWorld world, AnimationStepping stepping, Func<int, int, int, int, int> objectAt, Func<(int X, int Y)> pointer, IHoverHost host)
{
    /// <summary>The argument that makes the pump look under the pointer.</summary>
    // orig: the constant 0x270F of sub_28D26
    public const short UnderPointer = ObjectStore.NoObject;

    /// <summary>The highlight colour of an actor on the party's side.</summary>
    public const byte FriendColor = 0x2D;

    /// <summary>The highlight colour of an actor on the opposing side.</summary>
    public const byte FoeColor = 0x18;

    /// <summary>The highlight colour of any other actor.</summary>
    public const byte NeutralColor = 0xFE;

    // the template of the one kind of object that can be highlighted besides a combatant
    // UNCERTAIN: what the template 0x44D is; sub_28D26 compares the word at +26 of the actor record with it
    private const short HighlightableTemplate = 0x44D;
    private const int RecolorTicks = 5;
    private const byte PartySide = 1;
    private const byte OpposingSide = 4;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly AnimationStepping _stepping = stepping ?? throw new ArgumentNullException(nameof(stepping));
    private readonly Func<int, int, int, int, int> _objectAt = objectAt ?? throw new ArgumentNullException(nameof(objectAt));
    private readonly Func<(int X, int Y)> _pointer = pointer ?? throw new ArgumentNullException(nameof(pointer));
    private readonly IHoverHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>The actor the pump found, -1 for none.</summary>
    // orig: word DS:0BCB (state_4356_0BCB); the data segment holds -1
    public short Hovered { get; set; } = -1;

    /// <summary>Whether a highlight is shown (1) and the next call that finds an actor takes it off.</summary>
    // orig: word DS:0BCD (state_4356_0BCD)
    // UNCERTAIN: the name
    public short Shown { get; set; }

    /// <summary>The actor the shown highlight is on, -1 for none.</summary>
    // orig: word DS:0BD1 (state_4356_0BD1); the data segment holds -1
    public short Highlighted { get; set; } = -1;

    /// <summary>The colour the remap table is filled with.</summary>
    // orig: byte DS:0BD3 (state_4356_0BD3); the data segment holds 0xFE
    public byte Color { get; set; } = NeutralColor;

    /// <summary>The calls left to wait while animation commands are pending before the pump runs again.</summary>
    // orig: byte DS:0BD4 (state_4356_0BD4), read as a signed char
    public sbyte Countdown { get; set; }

    /// <summary>The 256-entry colour table the highlighted sprite is drawn through: every entry is <see cref="Color"/>.</summary>
    // orig: the 256 bytes at mechanic_item_N_b849b0, filled with memset when the colour changes
    public byte[] RemapTable { get; } = Enumerable.Repeat(NeutralColor, 256).ToArray();

    /// <summary>
    /// Updates the highlight for an actor or the one under the pointer. An actor that is a combatant (its side gives the colour: party 0x2D, opposing 0x18, others 0xFE) or the one
    /// highlightable object is picked; anything else clears a shown highlight. A pick when the highlight is not shown puts it on the actor and redraws; when it is shown it takes it off
    /// the actor it was on.
    /// </summary>
    /// <param name="index">an actor, or <see cref="UnderPointer"/></param>
    // orig: sub_28D26 exe 0x1E126 matched: an index other than 0x270F is the pick, else sub_30752 with the view origin and the mouse; -1 or a kind that is neither combatant (2) nor
    // item (1 with the template 0x44D) goes to the clearing; the pick runs only when the animation word DS:1F7E is clear and the argument is an index, or when the countdown (decremented
    // at every call while the word is set) was at or below 0; the countdown is then 5; a changed colour refills the table; an actor with no bitmap slot (+15 is -1) gets its bitmap
    // prepared (sub_30AFF(actor, 1L)); one whose bitmap cannot be made resident ends the call; then the redraw: sub_3176C(actor, 0), sub_299CD(1, 0L), sub_2F51A(view, 1, 0x10001L) and,
    // when that answers 0, sub_29908(0x10001L)
    // C: the pick is a word; the countdown is a signed char post-decremented and compared with 0 before the decrement takes effect; the catalog kind is a byte; the side is a byte
    // DIVERGENCE: "can be made resident" is a bitmap slot that exists (the bitmap cache's memory is not modelled, ActorBitmaps), where the original tests the slot's flag 2 or makes it
    // resident; a slot of -1 after the preparation ends the call (the original reads the table before its start)
    public void Update(short index)
    {
        Hovered = index != UnderPointer ? index : Under();
        if (Hovered != -1 && Pick() is { } color)
        {
            if (_stepping.TickPending)
            {
                var before = Countdown--;
                if (before > 0 && index == UnderPointer)
                {
                    return;
                }
            }
            else if (index == UnderPointer)
            {
                return;
            }
            Redraw(color);
            return;
        }
        if (Shown == 1 && Highlighted != -1)
        {
            Hovered = Highlighted;
            Refresh(Highlighted);
            Shown = 0;
            Highlighted = Hovered = -1;
            return;
        }
        Hovered = -1;
    }

    // the object under the pointer (sub_30752 with the view's origin)
    private short Under()
    {
        var (x, y) = _pointer();
        return (short)_objectAt(_world.Engine.View.X, _world.Engine.View.Y, x, y);
    }

    // the colour of the picked actor, or null when it cannot be highlighted
    private byte? Pick()
    {
        var (kind, _) = _world.Objects.Entry(Hovered);
        if (kind == ObjectKind.Combatant)
        {
            return _world.CombatRecords.CombatantOf(Hovered)[CombatRecords.Allegiance] switch
            {
                PartySide => FriendColor,
                OpposingSide => FoeColor,
                _ => NeutralColor,
            };
        }
        return kind == ObjectKind.Item && _world.Actors.Template(Hovered) == HighlightableTemplate ? FriendColor : null;
    }

    private void Redraw(byte color)
    {
        Countdown = RecolorTicks;
        if (color != Color)
        {
            Color = color;
            Array.Fill(RemapTable, color);
        }
        if (_world.Actors.BitmapSlot(Hovered) == -1)
        {
            _world.Bitmaps.Prepare(Hovered, true, 0);
        }
        if (_world.Actors.BitmapSlot(Hovered) < 0)
        {
            return;
        }
        if (Shown == 0)
        {
            Refresh(Hovered);
            Highlighted = Hovered;
            Shown = 1;
            return;
        }
        if (Highlighted != Hovered)
        {
            Hovered = Highlighted;
        }
        Refresh(Hovered);
        Shown = 0;
    }

    // the redraw: the actor's rectangle is marked, the panels' background restored, the view redrawn and the panels drawn when the redraw did not
    private void Refresh(short actor)
    {
        _stepping.MarkRectangle(actor, 0);
        _host.RestorePanels();
        if (_host.RedrawView(_world.Engine.View.X, _world.Engine.View.Y) == 0)
        {
            _host.DrawPanels();
        }
    }
}
