namespace DarkSun.Core.World;

/// <summary>Joining and leaving the party, as the PartyJoin and PartyLeave opcodes ask for them: the original's routines for both do nothing.</summary>
public static class PartyMembership
{
    /// <summary>
    /// Adds the named character to the party: nothing happens, and the answer is 0 (the opcode keeps it as the accumulator).
    /// </summary>
    // orig: sub_73A90 exe 0x6A700 (matched C, overlay 173, far entry 4251:002F): its one statement is a call of sub_res_1a2f1 (an empty far
    // routine that ignores its argument) with the character, then it returns 0
    // C: the opcode handler exe 0xB202 stores the answer as an unsigned byte
    public static int Join(int member) => 0;

    /// <summary>Removes the named character from the party: nothing happens, and the answer is 0.</summary>
    // orig: sub_73AA0 exe 0x6A710 (matched C, overlay 173, far entry 4251:0034): the same body as <see cref="Join"/>, with the same empty
    // far routine; the opcode handler is exe 0xB228
    public static int Leave(int member) => 0;
}
