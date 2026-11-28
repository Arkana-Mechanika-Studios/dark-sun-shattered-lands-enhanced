using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>
/// The story fight: four creatures stand beside the selected party member, the party is made ready and the world prepares for
/// combat; and the companion that ends it by taking the creatures off the map again.
/// </summary>
// orig: Request 14 sub_88B59 exe 0x80F19 (matched) and its companion sub_88D1C exe 0x810DC (matched); the spawn sub_88E05 exe 0x811C5
// is StoryActors; tests: StoryEncounterTests
public sealed class StoryEncounter(GameWorld world, StoryActors spawns)
{
    private const int LeaderTemplate = -296;
    private const int SecondTemplate = -171;
    private const int GuardTemplate = -269;
    private const int StoryAllegiance = 2;
    private const int StoryPartyAllegiance = 4;
    private const int CombatMarker = 35;
    private const int CharacterMarker = 39;
    private const int CharacterState = 28;
    private const byte LeaderMarker = 0x19;
    private const byte CharacterMarkerValue = 0xFD;
    private const byte CharacterStateValue = 0x19;

    /// <summary>
    /// Removes an actor's visible object: the visible index, the mode and the flags the original passes.
    /// </summary>
    // orig: sub_2E839 exe 0x23C39 (the companion passes mode 1 and flags 1)
    // GameWorld.Story sets it to GameWorld.Removal; a bare encounter stops with ScriptUnsupportedException
    public Action<int, int, uint> Remove { get; set; } = (_, _, _) =>
        throw new ScriptUnsupportedException("Removing a visible object (exe 0x23C39) is not ported.");

    /// <summary>
    /// Request 14: closes the text window, puts the four story creatures at the selected member's tile (offsets from it), marks the
    /// first one and its character, makes all four party combat records allegiance 4, centres the view on the first creature
    /// and prepares combat there.
    /// </summary>
    // orig: sub_88B59 exe 0x80F19: sub_856F5, four sub_88E05, the combat and character bytes, sub_293EF(first, 1), sub_73A4B(first's tile)
    // C: the unsigned tile of the selected name's cached position is offset in 16 bits; when the first spawn fails (9999) nothing
    // guards the camera and the combat tile, which read the actor table at 9999 (a fatal error here)
    public void Begin()
    {
        world.EndDialogs();
        world.MovementHost.PrepareTeleport();
        var (selectedX, selectedY) = world.Actors.CachedPosition(world.Registers.SelectedActor);
        var tileX = selectedX >> 4;
        var tileY = selectedY >> 4;
        var first = spawns.Spawn(LeaderTemplate, (short)(tileX - 3), (short)(tileY + 0x12), CombatRecords.PartyAllegiance);
        if (first != ObjectStore.NoObject && world.Objects.Entry(first).Kind == ObjectKind.Combatant)
        {
            MarkFirst(first);
        }
        spawns.Spawn(SecondTemplate, (short)(tileX + 3), (short)(tileY + 0x12), StoryAllegiance);
        spawns.Spawn(GuardTemplate, (short)(tileX + 3), (short)(tileY + 0x10), StoryAllegiance);
        spawns.Spawn(GuardTemplate, (short)(tileX + 3), (short)(tileY + 0x14), StoryAllegiance);
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            SetCombatByte(member, CombatRecords.Allegiance, StoryPartyAllegiance);
        }
        world.Engine.View.CenterOn(first, 1);
        var (x, y) = world.Actors.CachedPosition(first);
        world.Combat.Prepare(x >> 4, y >> 4);
    }

    /// <summary>
    /// The companion: when the selected member's combat record (indexed directly) has allegiance 4, the party goes back to
    /// allegiance 1, the view centres on the selected member and every creature of the three story templates is removed.
    /// </summary>
    // orig: sub_88D1C exe 0x810DC
    // C: the allegiance test indexes the combat pool by the selected name, not through the catalog
    public void End()
    {
        var selected = (short)world.Registers.SelectedActor;
        if (CombatByte(selected, CombatRecords.Allegiance) != StoryPartyAllegiance)
        {
            return;
        }
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            SetCombatByte(member, CombatRecords.Allegiance, CombatRecords.PartyAllegiance);
        }
        world.Engine.View.CenterOn(selected, 1);
        foreach (var template in new[] { LeaderTemplate, SecondTemplate, GuardTemplate })
        {
            var cursor = 0;
            int actor;
            while ((actor = world.Objects.Next(ref cursor, template)) != ObjectStore.NoObject)
            {
                Remove(world.Actors.VisibleIndex(actor), 1, 1);
            }
        }
    }

    private void MarkFirst(int actor)
    {
        var (_, index) = world.Objects.Entry(actor);
        var combat = Pool(ObjectKind.Combatant);
        var at = index * world.Objects.Layout.Stride(ObjectKind.Combatant);
        combat[at + CombatMarker] = LeaderMarker;
        combat[at + CombatRecords.Allegiance] = 1;
        var character = BitConverter.ToUInt16(combat, at + CombatRecords.CharacterIndex);
        if (character < ObjectStore.NoObject)
        {
            var record = Pool(ObjectKind.Character);
            var characterAt = character * world.Objects.Layout.Stride(ObjectKind.Character);
            record[characterAt + CharacterMarker] = CharacterMarkerValue;
            record[characterAt + CharacterState] = CharacterStateValue;
        }
    }

    private byte CombatByte(int index, int offset) => Pool(ObjectKind.Combatant)[index * world.Objects.Layout.Stride(ObjectKind.Combatant) + offset];

    private void SetCombatByte(int index, int offset, byte value) =>
        Pool(ObjectKind.Combatant)[index * world.Objects.Layout.Stride(ObjectKind.Combatant) + offset] = value;

    private byte[] Pool(ObjectKind kind) => world.Objects.Pool(kind) ?? throw new ScriptUnsupportedException($"The {kind} pool is not loaded.");
}
