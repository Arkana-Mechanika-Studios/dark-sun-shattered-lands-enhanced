namespace DarkSun.Core.Audio;

public sealed partial class SoundEngine
{
    /// <summary>
    /// The sound to take a channel from: the playing voice or sequence-voice sound with the most time left (its length less the time used), the first one on a tie,
    /// among the 182 table entries.
    /// </summary>
    /// <returns>the sound id; 0 when no sound qualifies</returns>
    // orig: sub_424DF exe 0x378DF asm (state 1 and kind 4 or 6; the remaining time is a signed word difference compared with a signed jle against the best so far, which starts at 0)
    // DIVERGENCE: with no qualifying sound the original returns the stale word at bp-2 (its result local is never initialised); 0 is returned.
    public int LongestRemaining()
    {
        var best = 0;
        var chosen = 0;
        for (var id = 0; id < SoundTable.Capacity; id++)
        {
            var slot = Table[id];
            if (slot.State != 1 || (slot.Kind != SoundKind.Voice && slot.Kind != SoundKind.SequenceVoice))
            {
                continue;
            }
            var remaining = (short)(slot.Descriptor.Length - slot.Descriptor.Elapsed);
            if (remaining > best)
            {
                best = remaining;
                chosen = id;
            }
        }
        return chosen;
    }

    /// <summary>
    /// Frees a sound's channel if it holds one: the slot is marked idle, the channel released, the active count reduced, and the time used set to the length so
    /// that no time is left.
    /// </summary>
    /// <param name="sound">the sound id (an index into the table)</param>
    // orig: sub_42462 exe 0x37862 matched
    // DIVERGENCE: the descriptor's first word (the driver handle) is not passed to the release; the host has one device.
    // C: the active count is a 16-bit word and is decremented without a floor.
    public void StopSlot(int sound)
    {
        var slot = Table[sound];
        if (slot.State == 0)
        {
            return;
        }
        slot.State = 0;
        Device.ReleaseChannel(slot.Descriptor.Channel);
        ActiveSounds--;
        slot.Descriptor.Elapsed = slot.Descriptor.Length;
    }
}
