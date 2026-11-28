using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DarkSun.Core.Audio;
using DarkSun.Host.Sdl;

namespace DarkSun.Host.Tests;

/// <summary>
/// The sound witness of a sweep packet (sound-witness.json, dsun.cr16-sound-witness.v1, written by the recorder (not published)): per witnessed event what the original asked of its AIL
/// library (every call: the function id, the caller, the argument words, the status answers, the clients' service counts then) and what reached the sound cards, traced by the emulator
/// without stopping: the service calls of the AIL timer's clients, the MIDI messages to the MPU-401 grouped by what sent them (a music service or a library call) and chained by hash from
/// the stage's first sequence start with a checkpoint every <see cref="Checkpoint"/> groups, the OPL register writes and the Sound Blaster's DSP commands and mixer writes (counts and
/// hashes). <see cref="Chain"/> is the recorder's chain.
/// </summary>
internal static class SoundWitness
{
    public const string Schema = "dsun.cr16-sound-witness.v1";
    public const int Checkpoint = 16;

    /// <summary>The chain's first value: SHA-256 of a fixed text.</summary>
    public static readonly byte[] ChainStart = SHA256.HashData("dsun.cr16-sound-witness.v1 chain"u8);

    /// <summary>One AIL call of the original (its id, the caller as an executable file offset, six argument words, the clients' service counts then) or the answer of a status call.</summary>
    public sealed record Ail(int? Id, int? Caller, int[] Arguments, IReadOnlyDictionary<int, int> Services, int? StatusReturn, int? Of = null, IReadOnlyDictionary<int, int>? Returned = null,
        IReadOnlyList<double>? ServicesDuring = null);

    /// <summary>A checkpoint of the chain: the groups chained, the music services since the first start, the chain's first 16 hex digits.</summary>
    public sealed record ChainPoint(int Groups, long Services, string Chain);

    /// <summary>One witnessed event: its AIL calls, the clients' service counts at its end, its MIDI counts and checkpoints (the grouped messages, the channel volumes), the card writes.</summary>
    public sealed record Event(string Id, IReadOnlyList<Ail> Calls, int? MusicClient, IReadOnlyDictionary<int, int> Services, int Messages, int AfterStart, IReadOnlyList<ChainPoint> Points,
        IReadOnlyList<ChainPoint> VolumePoints, int OplWrites, int DspWrites, IReadOnlyList<JsonObject> DspStarts);

    /// <summary>The channel-volume chain's checkpoint interval (messages).</summary>
    public const int VolumeCheckpoint = 32;

    /// <summary>A controller 7 (channel volume) message.</summary>
    public static bool IsVolume(byte[] message) => message.Length == 3 && (message[0] & 0xF0) == 0xB0 && message[1] == 7;

    /// <summary>The witness of a packet: the device descriptor the original had and its events in order.</summary>
    public sealed record Packet(JsonObject? Descriptor, IReadOnlyList<Event> Events)
    {
        /// <summary>The AIL timer's client whose services play the music (null: no MIDI message reached the card).</summary>
        public int? MusicClient => Events.Select(e => e.MusicClient).FirstOrDefault(c => c is not null);
    }

    /// <summary>A group's key: S and the service number from the start (a music service), or A and the AIL id (a library call).</summary>
    public static byte[] Key(bool service, int value)
    {
        var key = new byte[5];
        key[0] = (byte)(service ? 'S' : 'A');
        BinaryPrimitives.WriteInt32LittleEndian(key.AsSpan(1), value);
        return key;
    }

    /// <summary>The next link of the chain: SHA-256 of the previous link, the group's key, its message count and its messages each with its length (the recorder (not published) chain).</summary>
    public static byte[] Chain(byte[] previous, byte[] key, IReadOnlyList<byte[]> messages)
    {
        var data = new List<byte>(previous);
        data.AddRange(key);
        data.Add((byte)messages.Count);
        data.Add((byte)(messages.Count >> 8));
        foreach (var m in messages)
        {
            data.Add((byte)m.Length);
            data.AddRange(m);
        }
        return SHA256.HashData([.. data]);
    }

