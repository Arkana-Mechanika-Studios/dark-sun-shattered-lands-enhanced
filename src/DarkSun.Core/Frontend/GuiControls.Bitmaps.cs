namespace DarkSun.Core.Frontend;

public sealed partial class GuiControls
{
    private const string ControlBitmapTag = "BMP ";

    /// <summary>
    /// The widget initialiser: loads the control's background picture and its second picture (each only when its id is set) as "BMP " resources, stores them in the
    /// record and passes each through the recolour gate.
    /// </summary>
    /// <param name="control">the control record of this window</param>
    /// <param name="resources">the resource loader and the recolour gate</param>
    /// <param name="errors">the GUI error state a picture that did not load is reported to</param>
    /// <returns>0, or -1 when a picture did not load (the message is then "BMP" and the id) or the gate refused it</returns>
    // orig: sub_38591 exe 0x2D991 matched; tests: GuiControlBitmapsTests
    // C: the id is printed with "%u" (the formats at DS:3C30 and DS:3C37, both "BMP %u"), so as its low 16 bits although the argument is a dword. The loaded pointer is stored in
    // the record before it is tested, so a picture that failed to load leaves the pointer null and the first picture stays loaded when the second fails. The first picture's
    // failure ends the routine before the second is looked at.
    // DIVERGENCE: the call that precedes each message (sub_35944) only checks the stack and returns (replaced.csv), and the error code word DS:9DDA is not touched; only the message is.
    // DIVERGENCE: the original takes a pointer to the control's drawing sub-record; here the record is found by reference in this window (another window's record throws).
    // UNVERIFIED: no original case.
    public int InitializeBitmaps(GuiControlRecord control, IGuiResources resources, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(control);
        var index = IndexOfRecord(control);
        var result = InitializeBitmaps(control, resources, errors, out var updated);
        _controls[index] = updated;
        return result;
    }

    /// <summary>
    /// The widget initialiser on a record that is not in a window's control list (the window's own sub-record, which the window builder initialises the same way): the changed record is
    /// answered through <paramref name="updated"/> whatever the result.
    /// </summary>
    /// <param name="control">the record</param>
    /// <param name="resources">the resource loader and recolour gate</param>
    /// <param name="errors">the GUI error state a picture that did not load is reported to</param>
    /// <param name="updated">the record with the pictures that were loaded</param>
    /// <returns>0, or -1 when a picture did not load or the gate refused it</returns>
    public static int InitializeBitmaps(GuiControlRecord control, IGuiResources resources, GuiErrorState errors, out GuiControlRecord updated)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(errors);
        updated = control;
        if (control.BitmapId != 0)
        {
            var bitmap = resources.LoadBitmap(ControlBitmapTag, control.BitmapId);
            control = control with { Bitmap = bitmap };
            updated = control;
            if (bitmap is null)
            {
                errors.Message = $"BMP {(ushort)control.BitmapId}";
                return -1;
            }
            if (resources.Prepare(bitmap) != 0)
            {
                return -1;
            }
        }
        if (control.SecondBitmapId != 0)
        {
            var bitmap = resources.LoadBitmap(ControlBitmapTag, control.SecondBitmapId);
            updated = control with { SecondBitmap = bitmap };
            if (bitmap is null)
            {
                errors.Message = $"BMP {(ushort)control.SecondBitmapId}";
                return -1;
            }
            if (resources.Prepare(bitmap) != 0)
            {
                return -1;
            }
        }
        return 0;
    }
}
