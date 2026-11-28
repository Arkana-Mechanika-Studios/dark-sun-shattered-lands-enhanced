namespace DarkSun.Core.Audio;

/// <summary>
/// One of the effect slots: a sound effect that holds a MIDI channel (and, linked to it, the channel of a second voice). The record is 20 bytes of words in the
/// original; only the fields the ported rules read are modelled.
/// </summary>
// orig: a 20-byte record of the table at DS:16D4 (nine records); +0 the locked channel, +14 the index of the linked slot
// (the record is read by sub_41ADC, StopEffects)
// UNCERTAIN: the names. The table is set up by the sound trigger (SoundEngine.Start, sub_41C93) and its channel set-up, which lock a channel per voice, load the
// timbre and send the note; the other words of the record (note, velocity, bank, patch, volume, balance, pitch bend) are modelled with those routines.
// (The routine at exe 0x3681B is not that set-up: it is the sound mode setter, SoundEngine.SetSoundMode.)
public sealed class EffectSlot
{
    /// <summary>The channel value of a slot that holds none (one above the 16 MIDI channels).</summary>
    public const short NoChannel = 0x11;

    /// <summary>The MIDI channel the slot has locked, or <see cref="NoChannel"/>.</summary>
    // orig: word +0
    public short Channel { get; set; } = NoChannel;

    /// <summary>The index of the slot that plays with this one (its second voice); 0 for none.</summary>
    // orig: word +14 (DS:16E2 + 20 * slot)
    public short Link { get; set; }
}

/// <summary>The effect slots.</summary>
// orig: DS:16D4, nine records of 20 bytes (the loop of sub_41ADC for slot -1 runs 0..8)
// DIVERGENCE: a slot index outside the table throws where the original reads whatever lies there.
public sealed class EffectSlotTable
{
    /// <summary>The number of slots.</summary>
    public const int Capacity = 9;

    private readonly EffectSlot[] _slots = new EffectSlot[Capacity];

    /// <summary>A table whose slots hold no channel.</summary>
    public EffectSlotTable()
    {
        for (var i = 0; i < Capacity; i++)
        {
            _slots[i] = new EffectSlot();
        }
    }

    /// <summary>The slot at an index.</summary>
    public EffectSlot this[int index] => _slots[index];
}
