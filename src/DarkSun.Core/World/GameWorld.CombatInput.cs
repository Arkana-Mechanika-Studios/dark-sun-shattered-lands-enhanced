using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

// The player's combat commands: the view's left click in every input mode, the command menu, the right button's mode cycle.
public sealed partial class GameWorld
{
    private CombatCommands? _combatInput;
    private Targeting? _targeting;

    /// <summary>The player's commands: clicks, the command menu and the input mode cycle.</summary>
    public CombatCommands CombatInput => _combatInput ??= CreateCombatInput();

    // the turn machine opens the actor's command menu when a party member has no moves left (CombatLinks.CommandMenu)
    private CombatCommands CreateCombatInput()
    {
        var commands = new CombatCommands(this);
        Flow.Links.CommandMenu = (x, y) => commands.CommandMenu(x, y);
        commands.AttackHandler = (attacker, target, distance) => Attacks.Attack(attacker, target, distance);
        // orig: sub_25F48 exe 0x1B7A6 ends a targeted power's click with sub_62DC1 (the death queue is drained)
        commands.FlushDeaths = () => Attacks.Flush();
        return commands;
    }

    /// <summary>Input mode 5: the targeting of a power or thrown attack.</summary>
    public Targeting Targeting => _targeting ??= CreateTargeting();

    private Targeting CreateTargeting()
    {
        var targeting = new Targeting(this);
        targeting.Geometry = new PowerGeometry(this, targeting);
        targeting.Caster = new PowerCastService(this);
        return targeting;
    }

    private PsionicPermission? _psionics;

    /// <summary>Whether a party member can start a psionic power (the check before the targeting begins).</summary>
    public PsionicPermission Psionics => _psionics ??= new PsionicPermission(this);

    private AreaCollectors? _areas;

    /// <summary>The collectors of the creatures in an area (ring, sector, rectangle) and the pixel distance and angle they use.</summary>
    public AreaCollectors Areas => _areas ??= new AreaCollectors(this);
}
