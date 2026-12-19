using System.Buffers.Binary;
using System.Text.Json.Nodes;
using DarkSun.Content.Graphics;
using DarkSun.Core;
using DarkSun.Core.Audio;
using DarkSun.Core.Cinematics;
using DarkSun.Core.World;
using DarkSun.Presentation;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>
/// Product-method adapter for the cinematics differential wave 3 (contracts/differential/cine-v1-3, keys cine3_*): the scene scrolls, the block dissolve,
/// the stream-frame display, the sound cue and the stop of the colour cycles. A paged case loads the surface table, the arena words and both screen pages
/// as wave 2 does (<see cref="DifferentialCineEffects"/>), the script and tick words into the player's state, and runs the product method through a movie
/// player whose host is the case's keyboard ring, page flip, picture table and stream: the host draws a picture or a stream frame with the product's
/// checked bitmap draw (<see cref="SurfaceCanvases.DrawChecked"/> of <see cref="BitmapContainer.Frame"/>, as the SDL player's host does). The heap the
/// original's pictures and tables come from is the garbage collector's here, so it is not loaded.
/// </summary>
// The cine3_* entries drive the original's scrolls sub_99490 exe 0x92CA0, sub_99970 exe 0x93180, sub_99E5C exe 0x9366C, sub_9A33C exe 0x93B4C and
// sub_9A828 exe 0x94038, the block dissolve sub_97ADF exe 0x910FF, the stream frame sub_93BCC exe 0x8CC6C, the sound cue sub_9944E exe 0x92C3E and the
// stop of the colour cycles sub_9B90D exe 0x953ED; tests: DifferentialCineScenesTests
internal static class DifferentialCineScenes
{
    private const int Pages = 2;
    private const int Width = 320;
    private const int Height = 200;
    private const int PictureEntries = 6;
    private static readonly ushort[] PageSegments = [0xA000, 0xA400];

