using System.Buffers.Binary;
using System.Text;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.World;
using DarkSun.Core.Frontend;

namespace DarkSun.Presentation;

/// <summary>One control of a window template: its kind tag, its resource id and where it sits in the window.</summary>
public sealed record GuiControl(string Tag, int Id, int X, int Y);

/// <summary>A window template (RESOURCE.GFF WIND): its size and its controls in the order the window creates them.</summary>
public sealed record GuiWindow(int Id, int Width, int Height, IReadOnlyList<GuiControl> Controls);

/// <summary>A control resource (BUTN, APFM, EBOX): its size, the ICON that draws a button and a button's label.</summary>
public sealed record GuiControlDef(string Tag, int Id, int Width, int Height, int IconId, string Label);

/// <summary>
/// The window templates and control resources of the game's own GUI, and the images the character screens draw: RESOURCE.GFF's WIND, BUTN, APFM, ICON
/// and BMP chunks, the portraits of GPLDATA.GFF and the item icons of SEGOBJEX.GFF, read as they are asked for.
/// </summary>
// orig: the window resources WIND 0x2CEC (statistics), 0x34BC (character inventory), 0x34BD (six-cell container), 0x3C8E (item details); the control resources
// BUTN / APFM / EBOX; an item's icon is the word at +12 of its OJFF definition (sub_7B837 exe 0x72B47: resource 'OJFF', id = -item external id)
// UNCERTAIN: the WIND layout is read from the bytes: size at +0xBE / +0xC0, the control count at +0xF3 and 30-byte records from +0x105 (tag at +4, id at
// +8, x at +12, y at +14); the control resources: size at +0x28 / +0x2A, the ICON id of a button at +0x64, its label at +0x6D (length byte, text)
public sealed class GuiArt
{
    private const int WindowWidth = 0xBE;
    private const int WindowHeight = 0xC0;
    private const int WindowCount = 0xF3;
    private const int WindowFirst = 0x105;
    private const int Record = 30;
    private const int ControlWidth = 0x28;
    private const int ControlHeight = 0x2A;
    private const int ControlIcon = 0x64;
    private const int ControlLabel = 0x6D;
    private const int IconWord = 12;

    private static readonly GffTag WindowType = GffTag.Parse(GuiControlTag.Window);

    private readonly GffArchive _resource;
    private readonly GffArchive _gpl;
    private readonly GffArchive[] _objects;
    private readonly Dictionary<int, GuiWindow?> _windows = [];
    private readonly Dictionary<(string, int), GuiControlDef?> _controls = [];
    private readonly Dictionary<(string, int), Bitmap?> _bitmaps = [];
    private readonly Dictionary<(string, int, int), IndexedImage?> _images = [];
    private readonly Dictionary<int, int> _icons = [];

    private GuiArt(GffArchive resource, GffArchive gpl, GffArchive[] objects)
    {
        (_resource, _gpl, _objects) = (resource, gpl, objects);
        Font = Font.Read(resource.ReadChunk(Font.FontType, Font.UiFontId) ?? throw new InvalidDataException("RESOURCE.GFF has no FONT/100."));
    }

    /// <summary>The UI font.</summary>
    public Font Font { get; }

    /// <summary>RESOURCE.GFF, for the screens that run on the GUI stack (<c>GuiGameResources</c>) over the same art.</summary>
    public GffArchive Resource => _resource;

