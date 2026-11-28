namespace DarkSun.Core.World.Inventory;

/// <summary>What the item details panel and the item description window get from the resources and the window system.</summary>
// orig: sub_933D1 exe 0x8C2F1 (GuiArt.ItemIcon: an item's large bitmap), vm_resource_read('ICON', id) and ('NIPS', id), sub_6BCD2 (the window creation) and sub_6BD48 (a control's callback) of overlay 165, sub_29D26 exe 0x1F126
public interface IItemDetailsHost
{
    /// <summary>The large bitmap of an item (its object's bitmap, or the one its record names), or null when there is none.</summary>
    // orig: sub_933D1 exe 0x8C2F1
    IPieceBitmap? ItemPicture(int item);

    /// <summary>An ICON resource (the frame behind a small item picture, the pictures of scripted items), or null when it cannot be read.</summary>
    // orig: vm_resource_read(0x4E4F4349 = 'ICON', id)
    IPieceBitmap? Icon(int id);

    /// <summary>The text of a NIPS resource, or null when it cannot be read.</summary>
    // orig: vm_resource_read(0x4E495053 = 'NIPS', id) into a 200-byte buffer after a five-byte indent
    string? Description(int id);

    /// <summary>Sets the interface mode (the ten GUI colours and the font remap).</summary>
    // orig: sub_29D26 exe 0x1F126
    void SetMode(int mode);

    /// <summary>Opens the item description window (window 0x3C8F) at a position; its messages go to the item details callback (<see cref="ItemUse.DetailsCallback"/>).</summary>
    // orig: sub_6BCD2(0x3C8F, 0x380056, sub_92390): the position is the dword 0x380056
    // C: sub_6BCD2 passes the low word to sub_3617E as x: 0x56 is x and 0x38 y
    IWindowCanvas OpenDescriptionWindow(int x, int y);

    /// <summary>Sets the callback of a control of a window (to the item details callback) with a mask of the events it takes.</summary>
    // orig: sub_6BD48(window, control, sub_92390, mask)
    void SetControlCallback(IWindowCanvas window, int control, int mask);
}
