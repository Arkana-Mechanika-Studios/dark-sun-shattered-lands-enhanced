using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Objects;
using DarkSun.Core.Text;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Presentation;

/// <summary>
/// The party member's name plate on the right panel: the plate picture at (215, 4) with four centred lines on it: the name, the hit points as "current/maximum", the first
/// condition (or "Okay") and the moves left divided by ten.
/// </summary>
/// <param name="effects">the effect screen, which holds the world, the classification of the effect kinds and the names of the kinds</param>
/// <param name="surfaces">the surface table</param>
/// <param name="canvases">the pixels behind the surfaces</param>
/// <param name="art">RESOURCE.GFF's pictures</param>
/// <param name="panels">the interface panels, whose plate flag the drawing sets</param>
/// <param name="activeActor">the active actor (DS:4979)</param>
// orig: sub_2962B exe 0x1EA2B matched (seg_191f/strict_closure_20261021.c, a member of the unit of sub_2956E); the callees are sub_2D38F (the combatant lookup, ActorFootprint.Character),
// sub_29C30 (IWindowCanvas.DrawText), sub_295F1 (the text width), sub_2D532 (PrintfFormatter), sub_7AB4A (ConditionList.First), sub_1C02D (GraphicsSurfaces.CreateSub), sub_2D163
// (SurfaceCanvases.Copy) and gfx_release_surface (GraphicsSurfaces.Release); tests: NamePlateTests
public sealed class NamePlate(EffectScreen effects, GraphicsSurfaces surfaces, SurfaceCanvases canvases, GuiArt art, InterfacePanels panels, Func<int> activeActor)
{
    /// <summary>The BMP resource of the plate picture.</summary>
    // orig: vm_resource_read(BMP 0x1398), the picture cached in the far pointer DS:17642E (GuiArt.Image's cache here)
    public const int BitmapId = 0x1398;

    private const short Left = 0xD7;
    private const short Top = 4;
    private const short Right = 0x13B;
    private const short Bottom = 0x26;

    private const int NameY = 6;
    private const int HitPointsY = 0xC;
    private const int ConditionY = 0x12;
    private const int MovesY = 0x18;

    // the data-segment texts the plate formats
    private const int UnknownHitPoints = 0xD72;
    private const int HitPointsFormat = 0xD7A;
    private const int NoCondition = 0xD80;
    private const int MovesFormat = 0xD85;

    private const int CharacterBaseHitPointsAt = 8;
    private const byte StatusWithCondition = (byte)DarkSun.Core.World.Combat.CombatStatus.Okay;

    private readonly EffectScreen _effects = effects ?? throw new ArgumentNullException(nameof(effects));
    private readonly GraphicsSurfaces _surfaces = surfaces ?? throw new ArgumentNullException(nameof(surfaces));
    private readonly SurfaceCanvases _canvases = canvases ?? throw new ArgumentNullException(nameof(canvases));
    private readonly GuiArt _art = art ?? throw new ArgumentNullException(nameof(art));
    private readonly InterfacePanels _panels = panels ?? throw new ArgumentNullException(nameof(panels));
    private readonly Func<int> _activeActor = activeActor ?? throw new ArgumentNullException(nameof(activeActor));

    /// <summary>The window the plate's text is written into (the far pointer 38BB:0000); the plate draws nothing without it.</summary>
    public IWindowCanvas? Window { get; set; }

