using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

// The world while a dialog is open: the original's text and question windows suspend the scene when they open and resume it when they
// close, so the idle pump and the scripts it fires do not run during a question.
// sub_2816C (the mode resume at the end of a dialog) is InputControl.Resume, which carries the orig citation
public sealed partial class GameWorld
{
    /// <summary>Whether the world runs: the idle pump does nothing while it is false, and a question that is open turns it off.</summary>
    // orig: word DS:0BB6 (cleared by sub_27B2A exe 0x1CF2A, set by sub_27CC9 exe 0x1D0C9)
    public bool WorldEnabled { get; set; } = true;

    /// <summary>The scene mode (see <see cref="SceneModes"/>): none, running, suspended by a dialog or being restored.</summary>
    // orig: word DS:0BC9
    // orig: sub_28184 exe 0x1D584 (mapped by the gap audit: this reproduces it)
    public short SceneMode { get; set; }

    /// <summary>The host's palette load: run when a dialog's close resumes the scene, it writes the region's loaded palette to the registers again.</summary>
    public Action? PaletteReload { get; set; }

    /// <summary>Set while a dialog waits for the player.</summary>
    // orig: word DS:11B2 (set as every question and text opens, cleared by sub_856C0 exe 0x7D620)
    public bool TextWait { get; set; }

    /// <summary>Set when the string dialog has a line; cleared as ReadText opens it.</summary>
    // orig: word DS:11B4 (cleared by sub_74975 exe 0x6B5E5, set by the GUI callback that accepts the line)
    public bool StringReady { get; set; }

    /// <summary>
    /// Suspends the scene for a dialog: the animation resources are given up, the world is disabled, the input mode is saved and
    /// cleared. Nothing happens when the scene mode is 0 or the scene is already suspended.
    /// </summary>
    // orig: sub_27B2A exe 0x1CF2A (matched): the world effects of its sequence, in order, are sub_2E0E8 (DS:1F82 = 0), DS:0BB6 = 0,
    // sub_2814C(0), DS:0BC9 = 2
    // DIVERGENCE: its display work is not reproduced (redraw, hold counter DS:0BB8, the bitmap and cursor buffers, F_3e60 flag 2)
    public void SuspendScene()
    {
        if (SceneMode is SceneModes.None or SceneModes.Suspended)
        {
            return;
        }
        // orig: sub_27B2A calls the scene redraw sub_292E1 before it gives the animations up (a deferred object in the window gets its actor, an actor without a bitmap its slot)
        Engine.View.Redraw();
        Engine.Animations.Release(Resolver.Visible);
        WorldEnabled = false;
        // orig: sub_2814C(0) exe 0x1D54C: DS:4C25 = DS:11B8, DS:11B8 = 0 unless it was 0, the cursor for mode 0
        Engine.Input.SaveMode(0);
        SceneMode = SceneModes.Suspended;
    }

    /// <summary>
    /// Resumes a suspended scene: the animation resources are made available again, the input mode saved at the suspension returns, the
    /// world is enabled and the scene mode is 1. Nothing is restored when the scene was not suspended.
    /// </summary>
    // orig: sub_27CC9 exe 0x1D0C9 (matched): DS:0BBF = DS:0BBD = 0; for mode 2 sub_2E013 (DS:1F82 = 1); for mode 2 or 3 sub_2816C
    // (DS:11B8 = DS:4C25 and the cursor), DS:0BB6 = 1, DS:0BC9 = 1
    // DIVERGENCE: the words DS:0BBF/0BBD and the display work (the cursor and portrait resources, the redraw) are not reproduced
    public void ResumeScene()
    {
        if (SceneMode == SceneModes.Suspended)
        {
            // orig: sub_27CC9 (mode 2) calls sub_31F4D (ds_set_word_2f46_to_8, exe 0x2734D) after the cursor resources: the scroll's last direction DS:2F46 is 8, so
            // the next scroll redraw is not a continuation and draws its leading strips (which build the actors of the deferred objects they reach)
            Engine.View.ScrollStep = 8;
            // orig: sub_27CC9 (mode 2) calls sub_31ADB(region, 0) exe 0x26EDB, which loads the region's PAL with vga_write_palette_range 0x28894 (exe 0x26F8B, first 0, count 256):
            // the whole palette goes back to the loaded one on the registers, so the colour cycles' steps are undone (their counters stay). DIVERGENCE: the RMAP / GMAP reads and
            // the region's BMP chunks (sub_6BDE8, sub_2F243) are not repeated
            PaletteReload?.Invoke();
            Engine.Animations.Rebuild();
        }
        if (SceneMode is SceneModes.Suspended or SceneModes.Resuming)
        {
            // orig: sub_27CC9 (mode 2 or 3) redraws the scene with sub_292E1 after the animations are back
            Engine.View.Redraw();
            var input = Engine.Input;
            input.Resume();
            // orig: sub_27CC9 tail (mode 2 or 3 only): the cursor icon resource sub_27B2A freed is read again when the prompt DS:4AF9 is set, and with the input mode
            // (DS:11B8, restored above) at 5 the legal-cell word DS:942D is cleared: a notice raised inside a cast (the failed psionic check) leaves the targeting's cursor not legal
            if (ItemUse.Prompt != 0 && input.UpdateMode == 5)
            {
                Targeting.State.CursorLegal = false;
            }
            WorldEnabled = true;
            SceneMode = SceneModes.Running;
        }
    }

