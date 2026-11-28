using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

/// <summary>The turn machine: the active-actor update in combat, the combat state machine, starting a turn and the end of combat.</summary>
// orig: sub_273B3 exe 0x1C7B3 (the combat branch), sub_61787 exe 0x57167 (mechanical asm, the jump table read from exe 0x5737A),
// sub_290D6 exe 0x1E4D6, sub_291B0 exe 0x1E5B0; tests: CombatFlowTests
public sealed class CombatFlow(GameWorld world)
{
    private const byte AiFlag = 0x20;
    private const int FramePumps = 3;
    private const int NoActor = CombatState.NoActor;

    // the modes of Step (see its summary)
    private const int StepStart = 1;
    private const int StepAfterTurn = 2;
    private const int StepAfterAttack = 3;
    private const int StepPickNext = 4;
    private const int FirstSlotAbove = 0x30;
    private const int HuntOrderKind = 19;
    private const int MusicOffset = 0x0F;
    private const short NoSaved = -1;

    /// <summary>The services of the other combat parts and the effects engine (see <see cref="CombatLinks"/>).</summary>
    public CombatLinks Links { get; } = new()
    {
        AiTurn = actor => world.CombatAi.TakeTurn(actor),
        CommandMenu = (x, y) => world.CombatInput.CommandMenu(x, y),
        Walk = () => world.CombatMove.Walk((ushort)world.Engine.Input.CursorSource),
        Gather = () => world.CombatMove.Start.Gather(true),
        Reform = () => world.CombatMove.Start.Disband(true),
        RefreshStatus = actor => world.CombatMove.Permissions.Refresh(actor),
        FlushDeaths = () => world.Attacks.Flush(),
        Damage = (actor, amount) => world.Attacks.ApplyDamage(actor, amount),
        Heal = (actor, amount) => world.CombatEffects.Heal(actor, amount),
        SkillRoll = (actor, bit) => world.Rules.Trait(actor, bit),
        PoisonTick = (actor, damage) => world.CombatEffects.ApplyHit(new HitInfo(actor, actor, -1, 4, damage * 2, false, 0, 1, 0, 0, 0), ref damage),
    };

    /// <summary>Initiative: rounds, picking the next actor, saved orders.</summary>
    public TurnOrder Order { get; } = new(world);

    /// <summary>The conditions' effect on turns.</summary>
    public TurnConditions Conditions { get; } = new(world);

    /// <summary>The end of combat.</summary>
    public CombatEnd End { get; } = new(world);

    /// <summary>
    /// Turn focus: in combat, an actor that is not the one already focused at this game time gets the scene redrawn, the camera
    /// scrolled to it and its turn-start cells (menu due, pixel position, moves) recorded; a player actor waits three frames first.
    /// The focus time is stamped in every case.
    /// </summary>
    // orig: begin_turn_focus sub_290D6 exe 0x1E4D6: name 0x20 of 1 becomes 2; the camera scroll is sub_28F8D exe 0x1E38D (CameraScroll.ScrollToActor,
    // then the host's CenterOn draws), the pump sub_28D26 exe 0x1E126
    public void BeginTurn(int actor)
    {
        var state = world.CombatState;
        var host = world.CombatHost;
        if (world.Registers.InCombat)
        {
            if (world.Registers.Mode == CombatMode.Starting)
            {
                world.Registers.Mode = CombatMode.Running;
            }
            if (!(actor == state.FocusedActor && world.Registers.Time == state.FocusedAt))
            {
                host.Redraw();
                world.Camera.ScrollToActor(actor);
                host.CenterOn(actor);
                state.MenuDue = 1;
                state.FocusedActor = (short)actor;
                if ((CombatField(actor, CombatRecords.Flags) & AiFlag) == 0)
                {
                    for (var pump = 0; pump < FramePumps; pump++)
                    {
                        host.Pump();
                    }
                }
                var (x, y) = world.Actors.CachedPosition(actor);
                state.TurnX = (short)x;
                state.TurnY = (short)y;
                state.TurnMoves = state.Moves(state.PoolIndex(actor));
            }
        }
        state.FocusedAt = world.Registers.Time;
    }

