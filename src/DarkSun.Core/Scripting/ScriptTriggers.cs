namespace DarkSun.Core.Scripting;

/// <summary>The event lists of the trigger table, by their head's offset in segment 377E.</summary>
public enum TriggerList
{
    MoveTile = 0x05,
    DoorTile = 0x07,
    MoveBox = 0x09,
    DoorBox = 0x0B,
    Use = 0x0D,
    Talk = 0x0F,
    Attack = 0x11,
    Look = 0x13,
    DoorAction = 0x15,
    UseWith = 0x17,
}

/// <summary>
/// What a trigger opcode registers: the script to run (entry, chunk) and what it waits for. One-key triggers wait
/// for an object id; use-with triggers for two; tile triggers for a tile and box triggers for a rectangle, with a
/// priority. Persistent triggers (registered by master script 99) survive region changes.
/// </summary>
public readonly record struct TriggerRegistration(ushort Entry, short Chunk, short Key, short SecondKey, byte Width, byte Height,
    byte Priority, bool Persistent);
