using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Frontend;

// The alignment of the character being made: the step of the arrows and the rule that keeps it to what the chosen classes allow.
public sealed partial class CharacterCreation
{
    // the table of the alignments each class may have: 38F0:0252 + 9 * class + alignment, a byte that is 0 for a forbidden alignment
    private const int AllowedAlignments = 0x252;
    private const int CtrlKey = 4;

    // the original recurses without a limit; a step that no alignment of the classes satisfies would end in a stack overflow
    private const int DeepestRestriction = 64;

    private int _restrictionDepth;

    /// <summary>The keyboard shift flags (the BIOS keyboard service INT 16h function 2, AL); the host supplies them. The Ctrl bit lifts the class restriction.</summary>
    // the shift flags of sub_4015B (mov ah,2; int 16h), as World/Combat/CombatCommands.ShiftState
    public Func<int> ShiftState { get; set; } = () => 0;

    /// <summary>Moves the alignment one step (1..9, wrapping), then, unless Ctrl is held, on to one the classes allow.</summary>
    // orig: sub_6E424 exe 0x649D4 (step) matched: the active record's byte +26 += step as a signed byte, above 9 becomes 1, below 1 becomes 8;
    // when the shift flags (sub_4015B) have not bit 4, sub_6E467 (step) checks the classes
    public void StepAlignmentBy(int step)
    {
        var alignment = (sbyte)(Scratch[Alignment] + step);
        if (alignment > 9)
        {
            alignment = 1;
        }
        if (alignment < 1)
        {
            alignment = 8;
        }
        Scratch[Alignment] = (byte)alignment;
        if ((ShiftState() & CtrlKey) == 0)
        {
            RestrictAlignment(step);
        }
    }

    /// <summary>
    /// Keeps the alignment to the classes: with no class it is true neutral (5); with one, two or three classes (in order) each class that does not
    /// allow the current alignment steps it again, in the direction of the step. Other combinations of slots change nothing.
    /// </summary>
    // orig: sub_6E467 exe 0x64A17 (step; mechanical asm): the three class slots (record +0x21..0x23) go through sub_6D582 (ClassKind); its jump table
    // at overlay 0x18F7 sends 0 to "alignment = 5", 4 / 6 / 7 to the checks of the first / first two / all three slots and the rest to the end; a
    // check reads 38F0:0252 + 9 * class + alignment (the alignment is read again after each step, which may have changed it) and, for a zero, calls
    // sub_6E424 (step), which recurses here
    // DIVERGENCE: a recursion deeper than DeepestRestriction (the original runs out of stack) is a fatal error
    public void RestrictAlignment(int step)
    {
        if (++_restrictionDepth > DeepestRestriction)
        {
            _restrictionDepth = 0;
            throw new ScriptFatalException("No alignment satisfies the classes (the original recurses until the stack overflows).");
        }
        try
        {
            switch (Kind)
            {
                case 0:
                    Scratch[Alignment] = 5;
                    break;
                case 4:
                    StepUnlessAllowed(0, step);
                    break;
                case 6:
                    StepUnlessAllowed(0, step);
                    StepUnlessAllowed(1, step);
                    break;
                case 7:
                    StepUnlessAllowed(0, step);
                    StepUnlessAllowed(1, step);
                    StepUnlessAllowed(2, step);
                    break;
            }
        }
        finally
        {
            if (_restrictionDepth > 0)
            {
                _restrictionDepth--;
            }
        }
    }

    // a class that does not allow the current alignment moves it a step
    private void StepUnlessAllowed(int slot, int step)
    {
        var at = (sbyte)Scratch[CombatRecords.ClassIds + slot] * 9 + (sbyte)Scratch[Alignment];
        if (_tables.Byte(CreationTables.Races, AllowedAlignments + at) == 0)
        {
            StepAlignmentBy(step);
        }
    }
}
