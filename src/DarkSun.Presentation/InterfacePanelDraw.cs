namespace DarkSun.Presentation;

/// <summary>The interface panels drawn together: the frame panel's picture and, once a party is in play, the party member's name plate.</summary>
/// <param name="frame">the frame panel's picture</param>
/// <param name="plate">the name plate</param>
/// <param name="panels">the interface panels, whose party mode word says whether there is a plate</param>
// orig: sub_29908 exe 0x1ED08 matched (seg_191f/strict_closure_20261021.c); the callees are sub_2956E (InterfaceFrame.Draw) and sub_2962B (NamePlate.Draw); tests: InterfacePanelDrawTests
public sealed class InterfacePanelDraw(InterfaceFrame frame, NamePlate plate, InterfacePanels panels)
{
    private readonly InterfaceFrame _frame = frame ?? throw new ArgumentNullException(nameof(frame));
    private readonly NamePlate _plate = plate ?? throw new ArgumentNullException(nameof(plate));
    private readonly InterfacePanels _panels = panels ?? throw new ArgumentNullException(nameof(panels));

    /// <summary>
    /// Draws the frame panel with the frame it showed last, then the name plate when the party mode word is neither 0 nor 1.
    /// </summary>
    /// <param name="surface">the surface drawn on</param>
    /// <param name="both">1 to draw on the other screen page too</param>
    // orig: sub_29908 exe 0x1ED08 matched: sub_2956E(surface, DS:470BBA, both), then sub_2962B(surface, both) when DS:09039C is not 0 and not 1
    // C: the party mode word is tested as a signed word, 0 and 1 meaning no plate
    public void Draw(short surface, short both)
    {
        _frame.Draw(surface, (short)_frame.Frame, both);
        if (_panels.PartyMode != 0 && _panels.PartyMode != 1)
        {
            _plate.Draw(surface, both);
        }
    }
}
