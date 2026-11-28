namespace DarkSun.Core.Objects;

/// <summary>
/// Who is in the party, for walking it member by member: the first four combat records (handles 0 to 3) whose external
/// id is negative, then one guest.
/// </summary>
// orig: sub_2A385 exe 0x1F785 matched; tests: ObjectSearchTests
public sealed class PartyRoster
{
    /// <summary>The number of party members: handles 0 to 3.</summary>
    public const int Size = 4;

    /// <summary>
    /// The first handle that is not a party member, 4: the extra member when one has joined, then every other actor, creature
    /// and thing.
    /// </summary>
    public const int FirstNonPartyHandle = Size;

    /// <summary>The first handle past the four members and the extra member (handle 4): 5.</summary>
    public const int FirstOtherHandle = FirstNonPartyHandle + 1;

    /// <summary>The handle the guest starts with when a game starts.</summary>
    // orig: sub_742A5 stores 0x20B in DS:179E
    public const int InitialGuestHandle = 0x20B;

    private const int ExternalIdOffset = 6;

    /// <summary>Whether the walk offers the extra member after the four: set only while a SearchObjects instruction runs (GameWorld.TraceOpcode).</summary>
    // orig: word 3972:000A, in no save block (save_bind_blocks, the unpublished byte-exact C reconstruction): the dispatcher's trace hook (GameWorld.TraceOpcode) sets it to
    // (opcode == 0x33) before every opcode up to 0x80 runs, and sub_74EE7 (ScriptBlockError) clears it; so only SearchObjects' party walks reach DS:179E
    // C: the cleared word at start-up and after every other opcode is the same 0 every recording projects as party_guest_joined
    public bool GuestJoined { get; set; }

    /// <summary>The guest's handle.</summary>
    // orig: word 4356:179E (DS:179E), set to 0x20B when a game starts (sub_742A5)
    public int GuestHandle { get; set; } = InitialGuestHandle;

    /// <summary>The member after a handle (<see cref="ObjectStore.NoObject"/> for the first), or no object at the end.</summary>
    // C: the guest is offered only after member 3. When the scan from an earlier member finds nobody (members 2 and 3
    // are not in the party, say), the walk ends without the guest.
    public int Next(ObjectStore store, int after)
    {
        ArgumentNullException.ThrowIfNull(store);
        var first = (short)after == ObjectStore.NoObject ? 0 : (short)after + 1;
        var found = ObjectStore.NoObject;
        for (var member = first; member < Size && found == ObjectStore.NoObject; member++)
        {
            if (ExternalId(store, member) < 0)
            {
                found = member;
            }
        }
        if (first == Size && GuestJoined && store.Entry(GuestHandle).Kind != ObjectKind.None)
        {
            found = GuestHandle;
        }
        return found;
    }

    /// <summary>A combat record's external id, which is negative for a character in the party.</summary>
    // orig: word at +6 of record `member` in the combat pool (record size 58)
    private static int ExternalId(ObjectStore store, int member)
    {
        var pool = store.Pool(ObjectKind.Combatant) ?? throw new Scripting.ScriptUnsupportedException("The Combatant pool is not loaded.");
        var at = member * store.Layout.Stride(ObjectKind.Combatant) + ExternalIdOffset;
        return System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(pool.AsSpan(at));
    }
}
