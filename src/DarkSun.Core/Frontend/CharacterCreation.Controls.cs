using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Frontend;

public sealed partial class CharacterCreation
{
    // the creation window's controls
    private const int PictureArrow = 0x7D1;
    private const int Cleric = 0x7D2;
    private const int Druid = 0x7D3;
    private const int Fighter = 0x7D4;
    private const int Gladiator = 0x7D5;
    private const int Preserver = 0x7D6;
    private const int Psionicist = 0x7D7;
    private const int Ranger = 0x7D8;
    private const int Thief = 0x7D9;
    private const int RollAllButton = 0x7DA;
    private const int AlignmentArrow = 0x7DB;
    private const int FirstScoreControl = 0x7DC;
    private const int LastScoreControl = 0x7E1;
    private const int HitPointsControl = 0x7E2;
    private const int SecondPictureArrow = 0x7EB;
    private const int ExitControl = 0x80A;
    private const int NameControl = 0xFA3;

    // the sphere window's controls (DS:0EA2)
    private const int FirstSphere = 0x7F6;
    private const int LastSphere = 0x7F8;
    private const int SphereDim = 0x7F9;
    private const int ElementOpener = 0x7FE;

    // the element window's controls (DS:0EA6)
    private const int FirstElement = 0x7FA;
    private const int LastElement = 0x7FD;
    private const int ElementClose = 0x7FF;

    // the last portrait (the thri-kreen woman); the arrows wrap between it and picture 0, and the picture before it is the thri-kreen man
    private const int LastPicture = 0xD;
    private const int ThriKreenManPicture = 0xC;

    private readonly Dictionary<int, int> _controls = [];

    /// <summary>The sphere window (DS:0EA2) is open: the three sphere buttons of the class's spheres.</summary>
    public bool SphereWindowOpen { get; private set; }

    /// <summary>The element window (DS:0EA6) is open: the four elements a cleric, druid or ranger chooses from.</summary>
    public bool ElementWindowOpen { get; private set; }

    /// <summary>The name the generated name was last made as; the picture arrows replace the name only while it is unchanged.</summary>
    // orig: the buffer 3931:003B (mechanic_item_13da53)
    public string GeneratedName { get; private set; } = "";

    /// <summary>The last state a control was set to (0 normal, 1 dimmed, 2 chosen, 3 refreshed), or -1 before any.</summary>
    public int ControlStateOf(int control) => _controls.TryGetValue(control, out var state) ? state : -1;

    private void SetControl(int control, int state)
    {
        _controls[control] = state;
        Screen.ControlState(control, state);
    }

    // orig: sub_6DB07 exe 0x640B7 (gap-audit mapped)
    private bool Chosen(int control) => ControlStateOf(control) == GuiButtonState.Check;

    // ---- the messages

    /// <summary>
    /// The creation window's callback: the message's words by value, the event in word 0 and the control in word 1, the key in word 6. Event 1 ends the
    /// screen's loop (-1); a key 0x011B (Escape) cancels; event 2 is a control (the table of 22 controls); a class or arrow control is followed by the DONE
    /// check.
    /// </summary>
    // orig: sub_6FA5E exe 0x6620E: event 1: DS:11DA = 0, AX = 0xFFFF; event 6 with key 0x011B: sub_6FCEC (3931:025B, 0); event 2: a control of the table at
    // cs:0xF2B (0x7D0..0x7E2, 0x7EB, 0x80A, 0xFA3) calls its handler; then, for event 2 and a control 0x7D1..0x7D9, sub_6FC53; the return is 0
    public int Callback(ReadOnlySpan<ushort> message)
    {
        if (message.Length < GuiMessage.Words)
        {
            throw new ArgumentException("A GUI message has twelve words.", nameof(message));
        }
        switch (message[GuiMessage.EventIndex])
        {
            case GuiEvent.Close:
                _world.Screens.Dialog = false;
                return -1;
            case GuiEvent.Key:
                if (message[GuiMessage.KeyWordIndex] == BiosKey.Escape)
                {
                    Finish(Selected, false);
                }
                return 0;
            case GuiEvent.Control:
                Activate(message[GuiMessage.ControlIdIndex], message);
                if (message[GuiMessage.ControlIdIndex] is >= PictureArrow and <= Thief)
                {
                    DoneGate();
                }
                return 0;
            default:
                return 0;
        }
    }

