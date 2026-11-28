using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// The texts, tables and words of the executable's data segment that the character sheet reads, at the offsets they have in the executable (read from the
/// player's DSUN.EXE when the tests were written), with the real strings.
/// </summary>
internal static class SheetExecutable
{
    private const int DataSegment = 297312;

    /// <summary>The data of a sheet over a data segment that holds only these.</summary>
    public static PartsData Data() => PartsData.FromExecutable(Bytes());

    public static byte[] Bytes()
    {
        var exe = new byte[DataSegment + 0x3600];
        void Text(int offset, string text) => Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
        void Word(int offset, int value) => BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + offset), (ushort)value);
        Text(0xE11, "%C%C%C%s");
        Text(0xE2A, "%C%C%C%d%C/%C%d%C/%C%d");
        Text(0xE41, "%C%C%C%d%C/%C%d");
        Text(0xE51, "%C%C%C%d");
        Text(0xE5A, "%d/%d");
        Text(0xE60, "AC: %2d");
        Text(0xE68, "DAM: ");
        Text(0xE6E, ".5");
        Text(0xE71, "*");
        Text(0xE73, "D");
        Text(0xE75, "+");
        // the class line's formats (DS:1CEA one class, DS:1D79 two, DS:1D62 three)
        Text(0x1CEA, "%C%C%C%s");
        Text(0x1D79, "%C%C%C%s%C/%C%s");
        Text(0x1D62, "%C%C%C%s%C/%C%s%C/%C%s");
        // the texts the tables point at, in the data segment's 0xFB2.. area
        var at = 0xFB2;
        int Place(string text)
        {
            Text(at, text);
            var here = at;
            at += text.Length + 1;
            return here;
        }
        void Far(int table, int index, string text)
        {
            Word(table + index * 4, Place(text));
            Word(table + index * 4 + 2, 0x4356);
        }
        Far(0xEA6, 1, "MALE");
        Far(0xEA6, 2, "FEMALE");
        string[] races = ["HUMAN", "DWARF", "ELF", "HALF-ELF", "HALF-GIANT", "HALFLING", "MUL", "THRI-KREEN"];
        for (var i = 0; i < races.Length; i++)
        {
            Far(0xEAE, i + 1, races[i]);
        }
        string[] classes = ["CLERIC", "DRUID", "FIGHTER", "GLADIATOR", "PRESERVER", "PSIONICIST", "RANGER", "THIEF"];
        for (var i = 0; i < classes.Length; i++)
        {
            Far(0xED2, i, classes[i]);
        }
        string[] abilities = ["STR:", "DEX:", "CON:", "INT:", "WIS:", "CHR:"];
        for (var i = 0; i < abilities.Length; i++)
        {
            Far(0xEF2, i, abilities[i]);
        }
        string[] alignments = [OriginalText.Get(OriginalMessage.AlignmentLawfulGood), OriginalText.Get(OriginalMessage.AlignmentLawfulNeutral), OriginalText.Get(OriginalMessage.AlignmentLawfulEvil), OriginalText.Get(OriginalMessage.AlignmentNeutralGood), OriginalText.Get(OriginalMessage.AlignmentTrueNeutral), OriginalText.Get(OriginalMessage.AlignmentNeutralEvil), OriginalText.Get(OriginalMessage.AlignmentChaoticGood), OriginalText.Get(OriginalMessage.AlignmentChaoticNeutral)];
        for (var i = 0; i < alignments.Length; i++)
        {
            Far(0xF06, i + 1, alignments[i]);
        }
        Word(0xF62, 0x1A);
        Word(0xF64, 0x30);
        // the roster's texts and the interface notice
        Text(0x163E, (OriginalText.Get(OriginalMessage.BadScriptExit) + "\n"));
        Text(0x397, OriginalText.Get(OriginalMessage.NoCharacters));
        Text(0x3B2, OriginalText.Get(OriginalMessage.DeletePerson));
        Text(0x3C6, "YES");
        Text(0x3CA, "NO");
        Text(0x3CD, "CANCEL");
        return exe;
    }
}
