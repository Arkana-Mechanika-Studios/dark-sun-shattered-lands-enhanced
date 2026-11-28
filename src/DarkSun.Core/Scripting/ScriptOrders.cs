namespace DarkSun.Core.Scripting;

/// <summary>Which of an actor's two order scripts a registration sets.</summary>
// orig: the mode argument of actor_write_order_script exe 0x1F9F4
public enum OrderScriptMode
{
    /// <summary>The script run when the actor has no orders (NoOrdersList).</summary>
    Idle = 0,

    /// <summary>The script run by the line-of-sight check (VisibleTrigger, HiddenTrigger).</summary>
    Visibility = 1,
}

/// <summary>
/// What an order-script opcode registers: the script (entry, chunk) and the actor selector it is set for. The original
/// passes the trigger packet (exe 0xC94A) by value; its fourth member, set when master script 99 registers, is not read
/// by the order writer.
/// </summary>
/// <param name="Selector">an actor handle (nonnegative) or an external id (negative)</param>
/// <param name="FromMaster">whether the running chunk is master script 99</param>
public readonly record struct OrderScriptPacket(ushort Entry, short Chunk, short Selector, bool FromMaster);
