using System.Security.Cryptography;

namespace DarkSun.Core.Scripting;

/// <summary>One change to a script chunk: the bytes written at an offset of the chunk.</summary>
public sealed record ScriptEdit(int Offset, byte[] Bytes);

/// <summary>
/// A correction of a bug in the game's own scripts (GPLDATA.GFF) for the <see cref="GameplayMode.Fixed"/> mode. It applies only to the chunk whose
/// SHA-256 it names, so it never changes a script it was not written for (a mod's, another release's); the original bytes are not kept here,
/// only the hash and the new bytes.
/// </summary>
/// <param name="Id">the bug's id, as in <see cref="OriginalFixes.All"/></param>
/// <param name="Type">the chunk type (<see cref="ScriptMachine.Gpl"/> or <see cref="ScriptMachine.Mas"/>)</param>
/// <param name="Edits">same-length changes only: no offset another script, a trigger or a saved game points at moves</param>
public sealed record ScriptFix(string Id, int Type, int Chunk, string Sha256, IReadOnlyList<ScriptEdit> Edits);

/// <summary>The corrections of the game's scripts the Fixed mode makes (each one also a row of <see cref="OriginalFixes.All"/>).</summary>
public static class ScriptFixes
{
    public static IReadOnlyList<ScriptFix> All { get; } =
    [
        // BUG: the Lava Rifts ranger's re-armed sight trigger names entry 86 of GPL 100, the hermit's handler, where the region script registers the ranger at entry 445
        // GPL 100 @0x684 (1668): ClearVisibility of the ranger (-21), then VisibleTrigger 86, 100, -21, 7. Entry 86 is written for the hermit (-81: it clears
        // the hermit's sight trigger and gives the Iron Necklace), and the hermit's own re-arm at 0x68F names the same entry; MAS 27 registers the ranger at
        // GPL 100 entry 445. The re-arm replaces that registration (one sight script per creature), so every later approach to the ranger plays the hermit's scene.
        // FIX(lava-rifts-ranger-hermit): the re-arm names entry 445, the ranger's own handler (the entry operand is the 2-byte form 00 56 -> 01 BD).
        new("lava-rifts-ranger-hermit", ScriptMachine.Gpl, 100, "a4c7e31f6b95fe12a6eeae66ed81e37bf7689dc31f9e7de9cd75c1f745ae8e8a", [new(1669, [0x01, 0xBD])]),
    ];

    /// <summary>Whether the bytes are those the fix was written for.</summary>
    public static bool Matches(ScriptFix fix, ReadOnlySpan<byte> bytes)
    {
        ArgumentNullException.ThrowIfNull(fix);
        return Convert.ToHexStringLower(SHA256.HashData(bytes)) == fix.Sha256;
    }

    /// <summary>A copy of the chunk with the fix's edits written in.</summary>
    public static byte[] Apply(ScriptFix fix, ReadOnlySpan<byte> bytes)
    {
        ArgumentNullException.ThrowIfNull(fix);
        var copy = bytes.ToArray();
        foreach (var edit in fix.Edits)
        {
            edit.Bytes.CopyTo(copy.AsSpan(edit.Offset));
        }
        return copy;
    }
}

/// <summary>
/// A script library that hands out the chunks of <see cref="ScriptFixes"/> corrected while the game's mode is <see cref="GameplayMode.Fixed"/>, and every
/// chunk unchanged in <see cref="GameplayMode.Classic"/>. The mode is read at each load, so a game loaded in the other mode gets its own scripts.
/// A chunk whose bytes are not those a fix was written for (a mod's script, another release) is handed out unchanged, and said once.
/// </summary>
// DIVERGENCE: the original has no Fixed mode; in Classic this is the inner library exactly
/// <param name="fixes">the corrections (<see cref="ScriptFixes.All"/> unless a test gives its own)</param>
public sealed class FixedScriptLibrary(IScriptLibrary inner, Func<GameplayMode> mode, Action<string>? say = null, IReadOnlyList<ScriptFix>? fixes = null)
    : IScriptLibrary
{
    private readonly IReadOnlyList<ScriptFix> _fixes = fixes ?? ScriptFixes.All;
    private readonly HashSet<string> _said = [];

    public byte[]? Load(int chunk, int type)
    {
        var bytes = inner.Load(chunk, type);
        if (bytes is null || mode() != GameplayMode.Fixed || _fixes.FirstOrDefault(f => f.Type == type && f.Chunk == chunk) is not { } fix)
        {
            return bytes;
        }
        if (ScriptFixes.Matches(fix, bytes))
        {
            return ScriptFixes.Apply(fix, bytes);
        }
        if (_said.Add(fix.Id))
        {
            say?.Invoke($"Gameplay: the script fix {fix.Id} is not applied (script {chunk} is not the original's; a mod may have changed it).");
        }
        return bytes;
    }
}
