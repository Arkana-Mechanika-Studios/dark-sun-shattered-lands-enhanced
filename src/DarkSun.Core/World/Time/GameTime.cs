using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.Time;

/// <summary>
/// The game clock and the timed event queue: effect expiry (event kind 7), the queued effects, and the passing of time (PassTime,
/// rest) with the dispatch of the events that fall due (part "pclock").
/// </summary>
// orig: the clock dword at the far pointer DS:9B72 (the game time, 3781:035B, name slot 0x29; its signed divisor DS:9B70 is 1) and the
// second clock at DS:9B76 (the tick clock DS:11D6, divisor DS:9B71 is 4), both set by sub_32DC0 exe 0x281C0 (the start-up); time_event_insert
// sub_3287D exe 0x27C7D (the matched group the unpublished byte-exact C reconstruction), time_event_cancel sub_3267C exe 0x27A7C, the
// dispatchers sub_32B74 / sub_32B5C; time passing sub_80F62 exe 0x78AC2
// orig: sub_2A145 exe 0x1F545 (mapped by the gap audit: this reproduces it)
public sealed class GameTime
{
    // orig: sub_32DC0 (the start-up): DS:9B70 = 1, DS:9B71 = 4
    private readonly sbyte[] _divisors = [1, 4];

    public GameTime(GameWorld world)
    {
        World = world ?? throw new ArgumentNullException(nameof(world));
        Queue = new TimedEventQueue(this);
    }

    /// <summary>The world whose events fall due.</summary>
    public GameWorld World { get; }

    /// <summary>The two timed event queues.</summary>
    public TimedEventQueue Queue { get; }

    /// <summary>The queued-effect pool (SAVE block 24).</summary>
    public QueuedEffectPool Pool { get; set; } = new();

    /// <summary>What the dispatch calls outside the clock and the effect list (presentation); a world without a screen has none.</summary>
    public ITimeHost Host { get; set; } = NullTimeHost.Instance;

    /// <summary>The clock before it is divided by <see cref="Divisor"/>.</summary>
    // orig: the dword at the far pointer DS:9B72
    public int Clock => RawClock(0);

    /// <summary>The clock's signed divisor (zero faults in the original).</summary>
    // orig: DS:9B70
    public sbyte Divisor => _divisors[0];

    /// <summary>The divisor of a queue (DS:9B70 and 9B71; 1 and 4).</summary>
    public sbyte DivisorOf(int queue) => _divisors[queue];

    /// <summary>The raw clock of a queue: queue 0 the game time, queue 1 the tick clock.</summary>
    // orig: the dwords behind the far pointers DS:9B72 and DS:9B76
    public int RawClock(int queue) => queue == 0 ? World.Registers.Time : (int)World.Engine.Animations.Clock;

    /// <summary>The clock of a queue divided by its signed divisor (a zero divisor faults).</summary>
    // orig: the idiv of sub_3267C and sub_7EB92: dword / sign-extended byte, truncating
    public int DividedClock(int queue)
    {
        var divisor = _divisors[queue];
        var clock = RawClock(queue);
        return divisor == 0 || (divisor == -1 && clock == int.MinValue)
            ? throw new ScriptFatalException("The clock division faults.")
            : clock / divisor;
    }

    /// <summary>Queues an effect's expiry: event kind 7 for the owner and serial at the due time.</summary>
    // orig: sub_3287D exe 0x27C7D with queue 0, kind 7, payload {i16 owner, u8 serial} (called by sub_7EB92 exe 0x76442)
    public void ScheduleExpiry(int due, short owner, byte serial) => Queue.Insert(0, due, (sbyte)TimedEventQueue.KindRemoveSerial, Payload(owner, serial));

    /// <summary>Takes an effect's queued expiry out of the queue.</summary>
    // orig: sub_3267C exe 0x27A7C(owner, 7, &{owner, serial}, 0) from sub_7ED32 and sub_7EDFB. Cancelling dispatches the event taken out:
    // the effect is already gone from the list, so the serial removal it runs finds nothing
    public void CancelExpiry(short owner, byte serial) =>
        Queue.Cancel(owner, TimedEventQueue.KindRemoveSerial, Payload(owner, serial), hasPayload: true, flag: 0);

    /// <summary>Repoints the queued events that name an actor handle to another handle.</summary>
    // orig: the last loop of actor_rewrite_effect_references exe 0x77336 (queue 0 only)
    public void RewriteOwners(short oldHandle, short newHandle) => Queue.RewriteOwners(oldHandle, newHandle);

    /// <summary>
    /// Adds minutes to the game time (the clock counts minutes: an effect's duration is in them). It dispatches nothing: the events fall
    /// due at the next <see cref="Dispatch"/>.
    /// </summary>
    // orig: sub_80F62 exe 0x78AC2 after its multiplication: the dword 3781:035B += the sign-extended word
    public void Advance(int minutes) => World.Registers.Time += minutes;

    /// <summary>Lets hours pass: the game time gains the 16-bit product hours * 60. The PassTime opcode and rest use it.</summary>
    // orig: sub_80F62 exe 0x78AC2 (reached by PassTime exe 0xAB68 through sub_2A145 far 1A0A:0145 / 42A3:0057, and by rest sub_882AD
    // exe 0x8066D); the product is a 16-bit imul, sign-extended
    public void PassHours(int hours) => Advance((short)((short)hours * 60));

    /// <summary>Runs the events of both queues that are due now.</summary>
    // orig: sub_329B8 exe 0x27DB8 (far 2267:0348); the frame pump calls it each frame and rest after its time passed
    public void Dispatch() => Queue.DispatchAll();

    /// <summary>The state loaded from a save: the queues, the counts and the pool.</summary>
    // orig: SAVE blocks 26, 27 (the queue buffers), 28 (the two counts, DS:2FC6) and 24 (the pool)
    public void Load(ReadOnlySpan<byte> queue0, ReadOnlySpan<byte> queue1, short count0, short count1, byte[]? pool)
    {
        Queue.Load(0, queue0, count0);
        Queue.Load(1, queue1, count1);
        Pool = pool is null ? new QueuedEffectPool() : new QueuedEffectPool((byte[])pool.Clone());
    }

    private static byte[] Payload(short owner, byte serial) => [(byte)owner, (byte)(owner >> 8), serial];
}
