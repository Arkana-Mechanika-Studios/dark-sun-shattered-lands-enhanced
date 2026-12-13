using DarkSun.Core.Items;
using DarkSun.Core.Objects;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The contents of the item details window (window 0x3C8E): the item's picture and rows of facts, the list of party members who can use it, the switch
/// between the two and the window's decoration.
/// </summary>
// orig: overlay 200 sub_92BE9 exe 0x8BB09 (matched), sub_93298 exe 0x8C1B8 (matched), sub_93498 exe 0x8C3B8 (named symbolic assembly, read against it; the shared
// tails of the overlay are at link 12D8 = sub_93298, 161E / 1625 / 14D = the picture to draw, 1698 = the list of users, 16EA = the end after the picture,
// 16F2 = the end, 0C29 = sub_92BE9) and sub_936B6 exe 0x8C5D6 (matched); tests: ItemDetailsPanelTests
public sealed class ItemDetailsPanel(GameWorld world, IItemDetailsHost host)
{
    private const int RowHeight = 7;
    private const int Foreground = 0x81;
    private const int Background = 0x96;
    private const int TextX = 0xD;
    private const int FirstRowY = 0xC;
    private const int ClassBits = 0x13;
    private const int KindTwoHanded = 0x40;
    private const int DetailsMode = 6;
    private const int DefaultMode = 4;
    private const int BackgroundPicture = 11;
    private const int UseButton = 0x3BC9;
    private const int FrameIcon = 0x3B00;
    private const int FrameState = 3;
    private const int SmallPicture = 0x11;
    private const int TooWide = 0x55;
    private const int TooTall = 0x2B;
    private const int HeavyWeight = 0x1E;

    // the data segment: the formats and words
    private const int CountPrefix = 0x345C;
    private const int TwoHandedMaterial = 0x3460;
    private const int Plain = 0x3469;
    private const int TwoHandedOnly = 0x346D;
    private const int Enchanted = 0x3476;
    private const int Price = 0x347D;
    private const int Heavy = 0x3481;
    private const int ArmorBonus = 0x3487;
    private const int UsableBy = 0x3493;
    private const int NoOne = 0x349F;

    /// <summary>The first id of the icons of unscripted items the details window can show with a picture.</summary>
    public const int FirstPictureId = 0x754D;

    /// <summary>The last id of those.</summary>
    public const int LastPictureId = 0x7917;

    /// <summary>The icon those ids, and the scripted items with no icon of their own, show.</summary>
    public const int DefaultIcon = ScreenIds.UnknownIcon;

    /// <summary>The world whose items are shown.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The interface's table of pictures (for the window decoration).</summary>
    public PieceBitmaps? Pieces { get; set; }

    private readonly IItemDetailsHost _host = host ?? throw new ArgumentNullException(nameof(host));

    private CombatRecords Records => World.CombatRecords;

