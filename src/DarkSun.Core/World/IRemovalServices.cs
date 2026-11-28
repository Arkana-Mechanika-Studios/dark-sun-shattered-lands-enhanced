using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// What removing an actor needs of the engine that the world does not hold: the screen (the back buffer and the repaint of the
/// area the object covered), the timed event queue, the party mark table of the effects and the effect type table.
/// </summary>
// orig: the maintainers' notes (not published); the members name the routines of actor_remove_visible
// sub_2E839 exe 0x23C39 and actor_free sub_2E6D4 exe 0x23AD4 they stand for
public interface IRemovalServices
{
    /// <summary>Releases the view's back buffer when a removal is about to repaint: the display lock, a clear of the buffer and the unlock.</summary>
    // orig: sub_3988F, sub_24A90(0x10000), sub_3964D, called while the view's pending word (DS:11B6) is not 0; the caller then clears it
    void FlushBackBuffer();

    /// <summary>Repaints the screen rectangle an object covered, so its removal shows.</summary>
    /// <param name="viewX">the view's origin (DS:1178)</param>
    /// <param name="viewY">the view's origin (DS:117A)</param>
    /// <param name="mode">the high word of the removal's flags</param>
    /// <param name="left">the rectangle in view pixels: the object's origin less the view's, and its width and height further on</param>
    // orig: sub_2F35F exe 0x2475F (viewX, viewY, mode, left, top, right, bottom, 1)
    void Repaint(int viewX, int viewY, int mode, int left, int top, int right, int bottom);

    /// <summary>Takes every timed event an actor owns out of the queue (whatever its kind).</summary>
    // orig: sub_3267C exe 0x27A7C(owner, -1, null, 1)
    void CancelTimedEvents(int owner);

    /// <summary>Clears the mark of a party member's effect, for an effect whose parameter is 0x8A or more and whose source is below 4.</summary>
    // orig: and byte [37F0:FFED + source * 34 + parameter], FD in actor_remove_effects sub_7F334 exe 0x76BE4
    void ClearPartyMark(int source, int parameter);

    /// <summary>
    /// The flag byte of an effect type's record (the type is the actor's state byte less one): bit 4 says the effect marks the map's
    /// flag 80 at its tile and bit 5 its flag 40.
    /// </summary>
    // orig: the byte at 3C81:0002 + type * 18, the 18-byte effect type records the exe holds
    byte EffectTypeFlags(int type);
}

/// <summary>The removal services of a world that has no screen, no event queue and no effect type table.</summary>
// DIVERGENCE: nothing is drawn, so there is nothing to flush or repaint; the timed event queue is not held, so there is nothing to
// cancel; the party mark table and the effect type table are not held, so an actor that needs them stops with ScriptUnsupportedException
public sealed class NullRemovalServices : IRemovalServices
{
    public static NullRemovalServices Instance { get; } = new();

    public void FlushBackBuffer()
    {
    }

    public void Repaint(int viewX, int viewY, int mode, int left, int top, int right, int bottom)
    {
    }

    public void CancelTimedEvents(int owner)
    {
    }

    public void ClearPartyMark(int source, int parameter) =>
        throw new ScriptUnsupportedException("The party mark table of the effects (37F0:FFED) is not ported.");

    public byte EffectTypeFlags(int type) =>
        throw new ScriptUnsupportedException("The effect type table (3C81:0000, 18-byte records) is not ported.");
}
