using DarkSun.Core.Text;

namespace DarkSun.Core.World.Inventory;

/// <summary>The money bar of the character inventory window: the bar's picture and the party's money written in it with thousands grouped.</summary>
// orig: overlay 175 sub_76BD2 exe 0x6DA12 (matched C); tests: MoneyBarTests
public sealed class MoneyBar(GameWorld world, IPieceBitmapResources resources)
{
    /// <summary>The BMP resource of the bar.</summary>
    public const int BarResource = 0x32C8;

    private const int BarX = 0x39;
    private const int BarY = 0xB7;
    private const int TextX = 0x3C;
    private const int TextY = 0xB9;
    private const int TextColor = 0x2F;
    private const int FourGroups = 0x185C;
    private const int ThreeGroups = 0x186F;
    private const int TwoGroups = 0x187E;
    private const int OneGroup = 0x1888;
    private const int CaptionFormat = 0x188E;
    private const int Thousand = 1000;
    private const int Million = 1_000_000;
    private const int Billion = 1_000_000_000;

    private readonly IPieceBitmapResources _resources = resources ?? throw new ArgumentNullException(nameof(resources));

    /// <summary>The world whose party money is shown.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>Draws the bar and the money in it.</summary>
    /// <param name="window">the inventory window (DS:11A4)</param>
    // orig: sub_76BD2 exe 0x6DA12: the BMP resource 0x32C8 read, drawn on the screen surface at (0x39, 0xB7) and freed; the money 3781:0357 (a signed long)
    // formatted by sub_2D532 with the format of its magnitude (above 999999999 four groups, above 999999 three, above 999 two, else one: the groups are the
    // quotients by 10^9, 10^6 and 10^3 modulo 1000, the last the remainder), written by window_format_text at (0x3C, 0xB9) in the colours 0, 0xFF, 0xFE,
    // 0x2F, 0x14 and the shade DS:3270; checked against the disassembly (the x and y are the dword 0xB9003C)
    // C: the money is a signed long: a value of 2^31 or more is negative, takes the last format and shows the remainder's sign; the divisions and
    // remainders truncate towards zero; every group is cut to a 16-bit int (it is below 1000 in absolute value)
    // DIVERGENCE: the bitmap is not freed (sub_3FB3C); a resource that cannot be read draws no bar, as the original
    public void Draw(IWindowCanvas window)
    {
        ArgumentNullException.ThrowIfNull(window);
        _resources.Read(BarResource, false)?.Draw(BarX, BarY, 0);
        window.FormatText(TextX, TextY, Data.Text(CaptionFormat), 0, 0xFF, 0xFE, TextColor, 0x14, window.ShadeColor, Text(unchecked((int)World.Inventory.State.Currency)));
    }

    /// <summary>The text of an amount of money: its groups of three digits, the first without leading zeros (padded to the width of its format), then a dollar sign.</summary>
    // orig: the four calls of sub_76BD2 to sub_2D532 (the formats at DS:185C, 186F, 187E and 1888)
    public string Text(int money)
    {
        if (money > Billion - 1)
        {
            return PrintfFormatter.Format(Data.Text(FourGroups), money / Billion % Thousand, money / Million % Thousand, money / Thousand % Thousand, money % Thousand);
        }
        if (money > Million - 1)
        {
            return PrintfFormatter.Format(Data.Text(ThreeGroups), money / Million % Thousand, money / Thousand % Thousand, money % Thousand);
        }
        if (money > Thousand - 1)
        {
            return PrintfFormatter.Format(Data.Text(TwoGroups), money / Thousand % Thousand, money % Thousand);
        }
        return PrintfFormatter.Format(Data.Text(OneGroup), money % Thousand);
    }
}