    // orig: the dispatch of sub_6FA5E on word 1
    private void Activate(int control, ReadOnlySpan<ushort> message)
    {
        switch (control)
        {
            case DoneControl:
            case ExitControl:
                SetControl(control, GuiButtonState.Press);
                SetControl(control, GuiButtonState.Release);
                Finish(Selected, control == DoneControl);
                break;
            case PictureArrow:
            case SecondPictureArrow:
                StepPicture(message);
                break;
            case Cleric:
                ChooseElementClass((int)CreationClass.Cleric, Cleric);
                break;
            case Druid:
                ChooseElementClass((int)CreationClass.Druid, Druid);
                break;
            case Ranger:
                ChooseElementClass((int)CreationClass.Ranger, Ranger);
                break;
            case Psionicist:
                ChoosePsionicist();
                break;
            case Fighter:
                ToggleClass((int)CreationClass.Fighter, false, true);
                break;
            case Gladiator:
                ToggleClass((int)CreationClass.Gladiator, false, true);
                break;
            case Preserver:
                ToggleClass((int)CreationClass.Preserver, false, true);
                break;
            case Thief:
                ToggleClass((int)CreationClass.Thief, false, true);
                break;
            case RollAllButton:
                RollAll();
                break;
            case AlignmentArrow:
                StepAlignment(message);
                break;
            case >= FirstScoreControl and <= LastScoreControl:
                StepScore(control - FirstScoreControl, message);
                break;
            case HitPointsControl:
                StepHitPoints(message);
                break;
            case NameControl:
                // orig: sub_6D518 first takes the field's text into the combat record's name (sub_3D914)
                CommitName(Screen.ReadName() ?? Name);
                break;
        }
    }

    /// <summary>+1 for a primary click and -1 for any other: the arrows' direction from the message.</summary>
    // orig: sub_6CCA0 exe 0x63250 (matched): the ten words of the message by value; word 9 below 8 is +1, otherwise -1
    // C: word 9 is the condition mask the INT 33h callback (m3_chunk_03573D) stores; SdlInput sends the same masks (below 8 for the left button)
    public static int ClickDelta(ReadOnlySpan<ushort> message) => message.Length > 9 && message[9] < 8 ? 1 : -1;

    /// <summary>Builds the twelve words of a control message: event 2 (a control used), the control, the arrow direction in word 9.</summary>
    public static ushort[] ControlMessage(int control, bool secondary = false)
    {
        var message = new ushort[GuiMessage.Words];
        message[GuiMessage.EventIndex] = GuiEvent.Control;
        message[GuiMessage.ControlIdIndex] = (ushort)control;
        message[9] = (ushort)(secondary ? 0x10 : 1);
        return message;
    }

    // ---- the picture (race and gender)

