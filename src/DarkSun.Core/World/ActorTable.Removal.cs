namespace DarkSun.Core.World;

// The actor record's cell that removing an actor reads beyond the animation and placement cells.
public sealed partial class ActorTable
{
    /// <summary>The state byte (+14): an object definition's state, or an effect type plus one; 0 for none.</summary>
    // orig: OBJF +11 at 0x243A3
    public byte State(int actor) => Record(actor)[14];
}
