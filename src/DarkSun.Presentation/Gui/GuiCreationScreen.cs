using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Presentation.Gui;

/// <summary>
/// The individual-creation screen on the GUI stack: the product <see cref="ICreationScreen"/>. It makes the creation window (WIND 3011) and, over its lower right panel, the sphere
/// window (WIND 3012) and the element window (WIND 3013) with the window opener, draws the five parchment panels, the dice, the race picture, the portrait box and the sheet's parts the
/// way the original's routines do (the interface pieces, the centred bitmaps and the sheet routines over the creation window's canvas), keeps the sheet's background in the surfaces the
/// original makes for it, and sets the buttons' states. The rules are <see cref="CharacterCreation"/>; the window callbacks answer it.
/// </summary>
// orig: sub_6F48F exe 0x65C3F (the open: sub_27B2A, DS:3CD4 = 0, sub_356B8 (5, 0x34), sub_7BC93 (1, 0, 0, 0), sub_6BCD2 (0xBC3, 0, 0, the callback sub_6FA5E), sub_3572A (the same callback),
// sub_70E80 for BMP 20083 (135, 19), 20084 (0, 0), 20085 (129, 70), 20086 (208, 0) and 20087 (210, 88), the surfaces DS:0E8A / 0E8C (the portrait panel (135, 19)-(176, 52): a
// sub-surface of the page and a copy of it) and DS:0E8E / 0E90 ((0, 0)-(90, 7)), the ten sub-surfaces and copies at 38F0:03E4 / 03F8 of the rectangles DS:0F62 + 8 * i, sub_2D163 (the page
// region saved), the BMP 20047 at DS:0F32 and the dice 20048..20058 at DS:0F36, the die gfx_draw_bitmap_checked (1, 139, 66, 0), sub_7BDAA (the combat word +0x18 + 0x12 at (50, 60)), sub_70F54
// (the scratch combat record at (145, 22)), window_format_text (4, 125) "NAME:", the name field (sub_3D896, sub_3D914), sub_6EB6F (the ability labels), 421D:00B1 (sub_6EA3F, the bullets) and
// 421D:00B6 (sub_6EAC1, the markers), sub_711C7 (the sphere window), sub_71403 and the arrow cursor), sub_6F00B exe 0x657BB (the sheet's parts), the step handlers sub_6D1E9 / sub_6D248 /
// sub_6D474, sub_711C7 exe 0x67BD7 and sub_6DB34 exe 0x640E4 (the sub-windows), sub_6DDAA exe 0x6435A (the roll's dice) and sub_6FCEC exe 0x6649C (the teardown: sub_29D26 (0), sub_2D205
// for the surfaces, sub_6BC8F for the windows, sub_3572A / sub_3575A / sub_35742 (0)); tests: GuiCreationScreenTests
// C: the picture arrow handler sub_6CCB3 is matched (ovl_167/sub_6cca0_run.c): a change of the picture restores the portrait panel and the strip from their backup surfaces (the surfaces DS:0E8A
// ..0E90 are the ones the open makes for this) and draws both pictures again; the rectangles do not overlap and are shown in one present. sub_27B2A (the scene suspended) is the statistics screen's; the dice and the class marker bitmaps are read
// when drawn. The sphere and element windows are not given the original's sub_6DD47 / sub_6DCE6 as callbacks directly: a control used in them goes to the rules' Press, which flips the
// button as the GUI does and then calls those callbacks' ports
public sealed class GuiCreationScreen : ICreationScreen
{
    /// <summary>The creation window template.</summary>
    public const int MainWindow = 3011;

    /// <summary>The sphere window template.</summary>
    public const int SphereWindow = 3012;

    /// <summary>The element window template.</summary>
    public const int ElementWindow = 3013;

    /// <summary>The sphere and element windows' top left.</summary>
    public const int SideLeft = 210;

    /// <summary>See <see cref="SideLeft"/>.</summary>
    public const int SideTop = 88;