    /// <summary>
    /// The portrait arrows: the picture index (0..13, two a race, the last two thri-kreen) moves a step, and with it the race and gender; the classes are
    /// cleared, the sphere window is made again and the default class is chosen anew with its scores rolled; a name that was not changed is generated again.
    /// </summary>
    // orig: sub_6CCB3 exe 0x63263 (message): the combat word +0x18 += sub_6CCA0 (wrapping 13 <-> 0), the record's race = ((picture & -2) >> 1) + 1 (8 for 13),
    // gender = (picture & 1) + 1 (1 for 12, 2 for 13), the classes 0, the element window closed (the school read first), sub_711C7, DS:4980 = 0x80 with the
    // sphere buttons for it, DS:4982 = 0, the record's hit points 0, experience 0, alignment 5, DS:4998 / 4996 = 0, then sub_6D6E5 (3, reroll, apply); a new
    // character whose name still equals the generated one gets a new generated name (sub_71485 with the new race and gender)
    public void StepPicture(ReadOnlySpan<ushort> message)
    {
        var picture = ReadInt16(ScratchCombat, CreationRecordLayout.Picture) + ClickDelta(message);
        if (picture < 0)
        {
            picture = LastPicture;
        }
        if (picture > LastPicture)
        {
            picture = 0;
        }
        SetWord(ScratchCombat, CreationRecordLayout.Picture, picture);
        Scratch[CombatRecords.Race] = (byte)(((picture & -2) >> 1) + 1);
        if (picture == LastPicture)
        {
            Scratch[CombatRecords.Race] = CreationRecordLayout.LastRace;
        }
        Scratch[Gender] = (byte)((picture & 1) + 1);
        if (picture == ThriKreenManPicture)
        {
            Scratch[Gender] = (byte)Characters.Gender.Male;
        }
        if (picture == LastPicture)
        {
            Scratch[Gender] = (byte)Characters.Gender.Female;
        }
        Scratch[CombatRecords.ClassIds] = 0;
        Scratch[CombatRecords.ClassIds + 1] = 0;
        Scratch[CombatRecords.ClassIds + 2] = 0;
        if (ElementWindowOpen)
        {
            SchoolMask = (ushort)ReadMask(FirstElement, LastElement);
            ElementWindowOpen = false;
            Screen.SubWindow(CreationSubWindow.Element, false);
        }
        MakeSphereWindow();
        SphereMask = 0x80;
        ChooseButtons(FirstSphere, LastSphere, SphereMask);
        SchoolMask = 0;
        SetWord(Scratch, BaseHitPoints, 0);
        BinaryPrimitives.WriteInt32LittleEndian(Scratch, 0);
        Scratch[Alignment] = NewAlignment;
        HitPointsLow = 0;
        HitPointsHigh = 0;
        ToggleClass((int)CreationClass.Fighter, true, true);
        if (EditSlot != NewCharacter)
        {
            Screen.PicturesChanged();
            return;
        }
        if (Name == GeneratedName)
        {
            GeneratedName = GenerateName();
        }
        Screen.PicturesChanged();
    }

    // ---- the alignment, the scores and the hit points

    /// <summary>The alignment arrows: the alignment steps one (1..9, wrapping) and on to one the classes allow.</summary>
    // orig: sub_6D1E9 exe 0x63799 (message): sub_6E424 (step), StepAlignmentBy: the record's +26 += step, above 9 becomes 1, below 1 becomes 8, then
    // the class restriction (sub_6E467)
    public void StepAlignment(ReadOnlySpan<ushort> message)
    {
        StepAlignmentBy(ClickDelta(message));
        Screen.SheetPart(CreationSheetPart.Alignment);
        Screen.Changed();
    }