    private InventoryState State => World.Inventory.State;

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>
    /// Draws the facts of an item into the details window: its picture (centred in a framed box when small), the count before its name, its material, name,
    /// price, a "heavy" mark, its damage rows and its armour bonus. The rows start 12 pixels down and 13 across; beside a picture the price and the mark go
    /// to its right.
    /// </summary>
    /// <param name="window">the details window</param>
    /// <param name="item">the item record's pool index</param>
    /// <returns>1; 0 when the item index is 0x270F or more (nothing is drawn)</returns>
    // orig: sub_92BE9 exe 0x8BB09: the interface mode 6, the display hold, the picture sub_933D1 (a template class byte +8 with bit 0x10 or 0x20 and a picture
    // wider than 0x55 or taller than 0x2B drops it), a picture under 0x11 both ways is drawn at (+0xD + (0x10 - w) / 2, +0xC + (0x10 - h) / 2) over the
    // 'ICON' 0x3B00 frame 3 drawn at (+0xC, +0xB), else at (+0xD, +0xC); the name row (+18 not 0x270F): for a template below 0x270F the count word (+2) when
    // template flag +15 has 2 ("%d ", DS:345C), the material row when template byte +8 has no 0x40 (or has it and the template word has 0x13 and flag +15 has
    // 0x40; [TwoHandedFormat], "%Fs" or "2 handed"), the name ("%Fs%+d" with the enchantment byte +20 when it is not 0, else "%Fs") unless the template word has
    // 0x13 (sub_7B55F draws the name then); the price (+6 not 0 and not 0x270F; times the count with the flag, "%u$", not drawn for 1); "HEAVY" (template
    // word bit 1, flag +15 without 0x40, weight +4 over 30); sub_7B55F for a template word with 0x13; [ArmorBonusFormat] (template +18 plus the enchantment) for
    // flag +15 with 0x80; sub_284FD(0), the interface mode 4
    // C: the sizes are signed ints; the halves are C divisions (towards zero); the price times the count is a 16-bit multiply
    // C: the name row is drawn at x 13 whatever the count prefix drew (the original does not move it)
    // DIVERGENCE: a material class of 6 or more reads past the table of six names (zeros in the executable: a null far pointer); the text is empty here. It needs an item
    // template whose byte +8 & 0xF is 6 or more without the 0x40 bit, which a static scan of the templates would show
    public int DrawPanel(IWindowCanvas window, int item)
    {
        ArgumentNullException.ThrowIfNull(window);
        if ((ushort)item >= ObjectStore.NoObject)
        {
            return 0;
        }
        window.SetMode(DetailsMode);
        var record = Records.Item(item);
        var template = (ushort)CombatRecords.Word(record, CombatRecords.ItemType);
        var x = TextX;
        var (beside, width, y) = DrawPicture(window, item, template);
        var type = template < ObjectStore.NoObject ? Records.Template(template) : default;
        var flags = template < ObjectStore.NoObject ? CombatRecords.Word(type, CombatRecords.TypeFlags) : 0;
        var special = template < ObjectStore.NoObject ? type[CombatRecords.TypeFlags2] : 0;
        var kind = template < ObjectStore.NoObject ? type[CombatRecords.TypeClass] : 0;
        var count = CombatRecords.Word(record, CombatRecords.ItemCount);
        var counted = count != 0 && template < ObjectStore.NoObject && (special & ItemTemplateFlags.Quantity) != 0;
        var nameId = CombatRecords.Word(record, CombatRecords.ItemName);
        if (nameId != ObjectStore.NoObject)
        {
            y = DrawNameRows(window, record, nameId, (template < ObjectStore.NoObject, count, counted, flags, special, kind), x, y);
        }
        var value = CombatRecords.Word(record, 6);
        if (value != 0 && value != ObjectStore.NoObject)
        {
            if (counted)
            {
                DrawPrice(window, (short)(value * count), beside, width, x, ref y);
            }
            else if (value != 1)
            {
                DrawPrice(window, value, beside, width, x, ref y);
            }
        }
        if (template < ObjectStore.NoObject && (flags & 1) != 0 && (special & ItemTemplateFlags.TwoHanded) == 0 && CombatRecords.Word(type, CombatRecords.TypeWeight) > HeavyWeight)
        {
            window.DrawText(Data.Text(Heavy), beside ? width + 0xF : x, beside ? 0x13 : y, Foreground, Background);
            if (!beside)
            {
                y += RowHeight;
            }
        }
        if (template < ObjectStore.NoObject && (flags & ClassBits) != 0)
        {
            y += World.ItemRows.Draw(window, item, x, y, Foreground, Background, ObjectStore.NoObject) * RowHeight;
        }
        if (template < ObjectStore.NoObject && (special & ItemTemplateFlags.Armor) != 0)
        {
            window.DrawText(PrintfFormatter.Format(Data.Text(ArmorBonus), (sbyte)type[CombatRecords.TypeArmor] + (sbyte)record[CombatRecords.ItemEnchant]), x, y,
                Foreground, Background);
        }
        window.Refresh();
        window.SetMode(DefaultMode);
        return 1;
    }

    // the item's picture at the top left: a small one in a frame, a big one on its own (none for a too-big item with an oversized picture);
    // returns whether the text goes beside the picture, the width the text keeps clear of, and the y of the first text row
    private (bool Beside, int Width, int Y) DrawPicture(IWindowCanvas window, int item, int template)
    {
        var picture = _host.ItemPicture(item);
        int width = 0, height = 0;
        if (picture is not null)
        {
            width = picture.Width(0);
            height = picture.Height(0);
            if (template < ObjectStore.NoObject && (Records.Template(template)[CombatRecords.TypeClass] & 0x30) != 0 && (width > TooWide || height > TooTall))
            {
                picture = null;
            }
        }
        var y = FirstRowY;
        var beside = false;
        if (picture is not null)
        {
            beside = true;
            if (width < SmallPicture && height < SmallPicture)
            {
                _host.Icon(FrameIcon)?.Draw(window.Left + 0xC, window.Top + 0xB, FrameState);
                picture.Draw(window.Left + (0x10 - width) / 2 + 0xD, window.Top + (0x10 - height) / 2 + 0xC, 0);
                y = 0x1C;
                width = 0x12;
            }
            else
            {
                picture.Draw(window.Left + 0xD, window.Top + 0xC, 0);
                y = height + 0xC;
            }
        }
        return (beside, width, y);
    }

