using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

// Award: experience points for a party member.
public sealed partial class GameWorld
{
    /// <summary>The combatants and characters the catalog and the combat record may name.</summary>

    private const int StatusField = 73;
    private const int ExperienceField = 41;
    private const int NextExperienceField = 42;
    private const int MaxStatus = 2;
    private const int ExperienceCeiling = 2_000_000_000;

    /// <summary>
    /// Award for one actor: a party member (handle below 4) in a good enough state and on the party's side gains the points
    /// divided among its classes (a signed word divided by the class count); its experience is capped at 2,000,000,000 and
    /// the next-level mark follows it up.
    /// </summary>
    // orig: character_award_experience sub_74BA7 exe 0x6B817 (overlay 22, named symbolic assembly); the class count is
    // sub_8EAA5 exe 0x87535 (far 4312:002F); the object resolution is sub_2D38F exe 0x2278F
    // C: the class count is taken for the actor's handle read as a character index, not for the character its combat record names
    // orig: exe 0x6B8EB..0x6B8F8: out of combat (the word 377E:0019, Registers.InCombat, is 0) the award ends with sub_53177, the thunk of sub_8F24F (ported in CombatEnd.Refresh):
    // the open dialogs end and the party gains the levels its experience has reached (PartyLevelUp.Advance(false)); the native recorded-session stage
    // oracle/contracts/playthrough/cr14-stage06-grate, event 189: the grate's award raises the fourth member's second class to level 4 with its notice
    // DIVERGENCE: a world without the executable's creation tables (a test's) skips the level check, as CombatEnd.Refresh does
    public void AwardExperience(int actor, int amount)
    {
        if ((ushort)actor >= PartyRoster.Size || Resolve((ushort)actor) is not var (combat, character))
        {
            return;
        }
        var layout = Objects.Layout;
        var combatants = Objects.Pool(ObjectKind.Combatant)!;
        var characters = Objects.Pool(ObjectKind.Character)!;
        var combatAt = combat * layout.Stride(ObjectKind.Combatant);
        var characterAt = character * layout.Stride(ObjectKind.Character);
        if ((sbyte)combatants[combatAt + layout.Offset(ObjectKind.Combatant, StatusField)] > MaxStatus
            || (combatants[combatAt + layout.Offset(ObjectKind.Combatant, AllegianceField)] & DarkSun.Core.World.Combat.CombatRecords.PartyAllegiance) == 0)
        {
            return;
        }
        var experience = characters.AsSpan(characterAt + layout.Offset(ObjectKind.Character, ExperienceField));
        var nextExperience = characters.AsSpan(characterAt + layout.Offset(ObjectKind.Character, NextExperienceField));
        var total = unchecked(BinaryPrimitives.ReadInt32LittleEndian(experience) + (short)amount / ClassCount((ushort)actor));
        total = Math.Min(total, ExperienceCeiling);
        if (BinaryPrimitives.ReadInt32LittleEndian(nextExperience) < total)
        {
            BinaryPrimitives.WriteInt32LittleEndian(nextExperience, total);
        }
        BinaryPrimitives.WriteInt32LittleEndian(experience, total);
        if (!Registers.InCombat)
        {
            EndDialogs();
            if (CreationData is not null)
            {
                LevelUp.Advance(false);
            }
        }
    }

    /// <summary>The combat and character records a combatant handle names, when it names both.</summary>
    // orig: sub_2D38F exe 0x2278F (ActorFootprint.Character)
    private (int Combat, int Character)? Resolve(int handle) =>
        Objects.Pool(ObjectKind.Combatant) is not null && Objects.Pool(ObjectKind.Character) is not null
            && ActorFootprint.Character(Objects, handle) is { } character ? (Objects.Entry(handle).Index, character) : null;

    /// <summary>How many classes a character shares experience among: one for a human, else those it has (at least one).</summary>
    // orig: sub_8EAA5 exe 0x87535 (far 4312:002F), indexed by the handle given
    private int ClassCount(int index)
    {
        var stride = Objects.Layout.Stride(ObjectKind.Character);
        return Characters.CharacterRules.ClassCount(Objects.Pool(ObjectKind.Character)!.AsSpan(index * stride, stride));
    }
}