    // the controls of the sub-windows
    private const int FirstSphere = 0x7F6;
    private const int SphereDim = 0x7F9;
    private const int ElementOpener = 0x7FE;
    private const int FirstElement = 0x7FA;
    private const int LastElement = 0x7FD;
    private const int ElementClose = 0x7FF;

    // the interface table's pictures
    private const int BackgroundPiece = 1;
    private const int RacePieceBase = 0x12;

    // the pictures
    private const int ClassMarker = 20047;
    private const int FirstDie = 20048;
    private static readonly int[] PanelIds = [20083, 20084, 20085, 20086, 20087];
    private static readonly (int X, int Y)[] PanelAt = [(135, 19), (0, 0), (129, 70), (208, 0), (210, 88)];
    private const int DieX = 139;
    private const int DieY = 66;
    private const int ClassMarkX = 0xDA;
    private const int RaceX = 50;
    private const int RaceY = 60;
    private const int PortraitX = 145;
    private const int PortraitY = 22;

    // the sheet's data-segment words (the rectangle table DS:0F62 + 8 * i, four words each) and texts
    private const int RectangleTable = 0xF62;
    private const int Rectangles = 10;
    private const int NameFormat = 0xE7A;
    private const int NameText = 0xE83;
    private const int NameX = 4;
    private const int NameY = 125;
    private const int ElementFormat = 0xE11;
    private const int ElementTitle = 0xE1A;
    private const int SphereFormat = 0x10D2;
    private const int SphereTitle = 0x10DB;
    private const int TitleX = 14;
    private const int TitleY = 6;
    private const int SheetTransparent = 0xFF;
    private const int RowOffset = 2;
    private const int PointsOffset = 0x15;

    private readonly GuiStack _stack;
    private readonly GameWorld _world;
    private readonly PartsData _data;
    private readonly ushort[] _subs = new ushort[Rectangles];
    private readonly ushort[] _backups = new ushort[Rectangles];
    private readonly ushort[] _panel = new ushort[2];
    private readonly ushort[] _strip = new ushort[2];
    private readonly ushort[] _field = new ushort[2];
    private readonly SheetNames _names;
    private readonly SheetNumbers _numbers;
    private readonly SheetClasses _classes;
    private readonly ExperienceLine _experience;
    private readonly DamageLine _damage;
    private bool _surfaces;
    private bool _shown;

    /// <summary>The screen over a stack and a world.</summary>
    /// <param name="stack">the GUI stack (made with the executable's data: <see cref="GuiStackOptions.Parts"/>)</param>
    /// <param name="world">the world whose party gets the character</param>
    /// <param name="data">the executable's data (the sheet's texts and the rectangle table)</param>
    /// <param name="tables">the executable's creation tables (the experience line)</param>
    public GuiCreationScreen(GuiStack stack, GameWorld world, PartsData data, CreationTables tables)
    {
        _stack = stack ?? throw new ArgumentNullException(nameof(stack));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _data = data ?? throw new ArgumentNullException(nameof(data));
        ArgumentNullException.ThrowIfNull(tables);
        _names = new SheetNames(data);
        _numbers = new SheetNumbers(data);
        _classes = new SheetClasses(data);
        _experience = new ExperienceLine(tables) { ModeSource = () => world.Mode };
        _damage = new DamageLine(world);
    }

    /// <summary>The creation rules this screen shows; set before the screen is opened.</summary>
    public CharacterCreation? Creation { get; set; }

    /// <summary>The creation window, or null.</summary>
    public GuiOpenWindow? Window { get; private set; }

    /// <summary>The sphere window, or null.</summary>
    public GuiOpenWindow? Sphere { get; private set; }

    /// <summary>The element window, or null.</summary>
    public GuiOpenWindow? Element { get; private set; }

    // the stack draws on the shown page, so the software cursor is taken off the page while a routine draws on it and put back after (the original draws on the working page and shows it
    // with the cursor at the display exchange)
    private void Page(Action draw)
    {
        _stack.Cursor.EraseIfPagesAgree();
        try
        {
            draw();
        }
        finally
        {
            _stack.Cursor.DrawIfPagesAgree();
        }
    }

