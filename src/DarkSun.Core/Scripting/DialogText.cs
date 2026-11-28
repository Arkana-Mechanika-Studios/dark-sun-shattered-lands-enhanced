namespace DarkSun.Core.Scripting;

/// <summary>
/// The text window as scripts reach it, with the world's side of every window it opens: the page "END", a menu (and Continue and
/// yes/no, which are menus), and the string dialog suspend the world while they wait for the player; "CLOSE" and the end of the
/// string dialog resume it.
/// </summary>
// orig: sub_74975 exe 0x6B5E5, the Continue / yes-no / menu wrappers exe 0x6B785, exe 0x6B7BD, exe 0x6BB7E and PrintText exe 0x6B989 (overlay 173) call sub_84F23 (exe 0x7CE83), whose commands 2 (END), 3 and 4 call sub_27B2A; sub_859A9 closes a
// menu's wait (sub_856C0), sub_74975 and the text "CLOSE" call sub_856F5 (see GameWorld.Dialog.cs)
internal sealed class DialogText(IScriptText inner, IScriptWorld world) : IScriptText
{
    private static readonly byte[] End = "END"u8.ToArray();
    private static readonly byte[] Close = "CLOSE"u8.ToArray();

    /// <inheritdoc/>
    public void Print(ReadOnlySpan<byte> text, int mode)
    {
        if (text.SequenceEqual(End))
        {
            // orig: an "END" with nothing gathered does nothing: the scene is not suspended (its animation resources stay)
            var shows = inner.EndShowsText;
            if (shows)
            {
                world.OpenDialog(DialogKind.Text);
            }
            inner.Print(text, mode);
            if (shows)
            {
                world.CloseDialog(DialogKind.Text);
            }
        }
        else
        {
            inner.Print(text, mode);
            if (text.SequenceEqual(Close))
            {
                world.CloseDialog(DialogKind.Close);
            }
        }
    }

    /// <inheritdoc/>
    public void PrintValue(int value, int mode) => inner.PrintValue(value, mode);

    /// <inheritdoc/>
    public void NewLine() => inner.NewLine();

    /// <inheritdoc/>
    public void Continue()
    {
        world.OpenDialog(DialogKind.Menu);
        inner.Continue();
        world.CloseDialog(DialogKind.Menu);
    }

    /// <inheritdoc/>
    public int YesNo()
    {
        world.OpenDialog(DialogKind.Menu);
        var answer = inner.YesNo();
        world.CloseDialog(DialogKind.Menu);
        return answer;
    }

    /// <inheritdoc/>
    public void ShowPicture(int picture) => inner.ShowPicture(picture);

    /// <inheritdoc/>
    public void ClearPicture() => inner.ClearPicture();

    /// <inheritdoc/>
    public void MenuLine(int line, ReadOnlySpan<byte> text) => inner.MenuLine(line, text);

    /// <inheritdoc/>
    public int MenuChoice()
    {
        world.OpenDialog(DialogKind.Menu);
        var choice = inner.MenuChoice();
        world.CloseDialog(DialogKind.Menu);
        return choice;
    }

    /// <inheritdoc/>
    public byte[] ReadLine()
    {
        world.OpenDialog(DialogKind.String);
        var line = inner.ReadLine();
        world.CloseDialog(DialogKind.String);
        return line;
    }
}