    private static IReadOnlyDictionary<int, int> Counts(JsonNode? node) => node is JsonObject o ? o.ToDictionary(kv => int.Parse(kv.Key), kv => (int)kv.Value!) : new Dictionary<int, int>();

    /// <summary>The packet's sound witness, or null when it has none.</summary>
    public static Packet? Load(string packetFolder)
    {
        var path = Path.Combine(packetFolder, "sound-witness.json");
        if (!File.Exists(path))
        {
            return null;
        }
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal(Schema, (string?)root["schema"]);
        var events = root["events"]!.AsArray().Select(e =>
        {
            var mpu = e!["mpu401"]!;
            return new Event((string)e["event_id"]!,
                [.. (e["ail"]?.AsArray() ?? []).Select(a => new Ail((int?)a!["id"], (int?)a["caller"], [.. (a["args"]?.AsArray() ?? []).Select(w => (int)w!)], Counts(a["client_services"]),
                    (int?)a["status_return"], (int?)a["of"] ?? 0xAE, a["returned_client_services"] is { } r ? Counts(r) : null,
                    a["services_during_ms"] is JsonArray d ? [.. d.Select(x => (double)x!)] : null))],
                (int?)e["music_client"], Counts(e["client_services"]), (int)mpu["messages"]!, (int)mpu["after_start"]!,
                [.. mpu["checkpoints"]!.AsArray().Select(p => new ChainPoint((int)p![0]!, (long)p[1]!, (string)p[2]!))],
                [.. (mpu["volume_checkpoints"]?.AsArray() ?? []).Select(p => new ChainPoint((int)p![0]!, (long)p[1]!, (string)p[2]!))],
                (int)e["opl"]!["writes"]!, (int)e["dsp"]!["writes"]!, [.. e["dsp"]!["starts"]!.AsArray().Select(s => s!.AsObject())]);
        }).ToList();
        return new Packet(root["descriptor"] as JsonObject, events);
    }

    /// <summary>The bytes of a channel message as it goes out on the wire (two bytes for a program change and channel pressure, else three).</summary>
    public static byte[] Wire(int status, int data1, int data2) => (status & 0xF0) is 0xC0 or 0xD0 ? [(byte)status, (byte)data1] : [(byte)status, (byte)data1, (byte)data2];

    // the host-replaced loaders (replaced.csv: the device's LoadMusic / LoadDefaultMusic): their AIL calls (the old handle's status and release, the register, the timbre requests)
    // are the host's, so the original's calls made from inside one are one "LOAD" token, as the C# device's load is: sub_42C2D, sub_42CB6 and sub_42E2A exe 0x3802D..0x38295,
    // sub_43644 exe 0x38A44 (270 bytes) and sub_464BF exe 0x3B8BF (121 bytes), and sub_45A12 exe 0x3AE12 (204 bytes), the release of the current sequence those loaders call first
    private static readonly (int Start, int Size)[] Loaders = [(0x3802D, 0x3822A + 107 - 0x3802D), (0x38A44, 270), (0x3B8BF, 121), (0x3AE12, 204)];

    /// <summary>Whether a caller's return address lies in a host-replaced loader.</summary>
    public static bool InLoader(int? caller) => caller is { } c && Loaders.Any(l => c >= l.Start && c < l.Start + l.Size);
}

/// <summary>
/// The replay's MIDI port: what the C# players and the sound rules send, each message with the service tick it was sent at (the device's <see cref="SdlSoundDevice.TicksRun"/>), whether a
/// service sent it, and the library call that was running (<see cref="AilCallLog"/>).
/// </summary>
internal sealed class RecordingMidiPort : IMidiPort
{
    /// <summary>One message: the tick, whether a service sent it, the ordinal and id of the call running (or -1), the bytes.</summary>
    public sealed record Sent(long Tick, bool Service, int Call, int CallId, byte[] Message);

