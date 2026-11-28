namespace DarkSun.Core.World;

/// <summary>The gate in front of the sound effects: sound must be on, and so must the sound-effects setting.</summary>
/// <param name="music">the music state, whose enabled flag is the sound gate</param>
public sealed class SoundGate(MusicState music)
{
    /// <summary>The second word the sound trigger is given with every effect.</summary>
    // orig: the long 0x17711770 sub_29C5F passes to sub_41C11 after the sound
    public const int TriggerArgument = 0x17711770;

    /// <summary>Whether sound effects are on (the setting the preferences chunk carries).</summary>
    // orig: word DS:4B5FFA (mechanic_item_N_4b5ffa, file offset 301832)
    // DIVERGENCE: on by default; the host sets it from the sound configuration
    public bool EffectsEnabled { get; set; } = true;

    /// <summary>
    /// Whether an effect should be handed to the sound trigger: sound is on, the sound is not 0xFF (-1, none) and effects are on. The host then plays it with
    /// <see cref="TriggerArgument"/>.
    /// </summary>
    /// <param name="sound">the sound's id; 0xFF means none</param>
    // orig: sub_29C5F exe 0x1F05F matched (sound), which the other segments reach through the far thunk sub_2A703 exe 0x1FB03 (it passes its byte on): the trigger sub_41C11 (exe 0x37011, SoundEngine.Play, the host's to call) is called when DS:1162 is not 0, the sound (a char) is not -1 and DS:4B5FFA is not 0
    // UNVERIFIED: no original case; ported from the matched C
    public bool Play(byte sound) => music.Enabled && (sbyte)sound != -1 && EffectsEnabled;
}
