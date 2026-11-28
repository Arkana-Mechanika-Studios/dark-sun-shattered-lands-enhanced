using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Presentation.Gui.Inventory;

/// <summary>What the item details panel and the item description window get from the resources and the window system of the stack.</summary>
/// <param name="kit">the kit of the stack</param>
/// <param name="world">the world whose item records name the pictures</param>
// orig: sub_933D1 exe 0x8C2F1 (an item's large bitmap: the BMP the record's word +12 names, else the one its OJFF definition (-external id) names, stored back into the record),
// vm_resource_read('ICON', id) and ('NIPS', id: the chunk tag the file spells SPIN, as the dword 0x4E495053 stored little-endian), sub_6BCD2 exe 0x62182 (WindowOpener.Open) and sub_6BD48 exe 0x621F8 (GuiControls.SetControlData) of overlay 165, sub_29D26 exe 0x1F126;
// tests: GuiInventoryCanvasTests
// DIVERGENCE: the callback of a control is the user-field handle of the original's function (DetailsHandle, the exe offset of sub_92390); the handler a mouse event reaches through
// that field is the notification handler table of the stack's manager (GuiManager.NotificationHandlers), which resolves it through the kit's handle table (GuiHandleTable)
public sealed class GuiItemDetailsHost(GuiInventoryKit kit, GameWorld world) : IItemDetailsHost
{
    /// <summary>The exe offset of the item details callback sub_92390, the value its controls hold in their user fields.</summary>
    public const uint DetailsHandle = 0x8B2B0;

    private const int WordAt = 12;
    private const string TextTag = "SPIN";
    private const int DescriptionWindow = 0x3C8F;

    private readonly GuiInventoryKit _kit = kit ?? throw new ArgumentNullException(nameof(kit));
    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>Makes the details handle resolve to the world's details callback (sub_92390) in the stack's handle table.</summary>
    // orig: the far pointer in the user field of the details controls, called by the window manager's notifications (sub_39220)
    internal void RegisterHandle() => _kit.Handles.Register(DetailsHandle, message => _world.ItemUse.DetailsCallback(Words(message)));

    /// <inheritdoc />
    public IPieceBitmap? ItemPicture(int item)
    {
        var record = _world.CombatRecords.Item(item);
        var id = (short)-CombatRecords.Word(record, CombatRecords.ItemId);
        if (CombatRecords.Word(record, WordAt) != 0 && _kit.Resources.ReadBitmap((ushort)CombatRecords.Word(record, WordAt), false) is { } named)
        {
            return named;
        }
        if (_world.Containers.Resources?.Read(ResourceKind.Definition, id) is not { Length: >= WordAt + 2 } definition)
        {
            return null;
        }
        var bitmap = definition[WordAt] | definition[WordAt + 1] << 8;
        var picture = _kit.Resources.ReadBitmap(bitmap, false);
        CombatRecords.SetWord(record, WordAt, (short)bitmap);
        return picture;
    }

    /// <inheritdoc />
    public IPieceBitmap? Icon(int id) =>
        _kit.Stack.Resources.LoadGuiBitmap(GuiControlTag.Icon, (uint)id) is { } icon ? new GuiPieceBitmap(_kit, icon, icon.FrameCount) : null;

    /// <inheritdoc />
    public string? Description(int id)
    {
        if (_kit.Stack.Resources.Chunk(TextTag, id) is not { } bytes)
        {
            return null;
        }
        var end = Array.IndexOf(bytes, (byte)0);
        return Encoding.Latin1.GetString(bytes, 0, end < 0 ? bytes.Length : end);
    }

    /// <inheritdoc />
    public void SetMode(int mode) => _kit.Stack.SetInputMode(mode);

    /// <inheritdoc />
    // orig: sub_6BCD2(0x3C8F, 0x380056, sub_92390)
    public IWindowCanvas OpenDescriptionWindow(int x, int y)
    {
        var window = _kit.Stack.OpenWindow(DescriptionWindow, x, y, message => _world.ItemUse.DetailsCallback(Words(message)))
            ?? throw new InvalidOperationException("The item description window could not be opened.");
        return _kit.Canvas(window);
    }

    /// <inheritdoc />
    public void SetControlCallback(IWindowCanvas window, int control, int mask)
    {
        ArgumentNullException.ThrowIfNull(window);
        GuiControls.SetControlData(window.Controls, control, DetailsHandle, mask);
    }

    private static short[] Words(GuiMessage message) => [.. message.ToArray().Select(word => (short)word)];
}