    /// <summary>
    /// Draws the plate on a surface. With the second argument 1 and the surface one of the two screen pages, the plate's rectangle is then copied onto the other page.
    /// </summary>
    /// <param name="surface">the surface drawn on</param>
    /// <param name="both">1 to copy the plate to the other page</param>
    // orig: sub_2962B exe 0x1EA2B matched: no window or no picture returns; DS:0D60 is set; the picture is drawn at (0xD7, 4) and its width centres the lines; the active actor DS:4979
    // must be a combatant with a character (sub_2D38F); the name (combat record +0x28) at y 6; "%d/%d" of the combat record's hit points (+0) and the character's base hit points
    // (+8), or "???/???" when the actor's handle is above 4, at y 12; the first condition's name when the combat record's status byte (+28) is 1 and the condition list (the
    // only-clear kinds) is not empty, else "Okay", at y 18; "Move : %d" of the combatant's moves left divided by ten at y 24; each line centred on the picture: x = (width of
    // the picture - width of the text) / 2 + 0xD7, in the window's text and shade colours; then the plate's rectangle is copied
    // C: the centring is a signed int division; the moves divide as a signed int; the kind passed to the name table is a signed byte
    // DIVERGENCE: the picture is cached by GuiArt, not in a cell. A lookup that fails after the picture was drawn leaves the plate flag set and the picture on the page, as the
    // original does. The name table of the condition kinds is the effect screen's (EffectScreen.Kinds), loaded from the executable; a kind with no name draws the empty text
    public void Draw(short surface, short both)
    {
        if (Window is not { } window)
        {
            return;
        }
        if (_art.Image("BMP ", BitmapId, 0) is not { } plate)
        {
            return;
        }
        var data = _effects.World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");
        _panels.PlateDrawn = 1;
        _canvases.DrawChecked(surface, Left, Top, plate);
        var width = plate.Width;
        var actor = _activeActor();
        var objects = _effects.World.Objects;
        if (ActorFootprint.Character(objects, actor) is not { } character)
        {
            return;
        }
        var combatant = objects.Entry(actor).Index;
        var combat = objects.Pool(ObjectKind.Combatant)!.AsSpan(combatant * objects.Layout.Stride(ObjectKind.Combatant));
        var record = objects.Pool(ObjectKind.Character)!.AsSpan(character * objects.Layout.Stride(ObjectKind.Character));
        Line(window, width, Name(combat), NameY);
        var hitPoints = (short)actor > PartyRoster.Size
            ? data.Text(UnknownHitPoints)
            : PrintfFormatter.Format(data.Text(HitPointsFormat), BinaryPrimitives.ReadInt16LittleEndian(combat), BinaryPrimitives.ReadInt16LittleEndian(record[CharacterBaseHitPointsAt..]));
        Line(window, width, hitPoints, HitPointsY);
        var kind = combat[CombatRecords.Status] == StatusWithCondition
            ? ConditionList.First(_effects.World.Effects?.Table, _effects.KindFlags ?? throw new InvalidOperationException("The effect kind table is not set (EffectScreen.KindFlags)."), (short)actor)
            : 0;
        Line(window, width, kind == 0 ? data.Text(NoCondition) : _effects.KindEntry((sbyte)kind).Name ?? string.Empty, ConditionY);
        Line(window, width, PrintfFormatter.Format(data.Text(MovesFormat), (short)(_effects.World.CombatState.Moves(combatant) / 10)), MovesY);
        if (both != 1 || surface is not (0 or 1))
        {
            return;
        }
        var first = Sub(surface);
        if (first == -1)
        {
            return;
        }
        var second = Sub((short)(1 - surface));
        if (second != -1)
        {
            _canvases.Copy(first, second);
            _surfaces.Release(second);
        }
        _surfaces.Release(first);
    }

    // the plate's rectangle of a page as a sub-surface: -1 when it cannot be made
    private short Sub(short page) => (short)_surfaces.CreateSub((ushort)page, Left, Top, Right, Bottom);

    // one line centred on the picture
    private static void Line(IWindowCanvas window, int width, string text, int y) =>
        window.DrawText(text, (width - window.TextWidth(text)) / 2 + Left, y, window.TextColor, window.ShadeColor);

    private static string Name(ReadOnlySpan<byte> combat)
    {
        var name = combat.Slice(CombatRecords.NameOffset, CombatRecords.NameFieldLength);
        var end = name.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? name : name[..end]);
    }
}
