using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Presentation.Gui.Interface.Screens;

/// <summary>
/// The spell picker (window 0x445C) and the power picker (window 0x445D) on the GUI stack: the windows the party's gaining of a level opens for a preserver who has spells to learn and a psionicist who has
/// powers to pick. The Core's pickers are composed over the stack's window opener and the interface's pictures, their list buttons' callbacks are registered as the handles the buttons carry, and the
/// world's level-up (<see cref="GameWorld.LevelUp"/>) runs them.
/// </summary>
/// <param name="stack">the GUI stack the windows are on</param>
/// <param name="world">the world whose members pick</param>
/// <param name="services">the party screens' opener services</param>
/// <param name="poll">the modal poll the pickers wait on (the host's message source or the stack's)</param>
// orig: the pickers of overlay 196: sub_8CD10 (SpellPicker.Run) and sub_8CF21 (Open), sub_8D69C (PowerPicker.Run) and sub_8D71E (Open), the list buttons'
// callbacks sub_8D0D0 exe 0x85920 and sub_8D... exe 0x86379 (the handles SpellPicker.ButtonCallback and PowerPicker.ButtonCallback), reached from sub_8EF25 / sub_8F066 (PartyLevelUp) through the far
// entries 430A:005C and 430A:0057; tests: GuiPickerScreensTests
// DIVERGENCE: the pickers run their own poll loop as the originals do; a hidden host's loop is its message source's (the escape key, which closes them)
public sealed class GuiPickerScreens
{
    private readonly GameWorld _world;
    private readonly ScreenOpenServices _services;
    private readonly GuiPollMessage _poll;

    /// <summary>The pickers over a stack and a world; the world's <see cref="GameWorld.PickSpells"/> and <see cref="GameWorld.PickPowers"/> run them.</summary>
    public GuiPickerScreens(GuiStack stack, GameWorld world, ScreenOpenServices services, GuiPollMessage poll)
    {
        ArgumentNullException.ThrowIfNull(stack);
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _poll = poll ?? throw new ArgumentNullException(nameof(poll));
        world.SpellPicker.FlushInput = () => stack.Input.FlushInput();
        world.PowerPicker.FlushInput = () => stack.Input.FlushInput();
        var handles = stack.Inventory.Handles;
        handles.Register(SpellPicker.ButtonCallback, world.SpellPicker.ButtonEvent);
        handles.Register(PowerPicker.ButtonCallback, world.PowerPicker.ButtonEvent);
        world.PickSpells = member => world.SpellPicker.Run(member, _services, _poll);
        world.PickPowers = member => world.PowerPicker.Run(member, _services, _poll);
    }

    /// <summary>The window of the open picker (the two share the window pointer 40B0:0000), or null.</summary>
    // the picker keeps its window object after it is taken down; its canvas is what says it is up
    public GuiOpenWindow? Window => _world.PowerPicker.Window is null ? null : _world.PowerPicker.GuiWindow;

    /// <summary>Opens the spell picker of a member without the test the level-up makes (a driving aid and the tests).</summary>
    // orig: sub_8CF21
    public void OpenSpells(int member) => _world.SpellPicker.Open(member, _services);

    /// <summary>Opens the power picker of a member without the test the level-up makes (a driving aid and the tests).</summary>
    // orig: sub_8D71E
    public void OpenPowers(int member) => _world.PowerPicker.Open(member, _services);
}
