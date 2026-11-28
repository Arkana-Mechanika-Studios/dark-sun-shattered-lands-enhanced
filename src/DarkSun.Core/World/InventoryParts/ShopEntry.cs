using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Inventory;

/// <summary>The Shop script opcode's service: the character inventory opened with the shopkeeper as its secondary owner.</summary>
// orig: overlay 173 sub_74012 exe 0x6AC82 (matched C); the opcode handler is sub_15562 exe 0xA962 (ScriptMachine); tests: ShopEntryTests
public sealed class ShopEntry(GameWorld world)
{
    /// <summary>The world whose selected member shops.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>
    /// Opens the selected party member's inventory with the object a selector names as the counterpart. Nothing opens when the selector names no object.
    /// </summary>
    /// <param name="selector">a handle, or a negative external id</param>
    /// <returns>true when the inventory was opened</returns>
    // orig: sub_74012 exe 0x6AC82: r = selector_next(&cursor, selector) (sub_2A9C2 exe 0x1FDC2, ObjectStore.Next); 9999 returns; otherwise sub_7536B (the
    // selected actor 3781:0369, r) (CharacterScreens.OpenInventory) and sub_85E84 (the modal wait, TextWindow's WaitForDismiss)
    // C: the cursor is an uninitialised local of the original; a negative selector searches from whatever the stack held, here from the first handle
    // DIVERGENCE: sub_85E84 polls until the dialog flag DS:11B2 (GameWorld.TextWait) clears; the wait belongs to the host's loop, so this returns with
    // the inventory open
    public bool Open(int selector)
    {
        var cursor = 0;
        var target = World.Objects.Next(ref cursor, selector);
        if (target == ObjectStore.NoObject)
        {
            return false;
        }
        World.Screens.OpenInventory(World.Registers.SelectedActor, (short)target);
        return true;
    }
}
