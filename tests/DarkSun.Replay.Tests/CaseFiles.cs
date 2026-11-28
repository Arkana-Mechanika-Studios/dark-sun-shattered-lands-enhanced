using System.Security.Cryptography;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Scripting;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Binds a function's case file to what it was captured from before any case is replayed (the maintainers' notes (not published), the pooled
/// fixtures): the contract, the value pool, the case file and the player's script archive and executable must all be the ones
/// the hashes name. A case file whose bindings differ is not replayed at all (it is reported, never counted as a pass).
/// </summary>
internal static class CaseFiles
{
    private static readonly Dictionary<string, string> Hashes = [];

    /// <summary>The hash of a file's bytes (the repository stores fixtures without line-ending conversion).</summary>
    public static string Hash(string path)
    {
        lock (Hashes)
        {
            return Hashes.TryGetValue(path, out var hash) ? hash : Hashes[path] = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        }
    }

    /// <summary>
    /// Checks the bindings of <c>directory/cases/function.json</c>: its contract (<c>directory/function.json</c>), the value pool,
    /// the index's hash of the case file and of the pool, the player's script archive and the original executable.
    /// </summary>
    /// <returns>why the case file cannot be replayed on this machine, or null when every binding holds</returns>
    public static string? Verify(string directory, string function, JsonElement fixture, string gameFolder)
    {
        var contract = Path.Combine(directory, function + ".json");
        if (Hash(contract) != fixture.GetProperty("contract_sha256").GetString())
        {
            return $"{function}: the contract file differs from the one the cases were captured with";
        }
        using var index = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "index.json")));
        var root = index.RootElement;
        if (Hash(Path.Combine(directory, "values.json")) != root.GetProperty("values_sha256").GetString())
        {
            return "the value pool differs from the index's hash";
        }
        var entry = root.GetProperty("functions").EnumerateArray()
            .FirstOrDefault(f => f.GetProperty("fixture").GetString() == "cases/" + function + ".json");
        if (entry.ValueKind != JsonValueKind.Object || Hash(Path.Combine(directory, "cases", function + ".json")) != entry.GetProperty("sha256").GetString())
        {
            return $"{function}: the case file differs from the index's hash";
        }
        if (root.GetProperty("script_archive_sha256").GetString() != fixture.GetProperty("script_archive").GetProperty("sha256").GetString())
        {
            return "the index and the case file name different script archives";
        }
        return GameBinding(root, gameFolder);
    }

    /// <summary>Whether the player's script archive and executable are the captured ones.</summary>
    public static string? GameBinding(JsonElement bound, string gameFolder)
    {
        if (bound.TryGetProperty("script_archive_sha256", out var archive) && Hash(Path.Combine(gameFolder, "GPLDATA.GFF")) != archive.GetString())
        {
            return "the player's GPLDATA.GFF is not the captured archive";
        }
        var exe = Path.Combine(gameFolder, "DSUN.EXE");
        if (File.Exists(exe) && bound.TryGetProperty("original_exe_sha256", out var expected) && Hash(exe) != expected.GetString())
        {
            return "the player's DSUN.EXE is not the captured executable";
        }
        return null;
    }

    /// <summary>The type a contract declares for its return value (null when the function returns nothing).</summary>
    public static string? ReturnType(string directory, string function)
    {
        using var contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, function + ".json")));
        return contract.RootElement.TryGetProperty("return", out var r) && r.ValueKind == JsonValueKind.Object ? r.GetProperty("type").GetString() : null;
    }
}
