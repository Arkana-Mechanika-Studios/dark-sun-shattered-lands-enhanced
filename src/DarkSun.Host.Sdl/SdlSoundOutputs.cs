using DarkSun.Content;
using System.Diagnostics;
using System.Runtime.InteropServices;
using DarkSun.Content.Gff;
using DarkSun.Core.Audio;

namespace DarkSun.Host.Sdl;

/// <summary>The few SDL 3 audio entry points and the Windows MIDI output calls the sound host uses.</summary>
internal static class SdlSoundNative
{
    internal const uint InitAudio = 0x00000010;
    internal const int FormatS16 = 0x8010;
    internal const uint DefaultPlayback = 0xFFFFFFFF;

    /// <summary>Mirrors the SDL_AudioSpec of SDL 3: sample format, channels and frequency.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct AudioSpec
    {
        internal int Format;
        internal int Channels;
        internal int Frequency;
    }

    [DllImport(SdlNative.LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_InitSubSystem(uint flags);

    /// <summary>SDL_OpenAudioDeviceStream: opens a device (paused) with a stream that converts <paramref name="spec"/> to whatever the device plays; null on failure.</summary>
    [DllImport(SdlNative.LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr SDL_OpenAudioDeviceStream(uint device, ref AudioSpec spec, IntPtr callback, IntPtr userdata);

    [DllImport(SdlNative.LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_ResumeAudioStreamDevice(IntPtr stream);

    [DllImport(SdlNative.LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_PutAudioStreamData(IntPtr stream, IntPtr data, int length);

    [DllImport(SdlNative.LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_ClearAudioStream(IntPtr stream);

    /// <summary>SDL_GetAudioStreamQueued: the bytes put in and not yet taken by the device (-1 on failure).</summary>
    [DllImport(SdlNative.LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SDL_GetAudioStreamQueued(IntPtr stream);

    /// <summary>SDL_DestroyAudioStream: also closes the device SDL_OpenAudioDeviceStream opened.</summary>
    [DllImport(SdlNative.LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SDL_DestroyAudioStream(IntPtr stream);

    /// <summary>Opens the default playback device for 44100 Hz stereo 16-bit (SDL converts to the device's own format) and starts it; null when there is none.</summary>
    internal static IntPtr OpenStream(out string error)
    {
        error = "";
        if (!SDL_InitSubSystem(InitAudio))
        {
            error = Error();
            return IntPtr.Zero;
        }
        var spec = new AudioSpec { Format = FormatS16, Channels = 2, Frequency = SdlPcmOutput.DeviceRate };
        var stream = SDL_OpenAudioDeviceStream(DefaultPlayback, ref spec, IntPtr.Zero, IntPtr.Zero);
        if (stream == IntPtr.Zero)
        {
            error = Error();
            return IntPtr.Zero;
        }
        _ = SDL_ResumeAudioStreamDevice(stream);
        return stream;
    }

    /// <summary>Queues interleaved 16-bit samples on a stream; false when SDL refused them.</summary>
    internal static bool Put(IntPtr stream, short[] samples)
    {
        var handle = GCHandle.Alloc(samples, GCHandleType.Pinned);
        try
        {
            return SDL_PutAudioStreamData(stream, handle.AddrOfPinnedObject(), samples.Length * sizeof(short));
        }
        finally
        {
            handle.Free();
        }
    }

    /// <summary>The bytes queued on a stream that the device has not taken yet.</summary>
    internal static uint Queued(IntPtr stream) => (uint)Math.Max(0, SDL_GetAudioStreamQueued(stream));

    [DllImport("winmm.dll")]
    internal static extern uint midiOutOpen(out IntPtr handle, uint device, IntPtr callback, IntPtr instance, uint flags);

    [DllImport("winmm.dll")]
    internal static extern uint midiOutShortMsg(IntPtr handle, uint message);

    [DllImport("winmm.dll")]
    internal static extern uint midiOutReset(IntPtr handle);

    [DllImport("winmm.dll")]
    internal static extern uint midiOutClose(IntPtr handle);

    [DllImport("winmm.dll")]
    internal static extern uint midiOutGetNumDevs();

    /// <summary>MIDIOUTCAPSW: what Windows says about a MIDI output (only the name is read, for the log).</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct MidiOutCaps
    {
        public ushort Manufacturer;
        public ushort Product;
        public uint DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;
        public ushort Technology;
        public ushort Voices;
        public ushort Notes;
        public ushort ChannelMask;
        public uint Support;
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    internal static extern uint midiOutGetDevCapsW(UIntPtr device, out MidiOutCaps caps, uint size);

    internal static string Error() => SdlNative.Error();
}

/// <summary>The digital player on an SDL audio device: the clip is converted to 16-bit stereo at the device rate and queued; one clip sounds at a time.</summary>
// orig: the AIL digital driver (SOUND.CFG names sbpdig.adv): one voice, volume 0..127, balance 0..127 (ISoundDevice.SetDigitalVolume / SetDigitalPan, AIL ids 0x81 and 0x83)
// DIVERGENCE: the clip is resampled by linear interpolation to 44100 Hz; the original's Sound Blaster plays the 8000 Hz samples at their own rate
internal sealed class SdlPcmOutput : IPcmOutput
{
    internal const int DeviceRate = 44100;

    private readonly IntPtr _stream;

    private SdlPcmOutput(IntPtr stream) => _stream = stream;

    /// <summary>Opens the default audio device; null when SDL has none (the reason is in <paramref name="error"/>).</summary>
    public static SdlPcmOutput? Open(out string error)
    {
        var stream = SdlSoundNative.OpenStream(out error);
        return stream == IntPtr.Zero ? null : new SdlPcmOutput(stream);
    }

    /// <summary>Whether queued samples are still waiting for the device.</summary>
    public bool Playing => Queued > 0;

    /// <summary>The bytes the device has not taken yet.</summary>
    public uint Queued => SdlSoundNative.Queued(_stream);

    public void Play(PcmClip clip, int volume, int pan)
    {
        var samples = Convert(clip, volume, pan);
        _ = SdlSoundNative.SDL_ClearAudioStream(_stream);
        if (samples.Length > 0)
        {
            _ = SdlSoundNative.Put(_stream, samples);
        }
    }

    public void Stop() => SdlSoundNative.SDL_ClearAudioStream(_stream);

    public void Dispose() => SdlSoundNative.SDL_DestroyAudioStream(_stream);

    /// <summary>The clip as interleaved 16-bit stereo at the device rate, with the volume and the balance applied.</summary>
    internal static short[] Convert(PcmClip clip, int volume, int pan)
    {
        if (clip.Rate <= 0 || clip.Pcm.Length == 0)
        {
            return [];
        }
        var frames = (int)((long)clip.Pcm.Length * DeviceRate / clip.Rate);
        var gain = Math.Clamp(volume, 0, 127) / 127.0;
        pan = Math.Clamp(pan, 0, 127);
        var left = gain * (pan <= 64 ? 1.0 : (127 - pan) / 63.0);
        var right = gain * (pan >= 64 ? 1.0 : pan / 64.0);
        var output = new short[frames * 2];
        for (var frame = 0; frame < frames; frame++)
        {
            var position = (double)frame * clip.Rate / DeviceRate;
            var index = (int)position;
            var fraction = position - index;
            var a = clip.Pcm[index] - 128;
            var b = clip.Pcm[Math.Min(index + 1, clip.Pcm.Length - 1)] - 128;
            var value = (a + (b - a) * fraction) * 256.0;
            output[frame * 2] = (short)Math.Clamp(value * left, short.MinValue, short.MaxValue);
            output[frame * 2 + 1] = (short)Math.Clamp(value * right, short.MinValue, short.MaxValue);
        }
        return output;
    }
}

/// <summary>A pcm output that plays nothing but keeps time (a host without an audio device).</summary>
internal sealed class SilentPcmOutput : IPcmOutput
{
    private long _endsAt;

    public bool Playing => Stopwatch.GetTimestamp() < _endsAt;

    public void Play(PcmClip clip, int volume, int pan) => _endsAt = Stopwatch.GetTimestamp() + clip.Milliseconds * Stopwatch.Frequency / 1000;

    public void Stop() => _endsAt = 0;

    public void Dispose()
    {
    }
}

/// <summary>The Windows MIDI mapper's default synthesizer (Microsoft GS Wavetable Synth, or whatever the user chose for MIDI).</summary>
// orig: the music driver of SOUND.CFG (mt32mpu.adv, an MT-32 on an MPU-401)
// C: a device the player chooses: a General MIDI synthesizer plays the game's General MIDI sequences (GSEQ), as the installed SOUND.CFG has the original do through its MT-32 driver
// (sequence type 4); the MT-32's own sequences (LSEQ) play on Mt32Driver, the FM port uses STDPATCH.AD
internal sealed class WinMidiPort : IMidiPort, IDisposable
{
    private const uint MidiMapper = 0xFFFFFFFF;

    private readonly object _lock = new();
    private IntPtr _handle;

    private bool _errorLogged;

    private WinMidiPort(IntPtr handle) => _handle = handle;

    /// <summary>Opens the mapper's device; null when there is none (or this is not Windows). A refused open goes to the log (the console) with Windows' error code.</summary>
    public static WinMidiPort? Open()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }
        try
        {
            var result = SdlSoundNative.midiOutOpen(out var handle, MidiMapper, IntPtr.Zero, IntPtr.Zero, 0);
            if (result != 0)
            {
                Console.Error.WriteLine($"Music: Windows refused the MIDI synthesizer (midiOutOpen error {result}; {Devices()})");
                return null;
            }
            return new WinMidiPort(handle);
        }
        catch (DllNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The MIDI outputs Windows lists, for the log: how many and their names.</summary>
    public static string Devices()
    {
        try
        {
            var count = SdlSoundNative.midiOutGetNumDevs();
            var names = new List<string>();
            for (uint i = 0; i < count && i < 8; i++)
            {
                if (SdlSoundNative.midiOutGetDevCapsW((UIntPtr)i, out var caps, (uint)Marshal.SizeOf<SdlSoundNative.MidiOutCaps>()) == 0)
                {
                    names.Add(caps.Name);
                }
            }
            return $"{count} MIDI output(s): {string.Join(", ", names)}";
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return "no MIDI outputs";
        }
    }

    public void Send(int status, int data1, int data2)
    {
        lock (_lock)
        {
            if (_handle != IntPtr.Zero)
            {
                var result = SdlSoundNative.midiOutShortMsg(_handle, (uint)(status & 0xFF | (data1 & 0x7F) << 8 | (data2 & 0x7F) << 16));
                // the first refused message goes to the log (the console): the music is then silent while the game goes on
                if (result != 0 && !_errorLogged)
                {
                    _errorLogged = true;
                    Console.Error.WriteLine($"Music: Windows refused a MIDI message (midiOutShortMsg error {result}); the music may be silent");
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_handle != IntPtr.Zero)
            {
                SdlSoundNative.midiOutReset(_handle);
                SdlSoundNative.midiOutClose(_handle);
                _handle = IntPtr.Zero;
            }
        }
    }
}

/// <summary>A MIDI port that plays nothing.</summary>
internal sealed class SilentMidiPort : IMidiPort
{
    public void Send(int status, int data1, int data2)
    {
    }
}

/// <summary>The sound resources of the installed game: RESOURCE.GFF first, then CINE.GFF (the order of the original's archive chain for the chunks that are in both).</summary>
internal sealed class GffSoundResources(params GffArchive[] archives) : ISoundResources
{
    /// <summary>Opens the archives of a game folder (those that exist).</summary>
    public static GffSoundResources Open(string folder)
    {
        var archives = new List<GffArchive>();
        foreach (var name in new[] { "RESOURCE.GFF", "CINE.GFF" })
        {
            if (GameFiles.TryOpen(folder, name) is { } archive)
            {
                archives.Add(archive);
            }
        }
        return new GffSoundResources([.. archives]);
    }

    public byte[]? Read(string type, int id)
    {
        var tag = GffTag.Parse(type);
        foreach (var archive in archives)
        {
            if (archive.ReadChunk(tag, id) is { } bytes)
            {
                return bytes;
            }
        }
        return null;
    }
}
