using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Host.Tests;

/// <summary>
/// The comparison of the wired SDL game with the recorded projection of schema dsun.cr12-new-game-frontend.v1 (oracle/frontend.py project(), the typed layouts of
/// oracle/contracts/frontend/types.json): each cell the C# game has a counterpart for is read from the product's own state and compared with the original's.
/// </summary>
/// <remarks>
/// NOT COMPARED (no C# counterpart, or native observations): <c>movie</c> (the native XMIDI observations of the opening, "no per-frame timing is inferred"), <c>state_sha256</c>,
/// <c>party_slots</c> and <c>death_queue</c> (the party-slot table at DS:3972:0C36 and the death schedule have no C# state before the scene runs), and the native heap pointers
/// <c>active_character</c> / <c>active_combat</c> (the contract publishes presence, not addresses; the C# creation scratch is compared as <c>creation_character</c>). The clock is a
/// manual observation until the title's Start; afterwards it is the running native clock and is not compared (replay.json clock_extension).
/// </remarks>
internal static class ColdStartProjection
{
    private const int CharacterStride = 71, CombatStride = 58;

    /// <summary>The cells where the C# game differs from the original after an event (empty: equal).</summary>
    /// <param name="compareClock">the clock is still the manual one</param>
    public static List<string> Compare(SdlColdStartRig rig, JsonObject projection, JsonObject types, bool compareClock)
    {
        var rows = new List<string>();
        void Cell(string name, long original, long actual)
        {
            if (original != actual)
            {
                rows.Add($"{name}: original {original}, C# {actual}");
            }
        }
        var world = rig.Session.World;
        var creation = rig.Screens.Creation?.Creation;
        Cell("random_state", (long)projection["random_state"]!, world.Random.State);
        Cell("character_dialog", (long)projection["character_dialog"]!, world.Screens.Dialog ? 1 : 0);
        Cell("region_mode", (long)projection["region_mode"]!, world.SceneMode);
        Cell("all_party_dead", (long)projection["all_party_dead"]!, world.GameOver ? 1 : 0);
        if (projection["region"] is { } region)
        {
            Cell("region", (long)region, world.Region);
        }
        if (compareClock)
        {
            Cell("clock", (long)projection["clock"]!, world.Engine.Animations.Clock);
        }
        Cell("creation_sphere_mask", (long)projection["creation_sphere_mask"]!, creation?.SphereMask ?? 0);
        Cell("creation_school_mask", (long)projection["creation_school_mask"]!, creation?.SchoolMask ?? 0);

        var fields = types["characters"]!["fields"]!.AsArray();
        var characters = world.Objects.Pool(ObjectKind.Character)!;
        foreach (var row in projection["characters"]!.AsArray())
        {
            var index = (int)row!["index"]!;
            Record(rows, $"characters[{index}]", row.AsObject(), characters.AsSpan(index * CharacterStride, CharacterStride), fields);
            var classes = row["class_ids"]!.AsArray().Select(c => (int)c!).ToArray();
            for (var i = 0; i < 3; i++)
            {
                Cell($"characters[{index}].class_ids[{i}]", classes[i], characters[index * CharacterStride + 33 + i]);
            }
        }
        var combatFields = types["optional_combat"]!["fields"]!.AsArray();
        var combat = world.Objects.Pool(ObjectKind.Combatant)!;
        foreach (var row in projection["party_combat"]!.AsArray())
        {
            var index = (int)row!["index"]!;
            Record(rows, $"party_combat[{index}]", row.AsObject(), combat.AsSpan(index * CombatStride, CombatStride), combatFields);
        }
        if (projection["creation_character"] is JsonObject scratch && creation is { ActiveIsScratch: true })
        {
            Record(rows, "creation_character", scratch, creation.Scratch, fields);
        }

        var pointers = projection["pointers"]!.AsObject();
        // the original's title pointer is never cleared (DS:3C7F keeps the freed window's address)
        Cell("pointers.title_window", Bool(pointers["title_window"]), rig.TitleOpened ? 1 : 0);
        Cell("pointers.statistics_window", Bool(pointers["statistics_window"]), world.Screens.Open == CharacterScreen.Statistics ? 1 : 0);
        Cell("pointers.active_window", Bool(pointers["active_window"]), creation is { IsOpen: true } || world.Screens.Open != CharacterScreen.None ? 1 : 0);
        Cell("pointers.save_window", Bool(pointers["save_window"]), rig.Save is { Active: true } ? 1 : 0);
        Cell("pointers.game_over_window", Bool(pointers["game_over_window"]), 0);

        if (projection["cr16_reads"] is JsonObject reads)
        {
            CompareReads(rows, rig, reads);
        }

        if (rig.Save?.Menu is { } menu)
        {
            var saved = projection["save_menu"]!.AsObject();
            Cell("save_menu.load_flag", (long)saved["load_flag"]!, menu.LoadFlag ? 1 : 0);
            Cell("save_menu.base_slot", (long)saved["base_slot"]!, menu.BaseSlot);
            Cell("save_menu.selected_slot", (long)saved["selected_slot"]!, menu.SelectedSlot);
            foreach (var record in saved["records"]!.AsArray())
            {
                var index = (int)record!["index"]!;
                foreach (var (field, text) in new[] { ("filename", menu.Filename(index)), ("caption", menu.Caption(index)) })
                {
                    Cell($"save_menu.records[{index}].{field}.length", (long)record[field]!["length"]!, text.Length);
                    if ((string)record[field]!["sha256"]! != Convert.ToHexStringLower(SHA256.HashData(Encoding.Latin1.GetBytes(text))))
                    {
                        rows.Add($"save_menu.records[{index}].{field}.sha256: original {(string)record[field]!["sha256"]!}, C# differs");
                    }
                }
            }
        }
        return rows;
    }

