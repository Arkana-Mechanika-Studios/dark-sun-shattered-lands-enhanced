namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The hover tables of the statistics screen: for each of the three equipment lines the screen draws, the item it shows (read by the item click handler) and
/// the text id it shows. Both are reset whenever the screen is drawn again, then filled by the lines that follow.
/// </summary>
// orig: overlay 199: sub_91F93 exe 0x8AD53 (matched C); the arrays are D_9CEC (the items, held by CharacterScreens.StatisticsItems) and D_9CE6 (the texts);
// tests: StatisticsHoverTests
public sealed class StatisticsHover(GameWorld world)
{
    /// <summary>The equipment lines the screen has (the controls 0x2BCF to 0x2BD1).</summary>
    public const int Lines = 3;

    /// <summary>The entry of a line that shows nothing.</summary>
    public const int Empty = -1;

    /// <summary>The world whose character screens hold the item table.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The name each line shows when the pointer is on it (a record of the name pool, the item's name word; -1 for none).</summary>
    // orig: D_9CE6, three words, written by the line drawer (StatisticsLines) and read by the hover of sub_91B15 (CharacterScreens.StatisticsItem)
    public int[] Texts { get; } = [Empty, Empty, Empty];

    /// <summary>The item each line shows (-1 for none); the table the item click handler reads.</summary>
    // orig: D_9CEC, three words; held by CharacterScreens
    public int[] Items => World.Screens.StatisticsItems;

    /// <summary>Clears every line: no item and no text.</summary>
    // orig: sub_91F93 exe 0x8AD53 (matched C, no arguments): for i in 0 to 2, D_9CEC[i] and D_9CE6[i] are set to -1 (the text first, then the item); the original
    // does it on every redraw of the screen, from sub_910B0 and sub_91C14 (near call), where CharacterScreens.OpenStatistics clears the items only once, at open
    public void Reset()
    {
        for (var line = 0; line < Lines; line++)
        {
            Items[line] = Empty;
            Texts[line] = Empty;
        }
    }
}