    /// <summary>
    /// The generic notice: the scene is suspended (unless it already is), the message popup waits for its dismissal (the host's), and the scene
    /// the notice suspended is resumed.
    /// </summary>
    // orig: sub_5FCAE exe 0x5536E (matched): 37BB:0008 = 1 and sub_27B2A unless DS:0BC9 is 2, the popup and its wait; its close sub_5FE89 calls
    // sub_27CC9 when 37BB:0008 is 1, then clears it
    public void Notice(string text)
    {
        var suspended = SceneMode != SceneModes.Suspended;
        if (suspended)
        {
            SuspendScene();
        }
        CombatHost.Message(text);
        if (suspended)
        {
            ResumeScene();
        }
    }

    /// <summary>A text or question window opens.</summary>
    // orig: sub_84F23 exe 0x7CE83 (overlay 185): the text shown by "END", a menu (command 3) and the string dialog (command 4) each set
    // DS:11B2 and DS:573D (ActorUse.DialogShown) to 1 and call sub_27B2A
    public void OpenDialog(DialogKind kind)
    {
        ActorUse.DialogShown = true;
        if (kind == DialogKind.String)
        {
            // orig: sub_74975 first clears DS:11B4
            StringReady = false;
        }
        SuspendScene();
        TextWait = true;
    }

    /// <summary>A text or question window is answered or dismissed.</summary>
    // orig: sub_856C0 exe 0x7D620 (DS:11B2 = 0) ends a menu's wait (sub_859A9) and the text's; the string dialog ends with sub_856F5
    // exe 0x7D655 (sub_74975), which also resumes the scene; so does the text "CLOSE" (sub_84F23's close, which calls sub_856F5)
    public void CloseDialog(DialogKind kind)
    {
        TextWait = false;
        switch (kind)
        {
            case DialogKind.String:
                StringReady = true;
                ResumeScene();
                break;
            case DialogKind.Close:
                ResumeScene();
                break;
        }
    }

    /// <summary>
    /// The dispatcher's trace hook: the party walk takes the extra member (the held-item owner DS:179E) only while a SearchObjects
    /// instruction runs, and an ExitScript that finds a dialog still waiting ends the open dialogs.
    /// </summary>
    // orig: the fragment at exe 0x22220 (1A0A:2D80, seg_1a0a/m3_chunk_022220.asm), called by vm_dispatch through vm_trace_hook for every opcode up to 0x80:
    // opcode 0x31 (ExitScript) with DS:11B2 set calls sub_856F5 (EndDialogs); then word 3972:000A = (opcode == 0x33) (SearchObjects), which the party walk
    // sub_2A385 tests before it offers the extra member
    // C: when the word mechanic_item_9672cf (segment 3972) is set the fragment also copies 16 bytes of 3972:0330 + opcode into its own frame, which nothing reads
    public void TraceOpcode(byte opcode)
    {
        if (opcode == (byte)ScriptOpcode.ExitScript && TextWait)
        {
            EndDialogs();
        }
        Objects.Party.GuestJoined = opcode == (byte)ScriptOpcode.SearchObjects;
    }

    /// <summary>The world's part of the window service every teleport and the story fight start with: any open window's wait ends and
    /// a suspended scene resumes (its display work is the host's PrepareTeleport).</summary>
    // orig: sub_856F5 exe 0x7D655: sub_856C0 (DS:11B2 = 0), then sub_27CC9 (the scene's resume)
    public void EndDialogs()
    {
        CloseDialog(DialogKind.Close);
        DialogWindowsClosed?.Invoke();
    }

    /// <summary>The window half of <see cref="EndDialogs"/>: the host frees the open text and question windows and gives up the gathered text; none: nothing.</summary>
    // orig: sub_856F5 exe 0x7D655 frees the windows before its sub_856C0 and sub_27CC9. A script that asks a question and then teleports the party to another
    // region (the arena's sewer grate, region 41 to 40) prints no "CLOSE": the teleport's sub_856F5 is what takes the question down (GitHub issue #9)
    public Action? DialogWindowsClosed { get; set; }
}
