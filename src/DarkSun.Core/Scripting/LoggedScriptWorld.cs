namespace DarkSun.Core.Scripting;

/// <summary>
/// The world services' stand-in for hosts without a loaded game: PassTime, Sound, Music and Fight are only logged, every other service
/// stops the script with <see cref="ScriptUnsupportedException"/>.
/// </summary>
public sealed class LoggedScriptWorld(Action<string> log) : IScriptWorld
{
    /// <inheritdoc/>
    public int Request(int kind, int target, int a, int b) =>
        throw new ScriptUnsupportedException($"Request {kind} is not ported yet.");

    /// <inheritdoc/>
    public int GetRange(int source, int selector) =>
        throw new ScriptUnsupportedException("GetRange needs the actors of a loaded game.");

    /// <inheritdoc/>
    public void BindEventTile(int selector) => throw new ScriptUnsupportedException("BindEventTile needs the actors of a loaded game.");

    /// <inheritdoc/>
    public int NextPartyMember(int previous) => throw new ScriptUnsupportedException("NextPartyMember needs the party of a loaded game.");

    /// <inheritdoc/>
    public void RegisterTrigger(TriggerList list, TriggerRegistration trigger) =>
        throw new ScriptUnsupportedException("Triggers need the world of a loaded game.");

    /// <inheritdoc/>
    public void ClearVisibility(int selector) =>
        throw new ScriptUnsupportedException("ClearVisibility needs the actors of a loaded game.");

    /// <inheritdoc/>
    public void WriteOrderScript(OrderScriptPacket packet, OrderScriptMode mode, int extra, byte flags) =>
        throw new ScriptUnsupportedException("Order scripts need the actors of a loaded game.");

    /// <inheritdoc/>
    public int Clone(int template, int count, int tileX, int tileY, int placementClass, int search) =>
        throw new ScriptUnsupportedException("Clone needs the actors of a loaded game.");

    /// <inheritdoc/>
    public void PassTime(int amount) => log($"time passes: {amount}");

    /// <inheritdoc/>
    public void IssueOrder(int selector, int kind, int first, int second) =>
        throw new ScriptUnsupportedException("Orders need the actors of a loaded game.");

    /// <inheritdoc/>
    public int ReadOrderKind(int slot) => throw new ScriptUnsupportedException("ReadOrderKind needs the actors of a loaded game.");

    /// <inheritdoc/>
    public int? Teleport(int selector, int region, int tileX, int tileY, int search) =>
        throw new ScriptUnsupportedException("Teleport needs the actors of a loaded game.");

    /// <inheritdoc/>
    public int TeleportParty(int region, int tileX, int tileY) =>
        throw new ScriptUnsupportedException("Teleport needs the actors of a loaded game.");

    /// <summary>Where the Sound opcode's effect goes once a host has a sound to play it (it is logged until then).</summary>
    public Action<int>? SoundOut { get; set; }

    /// <summary>Where the Music opcode's start of a music goes once a host has a sound to play it (it is logged until then).</summary>
    public Action<int>? MusicOut { get; set; }

    /// <inheritdoc/>
    public void Sound(int sound)
    {
        log($"sound {sound}");
        SoundOut?.Invoke(sound);
    }

    /// <inheritdoc/>
    public void Music(int music)
    {
        log($"music {music}");
        MusicOut?.Invoke(music);
    }

    /// <inheritdoc/>
    public void Fight() => log("fight");

    /// <inheritdoc/>
    public int LineOfSight(int source, int selector, int radius) =>
        throw new ScriptUnsupportedException("LineOfSight needs the actors of a loaded game.");

    /// <inheritdoc/>
    public int RecordedStatus(int id) =>
        throw new ScriptUnsupportedException("StoryStatus needs the game's status table.");

    /// <inheritdoc/>
    public void AwardExperience(int actor, int amount) =>
        throw new ScriptUnsupportedException("Award needs the characters of a loaded game.");

    /// <inheritdoc/>
    public int Give(int count, int item, int receiver, int giver) =>
        throw new ScriptUnsupportedException("Give needs the objects of a loaded game.");

    /// <inheritdoc/>
    public int NextThing(int container, int previous) =>
        throw new ScriptUnsupportedException("NextHeldItem needs the objects of a loaded game.");
}
