namespace DarkSun.Core.World;

/// <summary>
/// The status the game last recorded for each story character, by the character's external id (1 to 50): the combat status
/// byte a character had when it was last cleared away. The StoryStatus opcode reads it.
/// </summary>
// orig: the 51 bytes at 3972:0333 (save block 18; written from combat +28 by exe 0x547F2, 0x586B7 and 0x6678F, and set to 8
// by exe 0x5493D); the reader sub_2A356 exe 0x1F756 matched; tests: GameWorldTests
public sealed class NpcStatuses
{
    public const int Size = 51;

    /// <summary>What the opcode answers for an id outside 1 to 50.</summary>
    public const int Unknown = 8;

    private readonly byte[] _statuses;

    public NpcStatuses()
        : this(new byte[Size])
    {
    }

    public NpcStatuses(byte[] statuses)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        _statuses = statuses.Length == Size ? statuses : throw new ArgumentException($"The status table has {Size} bytes.", nameof(statuses));
    }

    public ReadOnlySpan<byte> Bytes => _statuses;

    /// <summary>Sets every status, the unused entry 0 too, to one value.</summary>
    // orig: the loop of 51 byte stores at 3972:0333 of the start-up reset sub_742A5 exe 0x6AF15 (the value 1)
    public void Fill(byte status) => Array.Fill(_statuses, status);

    /// <summary>Records the status of an id (1 to 50); other ids are ignored.</summary>
    // orig: the byte store 3972:0333 + id of exe 0x586B7 (sub_62BBA)
    public void Set(int id, byte status)
    {
        if (id is >= 1 and < Size)
        {
            _statuses[id] = status;
        }
    }

    /// <summary>Records a status at a table position (0 to 50) whoever the position stands for; other positions are ignored.</summary>
    // the byte store 3972:0333 + position of the roster's ADD (RosterMemberAdd) and of the creation screen's finish: they give a party slot 0 to 3 where Set takes an id from 1
    public void SetAt(int position, byte status)
    {
        if ((uint)position < Size)
        {
            _statuses[position] = status;
        }
    }

    /// <summary>The recorded status of an id; external ids are negative, so the sign is dropped.</summary>
    // C: the id is an int made absolute; 1 to 50 index the table (as signed bytes), anything else is 8
    public int Get(int id)
    {
        id = (short)id;
        id = id < 0 ? -id : id;
        return id is >= 1 and < Size ? (sbyte)_statuses[id] : Unknown;
    }
}
