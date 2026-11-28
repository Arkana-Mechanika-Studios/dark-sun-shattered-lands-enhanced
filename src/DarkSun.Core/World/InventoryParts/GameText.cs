using System.Text;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The texts the interface routines read out of records. Their formatter is <see cref="DarkSun.Core.Text.PrintfFormatter"/> (sub_2D532) and their bounded append
/// <see cref="BoundedText"/> (sub_2D2EB).
/// </summary>
public static class GameText
{
    /// <summary>A zero-terminated text out of a record's bytes.</summary>
    public static string CString(ReadOnlySpan<byte> bytes)
    {
        var end = bytes.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? bytes : bytes[..end]);
    }
}