    public static bool Supports(string key) => key.StartsWith("cine3_", StringComparison.Ordinal);

    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        var name = key["cine3_".Length..];
        return name switch
        {
            "stop_cycles" => StopCycles(s),
            "sound_cue" => SoundCue(s),
            _ => Paged(name, s),
        };
    }

    // the sixteen eight-byte cycle slots (flags, counter, reload words, first and count bytes), the timer state words from 33A5:0068 and the handle
    private static long StopCycles(JsonObject s)
    {
        var bytes = DifferentialCine.Bytes(s, "cycle_slots");
        var cycles = new PaletteCycles();
        for (var i = 0; i < PaletteCycles.SlotCount; i++)
        {
            var slot = bytes.AsSpan(8 * i);
            cycles[i] = new PaletteCycleSlot
            {
                Flags = BinaryPrimitives.ReadUInt16LittleEndian(slot),
                Counter = BinaryPrimitives.ReadUInt16LittleEndian(slot[2..]),
                Reload = BinaryPrimitives.ReadUInt16LittleEndian(slot[4..]),
                First = slot[6],
                Count = slot[7],
            };
        }
        var timers = s["timers"]!.AsArray().Select(x => checked((ushort)x!.GetValue<long>())).ToArray();
        var state = new MovieState { TimerHandle = checked((ushort)ReadNumber(s, "timer_handle")), ColorCycleWord = ReadShort(s, "cycling") };
        var returned = new Movie(state, new CycleHost(cycles, timers)).StopAllColorCycles();
        for (var i = 0; i < PaletteCycles.SlotCount; i++)
        {
            ref var slot = ref cycles[i];
            var at = bytes.AsSpan(8 * i);
            BinaryPrimitives.WriteUInt16LittleEndian(at, slot.Flags);
            BinaryPrimitives.WriteUInt16LittleEndian(at[2..], slot.Counter);
            BinaryPrimitives.WriteUInt16LittleEndian(at[4..], slot.Reload);
            at[6] = slot.First;
            at[7] = slot.Count;
        }
        PutNumbers(s, "cycle_slots", bytes.Select(b => (int)b));
        PutNumbers(s, "timers", timers.Select(w => (int)w));
        s["cycling"] = state.ColorCycleWord;
        return returned;
    }

    // the sound device refuses sounds (descriptor id 71h, device state 2 or 5): the play request returns before the trigger; its call is recorded
    // as the harness traces it (callee 1, the volume and balance words)
    private static long SoundCue(JsonObject s)
    {
        var descriptor = DifferentialCine.Bytes(s, "descriptor_bytes");
        var music = new MusicDriver
        {
            DeviceDescriptor = BinaryPrimitives.ReadInt16LittleEndian(descriptor.AsSpan(8)),
            DeviceState = ReadShort(s, "device_state"),
        };
        var state = LoadScript(s);
        var plays = new List<int>();
        // the flow's own observer: a sound another test plays at the same time is not counted, and the process-wide observer (CompletenessRecorder) still hears this one
        var previous = Exercise.ScopedObserver;
        Exercise.ScopedObserver = (kind, what) =>
        {
            if (kind == "sound")
            {
                plays.AddRange([1, SoundEngine.DefaultVolume, SoundEngine.DefaultPan]);
            }
        };
        int returned;
        try
        {
            returned = new Movie(state, Reject<IMovieHost>(), new SoundEngine(new SoundTable(), Reject<ISoundDevice>(), music)).PlaySoundCue();
        }
        finally
        {
            Exercise.ScopedObserver = previous;
        }
        var records = s["plays"]!.AsArray().Count;
        PutNumbers(s, "plays", new[] { plays.Count / 3 }.Concat(plays).Concat(Enumerable.Repeat(0, records - 1 - plays.Count)));
        s["sound_cue"] = state.SoundCue;
        return returned;
    }

    private static MovieState LoadScript(JsonObject s) => new()
    {
        Script = s["script_words"]!.AsArray().Select(x => checked((ushort)x!.GetValue<long>())).ToArray(),
        ScriptLength = checked((uint)ReadNumber(s, "script_length")),
        ScriptPointer = checked((ushort)ReadNumber(s, "script_position")),
    };

    private static long Paged(string name, JsonObject s)
    {
        var surfaces = new GraphicsSurfaces(checked((ushort)ReadNumber(s, "arena_next")), checked((ushort)ReadNumber(s, "arena_limit")));
        DifferentialCine.Load(surfaces, s);
        var canvases = new SurfaceCanvases(surfaces);
        // handle 0 and handle 1 show the pages at the segments their base words hold (the flip's toggle decides the order)
        var bases = s["surface_base"]!.AsArray();
        var shown = new IndexedCanvas[Pages];
        for (var h = 0; h < Pages; h++)
        {
            var page = Array.IndexOf(PageSegments, checked((ushort)bases[h]!.GetValue<long>()));
            if (page < 0)
            {
                throw new InvalidDataException("a screen page outside the flip's two segments");
            }
            shown[h] = new IndexedCanvas(Width, Height);
            DifferentialCine.Bytes(s, "page" + page).CopyTo(shown[h].Pixels, 0);
            canvases.Attach((ushort)h, shown[h]);
        }
        var host = new SceneHost(s, shown, canvases);
        var state = LoadScript(s);
        state.Ticks = checked((ushort)ReadNumber(s, "ticks"));
        state.LastTick = checked((ushort)ReadNumber(s, "last_tick"));
        state.Late = ReadNumber(s, "late") != 0;
        state.StillLateTicks = checked((ushort)ReadNumber(s, "still_late"));
        var stream = name == "stream_frame";
        if (stream)
        {
            LoadStream(state, s);
        }
        var movie = new Movie(state, host);
        var video = new DifferentialCine.Video(surfaces, canvases, new SurfacePainter(surfaces, canvases));
        var scene = new MovieScene(movie, video, host);
        long returned = name switch
        {
            "scroll_left" => scene.ScrollLeft(),
            "scroll_right" => scene.ScrollRight(),
            "scroll_up" => scene.ScrollUp(),
            "scroll_down" => scene.ScrollDown(),
            "layers_left" => scene.ScrollLayersLeft(),
            "block_dissolve" => new MovieTransition(movie, video, host).BlockDissolve(),
            "stream_frame" => movie.ShowStreamFrame(),
            _ => throw new NotSupportedException(name),
        };
        if (stream)
        {
            StoreStream(state, s);
        }
        DifferentialCine.Store(surfaces, s);
        s["arena_next"] = surfaces.ArenaNext;
        s["ticks"] = state.Ticks;
        s["last_tick"] = state.LastTick;
        s["late"] = state.Late ? 1 : 0;
        s["still_late"] = state.StillLateTicks;
        host.Store(s);
        return returned;
    }

    // the stream's words (registered 40E2:0000, end of chunk 40E2:0002, DS:9D2C..9D64) and the chunk table (257 entries of a size and a frame count)
    private static void LoadStream(MovieState state, JsonObject s)
    {
        var chunks = s["chunks"]!.AsArray().Select(x => checked((ushort)x!.GetValue<long>())).ToArray();
        var table = new ChunkTable();
        for (var i = 0; i < chunks.Length / 2; i++)
        {
            table.Set(i, chunks[2 * i], chunks[2 * i + 1]);
        }
        state.Chunks = table;
        state.StreamRegistered = ReadNumber(s, "registered") != 0;
        state.EndOfChunk = ReadNumber(s, "end_of_chunk") switch
        {
            0 => false,
            1 => true,
            _ => throw new InvalidDataException("the end-of-chunk word is 0 or 1"),
        };
        state.ChunkCount = ReadShort(s, "chunk_count");
        state.CurrentChunk = ReadShort(s, "current_chunk");
        state.LoadedChunk = ReadShort(s, "loaded_chunk");
        state.StreamOffset = ReadUInt(s, "stream_offset");
        state.ChunkBytes = ReadUInt(s, "chunk_bytes");
        state.Remaining = ReadUInt(s, "remaining");
        state.Consumed = ReadUInt(s, "consumed");
        state.StreamResource = ReadUInt(s, "resource");
        state.Buffer = new byte[MovieState.BufferSize];
        DifferentialCine.Bytes(s, "buffer").CopyTo(state.Buffer, 0);
    }

    private static void StoreStream(MovieState state, JsonObject s)
    {
        s["end_of_chunk"] = state.EndOfChunk ? 1 : 0;
        s["chunk_count"] = state.ChunkCount;
        s["current_chunk"] = state.CurrentChunk;
        s["loaded_chunk"] = state.LoadedChunk;
        s["stream_offset"] = state.StreamOffset;
        s["chunk_bytes"] = state.ChunkBytes;
        s["remaining"] = state.Remaining;
        s["consumed"] = state.Consumed;
        var count = s["buffer"]!.AsArray().Count;
        PutNumbers(s, "buffer", state.Buffer!.Take(count).Select(b => (int)b));
    }

    /// <summary>
    /// The movie player's host over a paged case: the keyboard is the input driver's event ring, the page flip trades the two pages as the graphics driver
    /// does, a still is a picture of the case's table and the stream is the case's stream bytes; the pictures and frames are drawn with the product's
    /// checked bitmap draw as the SDL player's host draws them.
    /// </summary>
    // The fixture stands in for the original's event read sub_3FFAC exe 0x353AC (wave 2), the page flip sub_1F014 exe 0x14414, and the planted answers to
    // vm_resource_read exe 0x29EA4 and gff_read_range exe 0x2A1A6 (differential_cine3.py)
    private sealed class SceneHost : IMovieHost
    {
        private readonly IndexedCanvas[] _shown;
        private readonly SurfaceCanvases _canvases;
        private readonly ushort _installed;
        private readonly ushort _capacity;
        private readonly byte[] _ring;
        private readonly Dictionary<int, byte[]> _pictures = [];
        private readonly byte[]? _stream;
        private ushort _free;
        private ushort _head;
        private ushort _status;
        private ushort _toggle;

        public SceneHost(JsonObject s, IndexedCanvas[] shown, SurfaceCanvases canvases)
        {
            _shown = shown;
            _canvases = canvases;
            _installed = checked((ushort)ReadNumber(s, "queue_installed"));
            _capacity = checked((ushort)ReadNumber(s, "queue_capacity"));
            _ring = DifferentialCine.Bytes(s, "ring");
            _free = checked((ushort)ReadNumber(s, "queue_free"));
            _head = checked((ushort)ReadNumber(s, "queue_head"));
            _status = checked((ushort)ReadNumber(s, "queue_status"));
            _toggle = checked((ushort)ReadNumber(s, "page_toggle"));
            if (s.ContainsKey("pictures"))
            {
                // a count word, then (id dword, data offset word, length word) per entry; the first entry of an id is the one found
                var table = DifferentialCine.Bytes(s, "pictures");
                var count = BinaryPrimitives.ReadUInt16LittleEndian(table);
                for (var i = 0; i < Math.Min((int)count, PictureEntries); i++)
                {
                    var entry = table.AsSpan(2 + 8 * i);
                    var id = BinaryPrimitives.ReadUInt32LittleEndian(entry);
                    var at = BinaryPrimitives.ReadUInt16LittleEndian(entry[4..]);
                    var length = BinaryPrimitives.ReadUInt16LittleEndian(entry[6..]);
                    if (id <= ushort.MaxValue)
                    {
                        _pictures.TryAdd((int)id, table.AsSpan(at, length).ToArray());
                    }
                }
            }
            if (s.ContainsKey("stream"))
            {
                _stream = DifferentialCine.Bytes(s, "stream");
            }
        }

        public int NextInputEvent()
        {
            if (_installed != 1)
            {
                _status = 0x0D;
                return -1;
            }
            if (_free == _capacity)
            {
                return 0;
            }
            var code = (ushort)(Byte(0) | Byte(1) << 8);
            var length = (ushort)(Byte(2) | Byte(3) << 8);
            _free += length;
            var head = (ushort)(_head + length);
            if ((short)head >= (short)_capacity)
            {
                head -= _capacity;
            }
            _head = head;
            return (short)code;
        }

        private byte Byte(int offset)
        {
            var at = (ushort)(_head + offset);
            if ((short)at >= (short)_capacity)
            {
                at -= _capacity;
            }
            return _ring[at];
        }

        public void FlipPages()
        {
            _toggle ^= 1;
            var pixels = _shown[0].Pixels.ToArray();
            _shown[1].Pixels.CopyTo(_shown[0].Pixels, 0);
            pixels.CopyTo(_shown[1].Pixels, 0);
        }

        // as the SDL player's host draws (SdlMovieHost.DrawBitmap)
        public void DrawBitmap(int surface, int x, int y, int flags, byte[] bitmap, int frame) =>
            _canvases.DrawChecked((short)surface, x, y, BitmapContainer.Frame(bitmap, frame));

        public byte[]? ReadStill(int id) => _pictures.TryGetValue(id, out var picture) ? picture.ToArray() : null;

        public bool ReadStream(uint resource, uint start, Span<byte> destination)
        {
            var stream = _stream ?? throw Unused();
            if (start > stream.Length || destination.Length > stream.Length - start)
            {
                throw new InvalidDataException("a stream read past the synthetic stream");
            }
            stream.AsSpan((int)start, destination.Length).CopyTo(destination);
            return true;
        }

        public void Store(JsonObject s)
        {
            s["queue_free"] = _free;
            s["queue_head"] = _head;
            s["queue_status"] = _status;
            s["page_toggle"] = _toggle;
            // the toggle decides which segment each handle points at; each page's bytes are what its handle shows
            var segments = _toggle == 0 ? PageSegments : [PageSegments[1], PageSegments[0]];
            var bases = s["surface_base"]!.AsArray();
            for (var h = 0; h < Pages; h++)
            {
                bases[h] = segments[h];
                PutNumbers(s, "page" + Array.IndexOf(PageSegments, segments[h]), _shown[h].Pixels.Select(b => (int)b));
            }
        }

        public bool InstallInputQueue() => throw Unused();

        public ushort RegisterTimer() => throw Unused();

        public void SetTimerFrequency(ushort handle, int hertz) => throw Unused();

        public void StartTimer(ushort handle) => throw Unused();

        public byte[]? ReadPalette(int id) => throw Unused();

        public void WritePalette(byte[] colours, int first, int count) => throw Unused();

        public void PumpColorCycle() => throw Unused();

        public void RemoveInputQueue() => throw Unused();

        public void StopTimer(ushort handle) => throw Unused();

        public void ReleaseTimer(ushort handle) => throw Unused();

        public byte[]? ReadScript(uint resource) => throw Unused();

        public (byte Red, byte Green, byte Blue) ReadPaletteEntry(int index) => throw Unused();

        public void WritePaletteEntry(int index, byte red, byte green, byte blue) => throw Unused();

        public void StartColorCycle(int slot, int first, int count, int rate) => throw Unused();

        public void EnableColorCycle(int slot) => throw Unused();

        public void DisableColorCycle(int slot) => throw Unused();

        public void StopColorCycles() => throw Unused();

        public void FadeSequence(int milliseconds, int mode) => throw Unused();

        public void AwaitTimer() => throw Unused();

        public void FillSurface(int surface, int colour) => throw Unused();
    }

    /// <summary>
    /// The host of the stop of the colour cycles: the cycles are the product's <see cref="PaletteCycles"/> (as the SDL player's host stops them), the timer
    /// stop is the original's timer driver over its state table (a running timer, state 2, becomes stopped, 1).
    /// </summary>
    // The timer stop stands in for sub_44347 exe 0x39747 (platform, not ported: the word at 33A5:006C + 2 * handle); the case holds the words from 33A5:0068
    private sealed class CycleHost(PaletteCycles cycles, ushort[] timers) : IMovieHost
    {
        private const int TableStart = 0x6C;
        private const int WindowStart = 0x68;

        public void StopColorCycles() => cycles.StopAll();

        public void StopTimer(ushort handle)
        {
            var at = (ushort)(TableStart + 2 * handle) - WindowStart;
            if (at < 0 || at / 2 >= timers.Length)
            {
                throw new InvalidDataException("a timer handle outside the observed state words");
            }
            if (timers[at / 2] == 2)
            {
                timers[at / 2] = 1;
            }
        }

        public bool InstallInputQueue() => throw Unused();

        public int NextInputEvent() => throw Unused();

        public ushort RegisterTimer() => throw Unused();

        public void SetTimerFrequency(ushort handle, int hertz) => throw Unused();

        public void StartTimer(ushort handle) => throw Unused();

        public bool ReadStream(uint resource, uint start, Span<byte> destination) => throw Unused();

        public byte[]? ReadPalette(int id) => throw Unused();

        public void WritePalette(byte[] colours, int first, int count) => throw Unused();

        public void DrawBitmap(int surface, int x, int y, int flags, byte[] bitmap, int frame) => throw Unused();

        public void PumpColorCycle() => throw Unused();

        public void FlipPages() => throw Unused();

        public void RemoveInputQueue() => throw Unused();

        public void ReleaseTimer(ushort handle) => throw Unused();

        public byte[]? ReadScript(uint resource) => throw Unused();

        public byte[]? ReadStill(int id) => throw Unused();

        public (byte Red, byte Green, byte Blue) ReadPaletteEntry(int index) => throw Unused();

        public void WritePaletteEntry(int index, byte red, byte green, byte blue) => throw Unused();

        public void StartColorCycle(int slot, int first, int count, int rate) => throw Unused();

        public void EnableColorCycle(int slot) => throw Unused();

        public void DisableColorCycle(int slot) => throw Unused();

        public void FadeSequence(int milliseconds, int mode) => throw Unused();

        public void AwaitTimer() => throw Unused();

        public void FillSurface(int surface, int colour) => throw Unused();
    }

    private static NotSupportedException Unused() => new("the routines of this wave do not call this host routine");
}
