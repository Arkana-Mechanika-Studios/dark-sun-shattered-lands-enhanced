using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

/// <summary>The end of combat: the party reset, forgetting prepared powers, the exploration music, and choosing the party member who leads.</summary>
// orig: sub_64340 exe 0x59D20, sub_64479 exe 0x59E59, sub_66F8D exe 0x5CEBD, sub_6CB54 exe 0x63004 (matched), sub_28850 exe 0x1DC50,
// sub_8F24F exe 0x87CDF (mechanical asm)
public sealed class CombatEnd(GameWorld world)
{
    private const byte VisibleFlags = 0x50;
    private const int StatusAlive = (int)CombatStatus.Okay;
    private const int StatusOutCold = (int)CombatStatus.OutCold;
    private const int ParkedX = 0x840;
    private const int ParkedY = 0x660;
    private const int PowerSlots = 0x22;
    private const int FlagPrepared = 2;
    private const int FirstPowerEffect = 0x8A;

    /// <summary>
    /// The party after combat: each member loses the held effect and its order; a member that is down (status 1..3) is up again with at
    /// least 1 hit point; any other gets its visible record marked. When someone is up, the first living member leads; else the game is over.
    /// </summary>
    // orig: sub_64340 exe 0x59D20 matched: DS:116A = 1; it becomes 0 only for a member with hit points who is not status 3 (a member at 0
    // hit points is lifted to 1 and does not clear it); the last step is sub_28850(first status-1 member, 0) or sub_862E9
    public void ResetParty()
    {
        var state = world.CombatState;
        world.SetGameOverFlag(true);
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            var (kind, pool) = world.Objects.Entry(member);
            if (kind != ObjectKind.Combatant)
            {
                continue;
            }
            world.Effects?.RemoveKind((short)member, EffectKind.Paralyzed);
            world.Orders.SetKind(member, 0);
            world.Paths.SetDirection(member, PathTable.NoDirection);
            switch ((sbyte)state.Field(pool, CombatRecords.Status))
            {
                case 1 or 2 or 3:
                    if (state.Word(pool, CombatRecords.HitPoints) < 1)
                    {
                        state.SetWord(pool, CombatRecords.HitPoints, 1);
                    }
                    else if (state.Field(pool, CombatRecords.Status) != StatusOutCold)
                    {
                        world.SetGameOverFlag(false);
                    }
                    state.SetField(pool, CombatRecords.Status, StatusAlive);
                    break;
                default:
                    var visible = world.Resolver.Visible;
                    var index = world.Actors.VisibleIndex(member);
                    var record = visible.Get(index);
                    visible.Set(index, record with { Flags = (byte)(record.Flags | VisibleFlags) });
                    break;
            }
        }
        if (world.GameOver)
        {
            world.Flow.Links.GameOver();
            return;
        }
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            var (kind, pool) = world.Objects.Entry(member);
            if (kind == ObjectKind.Combatant && state.Field(pool, CombatRecords.Status) == StatusAlive)
            {
                SelectMember(member, false);
                return;
            }
        }
    }

    /// <summary>Makes a party member the selected one: orders aimed at the old selection follow, the old one is parked off the map and the new takes its place.</summary>
    // orig: select_party_member sub_28850 exe 0x1DC50 (mechanical asm), UNCERTAIN name: only a party member (below 4) in condition (status
    // 2 or less) that is not selected already; the followers' placing happens unless DS:1168 is set; the new leader gets a kind 15 order to
    // its own tile, planned at once
    public void SelectMember(int member, bool redraw)
    {
        var state = world.CombatState;
        if (member >= PartyRoster.Size)
        {
            return;
        }
        var old = world.Registers.SelectedActor;
        if (old == member)
        {
            return;
        }
        var (_, pool) = world.Objects.Entry(member);
        if ((sbyte)state.Field(pool, CombatRecords.Status) > 2)
        {
            return;
        }
        world.Resolver.RewriteOrderTargets(old, (short)member);
        world.Engine.Input.CursorSource = world.Registers.SelectedActor;
        if (world.PlaceFollowers)
        {
            return;
        }
        world.Actors.SetFlags(member, (byte)(world.Actors.Flags(member) & 0x7F));
        world.Actors.SetFlags(old, (byte)(world.Actors.Flags(old) | 0x80));
        var (oldX, oldY) = world.Actors.CachedPosition(old);
        world.Placer.Place(member, oldX, oldY);
        world.Placer.Place(old, ParkedX, ParkedY);
        var (x, y) = world.Actors.CachedPosition(member);
        world.Orders.Issue(member, OrderKind.Coordinate, (short)(x >> 4), (short)(y >> 4));
        world.PathService.Run(member, true);
        if (redraw)
        {
            world.CombatHost.Redraw();
        }
    }

    /// <summary>Forgets the prepared powers of the party.</summary>
    // orig: sub_64479 exe 0x59E59 matched: every member and slot whose prepared bit (2) is set goes through sub_66F8D
    public void ForgetPowers()
    {
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            for (var slot = 0; slot < PowerSlots; slot++)
            {
                if ((world.CombatState.PowerFlags[member * PowerSlots + slot] & FlagPrepared) != 0)
                {
                    ForgetPower(member, slot);
                }
            }
        }
    }

    // orig: sub_66F8D exe 0x5CEBD matched: clears the prepared bit and removes the effects of the member that were cast from the slot
    // (parameter = slot + 0x8A and source = the member), by serial through sub_7ED32
    public void ForgetPower(int member, int slot)
    {
        world.CombatState.PowerFlags[member * PowerSlots + slot] &= 0xFD;
        var effects = world.Effects;
        if (effects is null)
        {
            return;
        }
        var table = effects.Table;
        var parameter = slot + FirstPowerEffect;
        for (var index = 0; index < EffectTable.Capacity; index++)
        {
            if (table.Parameter(index) == parameter && table.Source(index) == member)
            {
                effects.RemoveSerial(ForgottenEffectOwner(member, table.Owner(index), world.Fixed), table.Serial(index));
            }
        }
    }

    /// <summary>The actor whose effect list a forgotten power's effect is removed from (the effect's serial is its carrier's).</summary>
    // C: the removal step of ForgetPower
    // BUG: the effect is removed from the caster's own list with the carrier's serial, so an effect on another (Share Strength) stays and an
    // unrelated effect of the caster with the same serial may go instead
    internal static short ForgottenEffectOwner(int member, short carrier, bool fixedMode) =>
        // FIX(maintained-power-end-wrong-owner): the effect is removed from the actor that carries it
        fixedMode ? carrier : (short)member;

    /// <summary>The exploration music comes back once.</summary>
    // orig: sub_6CB54 exe 0x63004 matched: byte DS:0D9A becomes 1 and, with sound on, track 1 is selected: Request 16's cache (MusicState.Request)
    public void RestoreMusic() => world.Engine.Music.Request(1);

    /// <summary>The interface refresh after combat.</summary>
    // orig: sub_8F24F exe 0x87CDF: sub_856F5 (the open dialogs end), then the overlay-local sub_8F066 with 0 (PartyLevelUp.Advance: the party gains the
    // levels its experience has reached); the redraw is the host's
    // DIVERGENCE: a world without the executable's creation tables (a test's) skips the level check
    public void Refresh()
    {
        world.EndDialogs();
        if (world.CreationData is not null)
        {
            world.LevelUp.Advance(false);
        }
        world.CombatHost.Redraw();
    }
}
