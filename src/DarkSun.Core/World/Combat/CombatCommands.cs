using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.Text;

namespace DarkSun.Core.World.Combat;

/// <summary>The input mode of the world view (DS:11B8): what a click does.</summary>
public enum InputMode : short
{
    /// <summary>The active actor walks to the click.</summary>
    Walk = 1,

    /// <summary>The party member looks at, or acts on, a creature.</summary>
    Look = 2,

    /// <summary>An action at a point.</summary>
    Use = 3,

    /// <summary>The active actor attacks the creature clicked.</summary>
    Attack = 4,

    /// <summary>The click chooses the target of a power.</summary>
    Target = 5,
}

/// <summary>What a left click in the view came to.</summary>
public enum ClickResult
{
    /// <summary>Nothing happened.</summary>
    Ignored,

    /// <summary>The actor got a walk-to-tile order.</summary>
    ToTile,

    /// <summary>The actor got an order to walk up to the creature clicked.</summary>
    ToCreature,

    /// <summary>The command menu of the turn actor was offered.</summary>
    Menu,

    /// <summary>The turn actor attacked the creature clicked.</summary>
    Attacked,

    /// <summary>An object action (modes 2 and 3) ran, or a message told why not.</summary>
    ObjectAction,

    /// <summary>The click went to the targeting (mode 5).</summary>
    Targeted,
}

/// <summary>The services of the object actions of input modes 2 and 3 (the original's overlay 162/176 windows), supplied by the host.</summary>
// orig: sub_69971 (look at a creature), sub_7BEE0 (a use-with is pending), sub_7BF4B (an object action at a point), sub_7BEF3 / sub_6C103 (its message)
// C: the host connects them: sub_7BEE0 and sub_7BF4B are the world's ItemTrade.HasHeldItem and ItemTrade.ActAt, sub_69971 the interface's action menu
public interface IObjectActions
{
    /// <summary>Mode 2: the party member looks at, or acts on, a creature. Returns whether it did something.</summary>
    bool Examine(int actor, int target, int screenX, int screenY);

    /// <summary>Mode 3: an action at a point; whether one was found (otherwise the mode becomes 2).</summary>
    bool ActAt(int actor, int screenX, int screenY, int pixelX, int pixelY);

    /// <summary>Whether a use-with is pending (the right button then goes from mode 2 to mode 3).</summary>
    bool UseWithPending { get; }
}

/// <summary>No object actions.</summary>
public sealed class NoObjectActions : IObjectActions
{
    public static NoObjectActions Instance { get; } = new();

    public bool Examine(int actor, int target, int screenX, int screenY) => false;

    public bool ActAt(int actor, int screenX, int screenY, int pixelX, int pixelY) => false;

    public bool UseWithPending => false;
}

/// <summary>
/// The player's commands in combat and out of it: the view's left-button callback in input modes 1..5, the turn actor's command menu
/// and the right button's cycle of the input modes.
/// </summary>
/// <remarks>
/// The input mode is DS:11B8 (<see cref="InputControl.UpdateMode"/>); the active actor DS:4979 is <see cref="InputControl.CursorSource"/>;
/// the actor whose player turn is open DS:4B75 is <see cref="CombatState.TurnActor"/>.
/// </remarks>
// orig: view_left_click sub_25F48 exe 0x1B348 (mechanical asm, read by hand with its jump table 1587:0B64), the command menu sub_2871F exe
// 0x1DB1F, the right button sub_25A37 exe 0x1AE37 (jump table 1587:0296); tests: CombatCommandsTests
// orig: sub_26B9D exe 0x1BF9D (mapped by the gap audit: this reproduces it; the flag test itself is ActorTable.IsMoving)
public sealed class CombatCommands(GameWorld world)
{
    private const byte NotPlayerControlled = 0x20;
    private const int WalkRange = 20;
    private const short WalkToCreature = 19;
    private const int GuardChoice = 1;
    private const int WaitChoice = 2;
    private const int EndTurnChoice = 3;
    private const int MaxTitle = 20;
    private const int PopupWidth = 0x92;
    private const int PopupHeight = 0x44;
    private const int SceneActive = 1;

