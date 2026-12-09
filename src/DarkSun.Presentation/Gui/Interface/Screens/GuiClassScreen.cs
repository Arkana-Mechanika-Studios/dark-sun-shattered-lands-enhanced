using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Presentation.Gui.Interface.Screens;

/// <summary>
/// The class selection window on the GUI stack (window 0x445E at (0x49, 0x29)): the Core's class window opened over the stack's window opener with the sheet of the member (the points, the portrait, the
/// scores, the alignment, the class levels, the class line and the experience) drawn from the executable's data, and the rule that gives the member the class.
/// </summary>
// orig: overlay 196: the opener sub_8DE77 (ClassWindow.Open, far 430A:0039), its message callback sub_8E2EF (ClassWindow.Callback), the closer sub_8E3CF and the adder
// sub_8E430 exe 0x86C80 (PartyClassAdder); the portrait menu that asks for it is sub_79821 (HudCallbacks.Portrait); tests: GuiClassScreenTests
// DIVERGENCE: the sheet's scratch records are a creation of its own (the experience line reads them), not the creation screen's; the window runs its own poll loop as the original does, on the host's modal
// message source (a hidden host answers the escape key, which closes it); the scene is suspended while it is up when it was running
public sealed class GuiClassScreen
{
    private readonly GameWorld _world;
    private readonly ClassWindowServices _services;

    /// <summary>The class window over a stack, a world and the party's character rules.</summary>
    /// <param name="stack">the GUI stack the window is on</param>
    /// <param name="world">the world whose member takes the class</param>
    /// <param name="characters">the host's rules (the creation tables and the adder)</param>
    /// <param name="services">the party screens' opener services</param>
    /// <param name="poll">the modal poll the window waits on</param>
    /// <param name="spells">opens the spell screen of a slot (the window returns to the screen the member was on)</param>
    /// <param name="effects">opens the effect screen of a slot</param>
    /// <param name="statistics">opens the statistics screen of a slot</param>
    /// <param name="inventory">opens the character inventory of a slot</param>
    public GuiClassScreen(GuiStack stack, GameWorld world, GuiInterfaceCharacters characters, ScreenOpenServices services, GuiPollMessage poll, Action<short> spells, Action<short> effects,
        Action<short>? statistics = null, Action<short>? inventory = null)
    {
        ArgumentNullException.ThrowIfNull(stack);
        ArgumentNullException.ThrowIfNull(characters);
        _world = world ?? throw new ArgumentNullException(nameof(world));
        var data = world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");
        var kit = stack.Inventory;
        var tables = characters.Tables;
        var rules = new PartyClassRules(new CharacterRules(world, tables), tables);
        Creation = new CharacterCreation(world, tables) { SphereFlags = world.Spells.Spheres };
        _services = new ClassWindowServices(services, poll, rules.CanTake, new SheetNames(data), new SheetNumbers(data), new SheetClasses(data), new ExperienceLine(tables) { ModeSource = () => world.Mode },
            new PortraitBox(kit.Pieces), new StatisticsLines(world, kit.Pieces), Creation, spells, effects, statistics, inventory);
        world.ClassWindow.ClassAdder = characters.ClassAdder;
        world.ClassWindow.Dispatcher = stack.Dispatcher;
        world.ClassWindow.FlushInput = () => stack.Input.FlushInput();
    }

    /// <summary>The creation whose scratch records the sheet's experience line is drawn from.</summary>
    public CharacterCreation Creation { get; }

    /// <summary>The window as a GUI window while it is open, or null.</summary>
    public GuiOpenWindow? GuiWindow => _world.ClassWindow.GuiWindow is { } window && _world.ClassWindow.IsOpen ? window : null;

    /// <summary>Opens the class selection of a party member and runs it until it is closed; the screen the member was on comes back.</summary>
    /// <param name="member">the party slot</param>
    // orig: sub_8DE77
    public void Open(int member)
    {
        var running = _world.SceneMode == 1;
        if (running)
        {
            _world.SuspendScene();
        }
        _world.Inventory.State.SelectedActor = (short)member;
        _world.ClassWindow.Open(member, _services);
        if (running && _world.Screens.Open == CharacterScreen.None)
        {
            _world.ResumeScene();
        }
    }
}
