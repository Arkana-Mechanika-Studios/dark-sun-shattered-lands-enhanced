namespace DarkSun.Core.Scripting;

// The opcode Menu: the player's choice among enabled items, whose target is called as a local subroutine.
public sealed partial class ScriptMachine
{
    /// <summary>
    /// Menu: a title, then items (text, target, enabled) to a 0x4A byte; the enabled items are offered, and the chosen
    /// one's target is called as a local subroutine.
    /// </summary>
    // orig: ShowMenu exe 0xB265, its body exe 0xCB5B
    // C: a disabled item's slot is reused by the next item; after 25 enabled items the list ends without reaching
    // 0x4A, and the byte read as the end marker is whatever follows.
    private void Menu()
    {
        var targets = new int[MaxMenuItems + 1];
        var count = 0;
        TracePrefix();
        _text.MenuLine(0, Memory.Text(Evaluate().Cell));
        while (Peek(0) != MenuEnd && count < MaxMenuItems)
        {
            TracePrefix();
            var text = Evaluate().Cell;   // a pointer: read when the line is set
            targets[count] = Eval();
            if ((byte)Eval() == 1)
            {
                _text.MenuLine(count + 1, Memory.Text(text));
                count++;
            }
            TracePrefix();
        }
        ReadByte();
        // BUG: the original has this fault too: a menu with no enabled item is asked forever, as no answer is one of its items. The
        // crash run reaches it only by entering GPL 69:1 and 72:1 (the endgame talk) out of their story state; the original's empty
        // menu, polled with no key, was recorded there (recorded-session stages cr16-gpl069-e1-fatal and cr16-gpl072-e1-fatal, 2026-11-22).
        // FIX(ShowMenu-no-enabled-item): a menu with no enabled item is not asked; the script goes on after it
        if (_world.Fixed && count == 0)
        {
            return;
        }
        int choice;
        do
        {
            choice = (byte)_text.MenuChoice() - 1;
        }
        while (choice < 0 || choice >= count);
        PushIp(targets[choice]);
    }
}