    // the count prefix, the material or two-handed row and the name row (with its enchantment); returns the y below them
    private int DrawNameRows(IWindowCanvas window, ReadOnlySpan<byte> record, int nameId, (bool HasTemplate, int Count, bool Counted, int Flags, int Special, int Kind) facts, int x, int y)
    {
        var (hasTemplate, count, counted, flags, special, kind) = facts;
        var nameX = x;
        if (hasTemplate)
        {
            if (counted)
            {
                var prefix = PrintfFormatter.Format(Data.Text(CountPrefix), count);
                window.DrawText(prefix, x, y, Foreground, Background);
                nameX += window.TextWidth(prefix);
            }
            var twoHanded = (flags & ClassBits) != 0 && (special & ItemTemplateFlags.TwoHanded) != 0;
            if ((kind & KindTwoHanded) == 0 || twoHanded)
            {
                var material = Data.Material(kind & 0xF) ?? string.Empty;
                var row = (kind & KindTwoHanded) != 0 ? Data.Text(TwoHandedOnly)
                    : PrintfFormatter.Format(Data.Text(twoHanded ? TwoHandedMaterial : Plain), material);
                window.DrawText(row, nameX, y, Foreground, Background);
                y += RowHeight;
            }
        }
        if (!hasTemplate || (flags & ClassBits) == 0)
        {
            var name = GameText.CString(Records.Name(nameId));
            var enchantment = (sbyte)record[CombatRecords.ItemEnchant];
            window.DrawText(enchantment != 0 ? PrintfFormatter.Format(Data.Text(Enchanted), name, enchantment) : PrintfFormatter.Format(Data.Text(Plain), name), x, y,
                Foreground, Background);
            y += RowHeight;
        }
        return y;
    }

    private void DrawPrice(IWindowCanvas window, int amount, bool beside, int width, int x, ref int y)
    {
        window.DrawText(PrintfFormatter.Format(Data.Text(Price), amount), beside ? width + 0xF : x, beside ? FirstRowY : y, Foreground, Background);
        if (!beside)
        {
            y += RowHeight;
        }
    }

    // the basic equipment filter DrawUsers asks, answered at the boundary by the generated-input differential (contracts/differential/callbacks-v1); null: BasicFilter
    internal Func<int, int, int, int>? FilterAnswer { get; set; }

