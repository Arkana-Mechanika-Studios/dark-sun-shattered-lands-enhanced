using System.Buffers.Binary;
using DarkSun.Core.Audio;

namespace DarkSun.Core.World;

/// <summary>
/// The preferences record PREF/100 (11 bytes) a game keeps in its saved-characters archive CHARSAVE.GFF, which the load reads after a saved game: the difficulty and the combat
/// animation mode are the cells the options window changes.
/// </summary>
// orig: sub_7D09B (the load: vm_resource_read PREF 100, found in the open archives, CHARSAVE.GFF among them) and sub_7CF7B (the save writes it); the record is
// DS:11AE (word, the difficulty), DS:232E..2330 (three bytes), 4B5F:FA (the music and effects settings), DS:11AA and DS:11AC (words; 11AC is the combat animation mode, the maintainers' notes (not published))
// The recorded-session recordings carry it: the start CHARSAVE.GFF of stage 2 holds 01 00 64 3F 64 00 00 00 00 01 00 (Normal, animations on), those of stages 3 and 4 hold 00 00 64 3F 64 01 00 01 00 00 00
// (Easy, animations off), which is where the original process of a stage gets the options of the previous stage
// The sound cells (the volumes, the slider and both toggles) go to the session's AudioSettings.Restore when the caller has one; the music and effects toggles were
// missing until 2026-11-22, when the recorded sessions' desert recordings showed the original loading them off (music slot 255) where the C# kept its defaults (on, slot 18)
public static class SavedPreferences
{
    /// <summary>The bytes of the record.</summary>
    public const int Length = 11;

    private const int DifficultyAt = 0;
    private const int VolumeAt = 2;
    private const int EffectsVolumeAt = 3;
    private const int SliderAt = 4;
    private const int EffectsAt = 5;
    private const int MusicAt = 7;
    private const int AnimationsAt = 9;

    /// <summary>
    /// The record a save writes: the world's difficulty and animation mode and, when given, the session's sound settings (without them those bytes are 0).
    /// </summary>
    // orig: the frame sub_7CF7B builds: DS:11AE (word), DS:232E, DS:232F, DS:2330, 4B5F:FA (word), DS:11AA (word), DS:11AC (word)
    public static byte[] Build(GameWorld world, AudioSettings? audio = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        var frame = new byte[Length];
        BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(DifficultyAt), (short)world.Difficulty);
        if (audio is not null)
        {
            frame[VolumeAt] = audio.Volume;
            frame[EffectsVolumeAt] = audio.EffectsVolume;
            frame[SliderAt] = audio.SliderPosition;
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(EffectsAt), audio.SoundSetting);
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(MusicAt), audio.MusicSetting);
        }
        BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(AnimationsAt), world.CombatState.AnimationMode);
        return frame;
    }

    /// <summary>Applies a record to a world and, when given, to the session's sound settings; a shorter frame changes nothing.</summary>
    public static void Apply(GameWorld world, ReadOnlySpan<byte> frame, AudioSettings? audio = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (frame.Length < Length)
        {
            return;
        }
        world.Difficulty = BinaryPrimitives.ReadInt16LittleEndian(frame[DifficultyAt..]);
        world.CombatState.AnimationMode = BinaryPrimitives.ReadInt16LittleEndian(frame[AnimationsAt..]);
        audio?.Restore(frame[VolumeAt], frame[EffectsVolumeAt], frame[SliderAt], BinaryPrimitives.ReadInt16LittleEndian(frame[EffectsAt..]),
            BinaryPrimitives.ReadInt16LittleEndian(frame[MusicAt..]));
    }
}