    /// <summary>
    /// The combat part of one active-actor update. Returns the step direction of the actor (8: none), or null when the update ends
    /// before any step (the actor is mid-step or not a combatant).
    /// </summary>
    /// <param name="noncombatWalk">the walk that runs when the machine has ended combat in this call</param>
    // orig: sub_273B3 exe 0x1C7B3 for name 0x20 not 0: a party actor with no moves left and the menu due opens the command menu (sub_2871F);
    // when the actor is AI-controlled, has no action permission word, has the turn-done bit, or the fight just began, sub_61787(name 0x20, &DS:4979)
    // runs and its result becomes name 0x20; at 0 the pre-combat actor is restored; then the combat walk sub_26BB6 (or the noncombat one)
    // C: DS:0BC1 is also used as an index of the combat records directly (no catalog lookup)
    public int? Update(Func<int> noncombatWalk)
    {
        var state = world.CombatState;
        var input = world.Engine.Input;
        var active = (ushort)input.CursorSource;
        var call = active >= NoActor || (active < ActorTable.Capacity && world.Actors.VisibleIndex(active) == -1)
            || active >= ActorTable.Capacity;
        if (!call)
        {
            if ((world.Actors.Flags(active) & ActorFlags.Moving) != 0 || world.Objects.Entry(active).Kind != ObjectKind.Combatant)
            {
                return null;
            }
            var ai = (CombatField(active, CombatRecords.Flags) & AiFlag) != 0;
            var status = state.Actions(active);
            if (status != 0 && (status & CombatState.HasMoves) == 0 && state.MenuDue == 1 && active <= PartyRoster.FirstNonPartyHandle && !ai
                && !(world.Orders.Kind(active) == HuntOrderKind && world.PathService.FootprintDistance(active, world.Orders.Target(active)) <= 1))
            {
                state.MenuDue = 0;
                var (x, y) = world.Actors.CachedPosition(active);
                Links.CommandMenu(x - world.Engine.View.X, y - world.Engine.View.Y);
            }
            status = state.Actions(active);
            call = ai || status == 0 || (status & CombatState.TurnDone) != 0 || world.Registers.Mode == CombatMode.Starting;
        }
        if (call)
        {
            if (world.Registers.Mode == CombatMode.Starting)
            {
                state.SavedActor = world.Registers.SelectedActor;
                state.FocusedActor = NoSaved;
            }
            var current = (int)(ushort)input.CursorSource;
            world.Registers.Mode = (short)Step(world.Registers.Mode, ref current);
            input.CursorSource = (short)current;
            if (!world.Registers.InCombat)
            {
                RestoreActor();
            }
        }
        return !world.Registers.InCombat ? noncombatWalk() : Links.Walk();
    }

    // orig: the mode 0 result of sub_273B3: the actor before combat leads again if it is in condition (status 1; the combat record read
    // by the saved handle itself), the orders aimed at the selection follow it, the party re-forms (unless DS:496A) and the panels redraw
    internal void RestoreActor()
    {
        var state = world.CombatState;
        var input = world.Engine.Input;
        if (state.SavedActor != NoSaved)
        {
            if (RecordByte(state.SavedActor, CombatRecords.Status) == 1)
            {
                input.CursorSource = state.SavedActor;
                world.Resolver.RewriteOrderTargets(world.Registers.SelectedActor, state.SavedActor);
            }
            else
            {
                input.CursorSource = world.Registers.SelectedActor;
            }
            state.SavedActor = NoSaved;
            if (state.SuppressPartyReform == 0)
            {
                Links.Reform();
            }
        }
        world.CombatHost.Redraw();
        // orig: sub_67C42 (through the same tail in sub_273B3 and sub_28BF2): the creatures' memorised powers are forgotten
        world.CombatAi.Book.Clear();
    }

