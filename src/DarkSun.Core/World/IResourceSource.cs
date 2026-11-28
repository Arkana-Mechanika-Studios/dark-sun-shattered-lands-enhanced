namespace DarkSun.Core.World;

/// <summary>The kinds of game resource that creating an actor reads.</summary>
public enum ResourceKind
{
    /// <summary>The records of a creature or item, with the header of each ("RDFF").</summary>
    // orig: tag 0x46464452
    Records,

    /// <summary>An object definition: flags, offsets, sprite and animation ("OJFF", 16 bytes).</summary>
    // orig: tag 0x46464A4F
    Definition,

    /// <summary>An animation: 72 bytes of selectors, then the command stream ("SCMD").</summary>
    // orig: tag 0x444D4353
    Animation,

    /// <summary>The monster encounter table ("MONR", chunk 1): 42-byte rows of a region word and ten (id, weight) pairs.</summary>
    // orig: tag 0x524E4F4D, read by request_monster_table sub_88824 exe 0x80BE4
    Encounters,
}

/// <summary>
/// Where the game's resources come from. The simulation never opens a file: the host supplies the bytes of a resource, whole,
/// or says it has none.
/// </summary>
// orig: the resource loader's size query sub_34BAB and read sub_34AA4 (called as vm_resource_size and
// vm_resource_read by exe 0x68000, 0x24487, 0x24D30); a failing query or read is "null" here
public interface IResourceSource
{
    /// <summary>The bytes of a resource, or null when the game has no such resource.</summary>
    byte[]? Read(ResourceKind kind, int resource);
}
