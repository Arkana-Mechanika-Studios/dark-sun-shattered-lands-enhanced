using DarkSun.Content.Graphics;
using DarkSun.Core.Cinematics;
using DarkSun.Core.Text;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Presentation;

/// <summary>
/// The two short pictures the combat shows over the field: the number of the damage (or the miss) over the creature that took it, and the icon of the message of a party member's
/// turn. Each is drawn with the screen under it saved, shown for 40 ticks and taken away again.
/// </summary>
/// <param name="world">the world whose actors, view and texts the pictures work from</param>
/// <param name="surfaces">the surface table the sub-surface of a picture is made in</param>
/// <param name="canvases">the pixels behind the surfaces</param>
/// <param name="background">the scratch surface that keeps the screen under a picture</param>
/// <param name="art">the pictures of the GUI</param>
/// <param name="flipPages">the host's page flip (replaced.csv: sub_1F014 is the host's present of the page the player sees)</param>
/// <param name="wait">the host's wait for a number of engine ticks (the clock DS:11D6 the original loops on)</param>
/// <param name="page">the surface the pictures are drawn on: 1 in the original (the work page, which the page flip then shows); the GUI stack draws on its one shown page, surface 0</param>
// orig: overlay 192 sub_8A13E exe 0x8269E (the number) and sub_8A603 exe 0x82B63 (the message icon), both mechanical asm, checked against the disassembly; the callees are CombatBackground
// (sub_8A037, sub_8A0AC), GraphicsSurfaces / SurfaceCanvases (sub_1C02D, gfx_draw_bitmap_checked, sub_2D205), PrintfFormatter (sub_2D532) and IWindowCanvas (sub_295F1, sub_29C30);
// tests: CombatBubblesTests
public sealed class CombatBubbles(GameWorld world, GraphicsSurfaces surfaces, SurfaceCanvases canvases, CombatBackground background, GuiArt art, Action flipPages, Action<int> wait, short page = 1)
{
    private readonly short _page = page;

    /// <summary>The BMP resource the two pictures are frames of (the bitmap the original keeps in DS:2EC6).</summary>
    public const int BitmapResource = 0x1396;

    /// <summary>How long a picture stays, in engine ticks.</summary>
    public const int ShownTicks = 0x28;

    /// <summary>The frames of the bitmap: the number's four looks (small, large, a hit by the party's side and the others) and the message icon.</summary>
    public const int SmallFrame = 0;
    public const int LargeFrame = 1;
    public const int HitFrame = 2;
    public const int MissFrame = 3;
    public const int HeavyFrame = 4;

    /// <summary>The number from which the large frame is used.</summary>
    public const int LargeFrom = 15;

    private const int NumberFormat = 0x2ECC;
    private const int HalfWidthAt = 0x12;
    private const int HalfHeightAt = 0x13;
    private const int TextHeight = 6;
    private const int Slots = 4;

    // the places of the message icon's four slots when the inventory is not up: the centres less the half sizes and ten
    private const int LeftColumn = 0x4E;
    private const int RightColumn = 0x81;
    private const int UpperRow = 0x36;
    private const int LowerRow = 0x72;
    private const int InventoryColumn = 0x25;
    private const int InventoryRowStep = 0x30;
    private const int InventoryRow = 0x1E;
    private const int Margin = -10;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly GraphicsSurfaces _surfaces = surfaces ?? throw new ArgumentNullException(nameof(surfaces));
    private readonly SurfaceCanvases _canvases = canvases ?? throw new ArgumentNullException(nameof(canvases));
    private readonly CombatBackground _background = background ?? throw new ArgumentNullException(nameof(background));
    private readonly GuiArt _art = art ?? throw new ArgumentNullException(nameof(art));
    private readonly Action _flipPages = flipPages ?? throw new ArgumentNullException(nameof(flipPages));
    private readonly Action<int> _wait = wait ?? throw new ArgumentNullException(nameof(wait));

    private bool _loaded;

    /// <summary>The combat window the number is written into (the far pointer 38BB:0000); the number draws nothing without it.</summary>
    public IWindowCanvas? Window { get; set; }

    /// <summary>
    /// The screen pixels to add to where the game has an actor's sprite (its place less the view's origin) so that a bubble stands where the display shows the actor; none: the game's place.
    /// </summary>
    // DIVERGENCE: not in the original (it draws the world at the game's own places, so there is no difference); a host that shows the figures between two frames of the game (the smooth movement)
    // sets it, and the bubble then follows the shown figure. The game's state is not touched
    public Func<int, (int X, int Y)>? DrawnShift { get; set; }