    private readonly List<Sent> _sent = [];

    /// <summary>Where the tick and the service flag come from (set once the device exists).</summary>
    public SdlSoundDevice? Device { get; set; }

    /// <summary>The call running now, if any.</summary>
    public AilCallLog? Calls { get; set; }

    /// <summary>The messages sent so far, in order.</summary>
    public IReadOnlyList<Sent> Messages => _sent;

    public void Send(int status, int data1, int data2)
    {
        var tick = Device?.TicksRun ?? 0;
        var serving = Device?.Serving ?? false;
        // the rest of a service after a branch comes from the branch call (AIL id 0xB5), as the original's messages after the callback's call do
        if (serving && Device!.BranchTick == tick)
        {
            _sent.Add(new Sent(tick, false, -1000 - (int)tick, Branch, SoundWitness.Wire(status, data1, data2)));
            return;
        }
        _sent.Add(new Sent(tick, serving, Calls?.Running ?? -1, Calls?.RunningId ?? -1, SoundWitness.Wire(status, data1, data2)));
    }

    private const int Branch = 0xB5;
}

/// <summary>
/// The C# half of a packet's sound witness on a running replay. The C# sequences run on the original's clock: before every library call the sound rules make, the device's services run
/// to the original's music-service count at the same call, and after every event to its count at the event's end (a service the original's timer skipped is no tick of a sequence, so
/// service counts, not emulated milliseconds, are the sequencer's time). Then the AIL calls are compared with the original's (function, order, volumes and times, status answers; a
/// host-replaced loader's calls are one token), and the messages from the first sequence start on are grouped by what sent them and chained as the recorder chains the MPU-401's.
/// </summary>
internal sealed class SoundWitnessReplay
{
    private readonly SoundWitness.Packet _packet;
    private readonly SdlSoundDevice _device;
    private readonly RecordingMidiPort _port;
    private readonly AilCallLog _log;
    private readonly int _firstCall;
    private readonly int _firstMessage;
    private readonly long _base;
    private readonly List<(string Token, long? Services)> _expected;
    private readonly IReadOnlyList<(int Rate, int Length, int Volume, int Pan)> _clips;
    private readonly int _firstClip;
    private readonly Action? _serviceQueue;

    public SoundWitnessReplay(SoundWitness.Packet packet, SdlSoundDevice device, RecordingMidiPort port, AilCallLog log, IReadOnlyList<(int Rate, int Length, int Volume, int Pan)> clips,
        Action? serviceQueue, Action<Func<long>>? digitalClock = null)
    {
        (_packet, _device, _port, _log, _clips, _firstClip, _serviceQueue) = (packet, device, port, log, clips, clips.Count, serviceQueue);
        device.Branched += (_, marker) => log.Branched(marker);
        // the digital voice plays for its clip's length on the replay's clock (the original's AIL digital status answers whether the DMA transfer is still running)
        digitalClock?.Invoke(() => device.TicksRun);
        port.Device = device;
        port.Calls = log;
        log.Clock = () => device.TicksRun;
        log.MessageCount = () => port.Messages.Count;
        // what the rig did before the recording's first event (the save's load and its music) is not the stage's
        (_firstCall, _firstMessage, _base) = (log.Calls.Count, port.Messages.Count, device.TicksRun);
        _expected = OriginalTokens(_packet.Events.SelectMany(e => e.Calls), _packet.MusicClient);
        // the clock is aligned at the calls the sound rules make (a branch is taken inside a service and does not move it): the n-th such call goes to the original's n-th
        var aligned = _expected.Where(t => !t.Token.StartsWith("B5", StringComparison.Ordinal)).Select(t => t.Services).ToList();
        var firstRuleCall = log.RuleCalls;
        log.BeforeCall = ordinal => RunTo(ordinal - firstRuleCall < aligned.Count ? aligned[ordinal - firstRuleCall] : null);
    }

