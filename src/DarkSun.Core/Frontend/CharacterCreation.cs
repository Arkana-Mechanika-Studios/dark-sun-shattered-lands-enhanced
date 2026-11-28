using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Frontend;

/// <summary>
/// Individual character creation: the screen's records and rules. A scratch character record and combat record (38D4:0048 and 38D4:008F) hold the
/// character being made; the classes chosen, the starting level and experience, the scores and the hit points are recomputed on every change and
/// copied to the party slot, whose record the derived rules (<see cref="CharacterRules"/>) fill; DONE copies the final scores and opens the
/// statistics screen. The window, the buttons' art and the input are the host's; the controls' states go to <see cref="Screen"/>.
/// </summary>
// orig: overlay 168 sub_6F48F exe 0x65C3F (open), sub_6FA5E 0x6620E (callback), sub_6FC53 0x66403 (DONE gate), sub_6FCEC 0x6649C (finalize), sub_70314 0x66AC4
// (party copy), sub_70541 0x66CF1, sub_70647 0x66DF7, sub_70866 0x67016, sub_70948 0x670F8, sub_702D1 0x66A81, sub_6EE26 0x655D6, sub_6F00B 0x657BB,
// sub_6F389 0x65B39, sub_70BE9 0x67399; overlay 167 sub_6D6E5 0x63C95 (class toggle), sub_6D582 0x63B32, sub_6D5C3 0x63B73, sub_6D650 0x63C00,
// sub_6D6B5 0x63C65, sub_6DFC5 0x64575, sub_6E35D 0x6490D; tests: FrontCreateTests, FrontCreateReplayTests (cold-creation-fighter-accept)
public sealed partial class CharacterCreation
{
    /// <summary>The "no character is being edited" value of the edit slot: a new character.</summary>
    public const short NewCharacter = -1;

    private const int CharacterSize = CharacterRules.CharacterSize;
    private const int CombatSize = CharacterRules.CombatSize;

    // the scratch character record (the layout is CreationRecordLayout's)
    private const int Experience = CreationRecordLayout.Experience;
    private const int BaseHitPoints = CreationRecordLayout.BaseHitPoints;
    private const int MaximumHitPoints = CreationRecordLayout.MaximumHitPoints;
    private const int BasePsionicPoints = CreationRecordLayout.BasePsionicPoints;
    private const int Gender = CreationRecordLayout.Gender;
    private const int Alignment = CreationRecordLayout.Alignment;
    // the alignment of a new character (the middle of the nine, 1..9)
    private const int NewAlignment = 5;
    private const int Abilities = CreationRecordLayout.Abilities;
    private const int BaseArmorClass = CreationRecordLayout.BaseArmorClass;

    // the creation window's controls
    private const int DoneControl = 2000;
    private const int FirstClassButton = 2002;
    private const int ClassMark = 2001;

    // the movement the creation gives a thri-kreen and every other race
    private const byte ThriKreenMovement = 0xF;
    private const byte OtherRacesMovement = 0xC;

    // the name texts a random name is drawn from: 33 male names from 0, 19 female names from 100, 8 thri-kreen names from 200 (an id is a roll plus its base)
    private const int MaleNameCount = 0x21;
    private const int FemaleNameCount = 0x13;
    private const int FemaleNameBase = 0x63;
    private const int ThriKreenNameBase = 0xC7;

    private readonly GameWorld _world;
    private readonly CreationTables _tables;