    /// <summary>
    /// Shows the number of the damage over a creature: the frame of the picture chosen by the flags (and the size of the number), the picture centred on the creature's sprite, the number
    /// centred in the picture, the page shown for 40 ticks and the screen put back.
    /// </summary>
    /// <param name="number">the number to show; a negative one shows nothing</param>
    /// <param name="actor">the creature</param>
    /// <param name="flags">what kind of number: bits 0x86 the heavy look, 0x41 the hit look, 0x200 the miss look</param>
    // orig: sub_8A13E (number, actor, flags): no window (38BB:0000) ends it; sub_2849C (the display lock); the bitmap DS:2EC6 is read (BMP 0x1396) unless it is there already, a failed read or a
    // negative number goes to the end; the frame, the number's y offset and its x offset by the flags: 0x86 frame 4, offsets 0xC and 2; 0x41 frame 2, 8 and 0; 0x200 frame 3, 0xB and 0; a number
    // below 15 frame 0, 6 and 0; else frame 1, 0xB and 0; the picture's left is the sprite's x (record DS:6694 + 32 * actor, +3) plus half the half width (+0x12) less half the picture's width less
    // the view's x (DS:1178), the top the same with +5, +0x13, the height and DS:117A; the picture's far corner is that plus its size; a picture whose left is 320 or more or whose top is 200 or
    // more, or whose far corner is negative, ends it; the corners are held to the screen (0, 0, 319, 199); a sub-surface of the page 1 over them (sub_1C02D) that cannot be made ends it; the
    // screen under it is saved (sub_8A037, page 1 at the corner), the picture drawn (gfx_draw_bitmap_checked) and the sub-surface released later; the number formatted with DS:2ECC; its x offset
    // grows by half the picture's width less half the text's; when the text starts after the screen's left edge (the sum above 0), ends before 320, and its y (the top plus the offset) is above
    // 0 and with 6 more below 200, it is written by sub_29C30 into the combat window in DS:326E and DS:3270; the page is flipped (sub_1F014 (-1)), 40 ticks of DS:11D6 are waited, the screen is put
    // back (sub_8A0AC), flipped and put back again; sub_284BD (0)
    // C: the halves are of signed words (C divisions, towards zero); the sums are 16-bit words and the screen tests are signed; the flags are tested as a word
    // DIVERGENCE: the display lock sub_2849C and the release sub_284BD are the host's (IRequestHost.ReleaseView); the bitmap is a resource read once and kept; the screen is saved before the
    // sub-surface is made (a failure to make it leaves a saved page that nothing restores); a frame the bitmap lacks has the size -1 (the original's answer), nothing is drawn of it
    public void Number(short number, int actor, ushort flags)
    {
        var shift = DrawnShift?.Invoke(actor) ?? (0, 0);
        if (Window is not { } window)
        {
            return;
        }
        var data = _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");
        if (!Load() || number < 0)
        {
            _world.Engine.Host.ReleaseView();
            return;
        }
        int frame, up, across = 0;
        if ((flags & 0x86) != 0)
        {
            (frame, up, across) = (HeavyFrame, 0xC, 2);
        }
        else if ((flags & 0x41) != 0)
        {
            (frame, up) = (HitFrame, 8);
        }
        else if ((flags & 0x200) != 0)
        {
            (frame, up) = (MissFrame, 0xB);
        }
        else if (number < LargeFrom)
        {
            (frame, up) = (SmallFrame, 6);
        }
        else
        {
            (frame, up) = (LargeFrame, 0xB);
        }
        var image = _art.Image("BMP ", BitmapResource, frame);
        var width = (short)(image?.Width ?? -1);
        var height = (short)(image?.Height ?? -1);
        var (spriteX, spriteY) = _world.Actors.SpriteOrigin(actor);
        var halfWidth = (sbyte)_world.Actors.RecordBytes(actor)[HalfWidthAt];
        var halfHeight = (sbyte)_world.Actors.RecordBytes(actor)[HalfHeightAt];
        var view = _world.Engine.View;
        var left = unchecked((short)(spriteX + halfWidth / 2 - width / 2 - view.X + shift.X));
        var top = unchecked((short)(spriteY + halfHeight / 2 - height / 2 - view.Y + shift.Y));
        var right = unchecked((short)(left + width));
        var bottom = unchecked((short)(top + height));
        if (left >= Screen320.Width || top >= Screen320.Height || right < 0 || bottom < 0)
        {
            _world.Engine.Host.ReleaseView();
            return;
        }
        left = left < 0 ? (short)0 : left;
        top = top < 0 ? (short)0 : top;
        right = right >= Screen320.Width ? (short)(Screen320.Width - 1) : right;
        bottom = bottom >= Screen320.Height ? (short)(Screen320.Height - 1) : bottom;
        var area = (short)_surfaces.CreateSub((ushort)_page, left, top, right, bottom);
        if (area == -1)
        {
            _world.Engine.Host.ReleaseView();
            return;
        }
        _background.Save(_page, left, top);
        _canvases.DrawChecked(area, left, top, image);
        var text = PrintfFormatter.Format(data.Text(NumberFormat), number);
        var textWidth = window.TextWidth(text);
        across = unchecked((short)(across + width / 2 - textWidth / 2));
        var x = unchecked((short)(left + across));
        var y = unchecked((short)(top + up));
        if (x > 0 && unchecked((short)(x + textWidth)) < Screen320.Width && y > 0 && unchecked((short)(y + TextHeight)) < Screen320.Height)
        {
            window.DrawText(text, x, y, window.TextColor, window.ShadeColor);
        }
        _surfaces.Release(area);
        Show(left, top);
        _world.Engine.Host.ReleaseView();
    }