    /// <summary>Report lines.</summary>
    public List<string> Lines { get; } = [];

    /// <summary>The checks made (the call sequence and each checkpoint) and how many failed; the first failure.</summary>
    public int Compared { get; private set; }
    public int Differing { get; private set; }
    public string? First { get; private set; }

    // runs the device's services to the original's count since the stage's start
    private void RunTo(long? services)
    {
        if (services is { } target && _base + target > _device.TicksRun)
        {
            // as the host's audio thread does before it lets time pass (SdlSound.Run): the queued track goes to the driver's control table
            _serviceQueue?.Invoke();
            _device.RunTicks((int)(_base + target - _device.TicksRun));
        }
    }

    /// <summary>After an event: the device runs to the original's music-service count at the event's end.</summary>
    public void After(string id)
    {
        if (_packet.MusicClient is { } client && _packet.Events.FirstOrDefault(r => r.Id == id) is { } e)
        {
            RunTo(e.Services.GetValueOrDefault(client));
        }
    }

    // the time into a start call after which a service sees the sequence started (between 0.43 and 5.1 ms in the captures; 1 ms taken)
    private const double StartEffectMilliseconds = 1.0;

    // the token of an AIL call: the arguments after the driver and sequence handles that the C# device sees (volume and time of a volume ramp, a channel message's words)
    private static string Token(int id, IReadOnlyList<int> args, int? answer) => id switch
    {
        AilCallLog.Load => "LOAD",
        0xB1 => $"B1({args[0]},{args[1]})",
        0xBA => $"BA({args[0]:X2},{args[1]},{args[2]})",
        0xB5 => $"B5({args[0]})",
        _ => id.ToString("X2"),
    } + (answer is { } a ? "=" + a : "");

    private static List<(string Token, long? Services)> OriginalTokens(IEnumerable<SoundWitness.Ail> calls, int? client)
    {
        var tokens = new List<(string Token, long? Services)>();
        var inLoader = false;
        var started = false;
        foreach (var c in calls)
        {
            started |= c.Id == 0xAA;
            // a branch before the stage's first start comes from the trigger of the sequence that was playing when the stage began: process history (its position is not in
            // the save), as are the C# side's
            if (c.Id == 0xB5 && !started)
            {
                continue;
            }
            if (c.StatusReturn is { } answer)
            {
                // the answer of the status call just made (the sequence status 0xAE or the digital status 0x7C)
                if (!inLoader && tokens.Count > 0 && tokens[^1].Token == c.Of!.Value.ToString("X2"))
                {
                    tokens[^1] = tokens[^1] with { Token = tokens[^1].Token + "=" + answer };
                }
                continue;
            }
            // a stop or volume call is aligned where it returned: the services the timer ran while it was under way did not see its effect. A start takes effect early in
            // the call, which may go on for tens of milliseconds while a service it let in sends its first burst: a service in its first StartEffect milliseconds did not see
            // the sequence started (an earlier capture of music 13: 0.43 ms, nothing sent), a later one did (music13-o6: 5.1 ms into a 41 ms start, the time-0 events)
            long? services = null;
            if (client is { } m)
            {
                services = c.Id == 0xAA && c.ServicesDuring is { } during ? c.Services.GetValueOrDefault(m) + during.Count(ms => ms < StartEffectMilliseconds)
                    : (c.Returned ?? c.Services).GetValueOrDefault(m);
            }
            var id = c.Id!.Value;
            if (SoundWitness.InLoader(c.Caller))
            {
                if (!inLoader)
                {
                    tokens.Add(("LOAD", services));
                }
                inLoader = true;
                continue;
            }
            inLoader = false;
            // the stack words after the caller: the driver handle, then (for a sequence call) the sequence handle, then the call's own arguments
            var own = id switch
            {
                0xB1 => c.Arguments.Skip(2).ToArray(),
                0xBA => c.Arguments.Skip(1).ToArray(),
                0xB5 => c.Arguments.Skip(2).ToArray(),
                _ => [],
            };
            tokens.Add((Token(id, own, null), services));
        }
        return tokens;
    }

