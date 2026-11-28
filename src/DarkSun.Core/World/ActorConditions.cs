namespace DarkSun.Core.World;

/// <summary>
/// The conditions of an actor: the kinds of the effects it holds, as a bitmap of ten bytes (effect kind e is bit e % 8 of
/// byte e / 8). Duplicate effects of a kind set the same bit.
/// </summary>
// orig: actor_conditions sub_7F094 exe 0x76944 matched (ovl_179); tests: EffectTableTests, EffectReplayTests
public sealed class ActorConditions
{
    public const int Size = 10;

    private readonly byte[] _bits;

    private ActorConditions(byte[] bits) => _bits = bits;

    public ReadOnlySpan<byte> Bytes => _bits;

    /// <summary>Whether the actor has an effect of the kind.</summary>
    // the test of one kind in a collected bitmap (the original's callers inline it); not sub_7F3D1, which tests a constant table: EffectKindFlags
    public bool Has(int effect) => (uint)effect < Size * 8 && (_bits[effect / 8] & (1 << (effect & 7))) != 0;

    /// <summary>Whether the actor has an effect of the named kind.</summary>
    public bool Has(EffectKind effect) => Has((int)effect);

    /// <summary>The bitmap itself, so a test of a named kind reads the same on a span and on the conditions.</summary>
    public static implicit operator ReadOnlySpan<byte>(ActorConditions conditions) => conditions._bits;

    /// <summary>Whether a collected bitmap (for example a span of <see cref="Bytes"/>) has the named kind's bit.</summary>
    public static bool Test(ReadOnlySpan<byte> bits, EffectKind effect) => (bits[(int)effect / 8] & (1 << ((int)effect & 7))) != 0;

    /// <summary>A bitmap byte, as the original's callers test masks against it.</summary>
    public byte this[int index] => _bits[index];

    /// <summary>The conditions of the effects the actor owns.</summary>
    // DIVERGENCE: an effect kind of 80 or more (only a direct insert can make one) writes past the ten bytes in the original;
    // here such a kind sets no bit
    public static ActorConditions Of(EffectTable effects, short actor)
    {
        ArgumentNullException.ThrowIfNull(effects);
        var bits = new byte[Size];
        // orig: the owner is read before the position is compared with the count, also at the end of the list
        for (var index = effects.LowerBound(actor); effects.Owner(index) == actor && index < effects.Count; index++)
        {
            var kind = effects.Kind(index);
            if (kind / 8 < Size)
            {
                bits[kind / 8] |= (byte)(1 << (kind & 7));
            }
        }
        return new ActorConditions(bits);
    }

    /// <summary>The conditions from ten bytes already collected.</summary>
    public static ActorConditions FromBytes(ReadOnlySpan<byte> bits) =>
        bits.Length == Size ? new ActorConditions(bits.ToArray()) : throw new ArgumentException($"The conditions are {Size} bytes.", nameof(bits));
}
