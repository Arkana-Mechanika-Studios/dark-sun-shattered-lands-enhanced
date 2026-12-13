namespace DarkSun.Core.Audio;

/// <summary>What loading the default music asks of the device: whether it holds a sequence, that sequence's release, the resource read and the new sequence.</summary>
public interface IMusicSlot
{
    /// <summary>Whether the device holds a music sequence (the original's flag byte 3931:02B3).</summary>
    bool HoldsMusic { get; }

    /// <summary>Stops and releases the sequence the device holds.</summary>
    // orig: sub_45A12 exe 0x3AE12
    void ReleaseMusic();

    /// <summary>The bytes of a sequence resource, or null when the archives hold none.</summary>
    // orig: vm_resource_read sub_34AA4 exe 0x29EA4 (into the buffer DS:3D43; the buffer pointer is cleared when the resource is missing)
    byte[]? ReadMusic(string type, int id);

    /// <summary>Makes the read sequence the one the device holds and answers its handle.</summary>
    // orig: sub_42C2D exe 0x3802D (the preparation of sequence 0 of the buffer DS:3D35)
    int CreateMusic(byte[] bytes);
}

/// <summary>The game's default music: the fixed sequence it plays when it cannot play the track asked for.</summary>
public static class DefaultMusic
{
    /// <summary>The resource type of the default sequence.</summary>
    public const string Type = "CSEQ";

    /// <summary>The resource id of the default sequence.</summary>
    public const int Id = 1000;

    /// <summary>The fatal error code when the default sequence is missing.</summary>
    public const int FatalMissing = 0x1E;

    /// <summary>Releases the sequence the device holds, reads the default sequence and makes it the device's.</summary>
    /// <returns>the new sequence's handle (the original keeps it in DS:3D2B)</returns>
    /// <exception cref="SoundFatalException">code 0x1E when the resource is missing (the original prints the message and exits)</exception>
    // orig: sub_464BF exe 0x3B8BF matched (the unpublished byte-exact C reconstruction): the release comes first (with the flag 3931:02B3 set), then the read, then the preparation
    // and the flag set; tests: DifferentialSoundTests (differential sound-v1)
    public static int Load(IMusicSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (slot.HoldsMusic)
        {
            slot.ReleaseMusic();
        }
        var bytes = slot.ReadMusic(Type, Id) ?? throw new SoundFatalException(FatalMissing, "The default music sequence is missing.");
        return slot.CreateMusic(bytes);
    }
}
