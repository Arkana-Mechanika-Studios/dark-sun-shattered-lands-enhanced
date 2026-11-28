namespace DarkSun.Core.World.Inventory;

/// <summary>What the inventory operations show: refusal texts and the cells' drawing. The default does nothing (the replays need no screen).</summary>
// orig: sub_772D1 exe 0x6E111 (the message), sub_76DEB / sub_76E53 / sub_76E9E (cell frames), sub_7702F (a cell's item), sub_7669A / sub_766EF
// (the portraits); the screens' drawing is part "sscreens"
public interface IInventoryPresentation
{
    /// <summary>Shows a refusal or hint in the inventory window.</summary>
    // orig: sub_772D1 exe 0x6E111 -> sub_7914D(window 0x2C06, text)
    void Message(string text);

    /// <summary>Draws a cell's frame: bitmap 0 for an occupied cell, cell + 5 for an empty worn one, 4 or 5 for the selection frames.</summary>
    // orig: sub_76DEB exe 0x6DC2B, sub_76E53 exe 0x6DC93 (bitmap 4), sub_76E9E exe 0x6DCDE (bitmap 5)
    void DrawCellFrame(int cell, int bitmap);

    /// <summary>Draws the item of an occupied cell.</summary>
    // orig: sub_7702F exe 0x6DE6F
    void DrawCellItem(int cell);

    /// <summary>Draws the portraits of the selected actor (the party strip and the selected character).</summary>
    // orig: sub_7669A exe 0x6D4DA, sub_766EF exe 0x6D52F
    void DrawPortraits(int actor);
}

/// <summary>The presentation that shows nothing.</summary>
public sealed class NullInventoryPresentation : IInventoryPresentation
{
    /// <summary>The one instance; it keeps no state.</summary>
    public static NullInventoryPresentation Instance { get; } = new();

    /// <inheritdoc />
    public void Message(string text)
    {
    }

    /// <inheritdoc />
    public void DrawCellFrame(int cell, int bitmap)
    {
    }

    /// <inheritdoc />
    public void DrawCellItem(int cell)
    {
    }

    /// <inheritdoc />
    public void DrawPortraits(int actor)
    {
    }
}