    /// <summary>
    /// A score's arrows: the score steps one within the classes' minimum and the race's maximum, wrapping to the other end; the party slot is brought up
    /// to date for strength and dexterity, constitution recomputes the hit points, and every score recomputes the psionic points.
    /// </summary>
    // orig: sub_6D248 exe 0x637F8 (message) with sub_6ECD0 exe 0x65480 (message, stat): kind 4 / 6 / 7: value = combat score + step; above DS:4992 it becomes
    // DS:4994 and then below DS:4994 it becomes DS:4992; kind other: nothing is stored; stat 0 and 1: sub_70314; stat 2: sub_6EE26 (no roll) and the hit
    // points clamped to DS:4998..4996 and copied to the combat record; every stat: sub_6F389 and the combat psionic points
    // orig: sub_6ECD0 exe 0x65480 (gap-audit mapped)
    public void StepScore(int stat, ReadOnlySpan<ushort> message)
    {
        var step = ClickDelta(message);
        var prime = PrimeCount;
        ScoreMaximum = (short)(_tables.SByte(CreationTables.Creation, 0x14D + Scratch[CombatRecords.Race] * 6 + stat) + 20);
        if (prime != 0)
        {
            var value = (sbyte)ScratchCombat[CombatRecords.Abilities + stat] + step;
            ScoreMinimum = (short)MinimumScore(prime, stat);
            if (value > ScoreMaximum)
            {
                value = ScoreMinimum;
            }
            if (value < ScoreMinimum)
            {
                value = ScoreMaximum;
            }
            ScratchCombat[CombatRecords.Abilities + stat] = (byte)value;
        }
        switch (stat)
        {
            case 0:
            case 1:
                PartyCopy(Selected);
                break;
            case 2:
                {
                    HitPointRange(false);
                    var hp = ReadInt16(Scratch, BaseHitPoints);
                    if (hp < HitPointsLow)
                    {
                        hp = HitPointsLow;
                    }
                    if (hp > HitPointsHigh)
                    {
                        hp = HitPointsHigh;
                    }
                    SetWord(Scratch, BaseHitPoints, hp);
                    SetWord(ScratchCombat, CombatRecords.HitPoints, hp);
                    break;
                }
        }
        // orig: sub_6D248: the six rows (sub_6ECD0 ends with 421D:00BB), the party copy (strength, dexterity) and the damage or armour class, or the hit points, then the psionic points
        Screen.SheetPart(CreationSheetPart.Abilities);
        switch (stat)
        {
            case 0:
                Screen.SheetPart(CreationSheetPart.Damage);
                break;
            case 1:
                Screen.SheetPart(CreationSheetPart.ArmourClass);
                break;
            case 2:
                Screen.SheetPart(CreationSheetPart.HitPoints);
                break;
        }
        SetPsionicPoints();
        SetWord(ScratchCombat, CombatRecords.PsionicPoints, ReadInt16(Scratch, BasePsionicPoints));
        Screen.SheetPart(CreationSheetPart.PsionicPoints);
        Screen.Changed();
    }

    /// <summary>The hit points' arrows: the hit points step one between the lowest and highest the classes allow, wrapping.</summary>
    // orig: sub_6D474 exe 0x63A24 (message): +8 += step; above DS:4996 it becomes DS:4998; below DS:4998 it becomes DS:4996; the combat hit points follow
    public void StepHitPoints(ReadOnlySpan<ushort> message)
    {
        var hp = ReadInt16(Scratch, BaseHitPoints) + ClickDelta(message);
        if (hp > HitPointsHigh)
        {
            hp = HitPointsLow;
        }
        if (hp < HitPointsLow)
        {
            hp = HitPointsHigh;
        }
        SetWord(Scratch, BaseHitPoints, hp);
        SetWord(ScratchCombat, CombatRecords.HitPoints, hp);
        Screen.SheetPart(CreationSheetPart.HitPoints);
        Screen.Changed();
    }

    /// <summary>Rolls the whole character anew: five rolls shown and a last one after a random picture.</summary>
    // orig: sub_6DDAA exe 0x6435A: five times (a picture, sub_6F00B (1), sub_71403), then rand() * 6 / 0x8000 picks the last picture and sub_6F00B (1) again
    public void RollAll()
    {
        for (var frame = 0; frame < 5; frame++)
        {
            // orig: the die of the frame (the table byte 38F0:0250 + frame) is drawn, sub_6F00B (1), sub_71403
            OpeningPicture = _tables.SByte(CreationTables.Races, 0x250 + frame);
            Screen.DrawDie(OpeningPicture);
            Refresh(true);
            Screen.Present();
            Screen.Changed();
        }
        OpeningPicture = _tables.SByte(CreationTables.Races, 0x256 + _world.Random.Next() * 6 / BorlandRandom.Range);
        Screen.DrawDie(OpeningPicture);
        Refresh(true);
        Screen.Present();
        Screen.Changed();
    }