    /// <summary>Compares the AIL calls and the message chain once the replay has ended.</summary>
    public void Finish()
    {
        var debug = Environment.GetEnvironmentVariable("DSUN_SOUND_DEBUG") is { Length: > 0 };
        // the AIL calls: the same functions in the same order with the same volumes, times and messages, and the same status answers
        var expected = _expected.Select(t => t.Token).ToList();
        var calls = _log.Calls.Skip(_firstCall).ToList();
        var firstStart = calls.FindIndex(c => c.Id == 0xAA);
        var actual = calls.Where((c, i) => c.Id != 0xB5 || (firstStart >= 0 && i > firstStart)).Select(c => Token(c.Id, c.Arguments, c.Returned)).ToList();
        Compared++;
        var mismatch = Enumerable.Range(0, Math.Min(expected.Count, actual.Count)).FirstOrDefault(i => expected[i] != actual[i], -1);
        if (mismatch < 0 && expected.Count != actual.Count)
        {
            mismatch = Math.Min(expected.Count, actual.Count);
        }
        if (mismatch >= 0)
        {
            Differing++;
            First = $"AIL call {mismatch}: original {string.Join(" ", expected.Skip(mismatch).Take(8))}; C# {string.Join(" ", actual.Skip(mismatch).Take(8))}";
        }
        Lines.Add($"  sound witness: AIL calls original {expected.Count}, C# {actual.Count}{(mismatch < 0 ? ", equal" : ", first difference " + First)}");
        if (debug)
        {
            Lines.Add("    original AIL: " + string.Join(" ", _expected.Select(t => $"{t.Token}@{t.Services}")));
            Lines.Add("    C# AIL:       " + string.Join(" ", calls.Select(c => $"{Token(c.Id, c.Arguments, c.Returned)}@{c.Tick - _base}")));
        }

        // the messages from the first sequence start on (before it, the music playing at the stage's start is process history: its position is not in the save)
        var points = _packet.Events.SelectMany(e => e.Points).ToList();
        var after = _packet.Events.Sum(e => e.AfterStart);
        var start = calls.FindIndex(c => c.Id == 0xAA);
        if (start < 0 || after == 0)
        {
            Lines.Add($"  sound witness: no sequence start {(start < 0 ? "on the C# side" : "with messages on the original's side")}: {_packet.Events.Sum(e => e.Messages)} original and " +
                $"{_port.Messages.Count - _firstMessage} C# messages not compared (process history)");
            ReportCards();
            return;
        }
        var startTick = calls[start].Tick;
        var sent = _port.Messages.Skip(calls[start].Messages).ToList();
        // DSUN_SOUND_DUMP=<file under build/tmp>: the C# messages after the start, one per line (service from the start or the call, the bytes), for a diagnosis against a private raw trace
        if (Environment.GetEnvironmentVariable("DSUN_SOUND_DUMP") is { Length: > 0 } dump)
        {
            File.WriteAllLines(dump, sent.Select(m => (m.Service ? $"S{m.Tick - startTick}" : $"A{m.CallId:X2}") + " " + Convert.ToHexString(m.Message)));
        }
        // the channel volumes (controller 7) are a chain of their own, compared by content; their services are the library's own time and only reported
        var volumes = SoundWitness.ChainStart;
        var volumePoints = new List<SoundWitness.ChainPoint>();
        var volumeCount = 0;
        foreach (var m in sent.Where(m => SoundWitness.IsVolume(m.Message)))
        {
            volumes = SHA256.HashData([.. volumes, .. m.Message]);
            if (++volumeCount % SoundWitness.VolumeCheckpoint == 0)
            {
                volumePoints.Add(new SoundWitness.ChainPoint(volumeCount, m.Tick - startTick, Convert.ToHexStringLower(volumes)[..16]));
            }
        }
        var originalVolumes = _packet.Events.SelectMany(e => e.VolumePoints).ToList();
        var volumeFirst = -1;
        var drift = 0L;
        for (var i = 0; i < originalVolumes.Count && i < volumePoints.Count; i++)
        {
            Compared++;
            if (originalVolumes[i].Chain != volumePoints[i].Chain)
            {
                Differing++;
                volumeFirst = volumeFirst < 0 ? i : volumeFirst;
            }
            else
            {
                drift = Math.Max(drift, Math.Abs(originalVolumes[i].Services - volumePoints[i].Services));
            }
        }
        if (volumeFirst >= 0)
        {
            var text = $"channel volumes differ within volume messages {volumeFirst * SoundWitness.VolumeCheckpoint + 1}..{(volumeFirst + 1) * SoundWitness.VolumeCheckpoint} after the start " +
                $"(original at service {originalVolumes[volumeFirst].Services}, C# {volumePoints[volumeFirst].Services})";
            First ??= text;
            Lines.Add("  sound witness: " + text);
        }
        Lines.Add($"  sound witness: {originalVolumes.Count} original volume checkpoints, {volumePoints.Count} C#; {(volumeFirst < 0 ? "equal" : "differing from checkpoint " + volumeFirst)}, " +
            $"service drift at equal checkpoints at most {drift}");

        // the other messages, grouped by what sent them
        var all = sent.Count;
        sent = [.. sent.Where(m => !SoundWitness.IsVolume(m.Message))];
        var chain = SoundWitness.ChainStart;
        var csharp = new List<SoundWitness.ChainPoint>();
        var groups = 0;
        for (var i = 0; i < sent.Count;)
        {
            var head = sent[i];
            var j = i;
            while (j < sent.Count && sent[j].Service == head.Service && (head.Service ? sent[j].Tick == head.Tick : sent[j].Call == head.Call))
            {
                j++;
            }
            var key = head.Service ? SoundWitness.Key(true, (int)(head.Tick - startTick)) : SoundWitness.Key(false, head.CallId);
            chain = SoundWitness.Chain(chain, key, [.. sent.Skip(i).Take(j - i).Select(m => m.Message)]);
            groups++;
            if (groups % SoundWitness.Checkpoint == 0)
            {
                csharp.Add(new SoundWitness.ChainPoint(groups, head.Tick - startTick, Convert.ToHexStringLower(chain)[..16]));
            }
            i = j;
        }
        var firstPoint = -1;
        for (var i = 0; i < points.Count && i < csharp.Count; i++)
        {
            Compared++;
            if (points[i] != csharp[i])
            {
                Differing++;
                firstPoint = firstPoint < 0 ? i : firstPoint;
            }
        }
        if (firstPoint >= 0)
        {
            var text = $"message groups differ within groups {(firstPoint == 0 ? 1 : points[firstPoint - 1].Groups + 1)}..{points[firstPoint].Groups} after the start " +
                $"(original at service {points[firstPoint].Services}, C# {csharp[firstPoint].Services})";
            First ??= text;
            Lines.Add("  sound witness: " + text);
        }
        Lines.Add($"  sound witness: {after} original messages after the start ({points.Count} checkpoints of {SoundWitness.Checkpoint} groups), {all} C# ({sent.Count} other than volumes, in {groups} groups); " +
            $"{Math.Min(points.Count, csharp.Count)} checkpoints compared, {(firstPoint < 0 ? "equal" : "differing from checkpoint " + firstPoint)}");
        ReportCards();
    }