    private static long Bool(JsonNode? value) => (bool)value! ? 1 : 0;

    /// <summary>
    /// The creation reads of a recorded-session creation stage (oracle/cr16_creation.py creation_reads, projection_extension dsun.cr16-creation-reads.v1): the catalog's free-list heads
    /// and counts (DS:4D70/4D72/4D74, DS:4C48/4C4A), the lists walked through the catalog's index words, the catalog's hash, the item records' free head DS:4D76 with its chain
    /// through the +4 words, the item pool's hash, and the party slot the active-record pointers DS:119C / DS:11A0 name ("other" for the creation scratch records).
    /// NOT COMPARED: halfling_range_rule (native observations of what sub_847D9's race-6 range clause reads; CombatRules.ToHitModifier).
    /// </summary>
    private static void CompareReads(List<string> rows, SdlColdStartRig rig, JsonObject reads)
    {
        var world = rig.Session.World;
        var lists = world.Resolver.FreeLists;
        var objects = world.Objects;
        void Cell(string name, JsonNode? original, string actual)
        {
            var expected = original is null ? "null" : original.ToJsonString();
            if (expected != actual)
            {
                rows.Add($"cr16_reads.{name}: original {expected}, C# {actual}");
            }
        }
        static string Json(IEnumerable<int> values) => "[" + string.Join(",", values) + "]";
        // python json.dumps of a list of ints
        static string Sha(IEnumerable<int> values) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes("[" + string.Join(", ", values) + "]")));
        var catalog = objects.Catalog.ToArray();
        List<int> Chain(int head)
        {
            var found = new List<int>();
            while (head != ObjectStore.NoObject && found.Count < 600 && head >= 0 && head < catalog.Length / 3)
            {
                found.Add(head);
                head = (short)(catalog[3 * head + 1] | catalog[3 * head + 2] << 8);
            }
            return found;
        }
        var heads = reads["free_list_heads"]!;
        Cell("free_list_heads.order_slots", heads["order_slots"], lists.Head(DarkSun.Core.World.CatalogList.OrderSlots).ToString());
        Cell("free_list_heads.reserved", heads["reserved"], lists.Head(DarkSun.Core.World.CatalogList.Reserved).ToString());
        Cell("free_list_heads.actors", heads["actors"], lists.Head(DarkSun.Core.World.CatalogList.Actors).ToString());
        var counts = reads["free_list_counts"]!;
        Cell("free_list_counts.reserved", counts["reserved"], lists.Count(DarkSun.Core.World.CatalogList.Reserved).ToString());
        Cell("free_list_counts.actors", counts["actors"], lists.Count(DarkSun.Core.World.CatalogList.Actors).ToString());
        Cell("catalog_sha256", reads["catalog_sha256"], $"\"{Convert.ToHexStringLower(SHA256.HashData(catalog))}\"");
        Cell("order_slot_chain", reads["order_slot_chain"], Json(Chain(lists.Head(DarkSun.Core.World.CatalogList.OrderSlots))));
        foreach (var (name, list) in new[] { ("actor", DarkSun.Core.World.CatalogList.Actors), ("reserved", DarkSun.Core.World.CatalogList.Reserved) })
        {
            var found = Chain(lists.Head(list));
            Cell(name + "_chain_length", reads[name + "_chain_length"], found.Count.ToString());
            Cell(name + "_chain_head", reads[name + "_chain_head"], Json(found.Take(8)));
            Cell(name + "_chain_sha256", reads[name + "_chain_sha256"], $"\"{Sha(found)}\"");
        }
        Cell("item_free_head", reads["item_free_head"], objects.FreeItemRecord.ToString());
        if (reads["item_pool_sha256"] is { } poolHash && objects.Pool(ObjectKind.Item) is { } pool)
        {
            Cell("item_pool_sha256", poolHash, $"\"{Convert.ToHexStringLower(SHA256.HashData(pool.AsSpan(0, Math.Min(pool.Length, 400 * 21))))}\"");
            var links = Enumerable.Range(0, Math.Min(400, pool.Length / 21)).Select(i => (int)(short)(pool[21 * i + 4] | pool[21 * i + 5] << 8)).ToList();
            Cell("item_links_sha256", reads["item_links_sha256"], $"\"{Sha(links)}\"");
            var chain = new List<int>();
            for (var at = objects.FreeItemRecord; at != ObjectStore.NoObject && chain.Count < 401 && at >= 0 && at < links.Count; at = links[at])
            {
                chain.Add(at);
            }
            Cell("item_free_chain", reads["item_free_chain"], Json(chain));
        }
        // the active-record pointers: the creation scratch while creation is open ("other"), else the member the screens last made active (-1: the null pointer)
        var scratch = rig.Screens.Creation?.Creation is { ActiveIsScratch: true };
        var active = scratch ? "\"other\"" : world.Screens.ActiveActor.ToString();
        Cell("active_character_slot", reads["active_character_slot"], active);
        Cell("active_combat_slot", reads["active_combat_slot"], active);
    }

    private static void Record(List<string> rows, string name, JsonObject expected, ReadOnlySpan<byte> record, JsonArray fields)
    {
        foreach (var field in fields)
        {
            var fieldName = (string)field![1]!;
            if (expected[fieldName] is not { } value)
            {
                continue;
            }
            var offset = (int)field[0]!;
            var actual = (string)field[2]! switch
            {
                "i8" => (long)(sbyte)record[offset],
                "u8" => record[offset],
                "i16" => (short)(record[offset] | record[offset + 1] << 8),
                "u16" => (ushort)(record[offset] | record[offset + 1] << 8),
                var other => throw new InvalidDataException(other),
            };
            if ((long)value != actual)
            {
                rows.Add($"{name}.{fieldName}: original {(long)value}, C# {actual}");
            }
        }
    }
}
