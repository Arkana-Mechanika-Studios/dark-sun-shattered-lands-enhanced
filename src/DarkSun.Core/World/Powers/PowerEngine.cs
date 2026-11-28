using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

/// <summary>
/// The power engine: the cast dispatcher and its wrappers, the per-target engine (gates, save, damage, conditions, the descriptor
/// dispatch) and the deferred power stack. One partial file per part of the original: Core (the per-target wrapper and body, saves,
/// damage), Deferred (the stack), Gates (eligibility, target gate, resistance), Dispatch (the descriptor-specific effects), Cast (the
/// dispatcher, direct cast, the damage roll, the spell and psionic wrappers).
/// </summary>
// orig: overlays 179 and 183; the parts' functions are listed in their files
public sealed partial class PowerEngine(GameWorld world)
{
    private const int DescriptorCount = 196;

    /// <summary>The world the engine acts on.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The descriptor of an index (0..195).</summary>
    // orig: image 3CB4:0030 + 32 * descriptor
    public PowerDescriptor Descriptor(int descriptor)
    {
        var table = World.PowerTable ?? throw new ScriptUnsupportedException("The power descriptor table is not loaded.");
        return (uint)descriptor < DescriptorCount
            ? new PowerDescriptor(table.Record(descriptor))
            : throw new ScriptUnsupportedException($"Descriptor {descriptor} is outside the table.");
    }

    /// <summary>The combat records the engine reads by offset.</summary>
    private CombatRecords Records => World.CombatRecords;
}