    /// <summary>The creation of a world, over the player's executable's tables.</summary>
    public CharacterCreation(GameWorld world, CreationTables tables)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _tables = tables ?? throw new ArgumentNullException(nameof(tables));
        Rules = new CharacterRules(world, tables);
        // orig: the data segment image of 38D4:0048 (71 bytes) and 38D4:008F (58 bytes): what the records hold before the first character is made
        Scratch = _tables.Bytes(CreationTables.Creation, 0x48, CharacterSize).ToArray();
        ScratchCombat = _tables.Bytes(CreationTables.Creation, 0x8F, CombatSize).ToArray();
    }

    /// <summary>The rules the party records are recomputed with.</summary>
    public CharacterRules Rules { get; }

    /// <summary>What the screen shows.</summary>
    public ICreationScreen Screen { get; set; } = NullCreationScreen.Instance;

    /// <summary>The services outside the screens.</summary>
    public ICreationServices Services { get; set; } = DefaultCreationServices.Instance;

    /// <summary>The scratch character record (38D4:0048).</summary>
    public byte[] Scratch { get; }

    /// <summary>The scratch combat record (38D4:008F).</summary>
    public byte[] ScratchCombat { get; }

    /// <summary>The party slot of the character being edited, or <see cref="NewCharacter"/>.</summary>
    // orig: DS:0E9C
    public short EditSlot { get; set; } = NewCharacter;

    /// <summary>The creation screen's loop runs (the window is open).</summary>
    public bool IsOpen { get; private set; }

    /// <summary>The records the active-character pointers (DS:119C and DS:11A0) name are the scratch ones (creation is open); after DONE they are the party's.</summary>
    // orig: DS:119C / DS:11A0
    public bool ActiveIsScratch { get; private set; }

    /// <summary>The class sphere mask (the element spheres the class may use; 0x80 the first).</summary>
    // orig: DS:4980 (mechanic_item_386051)
    public ushort SphereMask { get; set; }

    /// <summary>The school mask: the sphere the first class chosen needs.</summary>
    // orig: DS:4982
    public ushort SchoolMask { get; set; }

    /// <summary>The lowest hit points the classes allow (the levels counted).</summary>
    // orig: DS:4998
    public short HitPointsLow { get; private set; }

    /// <summary>The highest hit points the classes allow (the hit dice summed).</summary>
    // orig: DS:4996
    public short HitPointsHigh { get; private set; }

    /// <summary>The highest score the race allows for the stat last asked, and the lowest the classes allow.</summary>
    // orig: DS:4992, DS:4994
    public short ScoreMaximum { get; private set; }

    /// <summary>See <see cref="ScoreMaximum"/>.</summary>
    public short ScoreMinimum { get; private set; }

    /// <summary>The experience points the classes' starting levels need (the three classes).</summary>
    // orig: DS:49A8, DS:49A4, DS:49A0
    public int[] LevelExperience { get; } = new int[3];

    /// <summary>The picture the screen opened with (a random one of six), an index into the screen's picture table.</summary>
    // orig: the byte at 38F0:0256 + rand() * 6 / 0x8000 in sub_6F48F
    public int OpeningPicture { get; private set; }

    /// <summary>The words of the party's sphere flags: 7 bytes a member, three words (a flag per sphere of a cleric's classes).</summary>
    // orig: 37F0:0000 (mechanic_item_76c196)
    // the party's spell memory shares it (GameWorld.Spells.Spheres: save block 21), so a host assigns that array
    public byte[] SphereFlags { get; set; } = new byte[4 * 7];

    // the gear scratch words (38D4:0000, 0002, 0004): the class levels the equipment was last given at
    private ushort _gearPreserver;
    private ushort _gearPriest;
    private ushort _gearPriestSecond;

    private short Selected
    {
        get => _world.Inventory.State.SelectedActor;
        set => _world.Inventory.State.SelectedActor = value;
    }

    private static int ReadInt16(byte[] record, int offset) => BinaryPrimitives.ReadInt16LittleEndian(record.AsSpan(offset));

    private static void SetWord(byte[] record, int offset, int value) => BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(offset), (short)value);

    private Span<byte> PartyCharacter(int slot) => Rules.Character(slot);

    private Span<byte> PartyCombat(int slot) => Rules.Combat(slot);

    // ---- opening

    /// <summary>
    /// Opens the creation screen for a party slot: the scratch records are prepared (a new character is a male human of no class, alignment 5, no hit
    /// points, nothing in hand), a picture is drawn at random, and a new character takes the default class (Fighter) with its first rolled scores.
    /// </summary>
    // orig: sub_6F48F exe 0x65C3F (slot): 3931:025B = slot, DS:119C / 11A0 = the scratch records, DS:1A58 = 0xFF; a new character (DS:0E9C == -1) sets the
    // scratch combat word +0x18 = 0, the character's race 1, gender 1, hit points 0, alignment 5, experience 0, classes 0, the sphere mask 0x80, the school
    // mask 0, DS:4996 / 4998 = 0, the gear words 38D4:0000..0004 = 0 and the combat record's three hands (+8, +10, +12) = 9999; the window and its art
    // (resources, bitmaps, texts) are the host's; one rand() picks the picture; a new character runs the class toggle (3, 1, 1) and an edited one
    // (0, 0, 0); a new character then ends (sub_71403, the closing palette), an edited one walks its classes first (gear words)
    // DIVERGENCE: the window, resources and art are not made here; sub_6BCD2 / sub_70E80 / sub_70F54 / sub_711C7 (the window and control set-up) are the host's
    public void Open(int slot)
    {
        Selected = (short)slot;
        ActiveIsScratch = true;
        IsOpen = true;
        _controls.Clear();
        SphereWindowOpen = false;
        ElementWindowOpen = false;
        if (EditSlot == NewCharacter)
        {
            SetWord(ScratchCombat, CreationRecordLayout.Picture, 0);
            Scratch[CombatRecords.Race] = 1;
            Scratch[Gender] = (byte)Characters.Gender.Male;
            SetWord(Scratch, BaseHitPoints, 0);
            Scratch[Alignment] = NewAlignment;
            BinaryPrimitives.WriteInt32LittleEndian(Scratch, 0);
            Scratch[CombatRecords.ClassIds] = 0;
            Scratch[CombatRecords.ClassIds + 1] = 0;
            Scratch[CombatRecords.ClassIds + 2] = 0;
            SphereMask = 0x80;
            SchoolMask = 0;
            HitPointsLow = 0;
            HitPointsHigh = 0;
            _gearPreserver = 0;
            _gearPriest = 0;
            _gearPriestSecond = 0;
            SetWord(ScratchCombat, CreationRecordLayout.HandLinks + 0, ObjectStore.NoObject);
            SetWord(ScratchCombat, CreationRecordLayout.HandLinks + 2, ObjectStore.NoObject);
            SetWord(ScratchCombat, CreationRecordLayout.HandLinks + 4, ObjectStore.NoObject);
        }
        // orig: sub_27B2A ... the panels and the surfaces (sub_6F48F up to the first picture): the screen's
        Screen.WindowOpening(slot, EditSlot == NewCharacter);
        // orig: the picture is drawn here: rand() * 6 / 0x8000, then the die, the race picture, the portrait box and the NAME: label
        var draw = _world.Random.Next() * 6 / BorlandRandom.Range;
        OpeningPicture = _tables.SByte(CreationTables.Races, 0x256 + draw);
        Screen.DrawDie(OpeningPicture);
        Screen.OpeningPictures();
        // orig: a new character's name (sub_71485) goes into the name field (sub_3D896) and the field's text into the combat record and the name buffer (sub_3D914, twice);
        // an edited one's name into the field
        if (EditSlot == NewCharacter)
        {
            // the call is made for its two rolls and the name it generates (the screen's own name, when it has one, replaces it below)
            GenerateName();
            if (Screen.ReadName() is { } typed)
            {
                Name = typed;
                GeneratedName = typed;
            }
        }
        else
        {
            Screen.WriteName(Name);
        }
        Screen.SheetFrame();
        if (EditSlot == NewCharacter)
        {
            ToggleClass((int)CreationClass.Fighter, true, true);
        }
        else
        {
            ToggleClass(0, false, false);
        }
        // orig: sub_711C7 and sub_6DA3E (the sphere window and its buttons from DS:4980)
        MakeSphereWindow();
        ChooseButtons(FirstSphere, LastSphere, SphereMask);
        if (EditSlot != NewCharacter)
        {
            if (Chosen(Psionicist) && SphereMask is 0x80 or 0x40 or 0x20 or 0x10 or 8)
            {
                ForButtons(FirstSphere, LastSphere, GuiButtonState.Enable);
            }
            for (var i = 0; i < 3; i++)
            {
                if (Scratch[CombatRecords.ClassIds + i] == (byte)CreationClass.Preserver)
                {
                    _gearPreserver = (ushort)(sbyte)Scratch[CombatRecords.ClassLevels + i];
                }
                if (Scratch[CombatRecords.ClassIds + i] is (byte)CreationClass.Cleric or (byte)CreationClass.Druid)
                {
                    _gearPriest = (ushort)(sbyte)Scratch[CombatRecords.ClassLevels + i];
                    _gearPriestSecond = (ushort)(sbyte)ScratchCombat[CreationRecordLayout.Wisdom];
                    SetControl(ElementOpener, GuiButtonState.Check);
                    SetControl(ElementOpener, GuiButtonState.Enable);
                }
            }
        }
        Screen.Present();
        Screen.Changed();
    }

    /// <summary>The name of the character: the combat record's 16 bytes at +0x28 (a text of at most 15 characters and a zero).</summary>
    // orig: the combat record's name, bound to the name field (control 0xFA3) by sub_3D914(window, 0xFA3, combat + 0x28, 15)
    public string Name
    {
        get
        {
            var end = Array.IndexOf(ScratchCombat, (byte)0, CombatRecords.NameOffset);
            return System.Text.Encoding.Latin1.GetString(ScratchCombat, CombatRecords.NameOffset, Math.Min(end < 0 ? CombatRecords.NameLength : end - CombatRecords.NameOffset, CombatRecords.NameLength - 1));
        }
        set
        {
            var bytes = System.Text.Encoding.Latin1.GetBytes(value);
            var count = Math.Min(bytes.Length, CombatRecords.NameLength - 1);
            Array.Copy(bytes, 0, ScratchCombat, CombatRecords.NameOffset, count);
            ScratchCombat[CombatRecords.NameOffset + count] = 0;
        }
    }


    /// <summary>
    /// A new character's random name: a text of the race and gender, one draw: a thri-kreen's from 200..207, a male's from 0..32 and a female's from
    /// 100..118; the text ends at a carriage return or 15 characters; a missing text is "id Default".
    /// </summary>
    // orig: sub_71485 exe 0x67E95 (buffer, gender, race) with sub_6E311 (count 1, sides 8, 33 or 19): in sub_6F48F for a new character, then the name
    // field (control 0xFA3) takes the text and the combat record's name (+0x28, 15 characters) takes the field's
    public string GenerateName()
    {
        int id;
        if (Scratch[CombatRecords.Race] == (byte)Race.ThriKreen)
        {
            id = _world.CombatState.Roll(1, 8) + ThriKreenNameBase;
        }
        else if (Scratch[Gender] == (byte)Characters.Gender.Male)
        {
            id = _world.CombatState.Roll(1, MaleNameCount) - 1;
        }
        else
        {
            id = _world.CombatState.Roll(1, FemaleNameCount) + FemaleNameBase;
        }
        var text = Services.NameText(id);
        string name;
        if (text is null)
        {
            name = $"{id} Default";
        }
        else
        {
            var end = text.IndexOf('\r');
            name = end >= 0 ? text[..end] : text;
            if (name.Length > 15)
            {
                name = name[..15];
            }
        }
        Name = name;
        GeneratedName = name;
        Screen.WriteName(name);
        return name;
    }

    /// <summary>Opens the creation screen on an existing party member's record.</summary>
    // orig: sub_702D1 exe 0x66A81 (slot): DS:0E9C = slot, DS:4980 = 0, the record is loaded into the scratch (sub_70948), then the screen opens
    // C: the original does not set 3931:025B here (its callers have the slot selected already); this sets it so a caller need not
    public void Edit(int slot)
    {
        EditSlot = (short)slot;
        SphereMask = 0;
        Selected = (short)slot;
        LoadScratch(slot, slot);
        Open(slot);
    }

    /// <summary>
    /// Loads a party member's records into the scratch ones and derives the masks: the school mask is the first class's sphere, the scratch classes are
    /// the creation ids of the party record's, and the sphere mask is made of the member's sphere flags when it has none yet.
    /// </summary>
    // orig: sub_70948 exe 0x670F8 (character far, combat far, slot): memcpy to 38D4:0048 (71) and 38D4:008F (58); DS:4982 = 0; for the three classes of the
    // record of 3931:025B: the first non-zero mask 38D4:0xC9 + 2 * class goes to DS:4982 and the creation id 38D4:0xCA + 2 * class to the scratch class
    // (the party record keeps gameplay ids); DS:4980 takes the member's flags (37F0:0000 + 7 * slot + 2 * sphere) when it is 0
    public void LoadScratch(int source, int flagsSlot)
    {
        PartyCharacter(source).CopyTo(Scratch);
        PartyCombat(source).CopyTo(ScratchCombat);
        SchoolMask = 0;
        var record = PartyCharacter(Selected);
        for (var i = 0; i < 3; i++)
        {
            var cls = (sbyte)record[CombatRecords.ClassIds + i];
            if (SchoolMask == 0)
            {
                SchoolMask = _tables.Byte(CreationTables.Creation, 0xC9 + cls * 2);
            }
            Scratch[CombatRecords.ClassIds + i] = _tables.Byte(CreationTables.Creation, 0xCA + cls * 2);
        }
        var mask = 0;
        var bit = 0x80;
        for (var i = 0; i < 3; i++)
        {
            if (SphereFlags[flagsSlot * 7 + i * 2] == 1)
            {
                mask |= bit;
            }
            bit >>= 1;
        }
        if (mask != 0 && SphereMask == 0)
        {
            SphereMask = (ushort)mask;
        }
    }

    // ---- the class buttons

    /// <summary>Which of the three class slots are filled: bit 4 the first, 2 the second, 1 the third.</summary>
    // orig: sub_6D582 exe 0x63B32 (class 1, 2, 3) matched
    public static int ClassKind(int first, int second, int third) => (first != 0 ? 4 : 0) | (second != 0 ? 2 : 0) | (third != 0 ? 1 : 0);

    /// <summary>How many of the scores are prime (the classes' own): one for one class, two for two, three for three; none otherwise.</summary>
    private int PrimeCount => Kind switch { 4 => 1, 6 => 2, 7 => 3, _ => 0 };

    // the first of the three class slots that holds the class (the first, then the second, then the third), or -1
    private int SlotOf(CreationClass cls)
    {
        for (var i = 0; i < 3; i++)
        {
            if ((sbyte)Scratch[CombatRecords.ClassIds + i] == (sbyte)cls)
            {
                return i;
            }
        }
        return -1;
    }

    private int Kind => ClassKind((sbyte)Scratch[CombatRecords.ClassIds], (sbyte)Scratch[CombatRecords.ClassIds + 1], (sbyte)Scratch[CombatRecords.ClassIds + 2]);

    // the class buttons of a mask: bit 0x80 the first class button (control 0x7D2): dimmed (1) when the class may not be chosen, then refreshed (3)
    // orig: sub_6D5C3 exe 0x63B73 matched (mask): the loop over the eight buttons is the screen's; DS:49AC / 49AE are its temporaries
    private void ClassButtons(int mask)
    {
        var bit = 0x80;
        for (var i = 0; i < 8; i++)
        {
            SetControl(FirstClassButton + i, (mask & bit) != 0 ? GuiButtonState.Enable : GuiButtonState.Disable);
            SetControl(FirstClassButton + i, GuiButtonState.Uncheck);
            bit >>= 1;
        }
    }

    // the chosen-class mark of a class: lit (0) then chosen (2)
    // orig: sub_6D650 exe 0x63C00 matched (class): the bitmap, then control 0x7D1 + class states 0 and 2
    private void ChosenMark(int cls)
    {
        // the table's base is 38D4:0199 (mechanic_item_f53d2b, the unpublished C reconstruction's symbol tables): the screen witness of oracle/contracts/sweeps/creations/creation-halfling-cleric-x2
        // shows the mark beside the chosen class's button
        Screen.DrawClassMark(cls, _tables.Word(CreationTables.Creation, 0x199 + 2 * cls) + 1);
        SetControl(ClassMark + cls, GuiButtonState.Enable);
        SetControl(ClassMark + cls, GuiButtonState.Check);
    }

    // orig: sub_6D6B5 exe 0x63C65 (three classes): the chosen mark of each that is not 0
    private void ChosenMarks(int first, int second, int third)
    {
        if (first != 0)
        {
            ChosenMark(first);
        }
        if (second != 0)
        {
            ChosenMark(second);
        }
        if (third != 0)
        {
            ChosenMark(third);
        }
    }

    // ---- the class toggle

    /// <summary>
    /// Chooses or drops a class: the first free class slot takes it, or the slot that has it empties; the classes close up, the buttons show the classes
    /// that can be added, the starting levels and experience follow, the hit points are rolled and clamped and the scores are rolled (or kept).
    /// </summary>
    /// <param name="cls">the creation class id (1 cleric, 2 druid, 3 fighter, 4 gladiator, 5 preserver, 6 psionicist, 7 ranger, 8 thief)</param>
    /// <param name="reroll">the screen rolls the scores anew (the original's middle argument; the open sets it)</param>
    /// <param name="apply">the class is toggled (0: only the screen is refreshed)</param>
    // orig: sub_6D6E5 exe 0x63C95 (class, reroll, apply): with apply the class goes into the first empty slot, or empties the slot that holds it (the
    // slots checked in order); the kind of the three slots (sub_6D582) picks the buttons: 0 the race's mask (38F0:2 * race - 2), 4 one class: the mask of
    // the race and class (38F0:0xFFBF + 72 * race + 9 * class), 2 / 1 / 3 / 5 close the classes up first, 6 two classes (the mask adds the second), 7 three:
    // no mask; then with apply sub_6DFC5, sub_6EE26(.., 1), the hit points clamped to DS:4998..4996 and copied to the combat record, and always sub_6F00B(reroll)
    // UNCERTAIN: the middle argument (the doc calls it unused) is the reroll flag: sub_6F00B passes it to the score service, which rerolls when it is non-zero
    public void ToggleClass(int cls, bool reroll, bool apply)
    {
        if (apply)
        {
            // the slots are checked in order: an empty slot takes the class, a slot that holds it empties
            for (var i = 0; i < 3; i++)
            {
                if (Scratch[CombatRecords.ClassIds + i] == 0)
                {
                    Scratch[CombatRecords.ClassIds + i] = (byte)cls;
                    break;
                }
                if ((sbyte)Scratch[CombatRecords.ClassIds + i] == cls)
                {
                    Scratch[CombatRecords.ClassIds + i] = 0;
                    break;
                }
            }
        }
        var race = Scratch[CombatRecords.Race];
        switch (Kind)
        {
            case 0:
                ClassButtons(_tables.Word(CreationTables.Races, race * 2 - 2));
                break;
            case 1:
                Scratch[CombatRecords.ClassIds] = Scratch[CombatRecords.ClassIds + 2];
                Scratch[CombatRecords.ClassIds + 2] = 0;
                SingleClass(race);
                break;
            case 2:
                Scratch[CombatRecords.ClassIds] = Scratch[CombatRecords.ClassIds + 1];
                Scratch[CombatRecords.ClassIds + 1] = 0;
                SingleClass(race);
                break;
            case 3:
                Scratch[CombatRecords.ClassIds] = Scratch[CombatRecords.ClassIds + 1];
                CloseUp(race);
                break;
            case 4:
                SingleClass(race);
                break;
            case 5:
                CloseUp(race);
                break;
            case 6:
                Pair(race);
                break;
            default:
                ClassButtons(0);
                ChosenMarks((sbyte)Scratch[CombatRecords.ClassIds], (sbyte)Scratch[CombatRecords.ClassIds + 1], (sbyte)Scratch[CombatRecords.ClassIds + 2]);
                break;
        }
        if (apply)
        {
            SetStartingLevels();
            // the call rolls the hit points and leaves the range in HitPointsLow / HitPointsHigh; its answer (the slot's hit points) is not used here
            HitPointRange(true);
            var clamped = ReadInt16(Scratch, BaseHitPoints);
            if (clamped >= HitPointsHigh)
            {
                clamped = HitPointsHigh;
            }
            if (clamped <= HitPointsLow)
            {
                clamped = HitPointsLow;
            }
            SetWord(Scratch, BaseHitPoints, clamped);
            SetWord(ScratchCombat, CombatRecords.HitPoints, clamped);
        }
        Refresh(reroll);
    }

    // kind 1 / 2 / 4: the one class
    private void SingleClass(int race)
    {
        ClassButtons(_tables.Byte(CreationTables.Races, race * 0x48 + Scratch[CombatRecords.ClassIds] * 9 - 0x41));
        ChosenMarks((sbyte)Scratch[CombatRecords.ClassIds], 0, 0);
    }

    // kind 3 / 5: the second class moves up (kind 3 the first already took the second's place), the third closes up
    private void CloseUp(int race)
    {
        Scratch[CombatRecords.ClassIds + 1] = Scratch[CombatRecords.ClassIds + 2];
        Scratch[CombatRecords.ClassIds + 2] = 0;
        Pair(race);
    }

    // kind 6: two classes
    private void Pair(int race)
    {
        ClassButtons(_tables.Byte(CreationTables.Races, race * 0x48 + Scratch[CombatRecords.ClassIds] * 9 + Scratch[CombatRecords.ClassIds + 1] - 0x41));
        ChosenMarks((sbyte)Scratch[CombatRecords.ClassIds], (sbyte)Scratch[CombatRecords.ClassIds + 1], 0);
    }

    // ---- starting level and experience

    /// <summary>The starting levels and the experience of the classes chosen.</summary>
    // orig: sub_6DFC5 exe 0x64575: kind 0 clears the levels, the experience and DS:49A8 / 49A4 / 49A0; kind 4 (one class) level 3 and that class's
    // 38F0:(0x28 * class + 0x280) * 100 points; kind 6 and 7 start every class at level 2 with 38F0:(0x28 * class + 0x27E) * 100, the experience the largest,
    // then a class whose level-3 threshold (0x280) is reached becomes level 3; the other kinds (the classes not closed up) do nothing
    public void SetStartingLevels()
    {
        int Threshold(int cls, int offset) => _tables.Word(CreationTables.Races, cls * 0x28 + offset) * 100;
        switch (Kind)
        {
            case 0:
                Scratch[CombatRecords.ClassLevels] = 0;
                Scratch[CombatRecords.ClassLevels + 1] = 0;
                Scratch[CombatRecords.ClassLevels + 2] = 0;
                BinaryPrimitives.WriteInt32LittleEndian(Scratch, 0);
                LevelExperience[0] = 0;
                LevelExperience[1] = 0;
                LevelExperience[2] = 0;
                break;
            case 4:
                Scratch[CombatRecords.ClassLevels] = 3;
                Scratch[CombatRecords.ClassLevels + 1] = 0;
                Scratch[CombatRecords.ClassLevels + 2] = 0;
                LevelExperience[0] = Threshold((sbyte)Scratch[CombatRecords.ClassIds], 0x280);
                BinaryPrimitives.WriteInt32LittleEndian(Scratch, LevelExperience[0]);
                LevelExperience[1] = 0;
                LevelExperience[2] = 0;
                break;
            case 6:
            case 7:
                {
                    var count = Kind == 6 ? 2 : 3;
                    var experience = 0;
                    for (var i = 0; i < count; i++)
                    {
                        LevelExperience[i] = Threshold((sbyte)Scratch[CombatRecords.ClassIds + i], 0x27E);
                        Scratch[CombatRecords.ClassLevels + i] = 2;
                    }
                    for (var i = count; i < 3; i++)
                    {
                        LevelExperience[i] = 0;
                        Scratch[CombatRecords.ClassLevels + i] = 0;
                    }
                    for (var i = 0; i < count; i++)
                    {
                        experience = Math.Max(experience, LevelExperience[i]);
                    }
                    BinaryPrimitives.WriteInt32LittleEndian(Scratch, experience);
                    for (var i = 0; i < count; i++)
                    {
                        var third = Threshold((sbyte)Scratch[CombatRecords.ClassIds + i], 0x280);
                        if (third <= experience)
                        {
                            LevelExperience[i] = third;
                            Scratch[CombatRecords.ClassLevels + i] = 3;
                        }
                    }
                    break;
                }
        }
    }

    // ---- the scores

    /// <summary>The lowest score a stat may have: the highest minimum of the first classes (a class's prime stat has 17).</summary>
    // orig: sub_70BE9 exe 0x67399 (count, stat): over the first `count` classes, 17 when 38D4:(3 * class + 0x180) word is the stat, else the byte at
    // 38D4:(3 * class + 0x182)
    public int MinimumScore(int count, int stat)
    {
        var best = 0;
        for (var i = 0; i < count; i++)
        {
            var cls = (sbyte)Scratch[CombatRecords.ClassIds + i];
            int candidate = _tables.Word(CreationTables.Creation, cls * 3 + 0x180) == stat
                ? 0x11
                : _tables.SByte(CreationTables.Creation, cls * 3 + 0x182);
            if (candidate > best)
            {
                best = candidate;
            }
        }
        return best;
    }

    /// <summary>
    /// A score: rolled (the best of four rolls of 4d4 plus the race's modifier and 4, at least the classes' minimum), or the given one kept between the
    /// classes' minimum and the race's maximum. It does not store the score.
    /// </summary>
    // orig: sub_6E35D exe 0x6490D (unused, stat, reroll, value, prime): DS:4994 = sub_70BE9(prime, stat); DS:4992 = 20 + the racial modifier
    // 38D4:(0x14D + 6 * race + stat); a reroll takes four sub_6E311(4, 4) plus the modifier and 4 and keeps the largest, at least DS:4994
    public int ScoreService(int stat, bool reroll, int value, int prime)
    {
        ScoreMinimum = (short)MinimumScore(prime, stat);
        var modifier = _tables.SByte(CreationTables.Creation, 0x14D + Scratch[CombatRecords.Race] * 6 + stat);
        ScoreMaximum = (short)(modifier + 20);
        if (reroll)
        {
            var best = 0;
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var total = _world.CombatState.Roll(4, 4) + (modifier + 4);
                if (total > best)
                {
                    best = total;
                }
            }
            return best < ScoreMinimum ? ScoreMinimum : best;
        }
        if (value < ScoreMinimum)
        {
            return ScoreMinimum;
        }
        return value > ScoreMaximum ? ScoreMaximum : value;
    }

    /// <summary>Sets a stat to a value through the service (the plus and minus buttons, a roll button).</summary>
    public void SetScore(int stat, bool reroll)
    {
        var prime = PrimeCount;
        ScratchCombat[CombatRecords.Abilities + stat] = (byte)ScoreService(stat, reroll, ScratchCombat[CombatRecords.Abilities + stat], prime);
        Screen.SheetPart(CreationSheetPart.Abilities);
        Screen.Changed();
    }

    // sub_6F00B: the screen refresh the class toggle ends with
    // orig: sub_6F00B exe 0x657BB (reroll): the scores of a kind 4 / 6 / 7 selection are asked of the score service (sub_6E35D with prime 1 / 2 / 3),
    // the hit points (sub_6EE26 with the roll flag the argument) and, for a refresh or a new character, copied to the combat record; the psionic points
    // (sub_6F389) likewise; the movement word +0x27 is 10 (5 for a thri-kreen); the party slot is brought up to date (sub_70314)
    // orig (the draws): the gender and race (421D:002A), the alignment restricted to the classes (421D:00A7 (1) = sub_6E467) and drawn (421D:002F), the class names (421D:0034), the levels
    // (421D:0039) and the experience (4239:004D) come first, each after the page behind it was restored; then the scores, the six ability rows (421D:00BB), the hit points drawn
    // (sub_6E6BB), the psionic points drawn (sub_6E73D), and after the party copy (sub_70314) the armour class (sub_6E7C0) and the damage (421D:004D)
    private void Refresh(bool reroll)
    {
        Screen.SheetPart(CreationSheetPart.GenderAndRace);
        RestrictAlignment(1);
        Screen.SheetPart(CreationSheetPart.Alignment);
        Screen.SheetPart(CreationSheetPart.Classes);
        Screen.SheetPart(CreationSheetPart.Levels);
        Screen.SheetPart(CreationSheetPart.Experience);
        var prime = PrimeCount;
        if (prime != 0)
        {
            for (var stat = 0; stat < 6; stat++)
            {
                ScratchCombat[CombatRecords.Abilities + stat] = (byte)ScoreService(stat, reroll, ScratchCombat[CombatRecords.Abilities + stat], prime);
            }
        }
        Screen.SheetPart(CreationSheetPart.Abilities);
        HitPointRange(reroll);
        if (reroll || EditSlot == NewCharacter)
        {
            SetWord(ScratchCombat, CombatRecords.HitPoints, ReadInt16(Scratch, BaseHitPoints));
        }
        Screen.SheetPart(CreationSheetPart.HitPoints);
        SetPsionicPoints();
        if (reroll || EditSlot == NewCharacter)
        {
            SetWord(ScratchCombat, CombatRecords.PsionicPoints, ReadInt16(Scratch, BasePsionicPoints));
        }
        Screen.SheetPart(CreationSheetPart.PsionicPoints);
        Scratch[BaseArmorClass] = 10;
        if (Scratch[CombatRecords.Race] == CreationRecordLayout.LastRace)
        {
            Scratch[BaseArmorClass] = 5;
        }
        PartyCopy(Selected);
        Screen.SheetPart(CreationSheetPart.ArmourClass);
        Screen.SheetPart(CreationSheetPart.Damage);
        Screen.Changed();
    }

    /// <summary>The psionic points the scores and a psionicist's levels give.</summary>
    // orig: sub_6F389 exe 0x65B39 (matched): +12 = the table byte 38D4:0x11C + constitution (when 15 or more) + 0x124 + intelligence + 0x12C + wisdom;
    // a psionicist class adds ten a level above the first and the 38D4:0x134 byte of the wisdom for each (DS:4984 is the psionicist's level)
    public void SetPsionicPoints()
    {
        int points = 0;
        var constitution = (sbyte)ScratchCombat[CreationRecordLayout.Constitution];
        var intelligence = (sbyte)ScratchCombat[CreationRecordLayout.Intelligence];
        var wisdom = (sbyte)ScratchCombat[CreationRecordLayout.Wisdom];
        if (constitution >= 0xF)
        {
            points += _tables.SByte(CreationTables.Creation, 0x11C + constitution);
        }
        if (intelligence >= 0xF)
        {
            points += _tables.SByte(CreationTables.Creation, 0x124 + intelligence);
        }
        if (wisdom >= 0xF)
        {
            points += _tables.SByte(CreationTables.Creation, 0x12C + wisdom);
        }
        var psionicistSlot = SlotOf(CreationClass.Psionicist);
        if (psionicistSlot >= 0)
        {
            int level = (sbyte)Scratch[CombatRecords.ClassLevels + psionicistSlot];
            points += (level - 1) * 10;
            if (wisdom > 0xF)
            {
                points += (short)(_tables.SByte(CreationTables.Creation, 0x134 + wisdom) * (level - 1));
            }
        }
        SetWord(Scratch, BasePsionicPoints, points);
    }

    // ---- hit points

    /// <summary>
    /// Brings the party slot up to date with the scratch record, adds up the levels and hit dice of the classes (rolling each level's hit points when
    /// asked) and spreads them over the classes; leaves the lowest and highest hit points and the scratch record reloaded from the slot.
    /// </summary>
    // orig: sub_6EE26 exe 0x655D6 (out, low, high, roll): party copy of 3931:025B; its record's +10 = 0; for each class with a level: +0x3F = the level,
    // and for each level 1..n DS:4998 += 1, DS:4996 += 38D4:(0x14A + the scratch class) and with the flag sub_8E7C0 (slot, the party record's class, level); a half-giant (race 5) doubles
    // both; with a class: both divide by the classes and add the constitution bonus (sub_8EAEC), the out word is the slot's hit points; none: 0, 0, 0;
    // then sub_70948 loads the slot's record back into the scratch
    public short HitPointRange(bool roll)
    {
        var slot = Selected;
        var low = 0;
        var high = 0;
        var classes = 0;
        PartyCopy(slot);
        var record = PartyCharacter(slot);
        BinaryPrimitives.WriteInt16LittleEndian(record[MaximumHitPoints..], 0);
        for (var i = 0; i < 3; i++)
        {
            var level = (sbyte)record[CombatRecords.ClassLevels + i];
            record[CreationRecordLayout.HighestLevels + i] = (byte)level;
            if (level == 0)
            {
                continue;
            }
            classes++;
            for (var step = 1; step <= level; step++)
            {
                low++;
                high += _tables.SByte(CreationTables.Creation, 0x14A + (sbyte)Scratch[CombatRecords.ClassIds + i]);
                if (roll)
                {
                    Rules.RollLevelHitPoints(slot, (sbyte)record[CombatRecords.ClassIds + i], step);
                }
            }
        }
        short result;
        if (record[CombatRecords.Race] == CreationRecordLayout.HalfGiantRace)
        {
            low *= 2;
            high *= 2;
        }
        if (classes != 0)
        {
            var bonus = Rules.ConstitutionBonus(slot);
            low = (short)(low / classes) + bonus;
            high = (short)(high / classes) + bonus;
            result = BinaryPrimitives.ReadInt16LittleEndian(record[BaseHitPoints..]);
            SetWord(Scratch, BaseHitPoints, result);
        }
        else
        {
            high = 0;
            low = 0;
            result = 0;
            SetWord(Scratch, BaseHitPoints, 0);
        }
        HitPointsLow = (short)low;
        HitPointsHigh = (short)high;
        LoadScratch(slot, slot);
        return result;
    }

    // ---- the party slot

    /// <summary>
    /// Copies the scratch records to the party slot (a new character is also entered in the catalog), translates the creation classes to the game's,
    /// and recomputes what the record derives: the hit dice, the thri-kreen's differences, the maximum hit points, the to-hit base and the saving
    /// throws.
    /// </summary>
    // orig: sub_70314 exe 0x66AC4 (slot): the sphere index is the first set bit of DS:4982 among 0x80..0x10; an edited character (DS:0E9C) copies to its
    // own slot, a new one sets the catalog cell 3972:0C36 + 3 * slot to (2, slot) and the scratch combat word +4 = slot; each of the three classes
    // becomes 38D4:(0xED + 4 * class + sphere index) in the record of 3931:025B; sub_8EB4F; race 8 sets +0x31 = 4, +0x28 = 0xF, combat +0x1B = 0xF, +0x33 = 4,
    // +0x30 = 1, +0x36 = 1 and any other race +0x33 = 0, +0x30 = 0, +0x36 = 0, +0x2D = 0, +0x31 = 1, +0x28 = 0xC, combat +0x1B = 0xC; +10 = sub_8ED2E;
    // combat +0x1F = sub_8EBD6; sub_8ED5B
    public int PartyCopy(int slot)
    {
        var sphereIndex = 0;
        var probe = 0x80;
        for (var i = 0; i < 4; i++)
        {
            if ((SchoolMask & probe) != 0)
            {
                sphereIndex = i;
                break;
            }
            probe >>= 1;
        }
        int target;
        if (EditSlot != NewCharacter)
        {
            target = EditSlot;
        }
        else
        {
            target = slot;
            _world.Objects.SetEntry(slot, ObjectKind.Combatant, slot);
            SetWord(ScratchCombat, CombatRecords.CharacterIndex, slot);
        }
        Scratch.CopyTo(PartyCharacter(target));
        ScratchCombat.CopyTo(PartyCombat(target));
        var selected = PartyCharacter(Selected);
        for (var i = 0; i < 3; i++)
        {
            var cls = (sbyte)Scratch[CombatRecords.ClassIds + i];
            selected[CombatRecords.ClassIds + i] = _tables.Byte(CreationTables.Creation, 0xED + cls * 4 + sphereIndex);
        }
        Rules.SetBlows(slot);
        var record = PartyCharacter(slot);
        var combat = PartyCombat(slot);
        if (record[CombatRecords.Race] == CreationRecordLayout.LastRace)
        {
            record[CombatRecords.AttackSides] = 4;
            record[CreationRecordLayout.BaseMovement] = ThriKreenMovement;
            combat[CombatRecords.Movement] = ThriKreenMovement;
            record[CombatRecords.AttackSides + 2] = 4;
            record[CombatRecords.AttackDice + 2] = 1;
            record[CombatRecords.AttackBonuses + 2] = 1;
        }
        else
        {
            record[CombatRecords.AttackSides + 2] = 0;
            record[CombatRecords.AttackDice + 2] = 0;
            record[CombatRecords.AttackBonuses + 2] = 0;
            record[CombatRecords.AttackCounts + 2] = 0;
            record[CombatRecords.AttackSides] = 1;
            record[CreationRecordLayout.BaseMovement] = OtherRacesMovement;
            combat[CombatRecords.Movement] = OtherRacesMovement;
        }
        BinaryPrimitives.WriteInt16LittleEndian(record[MaximumHitPoints..], Rules.MaximumHitPointsOf(slot));
        combat[CombatRecords.ToHit] = (byte)Rules.ToHitBase(slot);
        Rules.SetSavingThrows(slot);
        return slot;
    }
}
