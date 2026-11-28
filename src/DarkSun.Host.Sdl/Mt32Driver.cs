using DarkSun.Core.Audio;

namespace DarkSun.Host.Sdl;

/// <summary>A Roland MT-32 the driver plays on: it takes MIDI short messages and system exclusive messages and renders the module's sound.</summary>
internal interface IMt32Synth : IDisposable
{
    /// <summary>Plays a short message: the status byte in the low byte, the data bytes above it.</summary>
    void PlayShort(uint message);

    /// <summary>Plays a whole system exclusive message (0xF0 .. 0xF7).</summary>
    void PlaySystemExclusive(ReadOnlySpan<byte> message);

    /// <summary>Renders the next interleaved 16-bit stereo samples at the output rate the synthesizer was opened with.</summary>
    void Render(Span<short> interleavedStereo);
}

/// <summary>
/// The game's MT-32 driver over an <see cref="IMt32Synth"/>: on opening it sets the module up as the original's driver does (a reset, the part channels, the partial reserve, the
/// reverb, then the controllers, pitch bend and patch of every part), and it plays the sequences' messages, turning the XMIDI reverb controllers into the module's reverb
/// parameters. The sequences it is made for are the MT-32's own (the LSEQ chunks; <see cref="SdlSoundDevice"/> reads them for device type 3).
/// </summary>
/// <remarks>
/// Every message reaches the synthesizer at once, under a lock: the game thread (the sound rules' channel calls) and the audio thread (the sequences, the rendering) both send.
/// </remarks>
// orig: the Miles AIL driver mt32mpu.adv that SOUND.CFG names (one of the ADV chunks of RESOURCE.GFF: the MT-32 driver for an MPU-401); what it sends was recorded from
// the original's MPU-401 (the recorder (not published); oracle/contracts/mt32/): the MPU commands FF, FF, 3F (reset twice, then UART mode), then the setup below before the first
// note, then the sequences' messages. With the installed SOUND.CFG (sequence type 4) the music is the General MIDI sequences; with type 3 the LSEQ sequences, and their controllers
// 61, 62 and 63 go out as the reverb mode, time and level of the system area (10 00 01..03), each a one-byte DT1 message in the controller's place; no other controller is turned.
// DIVERGENCE: the original's driver waits between its setup messages (50 to 170 ms apart on the wire, the MPU-401's pace and the module's reset time); the emulation takes them at once.
internal sealed class Mt32Driver : IMidiPort, IDisposable
{
    /// <summary>The XMIDI controller that sets the reverb mode (0 room, 1 hall, 2 plate, 3 tap delay).</summary>
    public const int ReverbModeController = 61;

    /// <summary>The XMIDI controller that sets the reverb time (0..7).</summary>
    public const int ReverbTimeController = 62;

    /// <summary>The XMIDI controller that sets the reverb level (0..7).</summary>
    public const int ReverbLevelController = 63;

    private const int RolandId = 0x41;
    private const int DeviceId = 0x10;
    private const int Mt32Model = 0x16;
    private const int DataSet = 0x12;
    private const int ResetAddress = 0x7F0000;
    private const int ReverbModeAddress = 0x100001;
    private const int PartialReserveAddress = 0x100004;
    private const int PartChannelAddress = 0x10000D;

    // the setup the driver sends after its reset, from the recording (oracle/contracts/mt32/setup-type3.json): parts 1..8 and the rhythm part on MIDI channels 2..10, the
    // partial reserve, the reverb (room, time 3, level 2), and for the channels 2..10 volume 127, modulation 0, pan 64, expression 127, sustain off, the pitch bend at its middle and,
    // for 2..9, the module's own first patches
    private static readonly byte[] s_partChannels = [1, 2, 3, 4, 5, 6, 7, 8, 9];
    private static readonly byte[] s_partialReserve = [3, 4, 3, 4, 3, 4, 3, 4, 4];
    private static readonly byte[] s_reverb = [0, 3, 2];
    private static readonly (int Controller, int Value)[] s_channelControllers = [(7, 127), (1, 0), (10, 64), (11, 127), (64, 0)];
    private static readonly byte[] s_firstPatches = [68, 48, 95, 78, 41, 3, 110, 122];
    private const int FirstPartChannel = 1;
    private const int RhythmChannel = 9;