    /// <param name="resource">RESOURCE.GFF</param>
    /// <param name="gpl">GPLDATA.GFF (the portraits)</param>
    /// <param name="objects">the archives with the object definitions and item bitmaps (SEGOBJEX.GFF, then the others)</param>
    public static GuiArt Load(GffArchive resource, GffArchive gpl, params GffArchive[] objects)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(gpl);
        return new GuiArt(resource, gpl, objects);
    }

    /// <summary>A window template, or null when the game has none with that id.</summary>
    public GuiWindow? Window(int id)
    {
        if (!_windows.TryGetValue(id, out var window))
        {
            _windows[id] = window = ReadWindow(id);
        }
        return window;
    }

    private GuiWindow? ReadWindow(int id)
    {
        if (_resource.ReadChunk(WindowType, id) is not { } d || d.Length < WindowFirst)
        {
            return null;
        }
        var count = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(WindowCount));
        var first = WindowFirst + d[WindowCount - 1];
        var controls = new List<GuiControl>();
        for (var k = 0; k < count && first + (k + 1) * Record <= d.Length; k++)
        {
            var at = first + k * Record;
            controls.Add(new GuiControl(Encoding.Latin1.GetString(d, at + 4, 4), BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(at + 8)),
                BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at + 12)), BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at + 14))));
        }
        return new GuiWindow(id, BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(WindowWidth)), BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(WindowHeight)), controls);
    }

    /// <summary>A control resource, or null.</summary>
    public GuiControlDef? Control(string tag, int id)
    {
        if (!_controls.TryGetValue((tag, id), out var control))
        {
            var d = _resource.ReadChunk(GffTag.Parse(tag), id);
            control = d is null || d.Length < ControlIcon + 2 ? null : new GuiControlDef(tag, id,
                BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(ControlWidth)), BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(ControlHeight)),
                BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(ControlIcon)), Label(d));
            _controls[(tag, id)] = control;
        }
        return control;
    }

    private static string Label(byte[] d)
    {
        if (d.Length <= ControlLabel)
        {
            return "";
        }
        var length = d[ControlLabel];
        return length is > 0 and < 32 && ControlLabel + 1 + length <= d.Length && d.AsSpan(ControlLabel + 1, length).ToArray().All(b => b is >= 0x20 and < 0x7F)
            ? Encoding.Latin1.GetString(d, ControlLabel + 1, length) : "";
    }

    /// <summary>One frame of an ICON or BMP resource of RESOURCE.GFF, or null.</summary>
    public IndexedImage? Image(string type, int id, int frame = 0)
    {
        if (!_images.TryGetValue((type, id, frame), out var image))
        {
            if (!_bitmaps.TryGetValue((type, id), out var bitmap))
            {
                var bytes = _resource.ReadChunk(GffTag.Parse(type), id);
                _bitmaps[(type, id)] = bitmap = bytes is null ? null : Bitmap.Read(bytes);
            }
            _images[(type, id, frame)] = image = bitmap?.Frame(frame)?.ToImage();
        }
        return image;
    }

    /// <summary>Portrait n of GPLDATA.GFF, or null.</summary>
    // orig: the portrait loader sub_85F7F (overlay 185)
    public IndexedImage? Portrait(int number) =>
        _gpl.ReadChunk(Bitmap.PortraitType, number) is { } port ? Bitmap.Read(port).Frame(0)?.ToImage() : null;

    /// <summary>The icon of an item by its external id (negative: an object definition), or null.</summary>
    // orig: sub_7B837 exe 0x72B47: the 'OJFF' resource -id, its word at +12
    // orig: sub_933D1 exe 0x8C2F1 (mapped by the gap audit: this reproduces it)
    public IndexedImage? ItemIcon(int externalId)
    {
        if (!_icons.TryGetValue(externalId, out var bitmap))
        {
            bitmap = 0;
            foreach (var archive in _objects)
            {
                if (archive.ReadChunk(ObjectDefinition.DefinitionType, Math.Abs(externalId)) is { Length: ObjectDefinition.Size } definition)
                {
                    bitmap = BinaryPrimitives.ReadUInt16LittleEndian(definition.AsSpan(IconWord));
                    break;
                }
            }
            _icons[externalId] = bitmap;
        }
        if (bitmap == 0)
        {
            return null;
        }
        if (!_images.TryGetValue(("OBJ", bitmap, 0), out var image))
        {
            var bytes = _objects.Select(a => a.ReadChunk(Bitmap.BitmapType, bitmap)).FirstOrDefault(b => b is not null);
            _images[("OBJ", bitmap, 0)] = image = bytes is null ? null : Bitmap.Read(bytes).Frame(0)?.ToImage();
        }
        return image;
    }
}
