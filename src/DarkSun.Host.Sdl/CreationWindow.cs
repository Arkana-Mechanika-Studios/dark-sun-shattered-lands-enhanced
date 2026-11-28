using DarkSun.Content;
using System.Buffers.Binary;
using System.Text;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The individual-creation screen in the SDL host: it opens for a party slot from the statistics screen (an empty slot's portrait: NEW) as the game's own windows on the GUI stack
/// (<see cref="GuiCreationScreen"/>: WIND 3011 with the sphere and element windows 3012 and 3013 over its lower right panel), and the mouse and the keys reach the windows' callbacks as the
/// input queue's driver records through the stack's poll. The rules are the Core's <see cref="CharacterCreation"/>; the character export and the party's powers are the host's services.
/// </summary>
// orig: the creation window WIND 3011 (WIND3011) and its callback sub_6FA5E exe 0x6620E; the sphere and element windows are WIND 3012 / 3013 with the callbacks sub_6DD47 and sub_6DCE6
// The world window feeds the screen like every other window of the stack: the SDL events become the driver's records on the stack's input queue (SdlInput) and the stack's loop polls and
// dispatches them (WorldWindow.Pump / Drain), so the name field, the buttons and the keys reach the windows' callbacks the way the original's drivers hand them over.
// DIVERGENCE: Key, Click and Move remain only as a driving aid for scripts and tests (PlayCommand, the creation tests): they make the same records from a key symbol or a screen point and run the
// stack's loop on them. A button going down or up alone (Button) does nothing: a click is a press and a release together. A key symbol becomes the BIOS key word of a US layout. Draw copies the
// stack's page into a canvas
internal sealed class CreationWindow
{
    private readonly GuiStack _stack;
    private readonly GameWorld _world;
    private readonly GuiCreationScreen _screen;
    private SdlInput? _pointer;

    /// <summary>The creation of a world over the player's game folder, on a GUI stack of its own.</summary>
    public CreationWindow(GuiArt art, GameWorld world, string folder)
        : this(GuiStack.Create(new GuiGameResources((art ?? throw new ArgumentNullException(nameof(art))).Resource), new GuiStackOptions(Fatal: Fatal)), world, folder)
    {
    }

    /// <summary>The creation of a world on a GUI stack that another part of the host runs.</summary>
    /// <param name="stack">the stack (its input queue takes the screen's input, its page shows the windows)</param>
    /// <param name="world">the world whose party gets the character</param>
    /// <param name="folder">the game folder</param>
    /// <param name="services">the creation's services outside the screen (the saved characters, the new member's object and equipment); none: the read-only ones of the game folder</param>
    public CreationWindow(GuiStack stack, GameWorld world, string folder, ICreationServices? services = null)
    {
        _stack = stack ?? throw new ArgumentNullException(nameof(stack));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        var exe = GameFiles.ReadExecutable(folder);
        world.Spells.LoadTables(exe);
        var parts = PartsData.FromExecutable(exe);
        if (stack.Inventory.Parts is null || stack.Inventory.Objects.Count == 0)
        {
            // the interface table's pictures of the portraits are object definitions' bitmaps: the object archive of the game
            var objects = stack.Inventory.Objects.Count > 0 ? stack.Inventory.Objects : [GameFiles.Open(folder, "SEGOBJEX.GFF")];
            stack.Inventory.UseGameData(stack.Inventory.Parts ?? parts, objects);
        }
        var tables = CreationTables.FromExecutable(exe);
        _screen = new GuiCreationScreen(stack, world, parts, tables);
        Creation = new CharacterCreation(world, tables)
        {
            Services = services ?? new HostServices(folder, world.Spells),
            SphereFlags = world.Spells.Spheres,
            Screen = _screen,
        };
        _screen.Creation = Creation;
    }

    private static void Fatal(int message) => throw new InvalidOperationException($"Fatal error, message 0x{message:X}: a window could not be opened.");

    /// <summary>The creation rules and state.</summary>
    public CharacterCreation Creation { get; }

    /// <summary>The creation screen is open: it takes the input and is drawn.</summary>
    public bool Active => Creation.IsOpen;

    /// <summary>The creation screen's windows on the stack.</summary>
    public GuiCreationScreen Screen => _screen;

    /// <summary>The stack the windows belong to.</summary>
    public GuiStack Stack => _stack;

    /// <summary>What the last input did.</summary>
    public string Status { get; private set; } = "";

    /// <summary>Opens the screen for a party slot: a new character, or an edit of the slot's character.</summary>
    public void Begin(int slot, bool edit)
    {
        _world.Screens.CloseStatistics();
        if (edit)
        {
            Creation.Edit(slot);
        }
        else
        {
            Creation.EditSlot = CharacterCreation.NewCharacter;
            Creation.Open(slot);
        }
        GuiInputPump.Run(_stack);
        Status = edit ? $"editing member {slot}" : $"new character for slot {slot}";
    }

    /// <summary>The mouse moved.</summary>
    public void Move(int x, int y)
    {
        if (!Active)
        {
            return;
        }
        Pointer.Move(x, y);
        GuiInputPump.Run(_stack);
    }

    /// <summary>A button went down or up (a click is the press and the release together: see <see cref="Click"/>).</summary>
    public void Button(bool down)
    {
        _ = down;
    }

    /// <summary>A click at a screen point: the driver records of a press and a release, run through the stack's poll.</summary>
    public void Click(int x, int y, bool right)
    {
        if (!Active)
        {
            return;
        }
        var button = right ? ButtonRight : ButtonLeft;
        Pointer.Move(x, y);
        Pointer.Button(button, true, x, y);
        Pointer.Button(button, false, x, y);
        GuiInputPump.Run(_stack);
        Status = Active ? $"{(right ? "right" : "left")} click ({x}, {y})" : "creation done";
    }

    /// <summary>A key while the screen is open (an SDL key symbol): its BIOS key word goes to the queue, the poll hands it to the name field that has the keyboard or to the callback.</summary>
    public void Key(int symbol)
    {
        if (!Active || SdlInput.KeyWordOf(symbol) is not { } word)
        {
            return;
        }
        Pointer.KeyWord(word);
        GuiInputPump.Run(_stack);
        Status = Active ? $"key {symbol}" : "creation done";
    }

    private SdlInput Pointer => _pointer ??= new SdlInput(_stack.Input);


    /// <summary>Draws the screen into a canvas: the stack's page, without the stack's software cursor.</summary>
    public void Draw(IndexedCanvas canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        _stack.Cursor.EraseIfPagesAgree();
        var page = _stack.Screen;
        Array.Copy(page.Pixels, canvas.Pixels, Math.Min(canvas.Pixels.Length, page.Pixels.Length));
        Array.Fill(canvas.Covered, true);
        _stack.Cursor.DrawIfPagesAgree();
    }

    // the character export file and the name texts: read from the player's game, never written
    // the party's powers are the spell memory's: the same implementation the item use goes through
    private sealed class HostServices(string folder, DarkSun.Core.World.Powers.SpellMemory spells) : ICreationServices
    {
        public void ForgetPower(int slot, int power) => spells.ForgetPower(slot, power);

        public void LearnPower(int slot, int power) => spells.LearnPower(slot, power);

        public void SetUpSpellLists(int slot, int preserverLevel, int priestClass, bool arcane, bool divine) =>
            spells.SetUpSpellLists(slot, preserverLevel, priestClass, arcane, divine);

        private GffArchive? _charsave;
        private GffArchive? _resource;

        public int? SavedCharacterId(int chunk)
        {
            _charsave ??= GameFiles.TryOpen(folder, "CHARSAVE.GFF");
            return _charsave?.ReadChunk(GffTag.Parse("CACT"), chunk) is { Length: >= 2 } bytes ? (short)(bytes[0] | bytes[1] << 8) : null;
        }

        public string? NameText(int id)
        {
            _resource ??= GameFiles.Open(folder, "RESOURCE.GFF");
            return _resource.ReadChunk(GffTag.Parse("TEXT"), id) is { } text ? Encoding.Latin1.GetString(text) : null;
        }
    }
}
