using DarkSun.Core.Frontend;

namespace DarkSun.Core.World;

/// <summary>
/// The input control mode: which cursor resource the game shows and the words that record the mode. Request 15 sets mode 1.
/// Choosing the cursor also reaches the host (the cursor resource, the override and the overlay buffer).
/// </summary>
// orig: input_set_control_mode sub_29C89 exe 0x1F089 (typed assembly) and sub_28197 exe 0x1D597 matched; none of these words has a
// save block
public sealed class InputControl(IRequestHost host)
{
    private const int Cursor1773 = 0x1773;
    private const int Cursor1777 = 0x1777;
    private const int Cursor177A = 0x177A;
    private const int CursorSourceLimit = 4;

    /// <summary>The mode the update pass is told: Request 15 and the mode 3 fallback store 1 here and in <see cref="ControlMode"/>.</summary>
    // orig: word DS:11B8 (the animation completion loop passes DS:11B8 == 1 to its update pass)
    // orig: 1 in the executable's initial data
    public short UpdateMode { get; set; } = 1;

    /// <summary>The mode last set; always stored together with <see cref="UpdateMode"/>.</summary>
    // orig: word DS:4C25
    public short ControlMode { get; set; }

    /// <summary>A cursor selection source word; below 4 mode 1 shows the first cursor.</summary>
    // orig: word DS:4979 (not written here)
    public short CursorSource { get; set; }

    /// <summary>The cursor resource last selected; an unchanged one is not selected again.</summary>
    // orig: word DS:497E
    public short CursorResource { get; set; }

    /// <summary>Set by mode 5, after the overlay buffer is freed.</summary>
    // orig: word DS:942D
    public bool OverlayReleased { get; set; }

    /// <summary>Saves the current input mode in <see cref="ControlMode"/>, makes <paramref name="mode"/> the current one unless the current one is 0, and applies the cursor.</summary>
    // orig: sub_2814C exe 0x1D54C (matched): DS:4C25 = DS:11B8, DS:11B8 = mode unless it is 0, the cursor applied
    public void SaveMode(short mode)
    {
        ControlMode = UpdateMode;
        if (UpdateMode != 0)
        {
            UpdateMode = mode;
        }
        Apply(mode);
    }

    /// <summary>Puts the mode saved in <see cref="ControlMode"/> back as the current one and applies it, when the two differ.</summary>
    // orig: sub_2816C exe 0x1D56C (matched): if DS:4C25 != DS:11B8 then DS:11B8 = DS:4C25 and sub_29C89(DS:11B8) re-applies the cursor
    public void Resume()
    {
        if (ControlMode != UpdateMode)
        {
            UpdateMode = ControlMode;
            Apply(UpdateMode);
        }
    }

    /// <summary>Stores a mode in both mode words and applies it.</summary>
    // orig: sub_28197 exe 0x1D597 matched
    public void Set(short mode)
    {
        UpdateMode = ControlMode = mode;
        Apply(mode);
    }

    /// <summary>
    /// Chooses the cursor for a mode: 1 shows the first cursor while the source is below 4, 2 the third, 3 the override when
    /// there is one, 4 the second, 5 frees the overlay buffer and selects nothing; any other mode shows the last.
    /// </summary>
    // orig: input_set_control_mode sub_29C89 exe 0x1F089; the service flag is 1 except for the override
    public void Apply(short mode)
    {
        var service = true;
        int resource;
        switch (mode)
        {
            case 5:
                host.ReleaseOverlayBuffer();
                OverlayReleased = true;
                return;
            case 1:
                resource = CursorSource < CursorSourceLimit ? GuiCursorResource.Default : Cursor177A;
                break;
            case 2:
                resource = Cursor1777;
                break;
            case 3 when host.CursorOverrideActive():
                resource = host.CursorOverrideResource();
                service = false;
                break;
            case 3:
                resource = GuiCursorResource.Default;
                UpdateMode = ControlMode = 1;
                break;
            case 4:
                resource = Cursor1773;
                break;
            default:
                resource = Cursor177A;
                break;
        }
        if (CursorResource != resource)
        {
            CursorResource = (short)resource;
            host.SetCursor(resource, service);
        }
    }
}
