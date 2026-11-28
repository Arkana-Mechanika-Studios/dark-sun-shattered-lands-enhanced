namespace DarkSun.Core.World.Regions;

/// <summary>
/// What removing an actor reaches that the world holds after all: the timed event queue, the effect type table of the executable and the party's
/// power marks. The screen work (the back buffer, the repaint) is the host's.
/// </summary>
// orig: IRemovalServices; sub_3267C exe 0x27A7C (owner, -1, null, 1), the 18-byte effect rows at 3C81:0000 (PowerGateTables.VisualByte), the party
// marks 37F0:FFED + source * 34 + parameter (CombatState.PowerFlags) that sub_7F334 exe 0x76BE4 clears
// DIVERGENCE: a mark index beyond the 4 x 34 table is ignored (the original writes past it)
public sealed class RegionRemovalServices(GameWorld world, IRemovalServices? screen = null) : IRemovalServices
{
    private readonly IRemovalServices _screen = screen ?? NullRemovalServices.Instance;

    public void FlushBackBuffer() => _screen.FlushBackBuffer();

    public void Repaint(int viewX, int viewY, int mode, int left, int top, int right, int bottom) => _screen.Repaint(viewX, viewY, mode, left, top, right, bottom);

    public void CancelTimedEvents(int owner) => world.Time.Queue.Cancel((short)owner, 0xFF, default, false, 1);

    public void ClearPartyMark(int source, int parameter)
    {
        var flags = world.CombatState.PowerFlags;
        var at = source * 0x22 + parameter;
        if ((uint)at < flags.Length)
        {
            flags[at] &= 0xFD;
        }
    }

    public byte EffectTypeFlags(int type) => world.Powers.GateTables is { } tables ? tables.VisualByte(type, 2) : (byte)0;
}
