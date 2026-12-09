namespace DarkSun.Core.Scripting;

/// <summary>The game services scripts call that are neither objects nor the text window.</summary>
public interface IScriptWorld
{
    /// <summary>Whether the game corrects the original's faults (<see cref="GameplayMode.Fixed"/>); a world with no mode plays the original's.</summary>
    bool Fixed => false;

    /// <summary>A request to the game; its low word becomes the accumulator.</summary>
    // orig: far 42E0:0061 (Request's four parameters, the first two as words)
    // UNCERTAIN: the request kinds are not traced yet
    int Request(int kind, int target, int a, int b);

    /// <summary>The distance in tiles from a source to the nearest selected object (999 for none); the nearest becomes
    /// name slot 0x28.</summary>
    // orig: world_get_range far 1A0A:01A0 (exe 0x1F640)
    int GetRange(int source, int selector);

    /// <summary>BindEventTile: the event tile becomes the selected objects' tile (the last one's).</summary>
    // orig: exe 0x1F6F6
    void BindEventTile(int selector);

    /// <summary>NextPartyMember: the party member after a previous one (9999 for the first; 9999 when none is left).</summary>
    // orig: exe 0x1F785
    int NextPartyMember(int previous);

    /// <summary>Registers a trigger in one of the event lists.</summary>
    // orig: the trigger opcodes' inserts (trigger_insert exe 0xCD25 and its variants)
    void RegisterTrigger(TriggerList list, TriggerRegistration trigger);

    /// <summary>Sets the visibility mode of every selected actor's order record to 0 (the actor's other orders stay).</summary>
    // orig: world_clear_los far 1A0A:057C (exe 0x1F97C)
    void ClearVisibility(int selector);

    /// <summary>
    /// Registers an order script for every selected actor: the no-orders script (mode idle) or the visibility script
    /// (mode visibility, with its mode word <paramref name="extra"/> and radius <paramref name="flags"/>).
    /// </summary>
    // orig: actor_write_order_script far 1A0A:05F4 (exe 0x1F9F4)
    void WriteOrderScript(OrderScriptPacket packet, OrderScriptMode mode, int extra, byte flags);

    /// <summary>
    /// Clone: creates up to <paramref name="count"/> actors from a template (a negative external id) around a tile; the
    /// result is how many were created, as the wrapping byte the original sums.
    /// </summary>
    // orig: clone_many near 043D:3457 (sub_17827 exe 0xCC27), called by the Clone handler exe 0xA9C1
    int Clone(int template, int count, int tileX, int tileY, int placementClass, int search);

    // orig: far 1A0A:00A5
    void PassTime(int amount);

    /// <summary>
    /// Gives every actor a selector names an order (kind, then two operands: a target or a tile) and plans its route at once
    /// outside combat. Hunt, Flee, Follow, Go, GoToTile and Wait all issue through it.
    /// </summary>
    // orig: actor_issue_order far 1A0A:03CA (exe 0x1F86A), which the Wait opcode calls with the selector, 0x11, 0 and 0
    void IssueOrder(int selector, int kind, int first, int second);

    /// <summary>The kind of an actor slot's order as a byte (ReadOrderKind); 0 for a slot above 47.</summary>
    // orig: sub_2A44A far 1A0A:03AA (exe 0x1F84A)
    int ReadOrderKind(int slot);

    /// <summary>
    /// Teleport: moves the actor a selector names (an actor handle, or every actor with an external id) to a tile of a region; the
    /// last attempt's result byte, or null when the selector named nobody.
    /// </summary>
    // orig: the Teleport handler exe 0xB67E calling actor_teleport far 4251:00A7 (exe 0x6AA8F) with a post-placement service of 0
    int? Teleport(int selector, int region, int tileX, int tileY, int search);

    /// <summary>Teleport with the party selector: the whole party to a tile; the result byte.</summary>
    // orig: actor_teleport_party far 4251:00AC (exe 0x6AC07)
    int TeleportParty(int region, int tileX, int tileY);

    // orig: far 1A0A:0663
    void Sound(int sound);

    // orig: far 1A0A:0672
    void Music(int music);

    /// <summary>Starts a fight (the script stops after it).</summary>
    // orig: far 4251:006B (called with the words at 377E:001B and 377E:001D)
    void Fight();

    /// <summary>
    /// LineOfSight: 1 when some object a selector names, other than the source, is within a radius (tiles) of it with nothing in the
    /// way, else 0; the last such object becomes name slot 0x28.
    /// </summary>
    // orig: sub_2A153 far 1A0A:00B3 (exe 0x1F553, matched C); the LineOfSight handler exe 0xA5F4 passes P0, P1 and P2 as a byte
    int LineOfSight(int source, int selector, int radius);

    /// <summary>StoryStatus: the status the game recorded for a story character id (8 for an id it has none for).</summary>
    // orig: sub_2A356 far 1A0A:0356 (exe 0x1F756, matched C)
    int RecordedStatus(int id);

    /// <summary>Award: gives one party member experience points (a signed word, shared among its classes).</summary>
    // orig: character_award_experience sub_74BA7 far 4251:005C (exe 0x6B817), called with the member and the amount
    void AwardExperience(int actor, int amount);

    /// <summary>
    /// Give: moves up to a count of the items with an id (0x7FFF: any) from the first object the last selector names to the first one
    /// the third names; the answer is how many moved. With no receiver (9999) they are destroyed, with no giver made.
    /// </summary>
    // orig: sub_744D3 exe 0x6B143 via sub_744B1 far 4251:0070 (the Give handler exe 0xADCE passes P0, P1, P2, P3 as words and -2)
    int Give(int count, int item, int receiver, int giver);