    /// <summary>The creature under a screen point (the host's object hit test sub_30752), or null.</summary>
    public Func<int, int, int?> HitTest { get; set; } = (_, _) => null;

    /// <summary>The object actions of modes 2 and 3.</summary>
    public IObjectActions ObjectActions { get; set; } = NoObjectActions.Instance;

    /// <summary>What a click that attacks does (sub_28BF2): the attacker, the target and the footprint distance.</summary>
    // orig: sub_28BF2 exe 0x1DFF2; the attack part fills it
    public Action<int, int, int>? AttackHandler { get; set; }

    /// <summary>Flushes the death queue after a targeted power (sub_62DC1).</summary>
    public Action? FlushDeaths { get; set; }

    /// <summary>The keyboard shift flags (the BIOS keyboard service INT 16h function 2, AL): bit 0 right shift, bit 1 left shift; the host supplies them.</summary>
    // orig: sub_4015B exe 0x3555B (7 bytes: mov ah,2; int 16h; xor ah,ah; retf). The earlier port read it as a random number (rand & 3): it is the shift
    // state, so a shifted click is the one that skips a check (modes 2 and 3, with DS:11B0) or casts at an illegal cell (mode 5)
    public Func<int> ShiftState { get; set; } = () => 0;

    /// <summary>DS:11B0: when set, a blocked sight or a long reach in modes 2 and 3 is not refused while a shift key is held.</summary>
    // UNCERTAIN: the cell's meaning (an option or a cheat); the executable's initial value is 0
    public bool Lenient { get; set; }

    /// <summary>The creature the last click hit (DS:496E); -1 for none.</summary>
    public int HitActor { get; private set; } = -1;

    /// <summary>The footprint distance to it (DS:496C).</summary>
    public int HitDistance { get; private set; }

    /// <summary>The input mode names for a host's status line (see <see cref="InputMode"/>).</summary>
    public static string ModeName(int mode) => (InputMode)mode switch
    {
        InputMode.Walk => "Walk",
        InputMode.Look => "Look",
        InputMode.Use => "Use",
        InputMode.Attack => "Attack",
        InputMode.Target => "Target",
        _ => "?",
    };

    /// <summary>The active actor (DS:4979): in combat the one the turn machine set, outside it the selected party member.</summary>
    // DIVERGENCE: outside combat nothing here keeps DS:4979 equal to the selected member (name 0x25), so the selected member is taken
    public int ActiveActor => Combat is 0 or 1 && world.Registers.SelectedActor is >= 0 and < PartyRoster.Size and var selected
        ? selected
        : (ushort)world.Engine.Input.CursorSource;

    private int Mode => world.Engine.Input.UpdateMode;

    private int Combat => world.Registers.Mode;

    /// <summary>Whether the view accepts a click now: outside combat (name 0x20 of 0 or 1), or while the open turn is a party member the player controls.</summary>
    // orig: sub_25F48 exe 0x1B348..0x1B382
    public bool AcceptsClicks()
    {
        if (Combat is 0 or 1)
        {
            return true;
        }
        var open = world.CombatState.TurnActor;
        // C: the signed compare of DS:4B75 with 4; the combat record is indexed by the handle directly
        if ((short)open >= PartyRoster.Size || (short)open < 0)
        {
            return false;
        }
        return (CombatByte(open, CombatRecords.Flags) & NotPlayerControlled) == 0;
    }

