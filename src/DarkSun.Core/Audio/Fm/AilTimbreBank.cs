namespace DarkSun.Core.Audio.Fm;

/// <summary>One FM timbre of a Miles timbre file: the register values of its two operators.</summary>
/// <param name="Transpose">semitones added to a melodic note; for a percussion timbre (bank 127) the MIDI note the timbre sounds at</param>
/// <param name="Modulator">the modulator's registers 0x20, 0x40, 0x60, 0x80 and 0xE0</param>
/// <param name="Feedback">register 0xC0 (feedback and connection)</param>
/// <param name="Carrier">the carrier's registers 0x20, 0x40, 0x60, 0x80 and 0xE0</param>
public sealed record FmTimbre(int Transpose, byte[] Modulator, byte Feedback, byte[] Carrier);

/// <summary>
/// The player's FM timbre file (STDPATCH.AD): a table of 6-byte entries (patch, bank, 32-bit file offset) ended by 0xFFFF, each pointing at a 16-bit length (14) and the twelve
/// bytes of a timbre.
/// </summary>
// orig: the loader sub_42CB6 exe 0x380B6 (the C reconstruction the unpublished byte-exact C reconstruction): it reads 6-byte records {byte patch, byte bank, dword offset} until a record whose bank byte is 0xFF, compares bank and patch with
// the request, seeks to the offset, reads a word length and the rest, then sub_42E2A exe 0x3822A hands the record to the driver's timbre install (stub sub_4472C exe 0x39B2C, called with the driver handle, bank, patch and the record); the file name is the string
// "stdpatch" (byte 0x572C3 of the analysed image build/analysis/ida-image.bin) with the extension ".ad" (0x57300 there), opened by sub_40450
// UNCERTAIN: the order of the twelve timbre bytes (transpose, modulator AVEKM / KSL-TL / AD / SR / WS, feedback-connection, carrier AVEKM / KSL-TL / AD / SR / WS) is the layout the
// Miles AdLib driver family uses; it was checked against the file (every length is 14, melodic transposes are 0, percussion transposes are notes, the operator bytes are sane register
// values) and not against the original driver's code, which is not in the game folder as source.
public sealed class AilTimbreBank
{
    private readonly Dictionary<(int Bank, int Patch), FmTimbre> _timbres = [];

    /// <summary>Reads a timbre file; a record that points outside the file is skipped, and of two records of the same bank and patch the first is kept.</summary>
    // orig: the loader's search reads the records in order and stops at the first whose bank and patch match (differential sound-v1)
    public static AilTimbreBank Parse(byte[] file)
    {
        var bank = new AilTimbreBank();
        for (var at = 0; at + 6 <= file.Length; at += 6)
        {
            int patch = file[at];
            int number = file[at + 1];
            if (number == 0xFF)
            {
                break;
            }
            var offset = (int)BitConverter.ToUInt32(file, at + 2);
            if (offset < 0 || offset + 14 > file.Length || BitConverter.ToUInt16(file, offset) != 14)
            {
                continue;
            }
            var p = offset + 2;
            bank._timbres.TryAdd((number, patch), new FmTimbre(
                (sbyte)file[p],
                [file[p + 1], file[p + 2], file[p + 3], file[p + 4], file[p + 5]],
                file[p + 6],
                [file[p + 7], file[p + 8], file[p + 9], file[p + 10], file[p + 11]]));
        }
        return bank;
    }

    /// <summary>How many timbres the file holds.</summary>
    public int Count => _timbres.Count;

    /// <summary>The timbre of a bank and patch, or null.</summary>
    public FmTimbre? Find(int bank, int patch) => _timbres.GetValueOrDefault((bank, patch));
}