    /// <summary>
    /// NextHeldItem: the next item an object holds after the one last found for it, as a handle in the reference register (name slot
    /// 0x2B); 9999 for none. A second argument of 9999 starts the walk again.
    /// </summary>
    // orig: sub_2C6BE far 1A0A:261E (exe 0x21ABE)
    int NextThing(int container, int previous);

    /// <summary>
    /// Shop: opens the selected party member's character inventory with the object a selector names as the counterpart (nothing opens when the selector
    /// names no object).
    /// </summary>
    // orig: the service the Shop handler calls with its operand (sub_74012, ported as ShopEntry.Open)
    void Shop(int selector) => throw new ScriptUnsupportedException("The Shop service is not wired in this world.");

    /// <summary>
    /// RollSkill: one skill roll of an actor against a difficulty (0 to 3: the bonus 20, 0, -10, -20) and a skill; 1 for a success, else 0.
    /// </summary>
    // orig: sub_73D7C far 4251:008E (exe 0x6A9EC), called by the RollSkill handler exe 0xB367 with the three parameters' low words
    int SkillRoll(int actor, int difficulty, int skill) =>
        throw new ScriptUnsupportedException("RollSkill needs the characters of a loaded game.");

    /// <summary>
    /// RollAbility: one roll against an ability score of an actor, made easier or harder by a difficulty (0 to 3: the modifier 5, 0, -5, -10);
    /// 1 for a success, else 0.
    /// </summary>
    // orig: sub_73DBD far 4251:0093 (exe 0x6AA2D), called by the RollAbility handler exe 0xB413 with the three parameters' low words
    int StatRoll(int actor, int difficulty, int ability) =>
        throw new ScriptUnsupportedException("RollAbility needs the characters of a loaded game.");

    /// <summary>
    /// Drop: puts up to a count of the items with an id (0x7FFF: any) that the actors a selector names carry on the ground, where each
    /// actor (or the selected party actor for a party member) stands; 1 when the count was met, else 0.
    /// </summary>
    // orig: sub_73AB0 far 4251:0066 (exe 0x6A720), called by the Drop handler exe 0xAA75 with the three parameters' low words
    int Drop(int count, int item, int selector) =>
        throw new ScriptUnsupportedException("Drop needs the objects of a loaded game.");

    /// <summary>AdjustMoney: adds an amount, negative to take, to the party's money.</summary>
    // orig: sub_2C996 far 1A0A:28F6 (exe 0x21D96, WorldRegisters.AddMoney), called by the AdjustMoney handler exe 0xBC94 with the evaluated expression
    void ChangeMoney(int amount) =>
        throw new ScriptUnsupportedException("AdjustMoney needs the party of a loaded game.");

    /// <summary>Damage: the object a selector names (a handle, or an external id when negative) takes a fixed amount of damage.</summary>
    // orig: sub_749EA far 4251:0039 (exe 0x6B65A, ScriptDamage.Apply), chosen by sub_15136 (exe 0xA536) with the selector's low word, the second parameter's low word and 0
    void Damage(int selector, int damage) =>
        throw new ScriptUnsupportedException("Damage needs the objects of a loaded game.");

    /// <summary>DamagePercent: the creature a selector names (a handle, or an external id when negative) loses a percentage of its hit points.</summary>
    // orig: sub_74A82 far 4251:003E (exe 0x6B6F2, PercentDamage.Apply), chosen by sub_15136 (exe 0xA536) with the selector's low word, the second parameter's low word and 0
    void PercentDamage(int selector, int percent) =>
        throw new ScriptUnsupportedException("DamagePercent needs the objects of a loaded game.");

    /// <summary>
    /// Take: moves up to a count of the items with an id (0x7FFF: any) from a character to a receiver; the answer is how many moved (a word). A party
    /// member gives through the guest first.
    /// </summary>
    // orig: sub_7445D far 4251:00A2 (exe 0x6B0CD), called by the Take handler exe 0xB5B9 with the count, the item, the giver and the receiver as words
    int Take(int count, int item, int giver, int receiver) =>
        throw new ScriptUnsupportedException("Take needs the characters of a loaded game.");

    /// <summary>A text or question window opens (the world is suspended behind it).</summary>
    // orig: sub_84F23 exe 0x7CE83 and its callers
    void OpenDialog(DialogKind kind)
    {
    }

    /// <summary>A text or question window is answered or dismissed.</summary>
    // orig: sub_856C0 exe 0x7D620 and sub_856F5 exe 0x7D655
    void CloseDialog(DialogKind kind)
    {
    }

    /// <summary>The dispatcher's trace hook, called with every opcode up to 0x80 before its handler runs.</summary>
    // C: the original's hook is the fragment 1A0A:2D80 (GameWorld.TraceOpcode), reached only through vm_trace_hook
    void TraceOpcode(byte opcode)
    {
    }
}

/// <summary>The windows that suspend the world while they wait for the player.</summary>
public enum DialogKind
{
    /// <summary>The page "END" shows: the text waits for the player to dismiss it.</summary>
    Text,

    /// <summary>A menu choice, Continue or yes/no (the same service command).</summary>
    Menu,

    /// <summary>The ReadText dialog; it also resumes the world when it closes.</summary>
    String,

    /// <summary>The text "CLOSE": all windows close and the world resumes.</summary>
    Close,
}

/// <summary>Everything outside the machine that scripts reach.</summary>
/// <param name="Rand">the C library's rand(): 0..32767</param>
public sealed record ScriptHost(IScriptNames Names, IScriptObjects Objects, IScriptText Text, IScriptWorld World, Func<int> Rand)
{
    /// <summary>The text window, wrapped so that every window it opens suspends the world as the original's does.</summary>
    public IScriptText Text { get; init; } = Text is DialogText ? Text : new DialogText(Text, World);
}