    /// <summary>The name field is left: an empty name becomes [DefaultName].</summary>
    // orig: sub_6D518 exe 0x63AC8: the field's text goes to the combat record's name (+0x28, 15 characters); an empty one is set to DS:0E04 [DefaultName]
    public void CommitName(string text)
    {
        Name = text;
        if (Name.Length == 0)
        {
            // orig: the field takes [DefaultName] (sub_3D896) and the record the field's text (sub_3D914)
            Screen.WriteName(OriginalText.Get(OriginalMessage.DefaultName));
            Name = Screen.ReadName() ?? OriginalText.Get(OriginalMessage.DefaultName);
        }
        Screen.Changed();
    }

    // ---- the class dialogs: spheres and elements

    // the cleric, druid and ranger buttons: the class is toggled; chosen, it asks for the element (the school defaults to the first); dropped, the sphere
    // window is shown again
    // orig: sub_6CF0F exe 0x634BF (cleric), sub_6CF91 exe 0x63541 (druid), sub_6CF50 exe 0x63500 (ranger): sub_6D6E5 (class, 0x10000), then
    // sub_6DB07 (the class button is chosen): DS:4982 = 0x80 and sub_6DB34, else sub_6DC09 and DS:4982 = 0
    // orig: sub_6CF50 exe 0x63500 (gap-audit mapped)
    // orig: sub_6CF91 exe 0x63541 (gap-audit mapped)
    private void ChooseElementClass(int cls, int button)
    {
        ToggleClass(cls, false, true);
        if (Chosen(button))
        {
            SchoolMask = 0x80;
            OpenElementWindow();
        }
        else
        {
            ShowSphereWindow();
            SchoolMask = 0;
        }
    }

    // the psionicist button
    // orig: sub_6CFD2 exe 0x63582: sub_6D6E5 (6, 0x10000); chosen: DS:4980 = 0xE0, the sphere window, its three buttons normal; dropped: DS:4980 = 0x80, the
    // element window when a cleric or druid is still chosen, else the sphere window and the buttons the mask leaves out dimmed
    private void ChoosePsionicist()
    {
        ToggleClass((int)CreationClass.Psionicist, false, true);
        if (Chosen(Psionicist))
        {
            SphereMask = 0xE0;
            ShowSphereWindow();
            ForButtons(FirstSphere, LastSphere, GuiButtonState.Enable);
            return;
        }
        SphereMask = 0x80;
        if (Chosen(Cleric) || Chosen(Druid))
        {
            OpenElementWindow();
            return;
        }
        ShowSphereWindow();
        var bit = 0x80;
        for (var control = FirstSphere; control <= LastSphere; control++)
        {
            if ((SphereMask & bit) == 0)
            {
                SetControl(control, GuiButtonState.Uncheck);
                SetControl(control, GuiButtonState.Disable);
                SphereMask = (ushort)ReadMask(FirstSphere, LastSphere);
            }
            bit >>= 1;
        }
    }

    /// <summary>Makes the sphere window: its dim control and the buttons of the sphere mask.</summary>
    // orig: sub_711C7 exe 0x67BD7: the window 0x0BC4 with its texts, control 0x7F9 state 1
    private void MakeSphereWindow()
    {
        Screen.SubWindow(CreationSubWindow.Sphere, true);
        SphereWindowOpen = true;
        SetControl(SphereDim, GuiButtonState.Disable);
    }

    /// <summary>Opens the element window in place of the sphere window.</summary>
    // orig: sub_6DB34 exe 0x640E4: the sphere window's mask is read (sub_6D94A) and the window freed, an element window already open freed, the window
    // 0x0BC5 is made with its texts and its four buttons set from DS:4982 (sub_6DA3E)
    private void OpenElementWindow()
    {
        if (SphereWindowOpen)
        {
            SphereMask = (ushort)ReadMask(FirstSphere, LastSphere);
            SphereWindowOpen = false;
            Screen.SubWindow(CreationSubWindow.Sphere, false);
        }
        Screen.SubWindow(CreationSubWindow.Element, true);
        ElementWindowOpen = true;
        ChooseButtons(FirstElement, LastElement, SchoolMask);
    }