    // the window opener shows the wait cursor on the shown page and the window is drawn over it; the cursor is off the page while a window opens
    private GuiOpenWindow? OpenQuiet(int template, int x, int y, Func<GuiMessage, int> callback)
    {
        var cursor = _stack.Cursor;
        cursor.EraseIfPagesAgree();
        cursor.DrawLocked++;
        try
        {
            return _stack.OpenWindow(template, x, y, callback);
        }
        finally
        {
            cursor.DrawLocked--;
            _stack.CursorImages.Select(GuiCursorResource.Default, 1);
        }
    }

    private CharacterCreation Rules => Creation ?? throw new InvalidOperationException("The creation rules are not set.");

    private IWindowCanvas Canvas => _stack.Inventory.Canvas(Window ?? throw new InvalidOperationException("The creation window is not open."));

    private int Slot => _world.Inventory.State.SelectedActor;

    /// <inheritdoc />
    public void Changed()
    {
    }

    /// <inheritdoc />
    // orig: sub_3A8EA exe 0x2FCEA (window, control, state)
    public void ControlState(int control, int state)
    {
        var window = control switch
        {
            >= FirstSphere and <= SphereDim or ElementOpener => Sphere,
            >= FirstElement and <= LastElement or ElementClose => Element,
            _ => Window,
        };
        if (window is null || window.Controls.SetState(control, state) != 0)
        {
            return;
        }
        // orig: a window that is shown draws the button again (the near routine 0x426 with mode 2 when the window flags +0x9E hold 8 or 0x10)
        _stack.RedrawShownButton(window, control);
    }

    /// <inheritdoc />
    public void WindowOpening(int slot, bool isNew)
    {
        _ = (slot, isNew);
        CloseWindows();
        _shown = false;
        _stack.Colors.Set(5, 0x34);
        Page(() => _stack.Inventory.Pieces.Draw(BackgroundPiece, 0, 0, 0));
        Window = OpenQuiet(MainWindow, 0, 0, MainCallback) ?? throw new InvalidOperationException("The creation window could not be opened.");
        _stack.KeyTarget.Window = Window;
        _stack.Dispatcher.SetGlobalHandler(MainCallback);
        for (var i = 0; i < PanelIds.Length; i++)
        {
            var (id, at) = (PanelIds[i], PanelAt[i]);
            Page(() => _stack.Inventory.DrawPicture(id, CentredBitmap.AtPoint, at.X, at.Y));
        }
        MakeSurfaces();
    }

    /// <inheritdoc />
    public void DrawDie(int die)
    {
        if (_stack.Resources.LoadGuiBitmap("BMP ", (uint)(FirstDie + Math.Clamp(die, 0, 10))) is { } bitmap)
        {
            Page(() => _stack.Drawing.DrawBitmap(_stack.Inventory.Page, DieX, DieY, 0, bitmap, 0));
        }
    }

    /// <inheritdoc />
    public void OpeningPictures()
    {
        DrawPictures();
        var colours = _stack.Inventory.Colours;
        Page(() => Canvas.FormatText(NameX, NameY, _data.Text(NameFormat), 0, SheetTransparent, 0xFE, 0x34, 0x14, colours.Shade, _data.Text(NameText)));
    }

    /// <inheritdoc />
    public void PicturesChanged()
    {
        // orig: the portrait panel DS:0E8C -> DS:0E8A and the strip DS:0E90 -> DS:0E8E
        Page(() =>
        {
            _stack.Canvases.Copy((short)_panel[1], (short)_panel[0]);
            _stack.Canvases.Copy((short)_strip[1], (short)_strip[0]);
        });
        DrawPictures();
    }

