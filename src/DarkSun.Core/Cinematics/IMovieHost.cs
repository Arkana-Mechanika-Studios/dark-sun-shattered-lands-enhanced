namespace DarkSun.Core.Cinematics;

/// <summary>
/// What the cinematic player needs of the machine around it: the keyboard queue, the timer that paces it, the video (bitmaps, palette, page flip,
/// colour cycling) and the game's resources. The player decides what to show and when; these members only do what the original's DOS, VGA and
/// timer-driver routines did. Each member names the original routine it stands for.
/// </summary>
// orig: the hardware and driver routines the player overlays (204 and 201) call; none of them has game rules (replaced.csv lists the ones the
// host's input and memory replace)
public interface IMovieHost
{
    /// <summary>
    /// Sets up the keyboard event queue the poll reads (the original allocates 50 ten-byte events and hands them to the keyboard driver).
    /// </summary>
    /// <returns>false when the driver refuses (it answered -1)</returns>
    // orig: sub_2FC2:0158 (exe 0x35178) with the queue of sub_98D33's gff_calloc(50, 10)
    bool InstallInputQueue();

    /// <summary>
    /// The next keyboard event. The host lets time pass here: the player's wait loops call this over and over while the tick counter stands still.
    /// </summary>
    /// <returns>-1 when no queue is installed, 0 when there is no event, otherwise the event code (1 is a key press)</returns>
    // orig: sub_3FFAC exe 0x353AC (reads the event word at the queue head)
    int NextInputEvent();

    /// <summary>Registers the callback that advances the tick counter.</summary>
    /// <returns>the timer handle, or 0xFFFF when there is no free timer</returns>
    // orig: sub_441CF exe 0x395CF (the sound driver's timer service; the callback is at 4340:0061)
    ushort RegisterTimer();

    /// <summary>Sets a timer's rate.</summary>
    // orig: sub_443E2 exe 0x397E2 (the period is 1,000,000 / hertz microseconds)
    void SetTimerFrequency(ushort handle, int hertz);

    /// <summary>Starts a registered timer.</summary>
    // orig: sub_44301 exe 0x39701
    void StartTimer(ushort handle);

    /// <summary>
    /// Reads a range of the "BMA " resource of the movie archive into a buffer.
    /// </summary>
    /// <param name="resource">the resource id</param>
    /// <param name="start">the offset of the first byte</param>
    /// <param name="destination">the bytes to fill</param>
    /// <returns>false when the read fails</returns>
    // orig: gff_read_range sub_34DA6 exe 0x2A1A6 with the tag 0x20414D42 (GffArchive reads whole chunks only: the range is the host's)
    bool ReadStream(uint resource, uint start, Span<byte> destination);

    /// <summary>The bytes of the "PAL " resource of an id (the 768 six-bit colours), or null when the game has none.</summary>
    // orig: vm_resource_read exe 0x29EA4 with the tag 0x204C4150
    byte[]? ReadPalette(int id);

    /// <summary>Writes colours to the VGA palette.</summary>
    /// <param name="colours">three six-bit values per colour</param>
    /// <param name="first">the first colour</param>
    /// <param name="count">how many colours</param>
    // orig: vga_write_palette_range sub_33494 exe 0x28894
    void WritePalette(byte[] colours, int first, int count);

    /// <summary>Draws a frame of a bitmap container onto a screen page (replaced.csv: IndexedCanvas.Draw).</summary>
    // orig: gfx_draw_bitmap_checked sub_2D220 exe 0x22620 (nothing is drawn when the surface is invalid or the frame is empty)
    void DrawBitmap(int surface, int x, int y, int flags, byte[] bitmap, int frame);

    /// <summary>Steps the running palette colour cycles once.</summary>
    // orig: vga_color_cycle_pump exe 0x287FC
    void PumpColorCycle();

    /// <summary>Swaps the visible and the hidden screen page.</summary>
    // orig: sub_1F014 exe 0x14414 called with -1
    void FlipPages();

    /// <summary>Takes the keyboard event queue down again (the original frees its 500-byte buffer separately).</summary>
    // orig: sub_3FC4E exe 0x3504E
    void RemoveInputQueue();

    /// <summary>Stops a registered timer.</summary>
    // orig: sub_44347 exe 0x39747
    void StopTimer(ushort handle);

    /// <summary>Gives a timer back.</summary>
    // orig: sub_4429A exe 0x3969A
    void ReleaseTimer(ushort handle);

    /// <summary>
    /// The bytes of the "ACF " resource of an id: the cinematic script, as the loader returns it (the size is the chunk's size in bytes). Null when
    /// the game has none.
    /// </summary>
    // orig: vm_resource_get sub_34A33 exe 0x29E33 with the tag 0x20464341 (GameResources.Read)
    byte[]? ReadScript(uint resource);

    /// <summary>The bytes of the "BMP " resource of an id (a bitmap container), or null when the game has none.</summary>
    // orig: vm_resource_read exe 0x29EA4 with the tag 0x20504D42
    byte[]? ReadStill(int id);

    /// <summary>The red, green and blue (six bits each) of one colour of the VGA palette.</summary>
    // orig: sub_1C2A7 exe 0x116A7
    (byte Red, byte Green, byte Blue) ReadPaletteEntry(int index);

    /// <summary>Sets the red, green and blue (six bits each) of one colour of the VGA palette.</summary>
    // orig: sub_1C28C exe 0x1168C
    void WritePaletteEntry(int index, byte red, byte green, byte blue);

    /// <summary>Defines a palette colour cycle: a slot, the first colour, how many colours, and the rate.</summary>
    // orig: vga_start_cycle sub_33307 exe 0x28707 (the slot is only defined; <see cref="EnableColorCycle"/> sets it running)
    void StartColorCycle(int slot, int first, int count, int rate);

    /// <summary>Sets a defined colour cycle running.</summary>
    // orig: sub_3335E exe 0x2875E
    void EnableColorCycle(int slot);

    /// <summary>Stops one colour cycle.</summary>
    // orig: sub_33382 exe 0x28782
    void DisableColorCycle(int slot);

    /// <summary>Stops every colour cycle.</summary>
    // orig: sub_333C7 exe 0x287C7
    void StopColorCycles();

    /// <summary>Fades the playing music sequence over a time (the audible ramp is the host's).</summary>
    /// <param name="milliseconds">how long the ramp takes</param>
    /// <param name="mode">0x32 fades the sequence out, 0x33 brings it back</param>
    // orig: sub_45E3D exe 0x3B23D (replaced.csv: the SDL audio host's volume ramp)
    void FadeSequence(int milliseconds, int mode);

    /// <summary>
    /// Lets time pass while the player waits for the tick counter to move without looking at the keyboard (the original spins on the counter and the
    /// timer interrupt advances it).
    /// </summary>
    // orig: the spin loops of sub_990D1 exe 0x927A1 (a DIVERGENCE: the host decides how time passes)
    void AwaitTimer();

    /// <summary>Fills a screen page with one colour.</summary>
    // orig: sub_1DF23 exe 0x13323 (writes the VGA planes through the sequencer ports)
    void FillSurface(int surface, int colour);
}
