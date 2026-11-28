namespace DarkSun.Core.World;

/// <summary>The fatal error of a script that closes a block it did not open: the windows close, the error is told, the machine stops and the guest leaves.</summary>
// orig: overlay 173: sub_74EE7 exe 0x6BB57 (matched C); the callers are the EndIf and EndCompare handlers when their depth would go below 0 (ScriptMachine.Leave); tests: ScriptBlockErrorTests
public static class ScriptBlockError
{
    private const int MessageOffset = 0x163E;

    /// <summary>
    /// Reports the error: every open window closes and the suspended scene resumes, the notice [BadScriptExit] is shown, the script machine is stopped, and the
    /// party roster's guest flag is cleared.
    /// </summary>
    /// <param name="world">the world: its dialogs, notice and party roster</param>
    /// <param name="stop">stops the script machine</param>
    // orig: sub_74EE7 exe 0x6BB57 (no arguments): sub_856F5 (GameWorld.EndDialogs), sub_5FCAE (GameWorld.Notice) of the text DS:163E, vm_set_stop (exe 0x098C9, the
    // machine's stopped flag), then the word 3972:000A = 0 (PartyRoster.GuestJoined)
    // C: ScriptMachine.Leave reaches it through ScriptMachine.Fatal (GameSession wires it); without the handler Leave throws ScriptFatalException
    public static void Report(GameWorld world, Action stop)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(stop);
        world.EndDialogs();
        world.Notice(world.InterfaceData?.Text(MessageOffset) ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables)."));
        stop();
        world.Objects.Party.GuestJoined = false;
    }
}
