using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World;

// The held item's hand-over, the cells' frames and the object menu flags of the inventory screens' small routines (overlays 162, 175, 177).
public sealed partial class GameWorld
{
    private ItemTrade? _itemTrade;
    private CellFrames? _cellFrames;
    private ObjectMenuFlags? _objectMenuFlags;
    private ItemRows? _itemRows;
    private AttackLines? _attackLines;
    private ItemHover? _itemHover;
    private HudText? _hudText;
    private HudHelp? _hudHelp;
    private ContainerWindow? _containerWindow;
    private ActionWindow? _actionWindow;
    private ShopEntry? _shopEntry;
    private StatusText? _statusText;

    /// <summary>Dropping, giving and picking up the held item, and an actor taking an item from another it greets.</summary>
    public ItemTrade ItemTrade => _itemTrade ??= new ItemTrade(this);

    /// <summary>The frames of the character inventory's cells while an item is held.</summary>
    public CellFrames CellFrames => _cellFrames ??= new CellFrames(this);

    /// <summary>The flag byte of the menu an object handle offers.</summary>
    public ObjectMenuFlags ObjectMenu => _objectMenuFlags ??= new ObjectMenuFlags(this, ItemTrade);

    /// <summary>The executable's texts and tables the interface routines read; null until <see cref="LoadExecutableTables"/> or a test sets them.</summary>
    public PartsData? InterfaceData { get; set; }

    /// <summary>The rows that describe an item in a window.</summary>
    public ItemRows ItemRows => _itemRows ??= new ItemRows(this);

    /// <summary>The lines that tell what an actor attacks with.</summary>
    public AttackLines AttackLines => _attackLines ??= new AttackLines(this);

    /// <summary>The text that names the item under the pointer in the character inventory.</summary>
    public ItemHover ItemHover => _itemHover ??= new ItemHover(this);

    /// <summary>The text lines of the main window's party strip.</summary>
    public HudText HudText => _hudText ??= new HudText(this);

    /// <summary>The help line of the main window.</summary>
    public HudHelp HudHelp => _hudHelp ??= new HudHelp(this, HudText);

    /// <summary>The message handler of the six-cell container window.</summary>
    public ContainerWindow ContainerWindow => _containerWindow ??= new ContainerWindow(this);

    /// <summary>The object action window's lifetime: the window and its target.</summary>
    public ActionWindow ActionWindow => _actionWindow ??= new ActionWindow(this);

    /// <summary>The status line under a party member's portrait.</summary>
    public StatusText StatusText => _statusText ??= new StatusText(this);

    /// <summary>The service of the Shop script opcode.</summary>
    public ShopEntry ShopEntry => _shopEntry ??= new ShopEntry(this);

    /// <summary>Shop: opens the selected member's inventory with the object a selector names as the counterpart.</summary>
    // orig: the service of sub_74012 (ShopEntry.Open)
    public void Shop(int selector) => ShopEntry.Open(selector);
}