    /// <summary>
    /// The left button pressed on the view, before the click itself: with the scene suspended, an open six-cell container gives the held item to the party member pressed on (and its
    /// cells are rebuilt) or else closes (which resumes the scene), and an open item details window closes. The answer says whether the press then goes on to
    /// <see cref="LeftClick"/>: only while the scene runs (as it does again after the container closed), outside combat or with a party member active.
    /// </summary>
    /// <param name="screenX">the press's x on the 320 x 200 view</param>
    /// <param name="screenY">the press's y</param>
    /// <returns>true when the press is a click of the input mode (sub_25F48)</returns>
    // orig: the view control's handler exe 0x1BCC3 (1587:1053), the notification 0x40 of its table at 1587:12D9 (1587:10D6, m3_chunk_01BCF7): DS:0BBF (a press held) set or
    // DS:0BC9 0 end it; DS:0BC9 2 or 3 (suspended): with the window 3E5F:0008 sub_29D26 (1) (the interface colours), 2D87:0004 (window, 0x1194), sub_364D8 (window), sub_284FD (1) and the
    // end; with 3E5F:0000 set the end; with the container's window DS:4952: when an item is held (sub_7BEE0, ItemTrade.HasHeldItem) and the object under the press (sub_25F2F,
    // sub_30752) is 0..3 (signed), 4281:006B (sub_7C5F0, ItemTrade.GiveHeldToMember) of it and 41D5:004D (sub_65B79, ContainerInventory.Rebuild), else 41D5:0048 (sub_65E7D,
    // ContainerInventory.Close); with the action window 3839:0000, 41F9:0020 (overlay 162) and sub_39A8E when nothing is under the press; with the item details window 40DF:0000, sub_92316
    // (ItemUse.CloseDetails) and sub_39A8E when nothing is under the press; with 3E5F:0004, 42CA:002A; with the command bar 38CC:0000, 420D:002F, sub_27CC9 and, when nothing is
    // under the press, sub_39A8E, sub_284FD (1) and the end. Then (any DS:0BC9 other than 0): 377E:0019 (the combat word) not 0 with DS:4979 at 4 or more, or DS:0BC9 not 1, end
    // it; else DS:0BBF = 1 and sub_25F48 (LeftClick). So a press on the scene closes the container and, with the scene running again, walks or acts in the input mode at once
    // (mode 3 when an item stayed in hand: sub_65E7D sets it and runs the item's use, sub_13C77) (GitHub issue #14)
    // DIVERGENCE: only the container and item details steps are ported; the steps of 3E5F:0008 (the string dialog's edit window), 3E5F:0000, the action window, 3E5F:0004 and the
    // command bar are not (UNCERTAIN: what 3E5F:0000, 41F9:0020, 42CA:002A and 420D:002F are or do was not traced). The press-held word DS:0BBF is the
    // host's (it acts on the press once). sub_39A8E (the display refresh) is the host's, which presents whole frames
    public bool ViewPress(int screenX, int screenY)
    {
        var scene = world.SceneMode;
        if (scene == SceneModes.None)
        {
            return false;
        }
        if (scene is SceneModes.Suspended or SceneModes.Resuming)
        {
            if (world.Containers.IsOpen)
            {
                if (world.ItemTrade.HasHeldItem && HitTest(screenX, screenY) is { } hit && (short)hit is >= 0 and < PartyRoster.Size)
                {
                    world.ItemTrade.GiveHeldToMember(hit);
                    world.Containers.Rebuild();
                }
                else
                {
                    world.Containers.Close();
                }
            }
            if (world.ItemUse.DetailsOpen)
            {
                world.ItemUse.CloseDetails();
            }
        }
        if (Combat != 0 && (short)world.Engine.Input.CursorSource >= PartyRoster.Size)
        {
            return false;
        }
        return world.SceneMode == SceneActive;
    }

    /// <summary>A left click at a screen point of the 320 x 200 view.</summary>
    // orig: sub_25F48: the mode switch DS:11B8 - 1 (1..5), anything else does nothing
    public ClickResult LeftClick(int screenX, int screenY)
    {
        if (!AcceptsClicks())
        {
            return ClickResult.Ignored;
        }
        return (InputMode)Mode switch
        {
            InputMode.Walk => Walk(screenX, screenY),
            InputMode.Look => Examine(screenX, screenY),
            InputMode.Use => ActAt(screenX, screenY),
            InputMode.Attack => Attack(screenX, screenY),
            InputMode.Target => Target(screenX, screenY),
            _ => ClickResult.Ignored,
        };
    }