    /// <summary>Closes the element window and shows the sphere window with the buttons of the classes chosen.</summary>
    // orig: sub_6DC09 exe 0x641B9: an open element window is read into DS:4982 and freed; sub_711C7; for each class 7, 1 or 2 the control 0x7FE goes 2 then
    // 0; a chosen psionicist makes DS:4980 0xE0 with the three buttons normal; sub_6DA3E sets the buttons from DS:4980
    public void ShowSphereWindow()
    {
        if (ElementWindowOpen)
        {
            SchoolMask = (ushort)ReadMask(FirstElement, LastElement);
            ElementWindowOpen = false;
            Screen.SubWindow(CreationSubWindow.Element, false);
        }
        MakeSphereWindow();
        for (var i = 0; i < 3; i++)
        {
            if (Scratch[CombatRecords.ClassIds + i] is (byte)CreationClass.Ranger or (byte)CreationClass.Cleric or (byte)CreationClass.Druid)
            {
                SetControl(ElementOpener, GuiButtonState.Check);
                SetControl(ElementOpener, GuiButtonState.Enable);
            }
        }
        if (Chosen(Psionicist))
        {
            SphereMask = 0xE0;
            ForButtons(FirstSphere, LastSphere, GuiButtonState.Enable);
        }
        ChooseButtons(FirstSphere, LastSphere, SphereMask);
    }

    /// <summary>The sphere window's callback: a sphere button, the element opener, or the end of the window.</summary>
    // orig: sub_6DD47 exe 0x642F7 (message): event 1: DS:11DA = 0, -1; event 2: 0x7F6 / 0x7F7 / 0x7F8 sub_6D0E8 (control, 0x80 / 0x40 / 0x20), 0x7FE sub_6DB34;
    // then sub_6FC53; the return 0. The GUI has already flipped the clicked button (a chosen one normal, any other chosen)
    public int SphereCallback(ReadOnlySpan<ushort> message)
    {
        if (message[GuiMessage.EventIndex] == GuiEvent.Close)
        {
            _world.Screens.Dialog = false;
            return -1;
        }
        if (message[GuiMessage.EventIndex] == GuiEvent.Control)
        {
            switch (message[GuiMessage.ControlIdIndex])
            {
                case FirstSphere:
                    PressSphere(message[GuiMessage.ControlIdIndex], 0x80);
                    break;
                case FirstSphere + 1:
                    PressSphere(message[GuiMessage.ControlIdIndex], 0x40);
                    break;
                case LastSphere:
                    PressSphere(message[GuiMessage.ControlIdIndex], 0x20);
                    break;
                case ElementOpener:
                    OpenElementWindow();
                    break;
            }
        }
        DoneGate();
        return 0;
    }

    /// <summary>A click on a sphere or element button as the GUI delivers it: the button flips (a chosen one to normal, any other to chosen), then the callback.</summary>
    // UNCERTAIN: the GUI's toggling of these buttons before the callback is inferred from the callbacks reading the states afterwards (sub_6D0E8, sub_6D18F)
    public void Press(int control)
    {
        _controls[control] = ControlStateOf(control) == GuiButtonState.Check ? GuiButtonState.Enable : GuiButtonState.Check;
        Screen.ControlState(control, _controls[control]);
        var message = ControlMessage(control);
        if (control is >= FirstElement and <= ElementClose)
        {
            ElementCallback(message);
        }
        else
        {
            SphereCallback(message);
        }
    }

