using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

/// <summary>The status line under a party member's portrait: what ails the member, centred in a field of 50 pixels.</summary>
/// <param name="world">the world whose party, effects and texts the line shows</param>
// orig: overlay 176 sub_7AA7B exe 0x71D8B (matched, matching/auto/ovl_176/sub_7aa7b.c; checked against the disassembly for the data-segment offsets); the callees are sub_2D2EB
// (BoundedText.Append), sub_7AB4A (ConditionList.First), sub_295F1 (IWindowCanvas.TextWidth) and sub_29C30 (IWindowCanvas.DrawText); tests: StatusTextTests
public sealed class StatusText(GameWorld world)
{
    /// <summary>The width of the field the text is centred in.</summary>
    public const int FieldWidth = 0x32;

    private const int StatusNames = 0x11DC;
    private const int HealthyEntry = 1;
    private const int Limit = 0x50;
    private const byte StatusWithConditions = (byte)CombatStatus.Okay;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>The text a member's line shows: the name of the status (the table DS:11DC), or, for the status 1, the name of the first condition (the first entry of the table when there is none).</summary>
    /// <param name="member">the member's pool index</param>
    public string Text(int member)
    {
        var records = _world.CombatRecords;
        var status = (sbyte)records.Combatant(member)[CombatRecords.Status];
        string text;
        if (status != StatusWithConditions)
        {
            text = Data.Text(Data.Word(StatusNames + status * 4));
        }
        else
        {
            var kind = ConditionList.First(_world.Effects?.Table, Flags, (short)member);
            text = kind == 0 ? Data.Text(Data.Word(StatusNames + HealthyEntry * 4)) : _world.EffectScreen.KindEntry(kind).Name ?? string.Empty;
        }
        return BoundedText.Append(string.Empty, text, Limit);
    }

    /// <summary>Draws the line of a member in the main window, centred in the field that starts at a left edge.</summary>
    /// <param name="member">the member's pool index</param>
    /// <param name="left">the left edge of the 50-pixel field, in window coordinates</param>
    /// <param name="y">the top of the text</param>
    // orig: sub_7AA7B(member, left, y): the buffer DS:49E63F cleared to the empty text DS:1A89, then the status of the combat record's byte +28 (a signed byte, cbw) other than 1 appends the
    // text of the table DS:11DC (four bytes an entry), 1 asks sub_7AB4A for the first condition: none appends the entry 1 of the table (DS:11E0), else the name of the kind (the table
    // 3F8D:FFFA + 6 * kind); each within 80 characters (sub_2D2EB); the left is moved by (50 - width) / 2 (a C division of a signed int) and held at 1 or more; the text is drawn by sub_29C30
    // into the main window (DS:11A4) in the interface colours DS:326E and DS:3270
    // C: the status is a signed byte, so a negative one reads the table below its start; the centring is an int division
    // DIVERGENCE: a condition kind the effect screen's table has no name for is the empty text (as in CreatureLook); a world without an effect list has no condition
    public void Draw(int member, int left, int y)
    {
        var window = _world.HudText.Window ?? throw new InvalidOperationException("The main window is not set (DS:11A4 is null).");
        var text = Text(member);
        var x = left + (FieldWidth - window.TextWidth(text)) / 2;
        if (x < 1)
        {
            x = 1;
        }
        window.DrawText(text, x, y, window.TextColor, window.ShadeColor);
    }

    private EffectKindFlags Flags =>
        _world.EffectScreen.KindFlags ?? throw new InvalidOperationException("The effect kind table is not set (EffectScreen.KindFlags).");
}
