namespace DarkSun.Core.World;

/// <summary>The kinds of the game's Request opcode, in the numbers the original's dispatcher uses (kind 0 and kinds above 20 do nothing).</summary>
// The codes read by the original's Request dispatcher (exe 0x7FF30, ported in GameWorld.RequestServices) (overlay 189; the maintainers' notes (not published))
internal enum RequestCode : ushort
{
    /// <summary>Rest the party and raise the fallen (<c>Rest.Run(1, hours)</c>).</summary>
    RestRevive = 1,

    /// <summary>Set the state of the portals of an actor.</summary>
    PortalState = 2,

    /// <summary>A skill check of an actor or the party.</summary>
    SkillCheck = 3,

    /// <summary>Rest the party (<c>Rest.Run(0, hours)</c>).</summary>
    Rest = 4,

    /// <summary>Toggle actors.</summary>
    Toggle = 5,

    /// <summary>Play the story scene of a selector.</summary>
    PlayEffect = 6,

    /// <summary>Spring a trap.</summary>
    Trap = 7,

    /// <summary>Select a monster encounter.</summary>
    Monster = 8,

    /// <summary>Replace actors.</summary>
    Replace = 9,

    /// <summary>Set the "blocked" flag (0x40) of a map cell: nothing can step onto it.</summary>
    SetBlocked = 10,

    /// <summary>Clear the "blocked" flag (0x40) of a map cell.</summary>
    ClearBlocked = 11,

    /// <summary>Set the "blocks sight" flag (0x80) of a map cell.</summary>
    SetBlocksSight = 12,

    /// <summary>Clear the "blocks sight" flag (0x80) of a map cell.</summary>
    ClearBlocksSight = 13,

    /// <summary>Begin the story encounter.</summary>
    Story = 14,

    /// <summary>Set the input mode.</summary>
    InputMode = 15,

    /// <summary>Request music.</summary>
    Music = 16,

    /// <summary>Show a view.</summary>
    View = 17,

    /// <summary>Set the allegiance of an actor.</summary>
    SetAllegiance = 18,

    /// <summary>End the game.</summary>
    GameOver = 19,

    /// <summary>Count the combatants by allegiance.</summary>
    Count = 20,
}
