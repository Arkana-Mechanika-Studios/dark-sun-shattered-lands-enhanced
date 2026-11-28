namespace DarkSun.Core.Frontend;

// The walks over a menu and the submenus below it: freeing the tree, finding an entry by its command, finding a menu by its id.
public sealed partial class GuiMenu
{
    /// <summary>
    /// Whether the menu's storage has been freed by its parent's <see cref="FreeSubmenus"/>: the model of the far-heap block the original releases (the
    /// pointer to it stays in the parent's entry).
    /// </summary>
    // DIVERGENCE: the .NET runtime owns the memory (replaced.csv sub_3FB3C); the flag only records that the original would have freed the block
    public bool IsFreed { get; private set; }

    /// <summary>
    /// Frees the submenus below this menu, deepest first: for every entry that has a submenu link, the submenu's own submenus are freed and then the
    /// submenu itself. The menu itself is not freed (its owner does that).
    /// </summary>
    /// <returns>0, or -1 when freeing a submenu's own tree answered -1 (which no path of the routine produces)</returns>
    // orig: sub_37F0D exe 0x2D30D asm; tests: GuiMenuTreeTests
    // C: the entries are visited by index while the unsigned count is above the index; the entry is read through menu_get_item (sub_374EA, mode 1) without a
    // null check. The test is on the dword at +0x12 and the freed pointer is the dword at +0x16.
    // DORMANT: the -1 answer of the recursive call is passed up, but the routine returns 0 on every other path, so it never happens.
    // DIVERGENCE: an entry with a submenu link but no submenu (a null pointer in the original, which the recursion would dereference) is skipped.
    public int FreeSubmenus()
    {
        for (var index = 0; (ushort)_items.Count > index; index++)
        {
            var item = _items[index];
            if (item.SubmenuLink != 0 && item.Submenu is { } submenu)
            {
                if (submenu.FreeSubmenus() == -1)
                {
                    return -1;
                }
                submenu.IsFreed = true;
            }
        }
        return 0;
    }

    /// <summary>Finds the first entry whose command is the given one.</summary>
    /// <param name="commandId">the command, compared as a word with the word at +0x1A</param>
    /// <param name="index">the entry's index, or -1 when there is none</param>
    /// <returns>the entry, or null</returns>
    // orig: sub_37B4F exe 0x2CF4F asm; tests: GuiMenuTreeTests
    // C: the entries are visited by index while the unsigned count is above the index; the original stores 0xFFFF through the caller's pointer and returns a null far pointer when
    // nothing matches. Only this menu's entries are searched, not its submenus.
    public GuiMenuItem? FindItemByCommand(ushort commandId, out int index)
    {
        for (var entry = 0; (ushort)_items.Count > entry; entry++)
        {
            if (_items[entry].CommandId == commandId)
            {
                index = entry;
                return _items[entry];
            }
        }
        index = -1;
        return null;
    }

    /// <summary>
    /// Finds the menu with an id in this menu or in the submenus below it. This menu is taken when its id equals the given one; otherwise the entries that
    /// have a submenu link are searched in order and the search stops at the first menu found.
    /// </summary>
    /// <param name="id">the id, a word compared with the menu's dword at +8</param>
    /// <param name="found">the menu found; the routine only ever stores into it, so the caller starts it null</param>
    /// <returns>0, or -1 when searching a submenu answered nonzero (which no path of the routine produces)</returns>
    // orig: sub_37ACB exe 0x2CECB asm; tests: GuiMenuTreeTests
    // C: the id is zero-extended to 32 bits for the comparison. After each recursive call that answers 0, a stored result ends the search; entries without a
    // submenu link are skipped without that check.
    // DORMANT: the -1 answer; the routine returns 0 on every other path.
    // DIVERGENCE: an entry with a submenu link but no submenu (a null pointer in the original) is skipped.
    public int FindById(ushort id, ref GuiMenu? found)
    {
        if (id == Id)
        {
            found = this;
            return 0;
        }
        for (var index = 0; (ushort)_items.Count > index; index++)
        {
            var item = _items[index];
            if (item.SubmenuLink == 0 || item.Submenu is not { } submenu)
            {
                continue;
            }
            if (submenu.FindById(id, ref found) != 0)
            {
                return -1;
            }
            if (found is not null)
            {
                return 0;
            }
        }
        return 0;
    }
}