    // the digital samples: the original's DSP sample starts (rate from the time constant, DMA block length) and the clips the C# output was given (rate, samples)
    private void ReportCards()
    {
        var opl = _packet.Events.Sum(e => e.OplWrites);
        var dsp = _packet.Events.Sum(e => e.DspWrites);
        var clips = _clips.Skip(_firstClip).ToList();
        if (opl > 0 || dsp > 0 || clips.Count > 0)
        {
            // each sample the original's DSP started (its rate from the time constant, its DMA length) is a clip the C# output was given, in order
            var starts = _packet.Events.SelectMany(e => e.DspStarts).Select(s => $"{(int?)s["rate_hz"]}Hz/{(int?)s["length"]}").ToList();
            var played = clips.Select(c => $"{c.Rate}Hz/{c.Length}").ToList();
            Compared++;
            var equal = starts.SequenceEqual(played);
            if (!equal)
            {
                Differing++;
                var at = Enumerable.Range(0, Math.Min(starts.Count, played.Count)).FirstOrDefault(i => starts[i] != played[i], Math.Min(starts.Count, played.Count));
                First ??= $"digital sample {at}: original {starts.ElementAtOrDefault(at) ?? "none"}, C# {played.ElementAtOrDefault(at) ?? "none"}";
            }
            Lines.Add($"  sound witness: original OPL writes {opl}, DSP writes {dsp}, sample starts {starts.Count} ({string.Join(" ", starts.Take(12))}); " +
                $"C# clips {clips.Count} ({string.Join(" ", played.Take(12))}); {(equal ? "equal" : "differ")}");
        }
    }
}

