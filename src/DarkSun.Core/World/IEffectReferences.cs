namespace DarkSun.Core.World;

/// <summary>
/// The effect lists that name an actor handle: the sorted ten-byte effect list (count DS:1E24) keyed by handle, and the
/// 17-byte owner records (count DS:2FC6). When an actor moves to another handle they are rewritten to follow it.
/// </summary>
// orig: actor_rewrite_effect_references sub_7FA86 exe 0x77336 (overlay 189; lists 3BF6:0106 and 4010:0357)
public interface IEffectReferences
{
    /// <summary>Repoints the effects of an actor that moved from one handle to another.</summary>
    void Rewrite(short oldHandle, short newHandle);
}

/// <summary>The world without effects: nothing names an actor, so nothing is rewritten.</summary>
// DIVERGENCE: the effect lists are not modelled. The original rewrites them whenever an actor is relocated; with no effects
// loaded (counts DS:1E24 and DS:2FC6 zero) that is no work, which is the only state this stands for
public sealed class NoEffectReferences : IEffectReferences
{
    public static NoEffectReferences Instance { get; } = new();

    public void Rewrite(short oldHandle, short newHandle)
    {
    }
}