    /// <summary>Mode 1: the active actor walks; in combat a click on it opens the command menu.</summary>
    // orig: sub_25F48 exe 0x1B396: in combat the hit test (sub_25F2F -> DS:496E) and, on the active actor, sub_2871F; else sub_25C97(DS:4979, click),
    // the edge-scroll offsets DS:0BB2/0BB4 cleared, and sub_293EF(actor, 1) unless sub_2587A exe 0x1AC7A says the actor is inside the window
    private ClickResult Walk(int screenX, int screenY)
    {
        if (Combat != 0)
        {
            HitActor = HitTest(screenX, screenY) ?? -1;
            if (HitActor == ActiveActor)
            {
                CommandMenu();
                return ClickResult.Menu;
            }
        }
        var actor = ActiveActor;
        var result = Order(actor, screenX, screenY);
        var (x, y) = world.Actors.CachedPosition(actor);
        if (!world.Engine.View.ContainsStrictly(x, y))
        {
            world.Engine.View.CenterOn(actor, 1);
        }
        return result;
    }

    /// <summary>
    /// The walking order of a click. A party member that clicks a creature next to it in combat that is hostile attacks it at once; otherwise it walks
    /// to the free tile nearest that creature, else to the clicked tile unless that is blocked. A route that cannot start says so.
    /// </summary>
    // orig: sub_25C97 exe 0x1B097 (matched): the clicked tile's flag 0x40 (gmap_test_flag40); only an actor below 4 looks for a creature (sub_30752):
    // a combatant above handle 4 at footprint distance 1 or less (sub_2CC45) while the combat word 377E:0019 is set and the target's combat byte +29
    // is 2 is attacked at once, sub_28BF2(actor, target, 1), answer 1; else sub_2CF39(target, &x, &y, actor) (the free tile next to it, written only
    // when found) makes the order 19 on the target (record +0) and clears the blocked flag; a blocked tile then answers 0; order 15 also writes the
    // tile (+0, +2); the kind (+4); actor_run_order_path(actor, 1) (sub_2ABAF); a first route step of 0xFF shows DS:0BD9 (sub_5FCAE); 3931:0001 = 1
    public ClickResult Order(int actor, int screenX, int screenY)
    {
        if ((ushort)actor >= ActorTable.Capacity)
        {
            return ClickResult.Ignored;
        }
        var view = world.Engine.View;
        var (tileX, tileY) = ((short)((screenX + view.X) / RegionGrid.TileSize), (short)((screenY + view.Y) / RegionGrid.TileSize));
        var blocked = RegionGrid.GetFlag40(world.Map, tileX, tileY) != 0;
        int? creature = null;
        if (actor < PartyRoster.Size && HitTest(screenX, screenY) is { } hit && IsCombatant(hit) && hit > PartyRoster.FirstNonPartyHandle)
        {
            if (world.PathService.FootprintDistance(actor, hit) <= 1 && Combat != 0
                && world.CombatRecords.CombatantOf(hit)[CombatRecords.Allegiance] == CombatRecords.HostileAllegiance)
            {
                if (AttackHandler is null)
                {
                    throw new ScriptUnsupportedException("The attack sub_28BF2 is not connected.");
                }
                AttackHandler(actor, hit, 1);
                return ClickResult.Attacked;
            }
            if (world.PathService.BestTileNear(hit, actor, out _, out _))
            {
                creature = hit;
                blocked = false;
            }
        }
        if (blocked)
        {
            return ClickResult.Ignored;
        }
        if (creature is { } target)
        {
            var second = BinaryPrimitives.ReadInt16LittleEndian(world.Orders.Record(actor)[2..]);
            world.Orders.Issue(actor, WalkToCreature, (short)target, second);
        }
        else
        {
            world.Orders.Issue(actor, OrderKind.Coordinate, tileX, tileY);
        }
        world.PathService.Run(actor, initialize: true);
        if (actor < PathTable.Slots && world.Paths.Step(actor, 0) == PathTable.NoDirection)
        {
            world.Notice(OriginalText.Get(OriginalMessage.NoPathFromHere));
        }
        return creature is null ? ClickResult.ToTile : ClickResult.ToCreature;
    }

