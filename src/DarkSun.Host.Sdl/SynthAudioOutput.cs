using DarkSun.Content;
using DarkSun.Core.Audio.Fm;

namespace DarkSun.Host.Sdl;

/// <summary>Where the game's FM timbre file is.</summary>
internal static class FmTimbres
{
    /// <summary>The name the original builds from the string "stdpatch" and the extension ".ad".</summary>
    // orig: DS image strings "stdpatch" and ".ad" (sub_42E2A opens it with sub_40450)
    public const string FileName = "STDPATCH.AD";

    /// <summary>Reads the timbre file of a game folder (any letter case, as on a case-sensitive disk); null when it is missing or holds no timbre.</summary>
    public static AilTimbreBank? Open(string folder)
    {
        var path = Directory.EnumerateFiles(folder).FirstOrDefault(f => Path.GetFileName(f).Equals(FileName, StringComparison.OrdinalIgnoreCase));
        // a mod's file of that name wins (GameMods); else the folder's, found in any letter case
        var bytes = GameMods.Sources(folder, FileName) is { Count: > 0 } mods ? Content.GameFiles.ReadFile(mods[^1]) : path is null ? null : File.ReadAllBytes(path);
        if (bytes is null)
        {
            return null;
        }
        var bank = AilTimbreBank.Parse(bytes);
        return bank.Count > 0 ? bank : null;
    }
}

/// <summary>
/// An SDL audio stream on the default device that plays what a synthesizer in the program renders (the FM port, the emulated MT-32): the host's audio thread calls
/// <see cref="Pump"/>, which keeps about a tenth of a second queued.
/// </summary>
internal sealed class SynthAudioOutput : IDisposable
{
    private const int DeviceRate = SdlPcmOutput.DeviceRate;
    private const int FrameBytes = 4;
    private const int TargetFrames = DeviceRate / 10;
    private const int ChunkFrames = 441;

    private readonly IntPtr _stream;
    private readonly Action<short[]> _render;
    private readonly short[] _chunk = new short[ChunkFrames * 2];

    private SynthAudioOutput(IntPtr stream, Action<short[]> render) => (_stream, _render) = (stream, render);

    /// <summary>The device rate the synthesizers render at.</summary>
    public const int Rate = DeviceRate;

    /// <summary>Opens the default audio device for the FM port; null when SDL has none (the reason is in <paramref name="error"/>).</summary>
    public static SynthAudioOutput? Open(FmMidiPort port, out string error) => Open(chunk => port.Render(chunk, DeviceRate), out error);

    /// <summary>Opens the default audio device for a synthesizer that fills interleaved stereo chunks at <see cref="Rate"/>; null when SDL has none.</summary>
    public static SynthAudioOutput? Open(Action<short[]> render, out string error)
    {
        var stream = SdlSoundNative.OpenStream(out error);
        return stream == IntPtr.Zero ? null : new SynthAudioOutput(stream, render);
    }

    /// <summary>Renders and queues audio until the device holds about a tenth of a second.</summary>
    public void Pump()
    {
        while (SdlSoundNative.Queued(_stream) < TargetFrames * FrameBytes)
        {
            _render(_chunk);
            if (!SdlSoundNative.Put(_stream, _chunk))
            {
                return;
            }
        }
    }

    public void Dispose() => SdlSoundNative.SDL_DestroyAudioStream(_stream);
}
