namespace DarkSun.Core.Scripting;

/// <summary>Name slots kept in memory, all 0 at first: for running scripts before the engine cells they mirror exist.</summary>
// DIVERGENCE: the original's name slots are engine cells (mode, position, region, object registers, time, money);
// here they are plain storage until those subsystems are ported.
public sealed class ScriptNameSlots : IScriptNames
{
    private readonly Dictionary<int, int> _slots = [];

    /// <inheritdoc/>
    public int Read(int slot) => _slots.GetValueOrDefault(slot);

    /// <inheritdoc/>
    public void Write(int slot, int value) => _slots[slot] = value;
}

