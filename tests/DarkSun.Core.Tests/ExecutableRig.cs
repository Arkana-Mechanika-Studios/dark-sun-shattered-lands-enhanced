using System.Text;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>A data segment of the executable with the texts a test names at their offsets, for the routines that read the game's own strings.</summary>
internal static class ExecutableRig
{
    /// <summary>The file offset of the data segment (the segment DS:0).</summary>
    public const int DataSegment = 297312;

    /// <summary>Interface data whose data segment holds the texts at the offsets; the format of the description line is always there.</summary>
    public static PartsData Data(params (int Offset, string Text)[] texts)
    {
        var exe = new byte[DataSegment + 0x3600];
        void Put(int offset, string text) => Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
        Put(0x1CEA, "%C%C%C%s");
        foreach (var (offset, text) in texts)
        {
            Put(offset, text);
        }
        return PartsData.FromExecutable(exe);
    }
}
