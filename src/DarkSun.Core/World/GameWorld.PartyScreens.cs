using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World;

// The party controls, skills and secondary screens (gap-audit work "party"): a file of its own so the world's other files stay the project lead's.
public sealed partial class GameWorld
{
    private SpellScreenRules? _spellScreens;
    private PartyActionTable? _actionTable;
    private SecondaryOwnerCells? _secondaryCells;
    private QuickSpellPanel? _quickSpells;
    private CommandBarWindow? _commandBar;
    private EffectScreen? _effectScreen;
    private ScreenWindow? _screenWindow;
    private PopupButtonMenu? _popupMenu;
    private StatisticsHover? _statisticsHover;
    private SpellScreenState? _spellScreenState;
    private SpellScreenView? _spellScreenView;
    private ClassWindow? _classWindow;
    private PowerPicker? _powerPicker;
    private SpellPicker? _spellPicker;
    private SpellScreenWindow? _spellWindow;

    /// <summary>The rules of the spell and psionic screen's lists.</summary>
    // see SpellScreenRules (overlay 198)
    public SpellScreenRules SpellScreens => _spellScreens ??= new SpellScreenRules(this);

    /// <summary>The action table of the party's spell and psionic screens.</summary>
    // see PartyActionTable (40BC:0004)
    public PartyActionTable PartyActionTable => _actionTable ??= new PartyActionTable();

    /// <summary>The six cells of the secondary owner beside the character inventory.</summary>
    // see SecondaryOwnerCells (overlay 193)
    public SecondaryOwnerCells SecondaryCells => _secondaryCells ??= new SecondaryOwnerCells(this);

    /// <summary>What the party controls draw; the host sets it, the default shows nothing.</summary>
    // see IPartyPresentation (overlays 154 and 165)
    public IPartyPresentation PartyPresentation { get; set; } = NullPartyPresentation.Instance;

    /// <summary>The button menu the party screens ask for (the class window's element, the pickers' exit, the secondary owner's offer): a title and up to three buttons; 1 to 3 answers a button, 0 the cancel button. The host that has the popup of the GUI stack sets it; without it the combat host's menu answers.</summary>
    // orig: sub_5F861 (ButtonMenu.Run), which the original's party overlays call directly
    // DIVERGENCE: the rewrite's Core reached it through the combat host (ICombatHost.Menu); a host with the stack's popup gives the real one here
    public Func<string, IReadOnlyList<string>, int>? ButtonMenuHost { get; set; }

    /// <summary>The button menu at a given place (<c>ButtonMenu.Run(x, y, title, 1, labels)</c>): the left and top edges, the title and up to three labels; 1 to 3 answers a button, 0 the cancel button. The fight's command menu pops up through it; without it the combat host's text-window menu answers.</summary>
    // orig: sub_2871F exe 0x1DB1F calls sub_5F861 (far 41B4:0025) with the placement of sub_6C296 / sub_6C2B7 and cancel allowed
    public Func<int, int, string, IReadOnlyList<string>, int>? PlacedButtonMenuHost { get; set; }

    /// <summary>Asks the party screens' button menu (<see cref="ButtonMenuHost"/>, else the combat host's menu).</summary>
    /// <param name="title">the question</param>
    /// <param name="options">the buttons' labels</param>
    /// <returns>1 to 3 for a button, 0 for the cancel button</returns>
    public int AskButtons(string title, IReadOnlyList<string> options) => ButtonMenuHost is { } menu ? menu(title, options) : CombatHost.Menu(title, options);

    /// <summary>The popup button menu's words and callback.</summary>
    // see PopupButtonMenu (overlay 154)
    public PopupButtonMenu PopupMenu => _popupMenu ??= new PopupButtonMenu();

    /// <summary>The quick-spell panel of a party member.</summary>
    // see QuickSpellPanel (overlay 154)
    public QuickSpellPanel QuickSpells => _quickSpells ??= new QuickSpellPanel(this);

