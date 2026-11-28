using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.Text;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>The fatal error of a script that closes a block it did not open (sub_74EE7, matched C).</summary>
public sealed class ScriptBlockErrorTests
{
    [Fact]
    public void TheDialogsCloseTheNoticeIsToldTheMachineStopsAndTheGuestLeaves()
    {

        var w = new PartsWorld();
        w.World.InterfaceData = SheetExecutable.Data();
        var log = new List<string>();
        w.World.CombatHost = new LogHost(log);
        w.World.SceneMode = 1;
        w.World.OpenDialog(DialogKind.Text);
        w.World.Objects.Party.GuestJoined = true;

        ScriptBlockError.Report(w.World, () => log.Add("stop"));

        // the dialog wait ended and the scene it suspended runs again before the notice; the machine stops after it
        Assert.False(w.World.TextWait);
        Assert.Equal(1, w.World.SceneMode);
        Assert.Equal([$"message {OriginalText.Get(OriginalMessage.BadScriptExit)}", "stop"], log);
        Assert.False(w.World.Objects.Party.GuestJoined);
    }

    // orig: sub_80E74 removes the extra member (handle 4) after combat with the notice DS:1E5B (sub_5FCAE), the game's own text
    [Fact]
    public void TheExtraMemberIsRemovedAfterCombatWithItsNotice()
    {
        var w = new PartsWorld();
        var log = new List<string>();
        w.World.CombatHost = new LogHost(log);
        w.Handle(4, ObjectKind.Combatant, 4);

        w.World.Flow.Conditions.SweepAfterCombat();

        Assert.Equal([$"message {OriginalText.Get(OriginalMessage.MonsterDissipates)}".TrimEnd()], log.Where(l => l.StartsWith("message", StringComparison.Ordinal)).Select(l => l.TrimEnd()));
    }
}
