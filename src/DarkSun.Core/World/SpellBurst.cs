using System.Buffers.Binary;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>What a spell burst draws: the screen steps of its animation, which are the host's.</summary>
// orig: sub_2849C, sub_31AB2 and sub_24A90 (1, DS:116E) before the particles; the particle draw 1DF3:2ADC (exe 0x25E0C, the scene's record draw); the
// frame flip sub_1F014 (-1) with the page restore sub_24A90; the end sub_284FD (1) and sub_284BD (0) (IRequestHost.ReleaseView)
public interface IBurstView
{
    /// <summary>Starts the burst: the display is locked and the page the particles are drawn over is saved.</summary>
    void Begin();

    /// <summary>Draws one particle of the effect object: the pass (0 the first, 1 a later frame), the screen position, the sprite word, the object.</summary>
    void Particle(int pass, int x, int y, int image, int handle);

    /// <summary>Shows the frame drawn so far (and, for a later frame, restores the page for the next).</summary>
    void ShowFrame();

    /// <summary>Shows the last frame and restores the page.</summary>
    void Restore();
}

/// <summary>The view that draws nothing.</summary>
// DIVERGENCE: the default
public sealed class NullBurstView : IBurstView
{
    /// <summary>The one instance.</summary>
    public static NullBurstView Instance { get; } = new();

    /// <inheritdoc />
    public void Begin()
    {
    }

    /// <inheritdoc />
    public void Particle(int pass, int x, int y, int image, int handle)
    {
    }

    /// <inheritdoc />
    public void ShowFrame()
    {
    }

    /// <inheritdoc />
    public void Restore()
    {
    }
}

/// <summary>
/// The animated burst of a spell effect: the view scrolls to the point when it is outside the window, an effect object is made there and a burst of
/// particles is drawn at a list of offsets in six frames that thin out, then the object is removed.
/// </summary>
// orig: sub_7F83D exe 0x770ED (x, y, offsets, count, effect kind; mechanical asm, ovl_179; stub 428F:0106); tests: SpellBurstTests
public sealed class SpellBurst(GameWorld world)
{
    private const int WindowWidth = 0x140;
    private const int WindowHeight = 0xC8;
    private const int Frames = 6;
    private const int FrameDenominator = 8;
    private const int ObjectX = 3;
    private const int ObjectY = 5;
    private const int ObjectImage = 0x0F;

    /// <summary>What the burst draws.</summary>
    public IBurstView View { get; set; } = NullBurstView.Instance;

    /// <summary>
    /// Plays the burst.
    /// </summary>
    /// <param name="x">the point's x in map pixels</param>
    /// <param name="y">the point's y in map pixels</param>
    /// <param name="offsets">the particles' offsets from the object's place</param>
    /// <param name="count">how many offsets the first frame draws</param>
    /// <param name="kind">the effect visual row whose word +3 is the object's template</param>
    // orig: sub_7F83D exe 0x770ED: when the point is outside the window (DS:1178 / 117A and 320 x 200, inclusive at the far edge) sub_29471 (x, y, 1)
    // scrolls to it; the object is made by sub_2E48A (row word +3, -1, x, y, 0, 0, 3) (-1: nothing else happens); sub_2849C, sub_31AB2, sub_24A90; the
    // first pass draws count particles with 1DF3:2ADC (0, ...) at the object's word +3 / +5 plus each offset less the window origin, then for n = 6
    // down to 1 the first count * n / 8 offsets (mode 1) and sub_1F014 (-1) with sub_24A90 after each; then sub_1F014 (-1), sub_24A90 (0, 1); the
    // object is removed by sub_2E839 (its visible index, 1, 0x00010001) and sub_284FD (1), sub_284BD (0)
    // C: the window test, the sums and the counts are signed 16-bit; the frame count is the 16-bit product count * n over 8, truncating
    // DIVERGENCE: the screen steps are the IBurstView's and the end is IRequestHost.ReleaseView; the object is made and removed through the view
    // service's Creator and Remover as view_create_animate_remove (sub_8A55E) does
    public void Play(short x, short y, IReadOnlyList<(short X, short Y)> offsets, short count, byte kind)
    {
        ArgumentNullException.ThrowIfNull(offsets);
        var view = world.Engine.View;
        if (x < view.X || (short)(view.X + WindowWidth) < x || y < view.Y || (short)(view.Y + WindowHeight) < y)
        {
            view.SetCamera(x, y, 1);
        }
        var tables = world.Powers.GateTables ?? throw new ScriptUnsupportedException("The power gate tables are not loaded.");
        var template = (short)(tables.VisualByte(kind, 3) | tables.VisualByte(kind, 4) << 8);
        var handle = view.Creator is { } create ? create(template, x, y) : world.Engine.Host.CreateView(template, x, y);
        if (handle != -1)
        {
            View.Begin();
            var record = world.Actors.RecordBytes(handle);
            var image = BinaryPrimitives.ReadInt16LittleEndian(record[ObjectImage..]);
            Draw(0, record, view, offsets, count, image, handle);
            for (var frame = Frames; frame > 0; frame--)
            {
                Draw(1, record, view, offsets, (short)((short)(count * frame) / FrameDenominator), image, handle);
                View.ShowFrame();
            }
            View.Restore();
            view.Remover?.Invoke(world.Actors.VisibleIndex(handle));
            world.Engine.Host.ReleaseView();
        }
    }

    private void Draw(int pass, ReadOnlySpan<byte> record, Viewport view, IReadOnlyList<(short X, short Y)> offsets, short count, short image, int handle)
    {
        var (left, top) = (BinaryPrimitives.ReadInt16LittleEndian(record[ObjectX..]), BinaryPrimitives.ReadInt16LittleEndian(record[ObjectY..]));
        for (var index = 0; index < count; index++)
        {
            var (dx, dy) = offsets[index];
            View.Particle(pass, (short)(left + dx - view.X), (short)(top + dy - view.Y), image, handle);
        }
    }
}
