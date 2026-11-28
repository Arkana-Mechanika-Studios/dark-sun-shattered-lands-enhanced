using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// The attack as the original plays it: a moving attacker first stops, the attacker turns to the target and takes its swing (or
/// shooting) stance, the scene is redrawn, a ranged attack's missile is created, flown and removed, a melee blow's sound plays, and the
/// attacker returns to its stance; the animations play to their end through the host's clock (<see cref="ICombatHost.Animate"/>).
/// Its actor commands, the missile's creation and removal are world state; the redraws, sounds and the flight are the host's.
/// </summary>
// orig: sub_89730 exe 0x81C90 (mechanical asm, overlay 192, 42F2:0020) with sub_898C1 exe 0x81E21 (matched, the stance) and sub_8A00B
// exe 0x8256B (the fixed redraw passes); tests: the step-7 playthrough (oracle/contracts/playthrough/party-sequence.json)
public sealed class AttackAnimation(GameWorld world) : IAttackPresentation
{
    private const int SwingStance = 4;
    private const int ShotStance = 5;
    private const int MissileFlags = 7;
    private const int MissileSound = 0x3F;

    public void Swing(int attacker, int target, int direction, int distance, int itemId)
    {
        var actors = world.Actors;
        var host = world.CombatHost;
        // orig: outside input mode 1 a moving attacker stops first: flag 0x20 cleared, sub_89FC8(attacker, 1)
        if (world.Engine.Input.UpdateMode != 1 && (actors.Flags(attacker) & ActorFlags.Moving) != 0)
        {
            actors.SetFlags(attacker, (byte)(actors.Flags(attacker) & ~ActorFlags.Moving));
            host.Animate(attacker, 1);
        }
        var ranged = distance > 1;
        var stance = ranged ? ShotStance : SwingStance;
        Stance(attacker, ref direction, stance);
        // orig: sub_8A00B(stance == 5 ? 1 : 2)
        host.Passes(stance == ShotStance ? 1 : 2);
        if (ranged)
        {
            Missile(attacker, target, itemId);
        }
        else if (ActorFootprint.Character(world.Objects, attacker) is { } character)
        {
            // orig: sub_2D38F, the character record's word +0x44 (its attack sound) when not 0
            var sound = (byte)CombatRecords.Word(world.CombatRecords.Character(character), CombatRecords.AttackSound);
            if (sound != 0)
            {
                host.Sound(sound);
            }
        }
        host.Animate(attacker, 1);
        Stance(attacker, ref direction, 0);
        host.Animate(attacker, 1);
    }

    // orig: the ranged branch: the missile's image by the item (0x3F2 / 0xA56 an arrow 0x1FB5, 0x3F7 / 0x3F8 / 0x9E5 / 0xA54 0x2134, any other
    // 0x1FA5), created by sub_2E48A(image, -1, x, y, 0, 0, 7) at the attacker, sound 0x3F, the flight sub_89F7E(missile, target, 4), the missile's
    // visible object removed (sub_2E839(index, 1, 0x10001)), sub_284FD(1) and sub_8A00B(1)
    // C: the creation point is the cached x less half the sprite's height and the cached y less half its width (the original's operands)
    private void Missile(int attacker, int target, int itemId)
    {
        var actors = world.Actors;
        var image = itemId switch
        {
            0x3F2 or 0xA56 => 0x1FB5,
            0x3F7 or 0x3F8 or 0x9E5 or 0xA54 => 0x2134,
            _ => 0x1FA5,
        };
        var record = actors.RecordBytes(attacker);
        var (x, y) = actors.CachedPosition(attacker);
        var halfWidth = (sbyte)record[18] / 2;
        var halfHeight = (sbyte)record[19] / 2;
        var missile = world.Creation is { } creation ? creation.Create(image, -1, (short)(x - halfHeight), (short)(y - halfWidth), 0, 0, MissileFlags) : -1;
        if (missile == -1)
        {
            return;
        }
        var host = world.CombatHost;
        host.Sound(MissileSound);
        host.Missile(missile, target);
        world.Removal.Remove(actors.VisibleIndex(missile), 1, 0x10001);
        host.Redraw();
        host.Passes(1);
    }

    /// <summary>Selects a combatant's stance animation for a facing: stance 0 the ordinary one, 1 keeps the facing, others snap the diagonals
    /// 1 / 3 to 2 and 5 / 7 to 6; a facing outside 0..7 becomes 0 (in the caller's variable too).</summary>
    // orig: sub_898C1 exe 0x81E21 matched: catalog kind 2 only; sub_2F8C9, then sub_30290(actor, selector(animation, byte DS:1184[facing] + stance - 1))
    public void Stance(int actor, ref int facing, int stance)
    {
        if (world.Objects.Entry(actor).Kind != ObjectKind.Combatant)
        {
            return;
        }
        if (facing is < 0 or > 7)
        {
            facing = 0;
        }
        if (stance != 1)
        {
            facing = facing switch
            {
                5 or 7 => 6,
                1 or 3 => 2,
                _ => facing,
            };
        }
        var animations = world.Engine.Animations;
        animations.Materialize(actor);
        var entry = NoncombatWalk.WalkEntry[facing] + stance - 1;
        var animation = world.Actors.Animation(actor);
        var selector = animations.Cache is { } cache && animation >= 0 ? cache.Selector(animation, entry) : 0;
        animations.SetCommand(actor, (byte)selector);
    }
}