    /// <summary>Mode 4: the active actor attacks the creature clicked.</summary>
    // orig: sub_25F48 exe 0x1B67B: nothing while the actor is moving (sub_26B9D, flag 0x20 of its cache record); the hit (DS:496E) must be a creature
    // other than the actor and in sight of the selected member (sub_18A24 from name 0x25); the distance is sub_2CC45 (DS:496C); outside combat
    // the actor gets action permission bit 2 (sub_63876); a combatant of handle 4 or more gets allegiance 2 (hostile); then sub_28BF2(actor, hit, distance)
    private ClickResult Attack(int screenX, int screenY)
    {
        var actor = ActiveActor;
        if ((ushort)actor < ActorTable.Capacity && world.Actors.IsMoving(actor))
        {
            return ClickResult.Ignored;
        }
        HitActor = HitTest(screenX, screenY) ?? -1;
        if (HitActor == -1 || HitActor == actor)
        {
            return ClickResult.Ignored;
        }
        var (sx, sy) = TileOf(world.Registers.SelectedActor);
        var (hx, hy) = TileOf(HitActor);
        if (world.Obstructed(sx, sy, hx, hy))
        {
            return ClickResult.Ignored;
        }
        // DORMANT: the original tests "in combat and the hit is the actor" here (a jump to the command menu); the test above has returned already
        HitDistance = world.PathService.FootprintDistance(actor, HitActor);
        if (Combat == 0)
        {
            world.CombatState.GrantActions(actor, 2);
        }
        if (HitActor >= PartyRoster.Size && world.Objects.Entry(HitActor) is (ObjectKind.Combatant, var index))
        {
            WriteCombatByte(index, CombatRecords.Allegiance, CombatRecords.HostileAllegiance);
        }
        if (AttackHandler is null)
        {
            throw new ScriptUnsupportedException("The attack sub_28BF2 is not connected.");
        }
        AttackHandler(actor, HitActor, HitDistance);
        return ClickResult.Attacked;
    }

    /// <summary>Mode 2: a click on a creature in sight and in reach; the host shows or does the action.</summary>
    // orig: sub_25F48 exe 0x1B407 (mode 2): sub_25F2F -> DS:496E (-1: sub_2932F); the sight from the selected member (sub_18A24; blocked: "NO LINE OF
    // SIGHT" unless a shift key is held and DS:11B0), the reach (sub_1898C more than 20: [TooFarAway] likewise), then sub_29325, sub_69971 (the action) and,
    // when sub_7BEE0 holds, mode 3 (sub_2814C)
    private ClickResult Examine(int screenX, int screenY)
    {
        HitActor = HitTest(screenX, screenY) ?? -1;
        if (HitActor == -1)
        {
            return ClickResult.Ignored;
        }
        var (tx, ty) = TileOf(HitActor);
        if (!InSightAndReach(tx, ty, checkSight: true))
        {
            return ClickResult.ObjectAction;
        }
        ObjectActions.Examine(world.Registers.SelectedActor, HitActor, screenX, screenY);
        if (ObjectActions.UseWithPending)
        {
            SetMode(3);
        }
        return ClickResult.ObjectAction;
    }

    /// <summary>Mode 3: a click on a point (a creature or the ground) in sight and in reach.</summary>
    // orig: sub_25F48 exe 0x1B54F (mode 3): the point is always the tile under the click; the sight is not tested when the hit is a party
    // member (0..3); the reach is; sub_7BF4B(click) found an action: mode 3 with its message (sub_28197, sub_7BEF3 / sub_6C103), else mode 2 (sub_2814C)
    private ClickResult ActAt(int screenX, int screenY)
    {
        HitActor = HitTest(screenX, screenY) ?? -1;
        var view = world.Engine.View;
        var (px, py) = (screenX + view.X, screenY + view.Y);
        var checkSight = HitActor is -1 or >= PartyRoster.Size;
        if (!InSightAndReach(px >> RegionGrid.TileShift, py >> RegionGrid.TileShift, checkSight))
        {
            return ClickResult.ObjectAction;
        }
        if (ObjectActions.ActAt(world.Registers.SelectedActor, screenX, screenY, px, py))
        {
            world.Engine.Input.Set(3);
        }
        else
        {
            SetMode(2);
        }
        return ClickResult.ObjectAction;
    }