    /// <summary>The command bar of the game screen.</summary>
    // see CommandBarWindow (overlay 165)
    public CommandBarWindow CommandBar => _commandBar ??= new CommandBarWindow(this);

    /// <summary>The effect screen of a party member.</summary>
    // see EffectScreen (overlay 187)
    public EffectScreen EffectScreen => _effectScreen ??= new EffectScreen(this);

    /// <summary>The window of the party screen that is up, with its drawing helpers.</summary>
    // see ScreenWindow (overlays 191 and 198)
    public ScreenWindow ScreenWindow => _screenWindow ??= new ScreenWindow(this);

    /// <summary>The hover tables of the statistics screen.</summary>
    // see StatisticsHover (overlay 199)
    public StatisticsHover StatisticsHover => _statisticsHover ??= new StatisticsHover(this);

    /// <summary>The cells the spell and psionic screen and the power picker share.</summary>
    // see SpellScreenState (overlays 196 and 198)
    public SpellScreenState SpellScreenState => _spellScreenState ??= new SpellScreenState();

    /// <summary>What the spell and psionic screen draws for the member it shows.</summary>
    // see SpellScreenView (overlay 198)
    public SpellScreenView SpellScreenView => _spellScreenView ??= new SpellScreenView(this);

    /// <summary>The class selection window of the class picker.</summary>
    // see ClassWindow (overlay 196)
    public ClassWindow ClassWindow => _classWindow ??= new ClassWindow(this);

    /// <summary>The window in which a psionic member picks powers.</summary>
    // see PowerPicker (overlay 196)
    public PowerPicker PowerPicker => _powerPicker ??= new PowerPicker(this);

    /// <summary>The window in which a member picks spells to learn.</summary>
    // see SpellPicker (overlay 196)
    public SpellPicker SpellPicker => _spellPicker ??= new SpellPicker(this);

    /// <summary>The executable's creation tables (the experience each level needs); set by <see cref="LoadExecutableTables"/>.</summary>
    public CreationTables? CreationData { get; set; }

    /// <summary>What the spell picker does for a member who gained a preserver level; the host that has the picker's screen sets it.</summary>
    // DIVERGENCE: the picker is a window of the host; the default stops (a fighter party never opens one)
    public Action<int> PickSpells { get; set; } = member => throw new Scripting.ScriptUnsupportedException($"The spell picker of member {member} needs a screen.");

    /// <summary>What the power picker does for a member who gained a psionic level; the host that has the picker's screen sets it.</summary>
    // DIVERGENCE: the picker is a window of the host; the default stops
    public Action<int> PickPowers { get; set; } = member => throw new Scripting.ScriptUnsupportedException($"The power picker of member {member} needs a screen.");

    /// <summary>The party's gaining of levels (overlay 197): the walk of the party for the experience each level needs, the notices and the new class level.</summary>
    // see PartyLevelUp; needs the creation tables (LoadExecutableTables)
    public PartyLevelUp LevelUp => _levelUp ??= new PartyLevelUp(this,
        new Characters.CharacterRules(this, CreationData ?? throw new Scripting.ScriptUnsupportedException("The creation tables are not loaded (LoadExecutableTables).")),
        CreationData, member => PickSpells(member), member => PickPowers(member));

    private PartyLevelUp? _levelUp;

    /// <summary>The window of the party's spell and psionic screen: its closing and its group picture's button.</summary>
    // see SpellScreenWindow (overlay 198)
    public SpellScreenWindow SpellWindow => _spellWindow ??= new SpellScreenWindow(this);

    /// <summary>The GUI manager the party screens' windows belong to (the display refresh sub_39A8E and the like); the host sets it.</summary>
    // see PowerPicker.Close, SpellScreenView and the screens that end by refreshing the display
    public GuiManager? PartyGui { get; set; }

    /// <summary>The window that describes a scripted item (sub_936D6, overlay 200), which the pickers open for the right button; the host sets it.</summary>
    // see ItemDescription
    public ItemDescription? ItemDescriptionWindow { get; set; }
}
