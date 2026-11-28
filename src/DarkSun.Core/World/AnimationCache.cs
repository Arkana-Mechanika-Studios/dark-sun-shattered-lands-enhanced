using System.Buffers.Binary;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>The two words that switch animation on: whether commands can be selected, and whether resources are loaded.</summary>
// orig: words DS:1F80 and DS:1F82
public interface IAnimationGates
{
    bool CommandsEnabled { get; }

    bool ResourcesEnabled { get; }
}

/// <summary>
/// The cache of animation resources: 64 slots, each a count of the actors using it, the resource it holds and the command
/// stream; the 72-byte selector table of every slot lives apart. An actor names its animation by slot.
/// </summary>
// orig: acquire sub_2F930 exe 0x24D30 (named symbolic assembly) and release sub_2FAF7 exe 0x24EF7 (matched), the slot table
// DS:6450 (64 nine-byte records) and the selector table DS:57CC; the maintainers' notes (not published); tests: ActorCreationReplayTests
public sealed class AnimationCache
{
    private readonly IResourceSource resources;
    private readonly IAnimationGates gates;

    /// <summary>A cache over a resource source; the actor animations (when those are the gates) use it from then on to materialize and step.</summary>
    public AnimationCache(IResourceSource resources, IAnimationGates gates)
    {
        (this.resources, this.gates) = (resources, gates);
        if (gates is ActorAnimations animations)
        {
            animations.Cache = this;
        }
    }

    public const int Slots = 64;
    public const int HeaderSize = 72;

    /// <summary>The slot argument that asks for an automatic choice, and the result for no animation.</summary>
    public const short Automatic = short.MinValue;

    private const byte Saturated = 0xFF;

    private readonly byte[] _references = new byte[Slots];
    private readonly ushort[] _resource = new ushort[Slots];
    private readonly byte[]?[] _commands = new byte[]?[Slots];
    private readonly ushort[] _commandCount = new ushort[Slots];
    private readonly byte[] _headers = new byte[Slots * HeaderSize];

    /// <summary>The selector tables of all slots: 72 bytes each, the first words select the animations an actor can run.</summary>
    // orig: the far allocation DS:57CC
    public byte[] Headers => _headers;

    public int References(int slot) => _references[slot];

    public int Resource(int slot) => _resource[slot];

    /// <summary>The slot's command stream, or null when it holds none.</summary>
    public byte[]? Commands(int slot) => _commands[slot];

    /// <summary>The number of commands (eight bytes each) in the slot's stream.</summary>
    public int CommandCount(int slot) => _commandCount[slot];

    /// <summary>The selector word of a slot at an entry: the command an actor in a given state runs.</summary>
    // orig: the 72-byte rows of the far table DS:57CC, read at slot * 72 + entry * 2
    public ushort Selector(int slot, int entry) => BinaryPrimitives.ReadUInt16LittleEndian(_headers.AsSpan(slot * HeaderSize + entry * 2));

    /// <summary>Puts a slot in a given state (a restored game's, or a replay's).</summary>
    internal void Set(int slot, byte references, ushort resource, byte[]? commands, ushort commandCount) =>
        (_references[slot], _resource[slot], _commands[slot], _commandCount[slot]) = (references, resource, commands, commandCount);

    /// <summary>
    /// The slot that holds an animation resource, loading it when no slot does. A slot that holds the resource is shared, and its
    /// count rises (a count at 255 refuses); otherwise the last unused slot is taken (or the one asked for, which is overwritten
    /// whatever uses it). Fails with the resource's negation (0x8000 for resource 0) when the cache is off, no slot is free, the
    /// resource is missing or too big, or it cannot be read; the actor then keeps the negation as a deferred animation.
    /// </summary>
    // orig: sub_2F930 exe 0x24D30
    // C: the failures after the slot was chosen keep what they changed: a size query that works but a read that does not leaves
    // the slot's resource and count raised and its stream freed
    // DIVERGENCE: a resource larger than 32,767 bytes is fatal (the original's sizes are 16-bit) and one shorter than the selector
    // table fails; the allocations cannot fail here
    public short Acquire(ushort resource, short slot = Automatic)
    {
        if (!gates.CommandsEnabled || !gates.ResourcesEnabled)
        {
            return Failure(resource);
        }
        if (slot == Automatic)
        {
            for (var candidate = 0; candidate < Slots; candidate++)
            {
                if (_resource[candidate] == resource)
                {
                    if (_references[candidate] == Saturated)
                    {
                        return Failure(resource);
                    }
                    _references[candidate]++;
                    return (short)candidate;
                }
                if (_references[candidate] == 0)
                {
                    slot = (short)candidate;
                }
            }
        }
        if (slot == Automatic)
        {
            return Failure(resource);
        }
        _commands[slot] = null;
        if (resources.Read(ResourceKind.Animation, resource) is not { } bytes || bytes.Length < HeaderSize)
        {
            return Failure(resource);
        }
        if (bytes.Length > short.MaxValue)
        {
            throw new ScriptFatalException($"Animation resource {resource} has {bytes.Length} bytes, more than the original's 16-bit sizes hold.");
        }
        _resource[slot] = resource;
        _references[slot]++;
        bytes.AsSpan(0, HeaderSize).CopyTo(_headers.AsSpan(slot * HeaderSize));
        _commands[slot] = bytes[HeaderSize..];
        _commandCount[slot] = (ushort)((bytes.Length - HeaderSize) >> 3);
        return slot;
    }

    /// <summary>Empties the cache: every slot, and the selector tables, are zero.</summary>
    // orig: sub_2E0E8 exe 0x234E8 frees the streams and the headers (DS:57CC, reallocated zeroed) and clears DS:6450 (576 bytes)
    public void Clear()
    {
        Array.Clear(_references);
        Array.Clear(_resource);
        Array.Clear(_commands);
        Array.Clear(_commandCount);
        Array.Clear(_headers);
    }

    /// <summary>Gives a slot up: its count falls. Slot 0 and negative slots are never counted.</summary>
    // orig: sub_2FAF7 exe 0x24EF7 matched: the stream and the selectors stay
    // DIVERGENCE: a slot past the table would be read from memory beyond it by the original; here that is a fatal error
    public void Release(int slot)
    {
        if (slot >= Slots)
        {
            throw new ScriptFatalException($"Animation slot {slot} lies outside the cache.");
        }
        if (gates.CommandsEnabled && slot > 0 && _references[slot] > 0)
        {
            _references[slot]--;
        }
    }

    /// <summary>
    /// Gives a slot up for good, as freeing an actor does: its count falls (a count of 0 wraps), and a slot no one uses any more
    /// loses its command stream, its resource and its count.
    /// </summary>
    // orig: the inline release of sub_2E6D4 exe 0x23AD4 (the count byte plus 0xFF, then the 9-byte slot record cleared, its stream
    // freed by sub_3FB3C); unlike <see cref="Release"/> it ignores the animation gate
    // DIVERGENCE: a slot past the table would be read from memory beyond it by the original; here that is a fatal error
    public void Drop(int slot)
    {
        if ((uint)slot >= Slots)
        {
            throw new ScriptFatalException($"Animation slot {slot} lies outside the cache.");
        }
        _references[slot] = unchecked((byte)(_references[slot] + 0xFF));
        if (_references[slot] == 0)
        {
            (_resource[slot], _commands[slot], _commandCount[slot]) = (0, null, 0);
        }
    }

    private static short Failure(ushort resource) => resource == 0 ? short.MinValue : unchecked((short)-resource);
}
