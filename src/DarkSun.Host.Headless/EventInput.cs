using System.Text;
using DarkSun.Core.Scripting;
using DarkSun.Presentation;

namespace DarkSun.Host.Headless;

/// <summary>The script asked a question the event's inputs have no answer for.</summary>
internal sealed class InputExhaustedException(string kind)
    : Exception($"input exhausted: the script asked for a {kind} answer and the event gave no more");

/// <summary>An answer that cannot answer the question (a menu item the menu does not have).</summary>
internal sealed class InputInvalidException(string message) : Exception(message);

/// <summary>
/// Answers the text window's questions from an event's inputs and records the pages it shows. A menu answer is the item
/// number from 1; the yes/no question is a two-item menu too (1 Yes, 2 No) and is answered from yes_no: 1 is Yes, 0 or 2 No.
/// Dismissing text needs no input. A v1 event asks no strings (the machine's ReadText stops as unsupported there) and no numbers;
/// what is left over is reported.
/// In a v2 event (<see cref="EventInputs.Schedule"/> given) a question reserves its answer when it opens, runs the answer's
/// scheduled frames (<see cref="Frames"/>) while it is open, then delivers the answer whole.
/// </summary>
internal sealed class EventInput : ITextWindowInput
{
    private EventInputs _inputs = EventInputs.None;
    private int _menu, _yesNo, _strings, _acknowledgements;

    public List<string> Pages { get; } = [];

    /// <summary>The items of each menu the event offered, in order (route finding only: the recorder (not published) shows them when DSUN_EXPLORE_MENUS is 1; never compared).</summary>
    public List<string[]> Menus { get; } = [];

    /// <summary>The frames a v2 question runs while it is open; null when the host cannot run them.</summary>
    public FrameClock? Frames { get; set; }

    /// <summary>The game's script variables, for a string answer that names a local string variable (<see cref="EventInputs.StringSlots"/>); null when the host has none.</summary>
    public ScriptVariables? Variables { get; set; }

    /// <summary>The answers reserved so far, per kind (a question reserves its answer when it opens). The acknowledgement count is
    /// present exactly when the event supplied that input key.</summary>
    public IReadOnlyDictionary<string, int> Consumed
    {
        get
        {
            var counts = new Dictionary<string, int> { ["menu"] = _menu, ["yes_no"] = _yesNo, ["strings"] = _strings, ["numbers"] = 0 };
            if (_inputs.Acknowledgements is not null)
            {
                counts[EventRequest.AcknowledgementKind] = _acknowledgements;
            }
            return counts;
        }
    }

    /// <summary>Starts an event: its answers from the first, an empty page record.</summary>
    public void Begin(EventInputs inputs)
    {
        (_inputs, _menu, _yesNo, _strings, _acknowledgements) = (inputs, 0, 0, 0, 0);
        Pages.Clear();
        Menus.Clear();
    }

    /// <summary>The answers the event did not use, per kind.</summary>
    public IReadOnlyDictionary<string, int> Unused => new Dictionary<string, int>
    {
        ["menu"] = _inputs.Menu.Count - _menu,
        ["yes_no"] = _inputs.YesNo.Count - _yesNo,
        ["strings"] = _inputs.Strings.Count - _strings,
        ["numbers"] = _inputs.Numbers.Count,
        [EventRequest.AcknowledgementKind] = (_inputs.Acknowledgements?.Count ?? 0) - _acknowledgements,
    }.Where(p => p.Value > 0).ToDictionary();

    /// <summary>A blocking PrintText page: the text window is waiting (DS:11B2 = 1) and `TextWindow.Print` calls this only for a page
    /// that has text (a nonblocking one, an empty buffer or a DEBUG page, never waits and so consumes no acknowledgement).
    /// In a v2 event the wait reserves the event's next acknowledgement (none left: <see cref="InputExhaustedException"/>, before any
    /// frame), runs its scheduled frames at the first poll while the text dialog is open, then returns as the queued Enter dismisses it.
    /// A v1 event needs no input to dismiss text.</summary>
    // orig: PrintText sub_74D19 exe 0x6B989 (opcode handler 0xB274) -> sub_84F23 -> sub_85E84 exe 0x7DDE4, polling while DS:11B2 == 1
    public void WaitForDismiss(TextWindow window)
    {
        Page(window);
        Acknowledge();
    }