    /// <summary>Shows the icon of the message of a party member's turn at the member's place of the strip.</summary>
    /// <param name="slot">the member's slot (0 to 3; the inventory window shows the icons in a column)</param>
    // orig: sub_8A603 (slot): a slot above 4 (a signed compare) ends it; the bitmap DS:2EC6 is read (BMP 0x1396) unless it is there already, a failed read ends it; the half width and half
    // height of the frame 4; with no inventory window (3B6A:003C) the slot 0 to 3 gives the place: the left is 0x4E (slots 0 and 2) or 0x81 less the half width and 10, the top 0x36 (slots 0 and 1)
    // or 0x72 less the half height; with the inventory window up the left is 0x25 less the half width and 10 and the top 0x30 * slot + 0x1E less the HALF WIDTH; the screen under the place is
    // saved (sub_8A037), the frame 4 drawn on the page 1, the page flipped, 40 ticks waited, the screen put back, flipped and put back again, and the bitmap freed
    // C: the halves are unsigned shifts of the words; the sums are 16-bit words
    // C: the top of the inventory window's column takes the half width where the strip's takes the half height (as the code does: the register of the width is used twice)
    // DIVERGENCE: with no inventory window a slot of 4 (or a negative one) leaves the place in registers the routine has not set; here the place is (0, 0)
    public void Icon(short slot)
    {
        if (slot > Slots || !Load())
        {
            return;
        }
        var image = _art.Image("BMP ", BitmapResource, HeavyFrame);
        var halfWidth = (ushort)(image?.Width ?? -1) >> 1;
        var halfHeight = (ushort)(image?.Height ?? -1) >> 1;
        short left = 0, top = 0;
        if (_world.Screens.Open != CharacterScreen.Inventory)
        {
            if ((ushort)slot < Slots)
            {
                left = unchecked((short)(((slot & 1) == 0 ? LeftColumn : RightColumn) - halfWidth + Margin));
                top = unchecked((short)((slot < 2 ? UpperRow : LowerRow) - halfHeight));
            }
        }
        else
        {
            left = unchecked((short)(InventoryColumn - halfWidth + Margin));
            top = unchecked((short)(slot * InventoryRowStep + InventoryRow - halfWidth));
        }
        _background.Save(_page, left, top);
        _canvases.DrawChecked(_page, left, top, image);
        Show(left, top);
        _loaded = false;
    }

    // the bitmap of the two pictures: read when it is not there already
    private bool Load()
    {
        if (!_loaded)
        {
            _loaded = _art.Image("BMP ", BitmapResource, 0) is not null;
        }
        return _loaded;
    }

    // a picture on the page: the page is flipped to the player, kept for the ticks, and the screen under it is put back on the page and on the page flipped back
    private void Show(short left, short top)
    {
        _flipPages();
        _wait(ShownTicks);
        _background.Restore(_page, left, top);
        _flipPages();
        _background.Restore(_page, left, top);
    }
}
