using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>The slow recovery of the party's hit and psionic points as the game's time passes outside rests.</summary>
public sealed class PassiveRegeneration(GameWorld world)
{
    private const int Interval = 300;
    private const int CombatSize = 58;
    private const int CharacterSize = 71;
    private const int CharacterMaxHitPoints = 8;
    private const int CharacterMaxPsionicPoints = 12;
    private const int RankThreshold = 20;
    private const int RankAt = 36;

    /// <summary>The game time at which the points were last topped up.</summary>
    // orig: dword DS:1654 (in no save block): save_restore_bank (the unpublished byte-exact C reconstruction) sets it to the game time 3781:035B after its reads, loaded or not
    // (LoadRebuild.RestoreTail); the native regeneration stages read it equal to the game time right after the cold load (58512 in regen02-n2 and regen21-n2)
    public int LastTime { get; set; }

    /// <summary>
    /// When more than 300 time units have passed since the last top-up, each party handle that is a combatant gains elapsed / 300 psionic
    /// points (to its maximum), and a member whose rank byte is 20 or more as many hit points too (to its maximum); the clock is stored.
    /// </summary>
    // orig: sub_2D3E5 exe 0x227E5 (matched C, seg 1a0a): the time is the dword 3781:035B (the game time, Registers.Time), compared as a signed long
    // with the stored one; the records are the 58-byte combat record (+0 hit points, +2 psionic points, +36 the byte tested) and the 71-byte
    // character record (+8 and +12 the maxima) numbered 0 to 3 by the handle itself, not through the catalog's index
    // C: the difference of the two clocks is a 32-bit long; it is divided as an unsigned long and added as a word; the rank byte is a signed
    // char and the comparison with the maximum a signed word compare
    public void Tick()
    {
        var now = world.Registers.Time;
        var elapsed = unchecked(now - LastTime);
        if (elapsed <= Interval)
        {
            return;
        }
        var gain = (int)((uint)elapsed / Interval);
        var objects = world.Objects;
        var combat = objects.Pool(ObjectKind.Combatant);
        var characters = objects.Pool(ObjectKind.Character);
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            if (objects.Entry(member).Kind != ObjectKind.Combatant)
            {
                continue;
            }
            // DIVERGENCE: a world with neither pool has nothing to heal
            if (combat is null || characters is null)
            {
                break;
            }
            var record = combat.AsSpan(member * CombatSize, CombatSize);
            var character = characters.AsSpan(member * CharacterSize, CharacterSize);
            Raise(record, CombatRecords.PsionicPoints, gain, BinaryPrimitives.ReadInt16LittleEndian(character[CharacterMaxPsionicPoints..]));
            if ((sbyte)record[RankAt] >= RankThreshold)
            {
                Raise(record, CombatRecords.HitPoints, gain, BinaryPrimitives.ReadInt16LittleEndian(character[CharacterMaxHitPoints..]));
            }
        }
        LastTime = now;
    }

    // C: `_main` calls it on every pass of its loop, right after the idle pump sub_27661 (GameSession.RunFrame). The native regeneration stage regen02-n2
    // (oracle/contracts/sweeps/regenerations: ten 4096-tick frames, each followed by this call) tops up one psionic point per member at its fifth and
    // tenth pass (the game time 320 past the last top-up, DS:1654 then the time) and the C# replays it equal
    private static void Raise(Span<byte> record, int offset, int gain, short maximum)
    {
        var points = (short)(BinaryPrimitives.ReadInt16LittleEndian(record[offset..]) + (short)gain);
        BinaryPrimitives.WriteInt16LittleEndian(record[offset..], points > maximum ? maximum : points);
    }
}

// The world's passive regeneration.
public sealed partial class GameWorld
{
    private PassiveRegeneration? _regeneration;

    /// <summary>The slow recovery of the party's points between rests, which the main loop runs on every pass.</summary>
    public PassiveRegeneration Regeneration => _regeneration ??= new PassiveRegeneration(this);
}
