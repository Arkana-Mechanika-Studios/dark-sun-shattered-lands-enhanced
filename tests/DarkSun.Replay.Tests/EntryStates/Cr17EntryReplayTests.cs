using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The recorded function entries: the original functions' captured calls (oracle/contracts/entries, bundles in the private store) replayed through the C#.
/// Each state is loaded from typed fields (never from a save), only where the bundle observed the bytes, run through the C# method and compared
/// with the original's exit state on every field the C# models. A state whose private objects, game files or captured bytes are missing returns
/// early with the reason in the test output (the main checkout has no private store).
/// </summary>
public sealed class Cr17EntryReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    // the functions this class dispatches (batches 1 and 2); later batches' functions are added here or in their own subsystem test class
    // as their C# seams are mapped
    internal static readonly HashSet<int> ScriptFunctions = [0xA409, 0xA890, 0xBE38, 0xBE85, 0x98C9, 0x98E4, 0x99D5, 0x9A60, 0xAB7E, 0xB7D5, 0xC246,
        0xC58D, 0xC5D7, 0xC9B5, 0xCA67, 0xCB2F, 0xD57A,
        // batch 3
        0x9871, 0x9AC3, 0x9B54, 0x9BC8, 0xA705, 0xACA5, 0xAE38, 0xB7C1, 0xD5D8, 0xD622,
        // batch 7
        0xA86B,
        // batches 9 and 10
        0xA346, 0xA5A3, 0xA962, 0xAD44, 0xAD73, 0xAE17, 0xB5B9, 0xB776, 0xBE1C,
        0xA365, 0xA3C3, 0xA436, 0xA45A, 0xA639, 0xB4BF, 0xBB6A, 0xBCAD, 0xC566, 0xD052,
        // batches 13 and 14
        0xA327, 0xA56C, 0xA6AB, 0xBB9D, 0xBC42, 0xBC6B, 0xC50B, 0xD13B,
        // batch 15
        0x9961, 0x997B, 0xA6F6, 0xA953, 0xAA66, 0xCA2D,
        // batch 16
        0xA2EC, 0xA385, 0xA6E2, 0xB24E,
        // batches 18 and 19
        0xBA92, 0xBAC5, 0xBAF8, 0xBB2F, 0xBBD0, 0xBC07, 0xBC94, 0xAA1C, 0xAB68, 0xABDA, 0xAEF8, 0xB202, 0xB228, 0xB33B, 0xCA47,
        // batch 20: Award, Log, Fetch, RollSkill, RollAbility
        0xA8BC, 0xAA4D, 0xAB8E, 0xB367, 0xB413,
        // batch 21: MatchText
        0xB53C];

    /// <summary>
    /// States the loader proves it cannot replay, by evidence text and cause (a different outcome fails the test, so a classified state that starts replaying shows).
    /// None remain: the three whole-script vm_execute states (02, 03, 10) replay through <see cref="ScriptedWorld"/>. The cells the loader first refused (3F8F7,
    /// 3FC3D, 71DB3.., 722AF..) are the trigger table (free head 3781:032D, list heads 377E:0017.., the DS:42CC node pool), which the C# models.
    /// </summary>
    private static readonly Dictionary<string, (string Evidence, string Cause)> Limits = new();

    public static IEnumerable<object[]> ScriptStates() => Index.Functions.Where(f => f.Backend == "fequiv_rt" && ScriptFunctions.Contains(f.FileOffset))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    public static IEnumerable<object[]> WorldStates() => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.FileOffset == 0x227E5 && f.Batch == "cr17-entry-batch01")
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    public static IEnumerable<object[]> RegenerationPoolStates() => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.FileOffset == 0x227E5 && f.Batch == "cr17-entry-batch03")
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesTheBatchAndItsFiveFunctions()
    {
        // the two dosbox-x full-RAM residue witnesses (sub_84947, sub_2ABAF) are diagnostic only and are not replayed
        var ordinary = Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.Batch == "cr17-entry-batch01").ToList();
        Assert.Equal(["sub_15009", "sub_15490", "sub_16A38", "sub_16A85", "sub_2D3E5"], ordinary.Select(f => f.Name));
        Assert.All(ordinary, f => Assert.Equal(4, f.Cases.Count));
    }

    [Fact]
    public void TheIndexAdvertisesBatchTwoAndTheLoaderReadsIt()
    {
        // batch 2 rejected 0x9871, 0x9AC3 and 0x9BC8 (no admitted states); batch 3 admits them after dispatcher / cache warming
        var two = Index.Functions.Where(f => f.Batch == "cr17-entry-batch02").ToList();
        Assert.Equal([0x98C9, 0x98E4, 0x99D5, 0x9A60, 0xAB7E, 0xB7D5, 0xC246, 0xC58D, 0xC5D7, 0xC9B5, 0xCA67, 0xCB2F, 0xD57A], two.Select(f => f.FileOffset));
        Assert.All(two, f => Assert.Equal(4, f.Cases.Count));
        Assert.DoesNotContain(two, f => f.FileOffset is 0x9871 or 0x9AC3 or 0x9BC8);
        // batch 3 admits them (and the nine other Scripting functions the dispatch above runs), four states each
        var three = Index.Functions.Where(f => f.Batch == "cr17-entry-batch03" && f.Subsystem == "Scripting").ToList();
        Assert.Equal([0x9871, 0x9AC3, 0x9B54, 0x9BC8, 0xA705, 0xACA5, 0xAE38, 0xB7C1, 0xD5D8, 0xD622], three.Select(f => f.FileOffset));
        Assert.All(three, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(ScriptStates))]
    public void AScriptVmCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        if (GameDirectory.Locate() is not { } folder)
        {
            output.WriteLine("not replayed: no game folder (the script chunks come from GPLDATA.GFF)");
            return;
        }
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var scripted = state.FileOffset == 0x9871 && ScriptedWorldStates.Contains(id);
        var loaded = VmEntryCase.Build(state, library, scripted ? TriggerEntryCells.Homes(state) : null);
        if (Limits.TryGetValue(id, out var limit) && loaded.Refusal is not null)
        {
            // a state the VM loader proves it cannot replay: the refusal must be exactly the named one (anything else fails the test)
            Assert.Contains(limit.Evidence, loaded.Refusal);
            output.WriteLine($"{function} {id}: classified, not replayed: {limit.Cause}. Loader: {loaded.Refusal}");
            return;
        }
        Assert.True(loaded.Refusal is null, $"{id}: {loaded.Refusal}");
        // the opcode handlers with no separately callable function are entered through the dispatcher's own handler table
        var opcodes = state.FileOffset switch
        {
            0xA409 => new List<byte> { 0x0A },          // CopyText
            0xA890 => [0x18],                           // the accumulator load
            0xAB7E => [0x31],                           // the exit opcode (its handler only calls vm_set_stop)
            0xB7D5 => [0x67],                           // EndIf
            0xA86B => [0x61],                           // EndCompare (compare depth - 1)
            0xA705 => [0x13],                           // CallLocal: vm_push_ip(vm_eval())
            0xACA5 => [0x1C],                           // HiddenTrigger (VisibleTrigger is 0x1B, exe 0xAC65)
            0xAE38 => [0x1F],                           // NegateIdName: accumulator = -vm_eval()
            0xB7C1 => [0x64],                           // EndWhile: vm_set_ip(vm_eval())
            0xA346 => [0x03],                           // gpl_word_dec
            0xA365 => [0x04],                           // gpl_long_dec
            0xA3C3 => [0x07],                           // gpl_long_inc
            0xA5A3 => [0x20],                           // TestBits
            0xA962 => [0x24],                           // Shop
            0xAD44 => [0x37],                           // Follow
            0xAD73 => [0x0F],                           // GetStatus
            0xAE17 => [0x1E],                           // NegateNameId
            0xB5B9 => [0x5C],                           // Take
            0xB776 => [0x62],                           // Wait
            0xBE1C => [0x26],                           // the default handler (opcode 0x26 is one of the table's unimplemented entries)
            0xA436 => [0x0B],                           // DamagePercent
            0xA639 => [0x1A],                           // NearestObject
            0xB4BF => [0x5A],                           // CompareText
            0xBB6A => [0x7A],                           // AddWord
            0xBCAD => [0x00],                           // Zero
            0xA327 => [0x02],                           // DecrementByte
            0xA56C => [0x0E],                           // the accumulator's logical not
            0xA6AB => [0x11],                           // MultiplyLong
            0xBB9D => [0x7B],                           // SubtractWord
            0xBC42 => [0x7E],                           // AddLong
            0xBC6B => [0x7F],                           // SubtractLong
            0x9961 or 0xA953 => [0x23],                 // TraceSource (vm_trace_string; sub_14561's caller is the handler)
            0x997B or 0xA6F6 => [0x4B],                 // TraceParams (vm_trace_params)
            0xA8BC => [0x21],                           // Award
            0xAA4D => [0x2C],                           // Log
            0xAB8E => [0x32],                           // Fetch
            0xB367 => [0x58],                           // RollSkill
            0xB413 => [0x59],                           // RollAbility
            0xB53C => [0x5B],                           // MatchText (batch 21)
            0xAA66 or 0xCA2D => [0x2E],                 // TraceLine (vm_trace_line)
            0xA2EC => [0x01],                           // DivideLong
            0xA385 => [0x05],                           // IncrementByte
            0xA6E2 => [0x12],                           // Jump: ip = vm_eval()
            0xB24E => [0x47],                           // LockDoorFlag: the run flag
            0xBA92 => [0x76],                            // AddByte
            0xBAC5 => [0x77],                            // SubtractByte
            0xBAF8 => [0x78],                            // MultiplyByte
            0xBB2F => [0x79],                            // DivideByte
            0xBBD0 => [0x7C],                            // MultiplyWord
            0xBC07 => [0x7D],                            // DivideWord
            0xBC94 => [0x0C],                            // AdjustMoney
            0xAA1C or 0xCA47 => [0x28],                  // TraceVariable
            0xAB68 => [0x30],                            // PassTime
            0xABDA => [0x49],                            // NextHeldItem
            0xAEF8 => [0x3D],                            // ReadOrderKind
            0xB202 => [0x45],                            // PartyJoin
            0xB228 => [0x46],                            // PartyLeave
            0xB33B => [0x5D],                            // Sound
            _ => new List<byte>(),                      // the other functions are called by their own entries
        };
        var exitAccumulator = (int)state.Exit.Integer(Far.Image(0x3781, 0x31B), 4, true, "the accumulator at exit");
        var world = new RecordingWorld { Answer = state.FileOffset == 0xD052 ? (int)(state.ReturnedEax & 0xFF) : exitAccumulator };
        // DecrementByte (0xA327) reached through an object-field operand: the real object store over the entry's catalog and pools, with the player's layout (GPLX/1)
        var store = state.FileOffset is 0xA327 or 0xA385 ? new WorldEntryCase(state).ObjectsFor(library.ReadObjectLayout()) : null;
        IScriptObjects objects = (IScriptObjects?)store ?? new NoExternalObjects();
        var game = scripted ? new ScriptedWorld(state) : null;
        var returnedWord = 0;
        Func<ScriptMachine, string?>? call = state.FileOffset switch
        {
            0xC9B5 => machine => CheckPacket(machine, loaded),
            // batches 18 and 19: the two services that write a name cell (the money and the game time) run over the machine's own name cells
            0xBC94 or 0xAB68 => machine => { world.Registers = new WorldRegisters(machine.Memory.Names); machine.Invoke((byte)(state.FileOffset == 0xBC94 ? 0x0C : 0x30)); return null; },
            0xA45A => machine => { machine.DamageSelected(loaded.Arguments[0] != 0); return null; },
            0xC566 => machine => { returnedWord = machine.Peek(0) * 256 + machine.Peek(1); return CheckReturn(returnedWord, state.ReturnedEax & 0xFFFF); },
            0xD052 => machine => CheckReturn(machine.NextTo((short)loaded.Arguments[0], (short)loaded.Arguments[1]) ? 1 : 0, state.ReturnedEax & 0xFF),
            0xACA5 => machine => CheckVisibility(machine, state, loaded, world),
            0x9871 => machine => { machine.Execute((short)loaded.Arguments[0], (ushort)loaded.Arguments[1], (short)loaded.Arguments[2], (sbyte)loaded.Arguments[3]); return null; },
            0x9AC3 => machine => { machine.SetContext((short)loaded.Arguments[0], (ushort)loaded.Arguments[1], (short)loaded.Arguments[2]); return null; },
            0x9B54 => machine => { machine.PopContext(); return null; },
            0x9BC8 => machine => CheckLoaded(machine.LoadChunk((short)loaded.Arguments[0], (short)loaded.Arguments[1]), state),
            // sub_1710B exe 0xC50B: the raw text of string kind 2 (the kind byte is already consumed): ScriptText.ReadBytes into the string buffer, which the compare below checks with the ip
            0xC50B => machine => { ScriptText.ReadBytes(machine, machine.Memory.StringBuffer); return null; },
            // sub_17D3B exe 0xD13B: the byte decoder, (char) argument in AL, result in AL
            0xD13B => machine => CheckReturn(ScriptText.Transform((byte)loaded.Arguments[0]), state.ReturnedEax & 0xFF),
            0xD5D8 => machine => { machine.SaveParams(); return null; },
            0xD622 => machine => { machine.RestoreParams(); return null; },
            _ => null,
        };
        var outcome = new ScriptVmReplayTests.Case(loaded.Case, loaded.Pool, library) { World = (IScriptWorld?)game ?? world, Text = (IScriptText?)game ?? new NoText(), Objects = objects }.Run(state.FileOffset, opcodes, loaded.Arguments, call);
        if (game is not null)
        {
            // the trigger table the scripts registered into, the calls the world received, against the original's cells
            outcome ??= game.Problem(state);
        }
        if (store is not null)
        {
            // the latches the object search leaves, against the original's cells (377C:0005, DS:42C8 as a far pointer is not modelled, DS:42D0)
            var (type, error) = ((byte)state.Exit.Integer(Far.Image(0x377C, 5), 1, false, "the last field type"), (short)state.Exit.Integer(Far.Image(0x4356, 0x42D0), 2, true, "the last error"));
            outcome ??= store.LastType != type ? $"the last field type {store.LastType} (original {type})" : store.LastError != error ? $"the last error {store.LastError} (original {error})" : null;
        }
        output.WriteLine($"{function} {id}: world calls [{game?.Summary ?? string.Join("; ", world.Calls)}]");
        output.WriteLine($"{function} {id}: {(outcome ?? "equal")}; writes to cells the C# does not model: [{string.Join(", ", loaded.WritesWithoutHome)}]");
        if (Limits.TryGetValue(id, out var named))
        {
            Assert.Contains(named.Evidence, outcome);
            output.WriteLine($"{function} {id}: classified, not replayed to the end: {named.Cause}");
            return;
        }
        Assert.Null(outcome);
        Batch20Checks.Check(state, world.Calls);
        if (state.FileOffset == 0xB776)
        {
            CheckWaitOrder(state, world);
        }
    }

    /// <summary>
    /// Wait (exe 0xB776) calls actor_issue_order(selector, 17, 0, 0); the world half is not run here, but the record it leaves must say the same: the order
    /// record of the slot whose kind byte changed (3972:08A6 + 19 * slot) holds the target and second words the C# passed and kind 17, and the header copy
    /// at DS:4C4E + 6 * slot is its first six bytes (Mirror).
    /// </summary>
    private static void CheckWaitOrder(EntryState state, RecordingWorld world)
    {
        var call = Assert.Single(world.Calls);
        Assert.Equal("IssueOrder(", call[..11]);
        var (recordsAt, headersAt) = (Far.Image(0x3972, 0x08A6), Far.Image(0x4356, 0x4C4E));
        var changed = state.Writes().Where(w => w.Linear >= recordsAt && w.Linear < recordsAt + 48 * 19 && w.Before.AsSpan().SequenceEqual(w.After) is false).ToList();
        if (changed.Count == 0)
        {
            return;     // the record already held the order: nothing to compare beyond the call
        }
        var slot = (changed[0].Linear - recordsAt) / 19;
        var record = state.Exit.Read(recordsAt + slot * 19, 19, "the order record");
        Assert.Equal(17, BitConverter.ToInt16(record, 4));
        Assert.Equal(call, $"IssueOrder(0, 17, {BitConverter.ToInt16(record, 0)}, {BitConverter.ToInt16(record, 2)})".Replace("IssueOrder(0", call[..call.IndexOf(',')]));
        Assert.Equal(record[..6], state.Exit.Read(headersAt + slot * 6, 6, "the order header"));
    }

    /// <summary>The batch 3 vm_execute states whose scripts register triggers or call the world's object search and order table: the world is scripted.</summary>
    private static readonly HashSet<string> ScriptedWorldStates = ["b03-f009871-state02", "b03-f009871-state03", "b03-f009871-state10"];

    /// <summary>An object system with no object carrying any external id: the walks over an external id end at once.</summary>
    private sealed class NoExternalObjects : IScriptObjects
    {
        public int Find(int id) => throw new NotSupportedException("objects are outside the VM fixtures");
        public int Read(int obj, ReadOnlySpan<byte> fields) => throw new NotSupportedException("objects are outside the VM fixtures");
        public void Write(int obj, ReadOnlySpan<byte> fields, int value) => throw new NotSupportedException("objects are outside the VM fixtures");
        public byte[] NameString(int obj) => throw new NotSupportedException("objects are outside the VM fixtures");
        public byte FieldType(int field) => throw new NotSupportedException("objects are outside the VM fixtures");
        public int Search(DarkSun.Core.Objects.ObjectSearchQuery query) => throw new NotSupportedException("objects are outside the VM fixtures");
        public int NextWithExternalId(int start, int id) => 9999;
        public byte[] InlineText(int address) => throw new NotSupportedException("objects are outside the VM fixtures");
    }

    private static string? CheckReturn(int ours, long original) => ours == original ? null : $"returned {ours}, the original {original}";

    /// <summary>The world call a NoOrdersList-family opcode makes: what the machine hands the order writer (sub_2A5C5 via exe 0x1F9C5).</summary>
    private sealed class RecordingWorld : NoWorld, IScriptWorld
    {
        /// <summary>The answer every service returns: the original's accumulator (or return value) at exit, which is what the service's answer became.</summary>
        public int Answer { get; set; }

        public List<string> Calls { get; } = [];

        public override int GetRange(int source, int selector) { Calls.Add($"GetRange({source}, {selector})"); return Answer != 0 ? 1 : 999; }
        public override void IssueOrder(int selector, int kind, int first, int second) => Calls.Add($"IssueOrder({selector}, {kind}, {first}, {second})");
        void IScriptWorld.Shop(int selector) => Calls.Add($"Shop({selector})");
        int IScriptWorld.Take(int count, int item, int giver, int receiver) { Calls.Add($"Take({count}, {item}, {giver}, {receiver})"); return Answer; }
        void IScriptWorld.Damage(int selector, int damage) => Calls.Add($"Damage({selector}, {damage})");
        void IScriptWorld.PercentDamage(int selector, int percent) => Calls.Add($"PercentDamage({selector}, {percent})");
        void IScriptWorld.AwardExperience(int actor, int amount) => Calls.Add($"AwardExperience({actor}, {amount})");
        int IScriptWorld.SkillRoll(int actor, int difficulty, int skill) { Calls.Add($"SkillRoll({actor}, {difficulty}, {skill})"); return Answer; }
        int IScriptWorld.StatRoll(int actor, int difficulty, int ability) { Calls.Add($"StatRoll({actor}, {difficulty}, {ability})"); return Answer; }
        public new int RecordedStatus(int id) { Calls.Add($"RecordedStatus({id})"); return Answer; }
        // batches 18 and 19: the one-call opcode handlers (explicit, so the shared NoWorld stays as it is)
        /// <summary>The party registers the money and time services write (names 0x29 and 0x2A of the machine's own name cells); set per state.</summary>
        public WorldRegisters? Registers { get; set; }

        // orig: PassTime exe 0xAB68 -> sub_2A145 -> sub_80F62 exe 0x78AC2: the game time (name 0x29) gains the 16-bit product hours * 60 (GameTime.PassHours)
        void IScriptWorld.PassTime(int amount) { Calls.Add($"PassTime({amount})"); Registers!.Time += (short)((short)amount * 60); }
        int IScriptWorld.ReadOrderKind(int slot) { Calls.Add($"ReadOrderKind({slot})"); return Answer; }
        // orig: NextHeldItem exe 0xABDA (sub_157DA): the accumulator is 1 when sub_2C6BE (exe 0x21ABE) answers anything but 9999; the answer here is the exit accumulator's
        int IScriptWorld.NextThing(int container, int previous) { Calls.Add($"NextThing({container}, {previous})"); return Answer != 0 ? 521 : 9999; }
        void IScriptWorld.Sound(int sound) => Calls.Add($"Sound({sound})");
        // orig: AdjustMoney exe 0xBC94 -> sub_2C996 exe 0x21D96 (WorldRegisters.AddMoney)
        void IScriptWorld.ChangeMoney(int amount) { Calls.Add($"ChangeMoney({amount})"); Registers!.AddMoney(amount); }

        public List<(OrderScriptPacket Packet, OrderScriptMode Mode, int Extra, byte Flags)> OrderScripts { get; } = [];

        public override void WriteOrderScript(OrderScriptPacket packet, OrderScriptMode mode, int extra, byte flags) => OrderScripts.Add((packet, mode, extra, flags));
    }

    /// <summary>
    /// The world of a whole script run (vm_execute): RegisterTrigger goes to a <see cref="GameWorld"/> whose trigger table is the entry state's (the cells of
    /// <see cref="TriggerEntryCells"/>), and the object search and the order table, which the VM fixtures do not hold, answer from the original's captured
    /// effects (see <see cref="Answers"/>).
    /// </summary>
    internal sealed class ScriptedWorld : NoWorld, IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) => Calls.Add($"Print({System.Text.Encoding.Latin1.GetString(text)}, {mode})");
        public void PrintValue(int value, int mode) => Calls.Add($"PrintValue({value})");
        public void NewLine() => Calls.Add("NewLine");
        public void Continue() => Calls.Add("Continue");
        public int YesNo() { Calls.Add("YesNo"); return 0; }
        public void ShowPicture(int picture) => Calls.Add($"ShowPicture({picture})");
        public void ClearPicture() => Calls.Add("ClearPicture");
        public void MenuLine(int line, ReadOnlySpan<byte> text) => Calls.Add("MenuLine");
        public int MenuChoice() { if (Calls.Count > 300) throw new NotSupportedException("menu loop"); Calls.Add("MenuChoice"); return 0; }
        public int RequestAnswer { get; set; }
        public override int Request(int kind, int target, int a, int b) { Calls.Add($"Request({kind}, {target}, {a}, {b})"); return RequestAnswer; }

        private readonly GameWorld _game;
        private readonly Queue<int> _ranges;

        public ScriptedWorld(EntryState state)
        {
            _game = TriggerEntryCells.World(state);
            _ranges = new Queue<int>(Answers.GetValueOrDefault(state.Id, []));
        }

        public List<string> Calls { get; } = [];

        public override void RegisterTrigger(TriggerList list, TriggerRegistration trigger)
        {
            Calls.Add($"RegisterTrigger {list} {trigger}");
            _game.RegisterTrigger(list, trigger);
        }

        public override int GetRange(int source, int selector)
        {
            Calls.Add($"GetRange({source}, {selector})");
            return _ranges.Count > 0 ? _ranges.Dequeue() : throw new NotSupportedException($"the world has no captured answer for GetRange({source}, {selector})");
        }

        public override void WriteOrderScript(OrderScriptPacket packet, OrderScriptMode mode, int extra, byte flags) =>
            Calls.Add($"WriteOrderScript({packet.Entry}, {packet.Chunk}, {packet.Selector}, {packet.FromMaster}, {mode}, {extra}, {flags})");

        public override void IssueOrder(int selector, int kind, int first, int second) => Calls.Add($"IssueOrder({selector}, {kind}, {first}, {second})");

        public string? Problem(EntryState state) => TriggerEntryCells.Compare(state, _game.Triggers);

        public string Summary => string.Join("; ", Calls);
    }

    /// <summary>
    /// The object search's answers per state. State02 (chunk 187 entry 1): the original's exit holds the script's parameter frame 5, -2257 (0xFFFFF72F), the
    /// arguments of the Request the script made, and a zero accumulator, so the branch after the search that makes that Request was taken; the script takes it
    /// for any distance of 15 or more (a scan of the C# over 0..999 reproduced the exit exactly for all of them and for none below 15), so the answer is 999,
    /// the search's "nothing near". The Request answers 0 (the accumulator at exit).
    /// </summary>
    internal static readonly Dictionary<string, int[]> Answers = new() { ["b03-f009871-state02"] = [999] };

    /// <summary>
    /// HiddenTrigger (exe 0xACA5): the opcode runs, then the one call it made to the order writer is compared with the packet the original left at 3781:00FD
    /// (entry, chunk, selector words and the master byte) and with its radius (the low byte of parameter 3 at exit) and mode word (2). The selector's search
    /// and the order records of the actors it names are the world's (the cells DS:42C8 / DS:42D0 are classified in the loader), not the opcode's.
    /// </summary>
    private static string? CheckVisibility(ScriptMachine machine, EntryState state, VmEntryCase loaded, RecordingWorld world)
    {
        machine.Invoke(0x1C);
        if (world.OrderScripts.Count != 1)
        {
            return $"the opcode made {world.OrderScripts.Count} order-writer calls, the original one";
        }
        var (packet, mode, extra, flags) = world.OrderScripts[0];
        var bytes = loaded.Packet;
        var orig = (Entry: BitConverter.ToUInt16(bytes, 0), Chunk: BitConverter.ToInt16(bytes, 2), Selector: BitConverter.ToInt16(bytes, 4), Master: bytes[6] != 0);
        var radius = (byte)state.Exit.Integer(Far.Image(0x3781, 180 + 12), 4, false, "parameter 3 at exit");
        var ours = (packet.Entry, packet.Chunk, packet.Selector, packet.FromMaster);
        return ours != orig ? $"order packet {ours} differs from the original's {orig}"
            : (mode, extra, flags) != (OrderScriptMode.Visibility, 2, radius) ? $"order writer called with ({mode}, {extra}, {flags}), the original's ({OrderScriptMode.Visibility}, 2, {radius})"
            : null;
    }

    /// <summary>vm_load_chunk's success byte (AL) against the original's.</summary>
    private static string? CheckLoaded(bool loaded, EntryState state) =>
        (loaded ? 1 : 0) == (state.ReturnedEax & 0xFF) ? null : $"vm_load_chunk returned {loaded} (original AL {state.ReturnedEax & 0xFF})";

    /// <summary>sub_175B5's result: the registration the machine makes from its parameters against the words the original stored at 3781:00F4..00FC.</summary>
    private static string? CheckPacket(ScriptMachine machine, VmEntryCase loaded)
    {
        var p = machine.UseWithPacket();
        var bytes = loaded.Packet;
        // 00F4 entry, 00F6 chunk, 00F8 first key, 00FA second key (the low words of parameters 2, 3, 0, 1), 00FC persistence
        var orig = (Entry: BitConverter.ToUInt16(bytes, 0), Chunk: BitConverter.ToInt16(bytes, 2), First: BitConverter.ToInt16(bytes, 4),
            Second: BitConverter.ToInt16(bytes, 6), Master: bytes[8] != 0);
        var (e, c, a, b, m) = (p.Entry, p.Chunk, p.Key, p.SecondKey, p.Persistent);
        return (e, c, a, b, m) == (orig.Entry, orig.Chunk, orig.First, orig.Second, orig.Master) ? null
            : $"use-with packet ({e}, {c}, {a}, {b}, {m}) differs from the original's ({orig.Entry}, {orig.Chunk}, {orig.First}, {orig.Second}, {orig.Master})";
    }

    [Fact]
    public void AWrongExitValueIsReportedAsADifference()
    {
        var (state, missing) = Index.Open("sub_16A38", "f00be38-state00");
        if (state is null || GameDirectory.Locate() is not { } folder)
        {
            output.WriteLine("not replayed: " + (missing ?? "no game folder"));
            return;
        }
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        // the original's exit has the IP ring entry of slot 1 one past the right value
        var bytes = (byte[])state.Exit.Bytes.Clone();
        bytes[Far.Image(0x3781, 661 + 2)]++;
        var loaded = VmEntryCase.Build(state.With(exit: state.Exit.WithBytes(bytes)), library);
        Assert.Null(loaded.Refusal);
        var outcome = new ScriptVmReplayTests.Case(loaded.Case, loaded.Pool, library).Run(state.FileOffset, []);
        Assert.NotNull(outcome);
        Assert.Contains("ip_ring", outcome);
    }

    [Fact]
    public void AWrongPacketWordOrReturnedByteIsReportedAsADifference()
    {
        var (packetState, why1) = Index.Open("sub_175B5", "b02-f00c9b5-state00");
        var (peekState, why2) = Index.Open("sub_1718D", "b02-f00c58d-state00");
        if (packetState is null || peekState is null || GameDirectory.Locate() is not { } folder)
        {
            output.WriteLine("not replayed: " + (why1 ?? why2 ?? "no game folder"));
            return;
        }
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        // the original's second key word one off: the registration the machine makes no longer equals it
        var bytes = (byte[])packetState.Exit.Bytes.Clone();
        bytes[VmEntryCase.PacketAt + 6]++;
        var loaded = VmEntryCase.Build(packetState.With(exit: packetState.Exit.WithBytes(bytes)), library);
        Assert.Null(loaded.Refusal);
        var outcome = new ScriptVmReplayTests.Case(loaded.Case, loaded.Pool, library).Run(0xC9B5, [], loaded.Arguments, m => CheckPacket(m, loaded));
        Assert.Contains("use-with packet", outcome);
        // the returned byte of vm_peek_at: the case's expected return value moved by one
        var peek = VmEntryCase.Build(peekState, library);
        Assert.Null(peek.Refusal);
        var text = peek.Case.GetRawText().Replace("\"return_value\":" + (peekState.ReturnedEax & 0xFF), "\"return_value\":" + ((peekState.ReturnedEax & 0xFF) ^ 1));
        using var doc = System.Text.Json.JsonDocument.Parse(text);
        Assert.Contains("return", new ScriptVmReplayTests.Case(doc.RootElement.Clone(), peek.Pool, library).Run(0xC58D, [], peek.Arguments));
    }

    [Fact]
    public void AFieldThatWasNotObservedRefusesTheCaseInsteadOfReadingTheBaseImage()
    {
        var (state, missing) = Index.Open("sub_16A38", "f00be38-state00");
        if (state is null || GameDirectory.Locate() is not { } folder)
        {
            output.WriteLine("not replayed: " + (missing ?? "no game folder"));
            return;
        }
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var loaded = VmEntryCase.Build(state.With(entry: state.Entry.Without(Far.Image(0x3781, 661), 100)), library);
        Assert.Contains("ip_ring", loaded.Refusal);
        Assert.Throws<UnobservedEntryException>(() => state.Entry.Without(Far.Image(0x3781, 661), 100).Read(Far.Image(0x3781, 663), 2, "the ring"));
    }

    [Theory]
    [MemberData(nameof(WorldStates))]
    public void ThePassiveRegenerationReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        // the cells the function reads: the game time (VM 3781:035B, the dword the name slot 0x29 points to) and the stored time (DS 4356:1654)
        var timeAt = Far.Image(0x3781, 0x35B);
        var lastAt = Far.Image(0x4356, 0x1654);
        var (now, last) = ((int)state.Entry.Integer(timeAt, 4, true, "the game time"), (int)state.Entry.Integer(lastAt, 4, true, "the stored time"));
        Assert.Empty(state.Writes());
        var (combat, characters) = (new byte[CombatState.Pool * 58], new byte[17 * 71]);
        // pools the function would change if its gate passed: the party handles 0 to 3 are combatants. Their bytes were not captured, so they hold a marker
        // and the replay requires them untouched (the gate decides alone).
        Array.Fill(combat, (byte)0xEE);
        Array.Fill(characters, (byte)0xEE);
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]),
            new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, combat, null, characters, null]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
            new LoggedScriptWorld(_ => { }));
        for (var member = 0; member < 4; member++)
        {
            world.Objects.SetEntry(member, ObjectKind.Combatant, member);
        }
        world.Registers.Time = now;
        var regeneration = new PassiveRegeneration(world) { LastTime = last };
        regeneration.Tick();
        var exitLast = (int)state.Exit.Integer(lastAt, 4, true, "the stored time at exit");
        Assert.Equal(exitLast, regeneration.LastTime);
        Assert.Equal(now, (int)state.Exit.Integer(timeAt, 4, true, "the game time at exit"));
        Assert.All(combat, b => Assert.Equal(0xEE, b));
        Assert.All(characters, b => Assert.Equal(0xEE, b));
        output.WriteLine($"{function} {id}: equal (time {now}, stored {last} -> {regeneration.LastTime}; the 300-unit gate {(now - last > 300 ? "passes" : "holds")})");
    }

    /// <summary>
    /// Batch 3's sub_2D3E5 state: 301 time units have passed since the stored time, so the 300-unit gate passes and the function writes the party's pools. The
    /// object catalog (DS 3972:0C36, 524 three-byte entries), the character and combat pool pointers (DS:1661 and DS:1665) and both pools are loaded from the
    /// observed entry RAM; the C# runs; its pools and its stored time must equal the original's exit bytes, and every cell the original wrote must lie in them.
    /// </summary>
    [Theory]
    [MemberData(nameof(RegenerationPoolStates))]
    public void ThePassiveRegenerationWritesTheOriginalsPoolsWhenTheGatePasses(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var timeAt = Far.Image(0x3781, 0x35B);
        var lastAt = Far.Image(0x4356, 0x1654);
        var (now, last) = ((int)state.Entry.Integer(timeAt, 4, true, "the game time"), (int)state.Entry.Integer(lastAt, 4, true, "the stored time"));
        Assert.True(now - last > 300, $"{id}: the gate must pass (elapsed {now - last})");
        var catalogAt = Far.Image(0x3972, 0x0C36);
        var characterPool = Far.Linear(state.Entry.Integer(Far.Image(0x4356, 0x1661), 4, false, "the character pool pointer"));
        var combatPool = Far.Linear(state.Entry.Integer(Far.Image(0x4356, 0x1665), 4, false, "the combat pool pointer"));
        var (combatSize, characterSize) = (CombatState.Pool * 58, 17 * 71);
        var combat = state.Entry.Read(combatPool, combatSize, "the combat pool");
        var characters = state.Entry.Read(characterPool, characterSize, "the character pool");
        var catalog = state.Entry.Read(catalogAt, (ObjectStore.ReferenceHandle + 4) * 3, "the object catalog");
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), catalog, [null, combat, null, characters, null]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
            new LoggedScriptWorld(_ => { }));
        world.Registers.Time = now;
        var regeneration = new PassiveRegeneration(world) { LastTime = last };
        regeneration.Tick();
        // every cell the original wrote is the stored time or lies in the pools; the pools and the time then equal the original's exit
        foreach (var (linear, _, after) in state.Writes())
        {
            var inCombat = linear >= combatPool && linear + after.Length <= combatPool + combatSize;
            var inCharacters = linear >= characterPool && linear + after.Length <= characterPool + characterSize;
            Assert.True(inCombat || inCharacters || (linear == lastAt && after.Length == 4),
                $"{id}: the original wrote {linear:X5} ({after.Length} bytes), which is neither the stored time nor in a pool");
        }
        Assert.Equal(state.Exit.Read(combatPool, combatSize, "the combat pool at exit"), combat);
        Assert.Equal(state.Exit.Read(characterPool, characterSize, "the character pool at exit"), characters);
        Assert.Equal((int)state.Exit.Integer(lastAt, 4, true, "the stored time at exit"), regeneration.LastTime);
        Assert.Equal(now, (int)state.Exit.Integer(timeAt, 4, true, "the game time at exit"));
        output.WriteLine($"{function} {id}: equal (time {now}, stored {last} -> {regeneration.LastTime}; {state.Writes().Count()} original writes, pools {combatSize} + {characterSize} bytes)");
    }

    /// <summary>
    /// The world's latches the object system leaves at every search (377C:0005 the last field type, DS:42C8 the last field address, DS:42D0 the last error):
    /// the services the opcodes call are not run by these fixtures, so a write to them is the world's, not the VM's.
    /// </summary>
    private static readonly (int Linear, int Size)[] ObjectLatches = [(Far.Image(0x377C, 5), 1), (Far.Image(0x4356, 0x42C8), 4), (Far.Image(0x4356, 0x42D0), 2)];

    public static IEnumerable<object[]> OrderWriterStates() => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.FileOffset == 0x1F9C5)
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    public static IEnumerable<object[]> ObjectNameStates() => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.FileOffset == 0xD07D)
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    /// <summary>
    /// sub_2A5C5 (exe 0x1F9C5), the by-value wrapper of the order writer for the VisibleTrigger family: far call, stack words (bp+6) the extra word, (bp+8) the
    /// packet (entry, chunk, selector words, the master-script byte), (bp+16) the flags; it calls actor_write_order_script (exe 0x1F9F4) with mode 1.
    /// All four states search for a selector that names no object (the answer is 9999), so the original writes nothing but the object latches; the C#
    /// <see cref="GameWorld.WriteOrderScript"/> over a world holding no object must leave every order record, the active head and the event actor alone.
    /// </summary>
    [Theory]
    [MemberData(nameof(OrderWriterStates))]
    public void TheOrderScriptWrapperFindsNothingAndWritesOnlyTheLatches(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var stack = state.Payload.GetProperty("stack_frame");
        var args = stack.GetProperty("ss").GetInt32() * 16 + stack.GetProperty("entry_sp").GetInt32() + 4;
        var extra = (short)state.Entry.Integer(args, 2, true, "extra");
        var packet = new OrderScriptPacket((ushort)state.Entry.Integer(args + 2, 2, false, "entry"), (short)state.Entry.Integer(args + 4, 2, true, "chunk"),
            (short)state.Entry.Integer(args + 6, 2, true, "selector"), state.Entry.Integer(args + 8, 1, false, "master") != 0);
        var flags = (byte)state.Entry.Integer(args + 10, 2, false, "flags");
        foreach (var (linear, before, after) in state.Writes())
        {
            for (var i = 0; i < after.Length; i++)
            {
                Assert.True(before[i] == after[i] || ObjectLatches.Any(l => l.Linear <= linear + i && linear + i < l.Linear + l.Size),
                    $"{id}: the original changed {linear + i:X5}, which is not an object latch");
            }
        }
        Assert.Equal(9999, (int)(state.ReturnedEax & 0xFFFF));
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]),
            new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, new byte[CombatState.Pool * 58], null, new byte[17 * 71], null]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
            new LoggedScriptWorld(_ => { }));
        var (records, head, eventActor) = (world.Orders.Records.ToArray(), world.Orders.Head, world.Registers.EventActor);
        world.WriteOrderScript(packet, OrderScriptMode.Visibility, extra, flags);
        Assert.Equal(records, world.Orders.Records.ToArray());
        Assert.Equal(head, world.Orders.Head);
        Assert.Equal(eventActor, world.Registers.EventActor);
        output.WriteLine($"{function} {id}: equal (selector {packet.Selector}, entry {packet.Entry}, chunk {packet.Chunk}, extra {extra}, flags {flags}: no object, nothing written)");
    }

    /// <summary>
    /// sub_17C7D (exe 0xD07D), the string-operand-1 builder: strcpy of the text at 377E:0000 into the string buffer DS:4285, then strcat of the name of the
    /// object in the name slot. The name half is <see cref="ObjectStore.NameString"/> over the captured catalog entry and combat record; the text at
    /// 377E:0000 is the executable's (OriginalMessage.NameStringPrefix, ScriptMachine.ReadString), so the original's buffer must be exactly that text
    /// followed by the C# name.
    /// </summary>
    [Theory]
    [MemberData(nameof(ObjectNameStates))]
    public void TheNameBuilderAppendsTheCombatantsNameToTheSharedText(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var slotAt = Far.Image(0x3781, 0x369);
        var handle = (int)state.Entry.Integer(slotAt, 2, true, "the name slot's object");
        var entryAt = Far.Image(0x3972, 0x0C36) + handle * 3;
        var (kind, index) = (state.Entry.Integer(entryAt, 1, false, "catalog kind"), (int)state.Entry.Integer(entryAt + 1, 2, true, "catalog index"));
        Assert.Equal((long)ObjectKind.Combatant, kind);
        var combatPool = Far.Linear(state.Entry.Integer(Far.Image(0x4356, 0x1665), 4, false, "the combat pool pointer"));
        var record = combatPool + index * 58;
        var combat = new byte[CombatState.Pool * 58];
        state.Entry.Read(record + 40, 16, "the combatant's name").CopyTo(combat, index * 58 + 40);
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), catalog, [null, combat, null, new byte[17 * 71], null]);
        store.SetEntry(handle, ObjectKind.Combatant, index);
        var name = store.NameString(handle);
        var shared = state.Entry.Read(Far.Image(0x377E, 0), 5, "the text at 377E:0000");
        var text = shared[..Array.IndexOf(shared, (byte)0)];
        if (DarkSun.Core.Text.OriginalText.Available)
        {
            Assert.Equal(System.Text.Encoding.Latin1.GetBytes(DarkSun.Core.Text.OriginalText.Get(DarkSun.Core.Text.OriginalMessage.NameStringPrefix)), text);
        }
        var writes = state.Writes().ToList();
        Assert.Single(writes);
        var (linear, _, after) = writes[0];
        Assert.Equal(Far.Image(0x4356, 0x4285), linear);
        Assert.Equal([.. text, .. name, (byte)0], after);
        Assert.Equal(0x4285, (int)(state.ReturnedEax & 0xFFFF));
        output.WriteLine($"{function} {id}: name half equal ('{System.Text.Encoding.Latin1.GetString(name)}'); the prefix from 377E:0000 is the executable's text");
    }
}