    // orig: sub_6D0E8 exe 0x63698 (control, mask)
    private void PressSphere(int control, int mask)
    {
        _ = control;
        SphereMask = (ushort)ReadMask(FirstSphere, LastSphere);
        if (Chosen(Psionicist))
        {
            if (SphereMask == 0)
            {
                ResetButtons(FirstSphere, LastSphere);
            }
            else
            {
                ChooseButtons(FirstSphere, LastSphere, SphereMask);
                ForButtons(FirstSphere, LastSphere, GuiButtonState.Enable);
            }
        }
        else if (SphereMask == 0)
        {
            ResetButtons(FirstSphere, LastSphere);
        }
        else
        {
            ChooseButtons(FirstSphere, LastSphere, mask);
        }
        SphereMask = (ushort)ReadMask(FirstSphere, LastSphere);
    }

    /// <summary>The element window's callback: an element button, or the end of the window.</summary>
    // orig: sub_6DCE6 exe 0x64296 (message): event 1: DS:11DA = 0, -1; event 2: 0x7FA..0x7FD sub_6D18F (control, 0x80 / 0x40 / 0x20 / 0x10), 0x7FF sub_6DC09;
    // then sub_6FC53; the return 0
    public int ElementCallback(ReadOnlySpan<ushort> message)
    {
        if (message[GuiMessage.EventIndex] == GuiEvent.Close)
        {
            _world.Screens.Dialog = false;
            return -1;
        }
        if (message[GuiMessage.EventIndex] == GuiEvent.Control)
        {
            switch (message[GuiMessage.ControlIdIndex])
            {
                case >= FirstElement and <= LastElement:
                    PressElement(message[GuiMessage.ControlIdIndex], 0x80 >> (message[GuiMessage.ControlIdIndex] - FirstElement));
                    break;
                case ElementClose:
                    ShowSphereWindow();
                    break;
            }
        }
        DoneGate();
        return 0;
    }

    // orig: sub_6D18F exe 0x6373F (control, mask)
    private void PressElement(int control, int mask)
    {
        if (Chosen(control))
        {
            ChooseButtons(FirstElement, LastElement, mask);
        }
        else
        {
            ResetButtons(FirstElement, LastElement);
        }
        SchoolMask = (ushort)ReadMask(FirstElement, LastElement);
    }

    // ---- button groups

    // the mask of the chosen buttons: 0x80 for the first control, shifting right
    // orig: sub_6D94A exe 0x63EFA (window, first, last)
    private int ReadMask(int first, int last)
    {
        var mask = 0;
        var bit = 0x80;
        for (var control = first; control <= last; control++)
        {
            if (ControlStateOf(control) == GuiButtonState.Check)
            {
                mask |= bit;
            }
            bit >>= 1;
        }
        return mask;
    }

    // every button normal
    // orig: sub_6D9AC exe 0x63F5C
    private void ForButtons(int first, int last, int state)
    {
        for (var control = first; control <= last; control++)
        {
            SetControl(control, state);
        }
    }

    // every button refreshed, then normal
    // orig: sub_6D9D5 exe 0x63F85
    private void ResetButtons(int first, int last)
    {
        for (var control = first; control <= last; control++)
        {
            SetControl(control, GuiButtonState.Uncheck);
            SetControl(control, GuiButtonState.Enable);
        }
    }

    // the buttons of a mask chosen (normal then chosen), the others dimmed then refreshed; a mask of 0 resets them all
    // orig: sub_6DA3E exe 0x63FEE (window, first, last, mask)
    private void ChooseButtons(int first, int last, int mask)
    {
        if (mask == 0)
        {
            ResetButtons(first, last);
            return;
        }
        var bit = 0x80;
        for (var control = first; control <= last; control++)
        {
            if ((mask & bit) == 0)
            {
                SetControl(control, GuiButtonState.Disable);
                SetControl(control, GuiButtonState.Uncheck);
            }
            else
            {
                SetControl(control, GuiButtonState.Enable);
                SetControl(control, GuiButtonState.Check);
            }
            bit >>= 1;
        }
    }
}
