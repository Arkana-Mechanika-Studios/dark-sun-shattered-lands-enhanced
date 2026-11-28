using DarkSun.Core.World;

namespace DarkSun.Core.Audio;

public sealed partial class SoundEngine
{
    /// <summary>The slot number that stands for every effect slot.</summary>
    public const int AllEffects = -1;


    /// <summary>The effect slots.</summary>
    public EffectSlotTable Effects { get; } = new();

    /// <summary>How many effect slots hold a channel now (a word; the rules below do not floor it in every path).</summary>
    // orig: word 3931:02CF (the count sub_41ADC reduces; it is not the count of <see cref="ActiveSounds"/>, 3931:02B7)
    public short ActiveEffects { get; set; }

    /// <summary>
    /// Stops an effect slot, or all of them: the channel is released and the slot marked as holding none, and a linked slot with a channel is stopped with it. Does
    /// nothing for descriptor id 0x71, device states 2 and 5, and device types 0 and 3.
    /// </summary>
    /// <param name="slot">the slot index, or <see cref="AllEffects"/> (-1)</param>
    // orig: sub_41ADC exe 0x36EDC matched
    // C: the slot is a 16-bit word; only -1 means all; stopping all lowers the count of active effects for each slot that held a channel without any floor, while stopping
    // one slot floors the count at 0; the link is followed one step.
    public void StopEffects(int slot)
    {
        if (Music.DeviceDescriptor == MusicDriver.RefusingDevice || Music.DeviceState is SoundMode.RefusingSounds or SoundMode.Disabled || Info.Type == NoDevice || Info.Type == RolandDeviceType)
        {
            return;
        }
        slot = (short)slot;
        if (slot == AllEffects)
        {
            for (var i = 0; i < EffectSlotTable.Capacity; i++)
            {
                if (Effects[i].Channel != EffectSlot.NoChannel)
                {
                    Device.ReleaseChannel(Effects[i].Channel);
                    Effects[i].Channel = EffectSlot.NoChannel;
                    ActiveEffects--;
                }
            }
            return;
        }
        var effect = Effects[slot];
        if (effect.Channel == EffectSlot.NoChannel)
        {
            return;
        }
        ReleaseEffect(effect);
        if (effect.Link != 0 && Effects[effect.Link].Channel != EffectSlot.NoChannel)
        {
            ReleaseEffect(Effects[effect.Link]);
        }
    }

    // releases the slot's channel, lowers the count of active effects if it is above 0, and marks the slot as holding none
    private void ReleaseEffect(EffectSlot effect)
    {
        Device.ReleaseChannel(effect.Channel);
        if (ActiveEffects > 0)
        {
            ActiveEffects--;
        }
        effect.Channel = EffectSlot.NoChannel;
    }
}
