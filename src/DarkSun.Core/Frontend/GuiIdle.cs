namespace DarkSun.Core.Frontend;

/// <summary>
/// The GUI's idle ticks: the idle tick that counts calls and steps the highlight's blink on every n-th one, and the timed idle that runs it once the clock has advanced by 24
/// ticks since the last time.
/// </summary>
/// <param name="highlight">the text highlight, whose box tells that a highlight exists</param>
/// <param name="blink">the blink the idle tick steps</param>
/// <param name="clock">the 96 Hz clock the timer interrupt advances (the dword the timed idle reads)</param>
// orig: sub_3BF5E exe 0x3135E (Tick) and sub_2D35F exe 0x2275F (Idle), both matched; the cells DS:9EA2, DS:ED6C8C, the clock DS:F3ACE9 and the overlay word 3972:0006; tests: GuiIdleTests
public sealed class GuiIdle(GuiEboxHighlight highlight, HighlightBlink blink, Func<uint> clock)
{
    /// <summary>The clock ticks that must pass between two runs of the timed idle.</summary>
    // orig: the constant 24 of sub_2D35F
    public const uint ClockInterval = 24;

    private readonly GuiEboxHighlight _highlight = highlight ?? throw new ArgumentNullException(nameof(highlight));
    private readonly HighlightBlink _blink = blink ?? throw new ArgumentNullException(nameof(blink));
    private readonly Func<uint> _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    /// <summary>The number of idle ticks so far.</summary>
    // orig: dword DS:9EA2 (state_4356_9EA2)
    public uint TickCounter { get; set; }

    /// <summary>The mask the tick counter is tested against: the blink steps when the counter has none of these bits set.</summary>
    // orig: dword DS:ED6C8C (mechanic_item_N_ed6c8c)
    // UNCERTAIN: the name and the code that sets it (not ported)
    public uint Mask { get; set; }

    /// <summary>The clock reading at the last run of the timed idle.</summary>
    // orig: the dword 3972:0006 (state_3972_0006_dword_38c64c)
    public uint LastClock { get; set; }

    /// <summary>
    /// The idle tick: the counter goes up by one, and when a highlight has a box and the counter masked is zero the blink takes a step.
    /// </summary>
    // orig: sub_3BF5E exe 0x3135E matched: DS:9EA2++ then ((DS:67747D != 0) & ((DS:9EA2 & DS:ED6C8C) == 0)) calls sub_3D6AB (HighlightBlink.Tick)
    // C: the counter is a 32-bit word and wraps; the two conditions are joined by the bitwise AND, so both are evaluated (neither has a side effect)
    public void Tick()
    {
        TickCounter++;
        if (_highlight.Box is not null & (TickCounter & Mask) == 0)
        {
            _blink.Tick();
        }
    }

    /// <summary>
    /// The timed idle: when the clock has advanced by at least <see cref="ClockInterval"/> since the last run, the idle tick runs and the clock reading is kept.
    /// </summary>
    // orig: sub_2D35F exe 0x2275F matched: (unsigned long)(DS:F3ACE9 - 3972:0006) >= 24 calls sub_3BF5E, then stores the clock
    // C: the difference is an unsigned 32-bit one, so a clock that wrapped still counts as advanced
    // DIVERGENCE: the clock is read twice in the original (the test and the store), and the timer interrupt may move it between; here once
    public void Idle()
    {
        var now = _clock();
        if (unchecked(now - LastClock) >= ClockInterval)
        {
            Tick();
            LastClock = now;
        }
    }
}
