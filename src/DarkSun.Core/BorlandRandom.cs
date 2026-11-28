namespace DarkSun.Core;

/// <summary>
/// The C library's random numbers (Borland C++ 3.1): a 32-bit seed advanced as seed * 0x015A4E35 + 1, each number the
/// new seed's high word with its top bit cleared (0..32767). The seed starts at 1; the game reseeds it once at start
/// with the low word of time(NULL).
/// </summary>
// orig: rand far 0000:0822 (exe 0x5C22), srand far 0000:0811 (exe 0x5C11), seed DS:4122 (initially 1); the startup
// call srand((unsigned)time(NULL)) at exe 0x61127 (time far 0000:0978); tests: BorlandRandomTests
public sealed class BorlandRandom
{
    /// <summary>The exclusive upper bound of <see cref="Next"/>: rand() returns 0..0x7FFF, so rand() * n / Range scales it to 0..n-1.</summary>
    public const int Range = 0x8000;

    private uint _seed = 1;

    /// <summary>The whole 32-bit seed, which a replay of a captured state sets.</summary>
    public uint State { get => _seed; set => _seed = value; }

    /// <summary>srand: the seed becomes the value, its high word 0.</summary>
    public void Seed(ushort value) => _seed = value;

    /// <summary>rand.</summary>
    public int Next()
    {
        _seed = unchecked(_seed * 0x015A4E35u + 1u);
        return (int)((_seed >> 16) & 0x7FFF);
    }
}
