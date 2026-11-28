using DarkSun.Core.Frontend;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

/// <summary>The two pictures the character inventory window draws for the selected member: the frame of the portrait and the portrait itself.</summary>
// orig: overlay 175 sub_7669A exe 0x6D4DA and sub_766EF exe 0x6D52F (matched C); tests: PartyPortraitsTests
public sealed class PartyPortraits(GameWorld world, PieceBitmaps pieces)
{
    /// <summary>The picture drawn behind the portrait.</summary>
    public const int FramePicture = 3;

    /// <summary>The picture index the portrait is added to (the combat record's picture word is relative to it).</summary>
    public const int PortraitBase = 0x12;

    private const int FrameOffset = 0x12;
    private const int PortraitX = 0x3F;
    private const int PortraitY = 0x4E;
    private const int PictureAt = 24;

    private readonly PieceBitmaps _pieces = pieces ?? throw new ArgumentNullException(nameof(pieces));

    /// <summary>The world whose selected member is shown.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The inventory window (3B6A:003C), set by the screen's opener.</summary>
    public GuiControls? Window { get; set; }

    private GuiControls RequiredWindow => Window ?? throw new InvalidOperationException("The inventory window is not open (3B6A:003C is null).");

    /// <summary>Draws picture 3 at the window's panel corner and 0x12 further right and down.</summary>
    // orig: sub_7669A exe 0x6D4DA (matched): sub_7869C(6) for the left and sub_7869C(5) for the top, then sub_7BC93(3, left + 0x12, top + 0x12, 0)
    // UNCERTAIN: the verdict calls picture 3 the member's portrait; it is drawn the same way as the container markers (pictures 4..7), so it is taken
    // to be the frame the portrait of sub_766EF sits in
    // C: the sums are 16-bit ints
    public void DrawFrame()
    {
        var (left, top) = CellRectangles.PanelCorner(RequiredWindow);
        _pieces.Draw(FramePicture, (short)(left + FrameOffset), (short)(top + FrameOffset), 0);
    }

    /// <summary>
    /// Draws the selected member's portrait centred at (0x3F, 0x4E) from the panel corner, when the member has a character (the character record's word
    /// +16 is not zero). The picture is the combat record's word +24 plus 0x12.
    /// </summary>
    // orig: sub_766EF exe 0x6D52F (matched): the character record of 3931:025B (DS:1661 + 0x47 * member) word +16; sub_7869C(6) and sub_7869C(5); sub_7BDAA
    // (the combat record DS:1665 + 0x3A * member word +24, plus 0x12; left + 0x3F; top + 0x4E; 0)
    // C: the matched sub_766EF draws the combat record's word +24 plus 0x12, as here
    // C: the sums are 16-bit ints
    public void DrawPortrait()
    {
        var actor = World.Inventory.State.SelectedActor;
        var records = World.CombatRecords;
        if (CombatRecords.Word(records.Character(actor), CombatRecords.CharacterExternalId) == 0)
        {
            return;
        }
        var (left, top) = CellRectangles.PanelCorner(RequiredWindow);
        _pieces.DrawCentred((short)(CombatRecords.Word(records.Combatant(actor), PictureAt) + PortraitBase), (short)(left + PortraitX), (short)(top + PortraitY), 0);
    }
}