/// <summary>
/// The sound device of a replay seen as the original's AIL calls: every call the sound rules make, with the AIL function id the original's stub for it passes (ISoundDevice names each
/// stub), its arguments other than handles, the answer of a status call, the service tick it was made at and how many MIDI messages had been sent before it.
/// </summary>
internal sealed class AilCallLog(ISoundDevice inner) : ISoundDevice
{
    /// <summary>The id of a host-replaced loader's work (the music loaders), compared as one token.</summary>
    public const int Load = -1;

    /// <summary>One call: the tick, the AIL id, the arguments the comparison uses, for a status the answer, and the messages sent before it.</summary>
    public sealed record Call(long Tick, int Id, int[] Arguments, int? Returned, int Messages);

    private readonly List<Call> _calls = [];

    /// <summary>Where the tick comes from.</summary>
    public Func<long>? Clock { get; set; }

    /// <summary>How many messages the MIDI port has sent.</summary>
    public Func<int>? MessageCount { get; set; }

    /// <summary>Run before each call with its ordinal (the replay brings the device's clock to the original's for that call).</summary>
    public Action<int>? BeforeCall { get; set; }

    /// <summary>The ordinal and the id of the call running now, or -1.</summary>
    public int Running { get; private set; } = -1;
    public int RunningId { get; private set; } = -1;

    /// <summary>The calls so far.</summary>
    public IReadOnlyList<Call> Calls => _calls;

    /// <summary>The calls the sound rules made (branches not counted).</summary>
    public int RuleCalls { get; private set; }

    private T Log<T>(int id, int[] arguments, Func<T> call, bool keep = false)
    {
        BeforeCall?.Invoke(RuleCalls++);
        var messages = MessageCount?.Invoke() ?? 0;
        var tick = Clock?.Invoke() ?? 0;
        (Running, RunningId) = (_calls.Count, id);
        try
        {
            var value = call();
            _calls.Add(new Call(tick, id, arguments, keep && value is int answer ? answer : null, messages));
            return value;
        }
        finally
        {
            (Running, RunningId) = (-1, -1);
        }
    }

    /// <summary>A branch the sequence's trigger callback took during a service (AIL id 0xB5): logged without bringing the clock forward (the service is running).</summary>
    public void Branched(int marker) => _calls.Add(new Call(Clock?.Invoke() ?? 0, 0xB5, [marker], null, MessageCount?.Invoke() ?? 0));