    /// <summary>
    /// The combat state machine. Mode 1 starts combat, 2 follows an actor's turn, 3 is asked after an attack, 4 picks the next actor;
    /// the result is the new name 0x20: 0 when combat ended, 2 when a turn goes on (a player's, or an AI turn that is done) and 3 when the
    /// AI ordered a move. <paramref name="active"/> is the turn actor (DS:4979).
    /// </summary>
    // orig: combat_step sub_61787 exe 0x57167 (the table at exe 0x5737A: mode 1 at +0x43, 2 at +0x7F, 3 at +0xAF, 4 at +0xD1 of the function;
    // any other mode goes straight to the pick test). The pool index of a missing actor is stack garbage in the original (0 here)
    // (the local <c>next</c> is the original's si register: the actor whose turn is next, or NoActor)
    public int Step(int mode, ref int active)
    {
        var state = world.CombatState;
        var next = active;
        var aiFlag = false;
        var pool = (ushort)next < NoActor ? state.PoolIndex(next) : 0;
        state.TurnActor = NoActor;
        switch (mode)
        {
            case StepStart:
                if (world.Engine.Music.Enabled)
                {
                    world.CombatHost.Music(state.MusicByte + MusicOffset);
                }
                Links.Gather();
                Order.Clear();
                BoundaryFlush();
                next = NoActor;
                Order.SaveOrders();
                break;
            case StepAfterTurn:
                if ((state.ActionWords[pool] & CombatState.TurnDone) == 0)
                {
                    if (next != NoActor)
                    {
                        Conditions.EndOfTurn(next);
                    }
                    state.Initiative[pool] = CombatState.NoInitiative;
                }
                else
                {
                    next = NoActor;
                }
                break;
            case StepAfterAttack:
                if (!world.Combat.CanStart())
                {
                    return EndCombat(ref active);
                }
                aiFlag = IsAi(pool);
                break;
            case StepPickNext:
                next = NoActor;
                break;
        }
        if (next == NoActor || state.Initiative[pool] == CombatState.NoInitiative)
        {
            while (true)
            {
                next = Order.PickNext(ref pool);
                if (next == NoActor)
                {
                    if (!Order.NewRound())
                    {
                        return EndCombat(ref active);
                    }
                    continue;
                }
                aiFlag = IsAi(pool);
                next = world.Resolver.Resolve(next);
                if (next >= FirstSlotAbove)
                {
                    state.GrantActions(next, 0);
                    next = NoActor;
                    continue;
                }
                break;
            }
        }
        Store(ref active, next);
        if (next < PartyRoster.FirstNonPartyHandle)
        {
            world.Resolver.RewriteOrderTargets(world.Registers.SelectedActor, (short)next);
            state.TurnActor = next;
            BeginTurn(next);
        }
        world.Engine.Input.Set(1);
        if (!aiFlag)
        {
            return 2;
        }
        var result = Links.AiTurn(next);
        if (result == 2)
        {
            Conditions.EndOfTurn(next);
        }
        Links.FlushDeaths();
        return result;
    }

    // orig: the end test of sub_61787 (L_012A): the music goes back, the story fight ends, powers are forgotten, the sweep runs, the party
    // is reset and either the exploration music, the interface and the saved orders come back or the game over screens start
    private int EndCombat(ref int active)
    {
        var state = world.CombatState;
        if (world.Engine.Music.Enabled)
        {
            world.CombatHost.Music(state.MusicByte - MusicOffset);
        }
        world.Story?.End();
        End.ForgetPowers();
        Conditions.SweepAfterCombat();
        world.CombatHost.Redraw();
        End.ResetParty();
        if (!world.GameOver)
        {
            End.RestoreMusic();
            End.Refresh();
            Order.RestoreOrders();
        }
        Store(ref active, NoActor);
        return 0;
    }

    // orig: the driver's actor argument is a pointer to the current actor word DS:4979 (every caller passes it) and sub_61787 stores the
    // chosen actor through it before the turn runs (mov [di], si at exe 0x57322), so the cursor selection (sub_28197 -> sub_29C89 reads DS:4979)
    // and every callee of the turn already see the new actor
    private void Store(ref int active, int actor)
    {
        active = actor;
        world.Engine.Input.CursorSource = (short)actor;
    }

    /// <summary>The combat boundary flush: every moving, visible actor stops moving and the animation is pumped once.</summary>
    // orig: sub_291B0 exe 0x1E5B0 matched: input mode 1 meanwhile, the actors with flag 0x20 and without 0x80 lose 0x20 (sub_89FC8(actor, 1))
    public void BoundaryFlush()
    {
        var input = world.Engine.Input;
        var saved = input.UpdateMode;
        input.UpdateMode = 1;
        for (var actor = 0; actor < OrderTable.Slots; actor++)
        {
            var flags = world.Actors.Flags(actor);
            if ((flags & ActorFlags.Moving) != 0 && (flags & ActorFlags.Hidden) == 0)
            {
                world.Actors.SetFlags(actor, (byte)(flags & ~ActorFlags.Moving));
                world.CombatHost.Animate(actor, 1);
            }
        }
        input.UpdateMode = saved;
    }

    private bool IsAi(int pool) => (world.CombatState.Field(pool, CombatRecords.Flags) & AiFlag) != 0;

    private byte CombatField(int handle, int offset) => world.CombatState.Field(world.CombatState.PoolIndex(handle), offset);

    private byte RecordByte(int index, int offset)
    {
        var records = world.Objects.Pool(ObjectKind.Combatant)!;
        var stride = world.Objects.Layout.Stride(ObjectKind.Combatant);
        return (ushort)index * stride + offset < records.Length ? records[(ushort)index * stride + offset] : (byte)0;
    }
}
