using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The draw hook of the effect screen: the four members' panel, the screen's backdrop picture, the list of effects of the selected member and the member's name.
/// </summary>
/// <param name="world">the world whose party and effect screen are drawn</param>
/// <param name="panel">the four members' panel</param>
/// <param name="drawPicture">draws a BMP resource centred on a point: the resource, the centring mode, x and y (<c>CentredBitmap.Draw</c>)</param>
// orig: overlay 187 sub_86440 exe 0x7E620 (matched, matching/auto/ovl_187/sub_86440.c; checked against the disassembly); registered as the window's draw hook by the screen's opener;
// the callees are PartyPanel (the loop), sub_70E80 (CentredBitmap.Draw), sub_86C1A (EffectScreen.Draw), sub_3D896 and sub_79238 (the name); tests: ScreenDrawsTests
public sealed class EffectScreenDraw(GameWorld world, PartyPanel panel, Action<int, int, int, int> drawPicture)
{
    /// <summary>The backdrop picture of the effect screen, and its centring and place.</summary>
    public const int Picture = 0x4E6B;
    public const int Centring = 1;
    public const int PictureX = 0x140;
    public const int PictureY = 0xB;

    /// <summary>The text of a slot with no character: this draw's copy of it.</summary>
    public const int InactiveText = 0x230E;


    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly PartyPanel _panel = panel ?? throw new ArgumentNullException(nameof(panel));
    private readonly Action<int, int, int, int> _drawPicture = drawPicture ?? throw new ArgumentNullException(nameof(drawPicture));

    /// <summary>Draws the screen's panel.</summary>
    /// <param name="window">the effect screen's window</param>
    /// <returns>0</returns>
    // orig: sub_86440 (no arguments): the four members' loop; sub_70E80 (0x14E6BL, 0xB0140L): the picture 0x4E6B with the mode 1 at (0x140, 0xB); when the character record of the selected
    // member (3931:025B) has its word +16 set, sub_86C1A draws the list; the name at the combat record's +0x28 (the text DS:230E without a character) goes to the box 0xFA3 (sub_3D896) and
    // the header 0x2C36 (sub_79238)
    public int Draw(IWindowCanvas window)
    {
        ArgumentNullException.ThrowIfNull(window);
        _panel.DrawMembers(window);
        _drawPicture(Picture, Centring, PictureX, PictureY);
        var selected = _world.Inventory.State.SelectedActor;
        if (CombatRecords.Word(_world.CombatRecords.Character(selected), CombatRecords.CharacterExternalId) != 0)
        {
            _world.EffectScreen.Draw();
        }
        _panel.DrawName(window, InactiveText);
        return 0;
    }
}

/// <summary>
/// The redraw hook of the spell and psionic screen: the four members' panel, the screen's backdrop picture, the list and the group picture of the selected member, the member's name, and
/// the flush of the display.
/// </summary>
/// <param name="world">the world whose party and spell screen are drawn</param>
/// <param name="panel">the four members' panel</param>
/// <param name="drawPicture">draws a BMP resource centred on a point: the resource, the centring mode, x and y (<c>CentredBitmap.Draw</c>)</param>
// orig: overlay 198 sub_8F280 exe 0x87D60 (matched, matching/auto/ovl_198/sub_8f280.c; checked against the call order of the statistics screen's identical loop); registered through
// 4319:0052; the callees are PartyPanel (the loop), sub_70E80 (CentredBitmap.Draw), sub_90C36 (SpellScreenView.BuildList), sub_90E79 (SpellScreenView.DrawGroupPicture), sub_3D896,
// sub_79238, sub_284FD (0) and sub_284BD (1); tests: ScreenDrawsTests
public sealed class SpellScreenDraw(GameWorld world, PartyPanel panel, Action<int, int, int, int> drawPicture)
{
    /// <summary>The backdrop picture of the spell and psionic screen, and its centring and place.</summary>
    public const int Picture = 0x4E70;
    public const int Centring = 1;
    public const int PictureX = 0x140;
    public const int PictureY = 0xB;

    /// <summary>The text of a slot with no character: this draw's copy of it.</summary>
    public const int InactiveText = 0x312F;


    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly PartyPanel _panel = panel ?? throw new ArgumentNullException(nameof(panel));
    private readonly Action<int, int, int, int> _drawPicture = drawPicture ?? throw new ArgumentNullException(nameof(drawPicture));

    /// <summary>Draws the screen's panel.</summary>
    /// <param name="window">the spell and psionic screen's window</param>
    /// <returns>0</returns>
    // orig: sub_8F280 (no arguments): the four members' loop; sub_70E80 (0x14E70L, 0xB0140L): the picture 0x4E70 with the mode 1 at (0x140, 0xB); when the character record of the selected
    // member has its word +16 set, sub_90C36 builds the list and sub_90E79 draws the group picture; the name (the text at DS:312F without a character) goes to the box 0xFA3 and the header
    // 0x2C36; sub_284FD (0) and sub_284BD (1)
    // C: the character record is tested twice (the second time for the name); nothing between the two tests changes it
    // DIVERGENCE: the release sub_284BD is the host's
    public int Draw(IWindowCanvas window)
    {
        ArgumentNullException.ThrowIfNull(window);
        _panel.DrawMembers(window);
        _drawPicture(Picture, Centring, PictureX, PictureY);
        var selected = _world.Inventory.State.SelectedActor;
        if (CombatRecords.Word(_world.CombatRecords.Character(selected), CombatRecords.CharacterExternalId) != 0)
        {
            _world.SpellScreenView.BuildList();
            _world.SpellScreenView.DrawGroupPicture();
        }
        _panel.DrawName(window, InactiveText);
        window.Refresh();
        return 0;
    }
}