    // orig: the shared checks of modes 2 and 3 (exe 0x1B3FE..0x1B538): see Examine
    private bool InSightAndReach(int tx, int ty, bool checkSight)
    {
        var (sx, sy) = TileOf(world.Registers.SelectedActor);
        if (checkSight && world.Obstructed(sx, sy, tx, ty) && !Forgiven())
        {
            world.Notice(OriginalText.Get(OriginalMessage.NoLineOfSight));
            return false;
        }
        if (GameWorld.Distance(sx, sy, tx, ty, world.DistanceCells) > WalkRange && !Forgiven())
        {
            world.Notice(OriginalText.Get(OriginalMessage.TooFarAway));
            return false;
        }
        return true;
    }

    // orig: the keyboard is read whenever the check fails, even when DS:11B0 is 0 (it has no effect)
    private bool Forgiven() => (ShiftState() & 3) != 0 && Lenient;

    /// <summary>Mode 5: the click goes to the targeting; in combat the actor's turn then ends and the deaths are flushed.</summary>
    // orig: sub_25F48 exe 0x1B7A6: sub_8B820(click); in combat sub_63876(DS:4979, 0) and sub_62DC1
    private ClickResult Target(int screenX, int screenY)
    {
        var view = world.Engine.View;
        world.Targeting.Click(screenX + view.X, screenY + view.Y);
        if (Combat != 0)
        {
            world.CombatState.GrantActions(ActiveActor, 0);
            FlushDeaths?.Invoke();
        }
        return ClickResult.Targeted;
    }

    /// <summary>The right button: the next input mode; false when it is not accepted now.</summary>
    // orig: sub_25A37 exe 0x1AE37: acts when name 0x20 is 0 or 1 or DS:4B75 is at most 4, and DS:0BC9 (the scene mode) is 1; mode 1 -> 4,
    // 2 -> 3 when sub_7BEE0 holds else 1, 3 -> 1, 4 -> 2, 5 -> 1 (the targeting is cancelled, sub_7ADE4(0)); a mode out of 1..5 -> 1
    // The cursor choice (sub_2826A) and the hint window (sub_6C103) are the host's
    public bool CycleMode(int sceneMode)
    {
        if (Combat is not (0 or 1) && (short)world.CombatState.TurnActor > PartyRoster.Size)
        {
            return false;
        }
        if (sceneMode != SceneActive)
        {
            return false;
        }
        switch ((InputMode)Mode)
        {
            case InputMode.Walk:
                SetModeWord(InputMode.Attack);
                break;
            case InputMode.Look when ObjectActions.UseWithPending:
                SetModeWord(InputMode.Use);
                break;
            case InputMode.Attack:
                SetModeWord(InputMode.Look);
                break;
            case InputMode.Target:
                world.Targeting.Cancel(Targeting.RightCancelCommits(world.Targeting.State.Scratch, world.Fixed) ? 1 : 0);
                SetModeWord(InputMode.Walk);
                break;
            default:
                SetModeWord(InputMode.Walk);
                break;
        }
        return true;
    }

    // orig: the mode word is stored (DS:11B8) and the cursor applied (sub_29C89); mode 5 is not applied again
    private void SetModeWord(InputMode mode)
    {
        world.Engine.Input.UpdateMode = (short)mode;
        world.Engine.Input.Apply((short)mode);
    }

    // orig: sub_2814C (InputControl.SaveMode)
    private void SetMode(short mode) => world.Engine.Input.SaveMode(mode);