    private readonly object _lock = new();
    private readonly IMt32Synth _synth;

    /// <summary>Sets the module up and makes the driver.</summary>
    public Mt32Driver(IMt32Synth synth)
    {
        _synth = synth;
        foreach (var message in SetupMessages())
        {
            Play(message);
        }
    }

    /// <summary>What the driver sends when it opens, in order: system exclusive messages whole, channel messages as their two or three bytes.</summary>
    public static IReadOnlyList<byte[]> SetupMessages()
    {
        var messages = new List<byte[]>
        {
            DataSetMessage(ResetAddress, [1]),
            DataSetMessage(PartChannelAddress, s_partChannels),
            DataSetMessage(PartialReserveAddress, s_partialReserve),
            DataSetMessage(ReverbModeAddress, s_reverb),
        };
        foreach (var (controller, value) in s_channelControllers)
        {
            for (var channel = FirstPartChannel; channel <= RhythmChannel; channel++)
            {
                messages.Add([(byte)(0xB0 | channel), (byte)controller, (byte)value]);
            }
        }
        for (var channel = FirstPartChannel; channel <= RhythmChannel; channel++)
        {
            messages.Add([(byte)(0xE0 | channel), 0x00, 0x40]);
            if (channel < RhythmChannel)
            {
                messages.Add([(byte)(0xC0 | channel), s_firstPatches[channel - FirstPartChannel]]);
            }
        }
        return messages;
    }

    /// <summary>A Roland data set (DT1) message to the MT-32: the three address bytes, the data and the checksum that makes their sum a multiple of 128.</summary>
    public static byte[] DataSetMessage(int address, ReadOnlySpan<byte> data)
    {
        var message = new byte[10 + data.Length];
        message[0] = 0xF0;
        message[1] = RolandId;
        message[2] = DeviceId;
        message[3] = Mt32Model;
        message[4] = DataSet;
        message[5] = (byte)(address >> 16 & 0x7F);
        message[6] = (byte)(address >> 8 & 0x7F);
        message[7] = (byte)(address & 0x7F);
        data.CopyTo(message.AsSpan(8));
        var sum = 0;
        for (var i = 5; i < 8 + data.Length; i++)
        {
            sum += message[i];
        }
        message[^2] = (byte)(-sum & 0x7F);
        message[^1] = 0xF7;
        return message;
    }

    /// <inheritdoc />
    public void Send(int status, int firstData, int secondData)
    {
        if ((status & 0xF0) == 0xB0 && firstData is >= ReverbModeController and <= ReverbLevelController)
        {
            Play(DataSetMessage(ReverbModeAddress + firstData - ReverbModeController, [(byte)(secondData & 0x7F)]));
            return;
        }
        lock (_lock)
        {
            _synth.PlayShort((uint)(status & 0xFF | (firstData & 0x7F) << 8 | (secondData & 0x7F) << 16));
        }
    }

    /// <inheritdoc />
    public void SendSystemExclusive(ReadOnlySpan<byte> message)
    {
        lock (_lock)
        {
            _synth.PlaySystemExclusive(message);
        }
    }

    /// <summary>Renders the next stereo samples (the audio output calls it; the rate is the one the synthesizer was opened with).</summary>
    public void Render(short[] interleavedStereo)
    {
        lock (_lock)
        {
            _synth.Render(interleavedStereo);
        }
    }

    private void Play(byte[] message)
    {
        if (message[0] == 0xF0)
        {
            SendSystemExclusive(message);
            return;
        }
        Send(message[0], message[1], message.Length > 2 ? message[2] : 0);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            _synth.Dispose();
        }
    }
}