    /// <summary>A blocking notice outside the text window (the generic notice sub_5FCAE that rest and combat open): it shows its text and
    /// waits for the same explicit acknowledgement as a PrintText page.</summary>
    // orig: sub_5FCAE exe 0x5536E, dismissed through the native queue and its popup close callback
    public void Notice(string text)
    {
        Pages.Add(text);
        Acknowledge();
    }

    // reserves the event's next acknowledgement and runs its frames (v2 only; a v1 event dismisses without input)
    private void Acknowledge()
    {
        if (_inputs.Schedule is null)
        {
            return;
        }
        var answers = _inputs.Acknowledgements;
        if (answers is null || _acknowledgements >= answers.Count)
        {
            throw new InputExhaustedException("acknowledgement");
        }
        var index = _acknowledgements++;
        RunFrames(EventRequest.AcknowledgementKind, index);
    }

    public int ChooseItem(TextWindow window)
    {
        Page(window);
        if (window.IsYesNo)
        {
            if (_yesNo >= _inputs.YesNo.Count)
            {
                throw new InputExhaustedException("yes/no");
            }
            var index = _yesNo++;
            var answer = _inputs.YesNo[index] switch
            {
                1 => 1,
                0 or 2 => 2,
                var other => throw new InputInvalidException($"yes_no answer {other} is not 1 (yes) or 0/2 (no)"),
            };
            RunFrames("yes_no", index);
            return answer;
        }
        Menus.Add([.. window.Items.Select(i => Encoding.Latin1.GetString(i))]);
        if (_menu >= _inputs.Menu.Count)
        {
            throw new InputExhaustedException("menu");
        }
        var number = _menu++;
        var item = _inputs.Menu[number];
        if (item < 1 || item > window.Items.Count)
        {
            throw new InputInvalidException($"menu answer {item} is not an item of the menu (1..{window.Items.Count})");
        }
        RunFrames("menu", number);
        return item;
    }

    /// <summary>The combat popup's choice (the command menu over the world, GUARD / WAIT / END TURN): the event's next menu answer, an item number from 1.</summary>
    // orig: the native popup 0x1DB1F resolves the choice through its accelerator letters; the playthrough request carries the key's item number
    public int ChooseCombatItem(string title, int count)
    {
        if (_menu >= _inputs.Menu.Count)
        {
            throw new InputExhaustedException("menu");
        }
        var number = _menu++;
        var item = _inputs.Menu[number];
        if (item < 1 || item > count)
        {
            throw new InputInvalidException($"menu answer {item} is not an item of the menu \"{title}\" (1..{count})");
        }
        RunFrames("menu", number);
        return item;
    }

    /// <summary>The ReadText dialog's line, delivered whole after the answer's frames (v2 only).</summary>
    public byte[] ReadLine(TextWindow window)
    {
        if (_inputs.Schedule is null)
        {
            throw new ScriptUnsupportedException("This host cannot ask the player to type a line.");
        }
        if (_strings >= _inputs.Strings.Count)
        {
            throw new InputExhaustedException("string");
        }
        var index = _strings++;
        RunFrames("strings", index);
        if (_inputs.StringSlots is { } slots && slots[index] >= 0)
        {
            // the answer the game itself holds (the manual's word the challenge copied into the variable), read now from the player's copy
            var variables = Variables ?? throw new ScriptUnsupportedException("This host cannot read the game's variables for a string answer.");
            var text = variables.LocalStrings.AsSpan(slots[index] * ScriptVariables.StringSize, ScriptVariables.StringSize);
            var end = text.IndexOf((byte)0);
            return text[..(end < 0 ? text.Length : end)].ToArray();
        }
        return Encoding.Latin1.GetBytes(_inputs.Strings[index]);
    }

    /// <summary>Runs the frames the reserved answer schedules, while its question is open. A scripted frame may open further questions,
    /// which reserve the answers after this one's.</summary>
    private void RunFrames(string kind, int index)
    {
        if (_inputs.Schedule is not { } schedule)
        {
            return;
        }
        var ticks = schedule.Of(kind)[index];
        if (ticks.Length == 0)
        {
            return;
        }
        var clock = Frames ?? throw new ScriptUnsupportedException(
            "Frames need the world's resources: the request must name SEGOBJEX.GFF and RESOURCE.GFF in archives.");
        clock.Schedule(ticks.Length);
        foreach (var t in ticks)
        {
            clock.Run(kind, index, t);
        }
    }

    private void Page(TextWindow window)
    {
        if (window.Shown.Length > 0)
        {
            Pages.Add(Encoding.Latin1.GetString(window.Shown));
        }
    }
}
