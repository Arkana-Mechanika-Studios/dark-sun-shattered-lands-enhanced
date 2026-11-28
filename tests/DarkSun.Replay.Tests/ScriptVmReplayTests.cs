using System.Security.Cryptography;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Scripting;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's captured script-VM function calls (oracle/contracts/script_vm, schema
/// dsun.script-vm-fixtures.v1, the maintainers' notes (not published)) against <see cref="ScriptMachine"/>: each complete case puts
/// the machine in the captured entry state, runs the same function, and compares the machine's whole modelled state
/// with the captured exit state. Scripts come from the player's GPLDATA.GFF, checked by hash.
/// </summary>
public sealed class ScriptVmReplayTests(ITestOutputHelper output)
{
    [Fact]
    public void EveryCompleteCaseReplaysToTheOriginalsState()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var root = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "script_vm");
        var pool = FixtureValues.Pool(Path.Combine(root, "values.json"));
        var archive = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")));
        var library = new ScriptLibrary(archive);
        var failures = new List<string>();
        var (passed, skipped) = (0, 0);
        foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "cases"), "*.json").Order())
        {
            var name = Path.GetFileNameWithoutExtension(path);
            using var descriptor = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, name + ".json")));
            using var fixture = JsonDocument.Parse(File.ReadAllText(path));
            var offset = descriptor.RootElement.GetProperty("original").GetProperty("file_offset").GetInt32();
            var opcodes = descriptor.RootElement.GetProperty("opcodes").EnumerateArray().Select(o => (byte)o.GetInt32()).ToList();
            var (ok, bad, unsupported) = (0, 0, 0);
            foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                if (!c.GetProperty("complete").GetBoolean())
                {
                    continue;
                }
                var replay = new Case(c, pool, library);
                var outcome = replay.Run(offset, opcodes);
                if (outcome is null)
                {
                    ok++;
                }
                else if (outcome.StartsWith("unsupported", StringComparison.Ordinal))
                {
                    unsupported++;
                }
                else
                {
                    bad++;
                    failures.Add($"{name} case {c.GetProperty("id").GetString()}: {outcome}");
                }
            }
            if (ok + bad + unsupported > 0)
            {
                output.WriteLine($"{name} opcodes [{string.Join(",", opcodes.Select(o => o.ToString("X2")))}]: {ok} pass, {bad} fail, {unsupported} not replayable");
            }
            passed += ok;
            skipped += unsupported;
        }
        output.WriteLine($"{passed} cases replay exactly, {failures.Count} differ, {skipped} not replayable");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(30)));
        Assert.True(passed > 300, $"only {passed} cases replayed");
    }

    /// <summary>One captured call and the machine set up to repeat it.</summary>
    internal sealed class Case
    {
        private readonly JsonElement _case;
        private readonly ScriptLibrary _library;
        private readonly VmReplayState _state;

        /// <summary>The world the machine calls; the default refuses every service (recorded entry states supply a recording one for the opcode they replay).</summary>
        public IScriptWorld World { get; init; } = new NoWorld();

        /// <summary>The text window the machine prints to; the default refuses every call.</summary>
        public IScriptText Text { get; init; } = new NoText();

        /// <summary>The object system the machine searches; the default refuses every call.</summary>
        public IScriptObjects Objects { get; init; } = new NoObjects();

        public Case(JsonElement c, Dictionary<string, JsonElement> pool, ScriptLibrary library)
        {
            (_case, _library) = (c, library);
            _state = new VmReplayState(c, pool, library);
        }

        /// <returns>null when the replay matches; otherwise the first differences, or "unsupported: why"</returns>
        /// <param name="arguments">the call's stack words after the return address (recorded-entry entry states), in order</param>
        /// <param name="call">replaces the dispatch below for a function with no machine member (it returns a difference, or null)</param>
        public string? Run(int function, IReadOnlyList<byte> opcodes, IReadOnlyList<long>? arguments = null, Func<ScriptMachine, string?>? call = null)
        {
            if (_state.ChunkMismatch() is { } mismatch)
            {
                return mismatch;
            }
            var input = _case.GetProperty("input");
            var names = new CapturedNames(_state, input);
            var draws = new Queue<int>(_case.GetProperty("random_draws").EnumerateArray().Select(d => d.GetInt32()));
            var machine = new ScriptMachine(_library, new ScriptHost(names, Objects, Text, World,
                () => draws.Count > 0 ? draws.Dequeue() : throw new InvalidOperationException("more random draws than captured")));
            string? why = _state.Hydrate(machine, input);
            if (why is not null)
            {
                return "unsupported: " + why;
            }
            int? returned = null;
            string? extra = null;
            try
            {
                switch (function)
                {
                    case var _ when call is not null:
                        extra = call(machine);
                        break;
                    case 0x98C9: // vm_set_stop
                        machine.SetStop();
                        break;
                    case 0x98E4: // vm_trace_prefix
                        machine.TracePrefix();
                        break;
                    case 0x99D5: // vm_push_ip(ip)
                        machine.PushIp((int)arguments![0]);
                        break;
                    case 0x9A60: // vm_local_ret
                        machine.ReturnLocal();
                        break;
                    case 0xC58D: // vm_peek_at(ahead): the byte in AL
                        returned = machine.Peek((int)(arguments![0] & 0xFF));
                        break;
                    case 0xC5D7: // vm_read_word_be: the word in AX
                        returned = ((IInstructionStream)machine).ReadWordBe();
                        break;
                    case 0xCB2F: // vm_set_ip(ip)
                        machine.Ip = (int)arguments![0];
                        break;
                    case 0xD57A: // vm_get_params(count)
                        machine.GetParams((short)arguments![0]);
                        break;
                    case 0xC246 when arguments is not null: // vm_store(kind, index, value): a dword on the stack
                        machine.Memory.Store((int)arguments[0], (ushort)arguments[1], (int)(arguments[2] | arguments[3] << 16));
                        break;
                    case 0xD15F:
                        returned = machine.Evaluate().Value;
                        break;
                    case 0xBEA6:
                        machine.ResolveVariable(_state.Int(input, "operand_tag_value"));
                        break;
                    case 0xC246:
                        machine.Memory.Store(_state.Int(input, "kind"), (ushort)_state.Int(input, "index"), _state.Int(input, "value"));
                        break;
                    case 0xCA67:
                        machine.StoreDestination();
                        break;
                    case 0xBE38:
                        machine.AdvanceIp();
                        break;
                    case 0xBE85:
                        returned = machine.LatchByte();
                        break;
                    default:
                        if (opcodes.Count != 1)
                        {
                            return "unsupported: no replay entry for this function";
                        }
                        machine.Invoke(opcodes[0]);
                        break;
                }
            }
            catch (Exception e) when (e is ScriptUnsupportedException or NotSupportedException)
            {
                return "unsupported: " + e.Message;
            }
            catch (ScriptFatalException e)
            {
                return "the C# machine stopped fatally: " + e.Message;
            }
            var expected = _case.GetProperty("expected");
            var differences = _state.Compare(machine, names, expected.GetProperty("state"));
            if (extra is not null)
            {
                differences.Insert(0, extra);
            }
            if (returned is { } r && expected.GetProperty("return_value") is { ValueKind: JsonValueKind.Number } ret && ret.GetInt64() != r)
            {
                differences.Insert(0, $"return {r} (original {ret.GetInt64()})");
            }
            return differences.Count == 0 ? null : string.Join("; ", differences.Take(6));
        }
    }
}