    /// <summary>
    /// Lists the party members who can use an item in the details window: the use button is cleared, a header is drawn and then the name of each present
    /// member the basic equipment filter accepts, eight pixels apart; "NO ONE" when none does.
    /// </summary>
    /// <param name="window">the details window</param>
    /// <param name="item">the item record's pool index</param>
    /// <returns>how many members can use it</returns>
    // orig: sub_93298 exe 0x8C1B8: sub_3A8EA(window, 0x3BC9, 1); [UseableBy] (DS:3493) at (0xD, 0xB); for the four slots whose character record word +16
    // is not 0 and sub_7801C(item, 0, record) is not 0: the combat record's name (+40) at (0xD, y), y 8 lower for each; "NO ONE" (DS:349F) when there was none
    public int DrawUsers(IWindowCanvas window, int item)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.Controls.SetState(UseButton, 1);
        var y = 0xB;
        window.DrawText(Data.Text(UsableBy), TextX, y, Foreground, Background);
        y += 8;
        var users = 0;
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            if (CombatRecords.Word(Records.Character(member), CombatRecords.CharacterExternalId) == 0 || (FilterAnswer ?? World.Inventory.BasicFilter)(item, 0, member) == 0)
            {
                continue;
            }
            users++;
            window.DrawText(GameText.CString(Records.Combatant(member)[CombatRecords.NameOffset..]), TextX, y, Foreground, Background);
            y += 8;
        }
        if (users == 0)
        {
            window.DrawText(Data.Text(NoOne), TextX, y, Foreground, Background);
        }
        return users;
    }

    /// <summary>
    /// Draws the details window's content again: with the display toggle set, the facts and the picture of a scripted item (or the default icon); with it
    /// clear, the list of users, unless the item cannot be used by a member (a template out of range or too big to carry), which sets the toggle.
    /// </summary>
    /// <param name="window">the details window, or null for none (nothing is drawn)</param>
    /// <returns>0</returns>
    // orig: sub_93498 exe 0x8C3B8: no window: 0; DS:0846 nonzero: sub_92BE9(DS:33BC, window), the counter (the item byte +14 when the template flag +15 has 2,
    // else the count byte +2), for a nonzero special byte (+15) the counter less one picks the icon (below 0x8A: + 0x5208; below 0xAC: + 0xBB8 - 0x8A;
    // 0xF8 up: + 0xC1C - 0xF9 + 1; between: 0x2B5F), for a zero special byte the external id (+0) as a magnitude in 0x754D..0x7917 picks 0x2B5F, else
    // none; the 'ICON' is drawn at (+0x4C, +0xC) of the window and freed; DS:0846 zero: a template at 0x270F or more or a class byte +8 with 0x10 or 0x20 sets
    // DS:0846 = 1, else sub_93298(DS:33BC, window); sub_29D26(4); 0
    // C: the counter is an unsigned byte; the id's magnitude is negated from a signed word, so -32768 stays below the range
    // DIVERGENCE: the original draws the icon at the origin of the details window pointer DS:40DF; the window given is that window
    public int Redraw(IWindowCanvas? window)
    {
        if (window is null)
        {
            return 0;
        }
        var item = State.DetailsItem;
        if (State.DetailsToggle != 0)
        {
            DrawPanel(window, item);
            var record = Records.Item(item);
            var template = (ushort)CombatRecords.Word(record, CombatRecords.ItemType);
            var counter = template < ObjectStore.NoObject && (Records.Template(template)[CombatRecords.TypeFlags2] & ItemTemplateFlags.Quantity) != 0
                ? record[CombatRecords.ItemCooldown]
                : record[CombatRecords.ItemCount];
            int icon;
            if (record[CombatRecords.ItemSpecial] != 0)
            {
                icon = ScriptedIcon(counter);
            }
            else
            {
                var id = CombatRecords.Word(record, CombatRecords.ItemId);
                id = id < 0 ? (short)-id : id;
                icon = id >= FirstPictureId && id <= LastPictureId ? DefaultIcon : 0;
            }
            if (icon != 0 && _host.Icon(icon) is { } bitmap)
            {
                bitmap.Draw(window.Left + 0x4C, window.Top + 0xC, 0);
            }
        }
        else
        {
            var template = (ushort)CombatRecords.Word(Records.Item(item), CombatRecords.ItemType);
            if (template >= ObjectStore.NoObject || (Records.Template(template)[CombatRecords.TypeClass] & 0x30) != 0)
            {
                State.DetailsToggle = 1;
            }
            else
            {
                DrawUsers(window, item);
            }
        }
        window.SetMode(DefaultMode);
        return 0;
    }

    // the icon of a scripted item by its counter, as the details panel picks it (the description window picks the same icons in the ranges it shares)
    private static int ScriptedIcon(int counter)
    {
        var index = (ushort)(counter - 1);
        if (index < 0x8A)
        {
            return index + 0x5208;
        }
        if (index < 0xAC)
        {
            return index + 0xBB8 - 0x8A;
        }
        return (ushort)(index + 1) < 0xF9 ? DefaultIcon : index + 0xC1C - 0xF9 + 1;
    }

    /// <summary>The window callback that draws table picture 11 at the window's origin.</summary>
    /// <returns>0</returns>
    // orig: sub_936B6 exe 0x8C5D6 (matched): sub_7BC93(11, window +150, window +152, 0)
    public int DrawBackground(IWindowCanvas window)
    {
        ArgumentNullException.ThrowIfNull(window);
        (Pieces ?? throw new InvalidOperationException("The table of pictures is not set.")).Draw(BackgroundPicture, window.Left, window.Top, 0);
        return 0;
    }
}
