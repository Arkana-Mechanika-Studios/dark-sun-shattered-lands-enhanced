using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.Resting;

namespace DarkSun.Core.World;

// The inventory and character screens, item use, rest and traps (port order step 6).
public sealed partial class GameWorld
{
    private CharacterInventory? _inventory;
    private ContainerInventory? _containers;
    private ItemUse? _itemUse;
    private Rest? _rest;
    private Traps? _traps;
    private CharacterScreens? _screens;

    /// <summary>The character inventory's operations and the screens' state.</summary>
    public CharacterInventory Inventory => _inventory ??= new CharacterInventory(this);

    /// <summary>The six-cell container window.</summary>
    public ContainerInventory Containers => _containers ??= new ContainerInventory(this);

    /// <summary>Item details and activation.</summary>
    public ItemUse ItemUse => _itemUse ??= new ItemUse(this);

    /// <summary>Resting the party.</summary>
    public Rest Rest => _rest ??= new Rest(this);

    /// <summary>Traps.</summary>
    public Traps Traps => _traps ??= new Traps(this);

    /// <summary>The character screens' lifecycle and routing.</summary>
    public CharacterScreens Screens => _screens ??= new CharacterScreens(this);
}