    private void Log(int id, int[] arguments, Action call) => Log(id, arguments, () =>
    {
        call();
        return true;
    });

    public bool TimbreLoaded(int bank, int patch) => Log(0x9F, [bank, patch], () => inner.TimbreLoaded(bank, patch));
    public void LoadTimbre(int bank, int patch) => inner.LoadTimbre(bank, patch);
    public void SendChannelMessage(int status, int data1, int data2) => Log(0xBA, [status, data1, data2], () => inner.SendChannelMessage(status, data1, data2));
    public int LockChannel() => Log(0xBF, [], inner.LockChannel);
    public void ReleaseChannel(int channel) => Log(0xC1, [channel], () => inner.ReleaseChannel(channel));
    public int SequenceStatus(int sequence) => Log(0xAE, [], () => inner.SequenceStatus(sequence), true);
    public void StartSequence(int sequence) => Log(0xAA, [], () => inner.StartSequence(sequence));
    public void StopSequence(int sequence) => Log(0xAB, [], () => inner.StopSequence(sequence));
    public void ReleaseSequence(int sequence) => Log(0x98, [], () => inner.ReleaseSequence(sequence));
    public void SetSequenceVolume(int sequence, int volume, int milliseconds) => Log(0xB1, [volume, milliseconds], () => inner.SetSequenceVolume(sequence, volume, milliseconds));
    // BORROWED FROM THE RECORDING: AIL_relative_volume follows the sound driver's own timer, which ran on wall time in the recording (a fade-in part-way when the options
    // opened after the load); a replay takes the original's answers in order (RelativeVolumes, from the recording's options states) and asks the device after them
    public int SequenceVolume(int sequence) => Log(0xAF, [], () => RelativeVolumes.Count > 0 ? RelativeVolumes.Dequeue() : inner.SequenceVolume(sequence), true);

    /// <summary>The original's answers to AIL_relative_volume, in order (see <see cref="SequenceVolume"/>).</summary>
    public Queue<int> RelativeVolumes { get; } = new();
    public int PrepareSequence(int index) => inner.PrepareSequence(index);
    public int LoadMusic(int sound) => Log(Load, [], () => inner.LoadMusic(sound));
    public int LoadDefaultMusic() => Log(Load, [], inner.LoadDefaultMusic);
    public void ResetCounter() => inner.ResetCounter();
    public int Counter => inner.Counter;
    public int DigitalStatus() => Log(0x7C, [], inner.DigitalStatus, true);
    public void StopDigital() => Log(0x7E, [], inner.StopDigital);
    public void StartDigital() => Log(0x7D, [], inner.StartDigital);
    public void SetDigitalVolume(int volume) => Log(0x81, [volume], () => inner.SetDigitalVolume(volume));
    public void SetDigitalPan(int pan) => Log(0x83, [pan], () => inner.SetDigitalPan(pan));
    public void FormatSample(int block) => Log(0x7B, [], () => inner.FormatSample(block));
    public void RegisterSample(int block) => Log(0x85, [], () => inner.RegisterSample(block));
    public bool LoadSound(int sound) => inner.LoadSound(sound);
}

/// <summary>The recorder's and the replay's chain agree on two fixed groups (the recorder (not published) selftest).</summary>
public sealed class SoundWitnessTests
{
    [Fact]
    public void ChainMatchesTheRecorders()
    {
        var chain = SoundWitness.Chain(SoundWitness.ChainStart, SoundWitness.Key(true, 1), [SoundWitness.Wire(0x90, 60, 100), SoundWitness.Wire(0xB0, 7, 127)]);
        chain = SoundWitness.Chain(chain, SoundWitness.Key(false, 0xB1), [SoundWitness.Wire(0xC0, 5, 0)]);
        Assert.Equal("759892063e9168c2", Convert.ToHexStringLower(chain)[..16]);
    }
}
