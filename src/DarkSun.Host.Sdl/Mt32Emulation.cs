using Mt32emu;

namespace DarkSun.Host.Sdl;

/// <summary>An emulated Roland MT-32 (or CM-32L): Munt's mt32emu, a separate LGPL library loaded beside the program (libmt32emu), with the player's own ROMs.</summary>
// DIVERGENCE: not in the original (it drove a real module through an MPU-401); the module is emulated with the ROMs the player supplies
internal sealed class Mt32Emulation : IMt32Synth
{
    private readonly Mt32Context _context;

    private Mt32Emulation(Mt32Context context, string description) => (_context, Description) = (context, description);

    /// <summary>The ROMs in use as mt32emu identified them, and the library's version.</summary>
    public string Description { get; }

    /// <summary>Opens the module with the ROM pair of <paramref name="roms"/>, rendering at <paramref name="sampleRate"/>; null (and the reason) when the library or the ROMs fail.</summary>
    public static Mt32Emulation? TryOpen(Mt32RomFiles roms, int sampleRate, out string message)
    {
        Mt32Context? context = null;
        try
        {
            context = new Mt32Context(new QuietReports());
            context.AddRom(roms.Control);
            context.AddRom(roms.Pcm);
            context.SetSampleRate(sampleRate);
            context.OpenSynth();
            var info = context.GetRomInfo();
            message = $"{info.ControlRomDescription} / {info.PcmRomDescription} ({Path.GetDirectoryName(roms.Control)})";
            return new Mt32Emulation(context, message);
        }
        catch (Exception x) when (x is Mt32EmuException or IOException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            context?.Dispose();
            message = "the MT-32 emulation could not start: " + x.Message;
            return null;
        }
    }

    public void PlayShort(uint message) => _context.PlayMessage(message);

    public void PlaySystemExclusive(ReadOnlySpan<byte> message) => _context.PlaySysex(message);

    public void Render(Span<short> interleavedStereo) => _context.Render(interleavedStereo);

    public void Dispose() => _context.Dispose();

    // the module's own reports (its display, MIDI errors) are not shown
    private sealed class QuietReports : IMt32ReportHandler
    {
        public void PrintDebug(string? message)
        {
        }

        public void OnErrorControlROM()
        {
        }

        public void OnErrorPCMROM()
        {
        }

        public void ShowLCDMessage(string? message)
        {
        }

        public void OnMIDIMessagePlayed()
        {
        }

        public bool OnMIDIQueueOverflow() => false;

        public void OnMIDISystemRealtime(byte data)
        {
        }

        public void OnDeviceReset()
        {
        }

        public void OnDeviceReconfig()
        {
        }

        public void OnNewReverbMode(byte mode)
        {
        }

        public void OnNewReverbTime(byte time)
        {
        }

        public void OnNewReverbLevel(byte level)
        {
        }

        public void OnPolyStateChanged(byte partNumber)
        {
        }

        public void OnProgramChanged(byte partNumber, string? soundGroupName, string? patchName)
        {
        }
    }
}
