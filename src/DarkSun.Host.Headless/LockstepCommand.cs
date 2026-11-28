using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Game;
using DarkSun.Persistence;

namespace DarkSun.Host.Headless;

/// <summary>
/// The C# side of the lockstep oracle: reads a
/// dsun.lockstep-request.v1 and writes a dsun.lockstep-actual.v1 with the C# game's typed state at each checkpoint,
/// in projection dsun.game-state.v1. It never reads expected values.
/// </summary>
// DIVERGENCE: the C# game has no game loop yet, so only the "loaded" checkpoint (the state right after loading the
// request's save) can be computed; a request for any other checkpoint fails instead of answering.
internal static class LockstepCommand
{
    private const string RequestSchema = "dsun.lockstep-request.v1";
    private const string ActualSchema = "dsun.lockstep-actual.v1";
    private const string Projection = "dsun.game-state.v1";
    private const string Loaded = "loaded";

    public static int Run(string requestPath, string responsePath)
    {
        var requestBytes = File.ReadAllBytes(requestPath);
        var request = JsonNode.Parse(requestBytes)!.AsObject();
        if ((string?)request["schema"] is EventRequest.Schema or EventRequest.SchemaV2)
        {
            return EventLockstep.Run(requestBytes, request, requestPath, responsePath);
        }
        if ((string?)request["schema"] == Playthrough.PlaythroughRequest.Schema)
        {
            return Playthrough.PlaythroughLockstep.Run(requestBytes, request, requestPath, responsePath);
        }
        if ((string?)request["schema"] != RequestSchema || (string?)request["projection"] != Projection)
        {
            return Fail($"Expected a {RequestSchema} request for projection {Projection}.");
        }
        var folder = GameDirectory.Locate();
        var exe = folder is null ? null : GameFiles.TryReadExecutable(folder);
        if (exe is null)
        {
            return Fail("The player's DSUN.EXE was not found (DSUN_GAME or dsun.local.json).");
        }
        var exeHash = Convert.ToHexStringLower(SHA256.HashData(exe));
        if (exeHash != (string?)request["original_exe_sha256"])
        {
            return Fail("The request names another original executable than the player's.");
        }
        if ((string?)request["save"] is not { } savePath)
        {
            return Fail("The request has no save; the C# host can only start from a loaded save.");
        }
        var saveBytes = File.ReadAllBytes(savePath);
        if (Convert.ToHexStringLower(SHA256.HashData(saveBytes)) != (string?)request["save_sha256"])
        {
            return Fail("The save file does not match the request's hash.");
        }
        var state = SavedGameState.Read(SaveGame.Read(GffArchive.Parse(saveBytes)));

        var checkpoints = new JsonArray();
        foreach (var checkpoint in request["checkpoints"]!.AsArray())
        {
            var label = (string?)checkpoint!["label"];
            if (label != Loaded)
            {
                return Fail($"Checkpoint \"{label}\" needs C# gameplay, which does not exist yet; only \"{Loaded}\" is supported.");
            }
            checkpoints.Add(new JsonObject
            {
                ["label"] = label,
                ["virtual_ms"] = checkpoint["virtual_ms"]?.DeepClone(),
                ["state"] = Project(state),
            });
        }
        var response = new JsonObject
        {
            ["schema"] = ActualSchema,
            ["projection"] = Projection,
            ["request_sha256"] = Convert.ToHexStringLower(SHA256.HashData(requestBytes)),
            ["original_exe_sha256"] = exeHash,
            ["checkpoints"] = checkpoints,
        };
        File.WriteAllText(responsePath, response.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"{responsePath}: {checkpoints.Count} checkpoint(s) from the C# state");
        return 0;
    }

    /// <summary>The dsun.game-state.v1 projection: named values only, in the field names the oracle compares.</summary>
    private static JsonObject Project(GameState s) => new()
    {
        ["region"] = s.Region,
        ["party"] = new JsonArray([.. s.Party.Select(m => (JsonNode)new JsonObject
        {
            ["hp"] = m.Combatant.HitPoints,
            ["psp"] = m.Combatant.PsionicPoints,
            ["character"] = m.CharacterIndex,
            ["base_hp"] = m.Character.BaseHitPoints,
            ["xp"] = m.Character.Experience,
            ["position"] = new JsonArray(m.Position.X, m.Position.Y),
        })]),
        ["occupied_item_count"] = s.Items.Count,
        ["inventory"] = new JsonArray([.. s.Items.Select(i => (JsonNode)new JsonObject
        {
            ["id"] = i.Item.Id,
            ["quantity"] = i.Item.Quantity,
            ["next"] = i.Item.Next,
            ["value"] = i.Item.Value,
            ["pack"] = i.Item.Pack,
            ["item_index"] = i.Item.ItemIndex,
            ["pool_slot"] = i.Slot,
            ["charges"] = i.Item.Charges,
            ["special"] = i.Item.Special,
            ["slot"] = i.Item.Slot,
            ["name_index"] = i.Item.NameIndex,
            ["bonus"] = i.Item.Bonus,
            ["unknown14"] = i.Enchantment,   // the enchantment byte (+20); the key keeps its old name for the recordings
        })]),
        ["global_flags"] = new JsonArray([.. s.Variables.GlobalFlags.Select(f => (JsonNode)f)]),
    };

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