    private void DrawPictures()
    {
        var combat = Rules.ScratchCombat;
        var picture = combat[0x18] | combat[0x19] << 8;
        Page(() =>
        {
            _stack.Inventory.Pieces.DrawCentred(picture + RacePieceBase, RaceX, RaceY, 0);
            new PortraitBox(_stack.Inventory.Pieces).Draw(combat, PortraitX, PortraitY);
        });
    }

    /// <inheritdoc />
    // C: the box draws its lines over what is there and its frame only when the first visible line changes; the page behind the old text is put back first, as the field's
    // repaint (sub_3D896 / sub_3D914, ported) does
    public void WriteName(string name)
    {
        var window = Window ?? throw new InvalidOperationException("The creation window is not open.");
        if (_surfaces && _field[1] != 0)
        {
            Page(() => _stack.Canvases.Copy((short)_field[1], (short)_field[0]));
        }
        _stack.Manager.SetEditText(window, NameControl, System.Text.Encoding.Latin1.GetBytes(name));
    }

    /// <inheritdoc />
    public string? ReadName()
    {
        if (Window is null)
        {
            return null;
        }
        var buffer = new byte[16];
        return _stack.Manager.GetEditText(Window, NameControl, buffer, 15) < 0 ? null : TextOf(buffer);
    }

    private const int NameControl = 0xFA3;

    private static string TextOf(byte[] buffer)
    {
        var end = Array.IndexOf(buffer, (byte)0);
        return System.Text.Encoding.Latin1.GetString(buffer, 0, end < 0 ? buffer.Length : end);
    }

    /// <inheritdoc />
    public void SheetFrame() => Page(DrawSheetFrame);

    private void DrawSheetFrame()
    {
        var canvas = Canvas;
        var (x, y) = (_data.Word(RectangleTable), _data.Word(RectangleTable + 2));
        _names.AbilityLabels(canvas, x - 0x17, y - RowOffset);
        CreationSheet.Bullets((short)(x - 0x1E), (short)y, 1, (short)canvas.ShadeColor, (left, top, right, bottom, colour) => canvas.FillRectangle(left, top, right, bottom, colour));
        // orig: sub_6F48F exe 0x65C3F (ovl_168 asm, before 0x0444 + 0x40): 421D:00B6 (word[0xF72] - 7, word[0xF74], word[0xF92] - 7, word[0xF94], 1): the alignment's rectangle (2) and
        // the hit points' (6), only x moved; the screen witness of oracle/contracts/sweeps/creations/creation-halfling-cleric-x2 shows the squares beside those two lines
        var (secondX, secondY) = (Rectangle(2, 0), Rectangle(2, 1));
        var (thirdX, thirdY) = (Rectangle(6, 0), Rectangle(6, 1));
        SheetMarkers.Draw(canvas, secondX - 7, secondY, thirdX - 7, thirdY, 1);
    }

    /// <inheritdoc />
    public void DrawClassMark(int cls, int y)
    {
        if (_stack.Resources.LoadGuiBitmap("BMP ", ClassMarker) is { } bitmap)
        {
            Page(() => _stack.Drawing.DrawBitmap(_stack.Inventory.Page, ClassMarkX, y, 0, bitmap, 1));
        }
    }

    /// <inheritdoc />
    public void SheetPart(CreationSheetPart part)
    {
        if (Window is not null)
        {
            Page(() => DrawPart(part));
        }
    }