    /// <summary>The command menu of the active actor: guard, wait or end the turn.</summary>
    // orig: sub_2871F exe 0x1DB1F: the title is "END <name>'s MOVE", or "END MOVE" when that is over 20 characters; the view is centred on the actor
    // when it is outside (sub_2587A / sub_293EF); the menu offers GUARD (sub_637F4(actor, 1)), WAIT (sub_637F4(actor, 2)) and END TURN
    // (sub_63876(actor, 0)); the strings are DS:0C1D, 0C2C, 0C35, 0C3B and 0C40
    public int CommandMenu()
    {
        var (spriteX, spriteY) = world.Actors.SpriteOrigin(ActiveActor);
        return CommandMenu(spriteX - world.Engine.View.X, spriteY - world.Engine.View.Y);
    }

    /// <summary>The command menu of the active actor, given the place its caller found for it (the actor's place relative to the view).</summary>
    /// <param name="screenX">the place's column, used when the actor is inside the view</param>
    /// <param name="screenY">the place's line</param>
    // orig: sub_2871F's two arguments ([bp+6], [bp+8]); an actor outside the view is centred first and its sprite origin less the view's is used instead. The pop-up is sub_5F861 at
    // x = sub_6C296(screenX, frame width +18, 0x92) and y = sub_6C2B7(screenY, frame height +19, 0x44), cancel allowed
    public int CommandMenu(int screenX, int screenY)
    {
        var actor = ActiveActor;
        var name = Encoding.Latin1.GetString(world.Objects.NameString(actor));
        var title = $"END {name}'s MOVE";
        if (title.Length > MaxTitle)
        {
            title = "END MOVE";
        }
        var (x, y) = world.Actors.CachedPosition(actor);
        var view = world.Engine.View;
        if (!view.ContainsStrictly(x, y))
        {
            view.CenterOn(actor, 1);
            var (originX, originY) = world.Actors.SpriteOrigin(actor);
            (screenX, screenY) = (originX - view.X, originY - view.Y);
        }
        string[] labels = ["GUARD", "WAIT", "END TURN"];
        int choice;
        if (world.PlacedButtonMenuHost is { } popup)
        {
            var (width, height) = world.Actors.BitmapSize(actor);
            var left = PopupPlacement.Horizontal(screenX, width, PopupWidth);
            var top = PopupPlacement.Vertical(screenY, height, PopupHeight);
            world.SuspendScene();
            choice = popup(left, top, title, labels);
            world.ResumeScene();
        }
        else
        {
            choice = world.CombatHost.Menu(title, labels);
        }
        switch (choice)
        {
            case GuardChoice:
                Guard(actor);
                break;
            case WaitChoice:
                Wait(actor);
                break;
            case EndTurnChoice:
                world.CombatState.GrantActions(actor, 0);
                break;
        }
        world.CombatHost.Redraw();
        return choice;
    }

    /// <summary>GUARD: the actor stands guard; its guard flag is set and its turn ends (the turn order's command 1).</summary>
    // orig: sub_637F4(actor, 1) exe 0x591D4 (TurnOrder.Delay)
    public void Guard(int actor) => world.Flow.Order.Delay(actor, (int)HoldCommand.Guard);

    /// <summary>WAIT: the actor's initiative is lowered and its turn is done for now; it comes up again later in the round (the turn order's command 2).</summary>
    // orig: sub_637F4(actor, 2) exe 0x591D4 (TurnOrder.Delay)
    public void Wait(int actor) => world.Flow.Order.Delay(actor, (int)HoldCommand.Wait);

    private (int X, int Y) TileOf(int actor)
    {
        var (x, y) = world.Actors.CachedPosition(actor);
        return (x >> RegionGrid.TileShift, y >> RegionGrid.TileShift);
    }

    private bool IsCombatant(int actor) => world.Objects.Entry(actor).Kind == ObjectKind.Combatant;

    private byte CombatByte(int handle, int offset)
    {
        var (_, index) = world.Objects.Entry(handle);
        return world.Objects.Pool(ObjectKind.Combatant)![index * world.Objects.Layout.Stride(ObjectKind.Combatant) + offset];
    }

    private void WriteCombatByte(int index, int offset, byte value) =>
        world.Objects.Pool(ObjectKind.Combatant)![index * world.Objects.Layout.Stride(ObjectKind.Combatant) + offset] = value;
}
