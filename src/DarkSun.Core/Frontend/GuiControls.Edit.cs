namespace DarkSun.Core.Frontend;

public sealed partial class GuiControls
{
    /// <summary>Replaces a control's record by a changed copy of it, in the same place, and answers the copy.</summary>
    /// <param name="control">the control record of this window</param>
    /// <param name="change">makes the changed copy from the record</param>
    /// <returns>the new record</returns>
    // DIVERGENCE: the original edits the words of the record in place; a record here is immutable, so the routines that change one store a changed copy and read it again
    public GuiControlRecord Update(GuiControlRecord control, Func<GuiControlRecord, GuiControlRecord> change)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(change);
        var index = IndexOfRecord(control);
        var updated = change(control);
        _controls[index] = updated;
        return updated;
    }

    /// <summary>Adds a control record to the window, after those it has.</summary>
    // DIVERGENCE: the original's controls are the entries of the window record, in the order of the window template; the window builder adds each as it loads it
    public void Add(GuiControlRecord control)
    {
        ArgumentNullException.ThrowIfNull(control);
        _controls.Add(control);
    }
}