    private void DrawPart(CreationSheetPart part)
    {
        var canvas = Canvas;
        var scratch = Rules.Scratch;
        var combat = Rules.ScratchCombat;
        switch (part)
        {
            case CreationSheetPart.Abilities:
                _numbers.AbilityRows(canvas, combat, () => Restore(0), Rectangle(0, 0), Rectangle(0, 1));
                return;
            case CreationSheetPart.GenderAndRace:
                Restore(1);
                _names.GenderAndRace(canvas, scratch, Rectangle(1, 0), Rectangle(1, 1) - RowOffset);
                return;
            case CreationSheetPart.Alignment:
                Restore(2);
                _names.Alignment(canvas, scratch, Rectangle(2, 0), Rectangle(2, 1) - RowOffset);
                return;
            case CreationSheetPart.Classes:
                Restore(3);
                _classes.Names(canvas, scratch, Rectangle(3, 0), Rectangle(3, 1) - RowOffset);
                return;
            case CreationSheetPart.Levels:
                Restore(4);
                _classes.Levels(canvas, scratch, Rectangle(4, 0), Rectangle(4, 1) - RowOffset);
                return;
            case CreationSheetPart.Experience:
                Restore(5);
                _experience.Draw(canvas, scratch, Rectangle(5, 0), Rectangle(5, 1) - RowOffset);
                return;
            case CreationSheetPart.HitPoints:
                Restore(6);
                _numbers.HitPoints(canvas, scratch, combat, Rectangle(6, 0) + PointsOffset, Rectangle(6, 1) - RowOffset, SheetTransparent);
                return;
            case CreationSheetPart.PsionicPoints:
                Restore(7);
                _numbers.PsionicPoints(canvas, scratch, combat, Rectangle(7, 0) + PointsOffset, Rectangle(7, 1) - RowOffset, SheetTransparent);
                return;
            case CreationSheetPart.ArmourClass:
                Restore(8);
                _numbers.ArmourClass(canvas, _world.Rules.ArmorClass(Slot, Slot, false), Rectangle(8, 0), Rectangle(8, 1) - RowOffset);
                return;
            case CreationSheetPart.Damage:
                Restore(9);
                _damage.Draw(canvas, Rectangle(9, 0), Rectangle(9, 1) - RowOffset);
                return;
        }
    }

    /// <inheritdoc />
    // orig: sub_711C7 exe 0x67BD7 and sub_6DB34 exe 0x640E4: an old window of the kind is freed (sub_368F1), the new one made at (210, 88) with its callback, its title written in the colours
    // 0 -> 0xFF, 0xFE -> 0xFE, 0x14 -> 0x3C and the font's colours put back (0xFE -> 0x34, 0x14 -> DS:3270), the arrow cursor chosen
    public void SubWindow(CreationSubWindow which, bool open)
    {
        var current = which == CreationSubWindow.Sphere ? Sphere : Element;
        if (current is not null)
        {
            _stack.Manager.CloseWindow(current);
            if (which == CreationSubWindow.Sphere)
            {
                Sphere = null;
            }
            else
            {
                Element = null;
            }
        }
        if (!open)
        {
            return;
        }
        var sphere = which == CreationSubWindow.Sphere;
        var window = OpenQuiet(sphere ? SphereWindow : ElementWindow, SideLeft, SideTop, sphere ? SphereCallback : ElementCallback)
            ?? throw new InvalidOperationException("The creation sub-window could not be opened.");
        var colours = _stack.Inventory.Colours;
        Page(() => _stack.Inventory.Canvas(window).FormatText(TitleX, TitleY, _data.Text(sphere ? SphereFormat : ElementFormat), 0, SheetTransparent, 0xFE, 0xFE, 0x14, 0x3C,
            _data.Text(sphere ? SphereTitle : ElementTitle)));
        _stack.Text.RemapFontColor(0xFE, 0x34);
        _stack.Text.RemapFontColor(0x14, colours.Shade);
        _stack.CursorImages.Select(GuiCursorResource.Default, 1);
        if (sphere)
        {
            Sphere = window;
        }
        else
        {
            Element = window;
        }
    }

    /// <inheritdoc />
    // orig: sub_71403 exe 0x67413 (the display exchange); the arrow cursor sub_6C103 (0x11771) ends the open
    public void Present()
    {
        _stack.Display.Present();
        if (!_shown)
        {
            _shown = true;
            _stack.CursorImages.Select(GuiCursorResource.Default, 1);
        }
    }

    /// <inheritdoc />
    public void WindowClosing() => CloseWindows();

    // ---- the window callbacks

    // orig: sub_6FA5E exe 0x6620E, also the global handler (sub_3572A)
    private int MainCallback(GuiMessage message) => Creation is null ? 0 : Creation.Callback(message.ToArray());

    // orig: sub_6DD47 exe 0x642F7
    private int SphereCallback(GuiMessage message) => SubCallback(message, true);

    // orig: sub_6DCE6 exe 0x64296
    private int ElementCallback(GuiMessage message) => SubCallback(message, false);

    private int SubCallback(GuiMessage message, bool sphere)
    {
        if (Creation is null)
        {
            return 0;
        }
        if (message.Event == GuiEvent.Control && message.ControlId is >= FirstSphere and <= ElementClose)
        {
            Creation.Press(message.ControlId);
            return 0;
        }
        var words = message.ToArray();
        return sphere ? Creation.SphereCallback(words) : Creation.ElementCallback(words);
    }

    // ---- the surfaces

    private int Rectangle(int index, int word) => _data.Word(RectangleTable + index * 8 + word * 2);

    // the saved background of a part: the backup copied over its sub-surface of the page
    // orig: sub_2D163 (the backup, the sub-surface)
    private void Restore(int index) => _stack.Canvases.Copy((short)_backups[index], (short)_subs[index]);

    // orig: sub_6F48F: sub_1C02D (the page, the rectangle), sub_1BFA8 (the rectangle), sub_2D163 (the sub-surface to the copy), for the portrait panel, the strip and the table's ten
    private void MakeSurfaces()
    {
        var surfaces = _stack.Surfaces;
        var page = (ushort)_stack.Inventory.Page;
        (ushort Sub, ushort Backup) Make(int left, int top, int right, int bottom)
        {
            var sub = surfaces.CreateSub(page, (short)left, (short)top, (short)right, (short)bottom);
            var backup = surfaces.Create((short)left, (short)top, (short)right, (short)bottom);
            _stack.Canvases.Copy((short)sub, (short)backup);
            return (sub, backup);
        }
        _surfaces = true;
        (_panel[0], _panel[1]) = Make(135, 19, 176, 52);
        // orig: sub_1C02D(1, 0, 0x0070005A): the race picture's area (0, 0) to (90, 112) (the dword's high word is the bottom, 0x70); the screen witness of
        // oracle/contracts/sweeps/creations/creation-halfling-cleric-x2 shows the old picture gone behind the new one after a picture step
        (_strip[0], _strip[1]) = Make(0, 0, 90, 112);
        var box = Window?.Controls.Find(GuiControlTag.Ebox, NameControl);
        if (box is not null)
        {
            (_field[0], _field[1]) = Make(box.Left, box.Top, box.Left + box.Width - 1, box.Top + box.Height - 1);
        }
        for (var i = 0; i < Rectangles; i++)
        {
            (_subs[i], _backups[i]) = Make(Rectangle(i, 0), Rectangle(i, 1), Rectangle(i, 2), Rectangle(i, 3));
        }
    }

    // orig: sub_6FCEC: sub_29D26 (0), sub_2D205 for the surfaces, sub_6BC8F for the windows (DS:0EA2, DS:0EA6, DS:11A4), sub_3572A / sub_3575A / sub_35742 (0)
    private void CloseWindows()
    {
        if (Window is null && Sphere is null && Element is null && !_surfaces)
        {
            return;
        }
        _stack.SetInputMode(0);
        if (_surfaces)
        {
            foreach (var handle in _panel.Concat(_strip).Concat(_field).Concat(_subs).Concat(_backups))
            {
                if (handle != 0)
                {
                    _stack.Surfaces.Release((short)handle);
                }
            }
            _surfaces = false;
        }
        foreach (var window in new[] { Sphere, Element, Window })
        {
            if (window is not null)
            {
                _stack.Manager.CloseWindow(window);
            }
        }
        (Sphere, Element, Window) = (null, null, null);
        _stack.Dispatcher.SetGlobalHandler(null);
        _stack.Dispatcher.SetSceneCallback(null);
        _stack.Dispatcher.SetIdleCallback(null);
    }
}
