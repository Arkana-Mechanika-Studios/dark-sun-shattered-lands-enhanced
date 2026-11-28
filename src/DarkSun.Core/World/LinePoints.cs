namespace DarkSun.Core.World;

/// <summary>
/// The line point generator: the integer line between two points written into a caller's buffer, one point (x, y as two words)
/// for every step from the first point (not included) to the second (included). The cinematics use it for frame geometry.
/// </summary>
// orig: sub_18AFE exe 0xDEFE (the generator, named symbolic assembly) and sub_18B92 exe 0xDF92 (the setter of its output buffer),
// with the axis helper 0898:0088 (exe 0xDE08, <see cref="LineWalk.Axis"/>) and the step helper 0898:0142 (exe 0xDEC2)
// DIVERGENCE: the generator and the line walk share one work area (DS:37B7:000B..0023: the distances, steps, current point, errors
// and the z axis); here each keeps its own. The z axis is not modelled: the generator never emits it, and the line walk sets up every
// word of its own before it reads it, so no result depends on the words one leaves for the other
public sealed class LinePoints
{
    /// <summary>The word the buffer starts with when the line has no points, and the one that marks a line the buffer was too short for.</summary>
    public const ushort Sentinel = 0x3E7;

    /// <summary>The bytes of one point: its x word and its y word.</summary>
    public const int PointSize = 4;

    private ushort[]? _buffer;
    private int _length;

    /// <summary>
    /// Sets the buffer the next lines are written into and its length in bytes. The line stops (and the buffer's first word becomes the
    /// sentinel) when the points written reach the length, so a buffer of n points holds n - 1 of a longer line.
    /// </summary>
    // orig: sub_18B92 exe 0xDF92: stores the far pointer (offset, segment) and the length word at DS:37B7
    // DIVERGENCE: the buffer is an array of words, not a far pointer; a length longer than the array is refused (the original would write
    // beyond the buffer)
    public void SetBuffer(ushort[] buffer, int length)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if ((short)length > buffer.Length * 2)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "The length is longer than the buffer.");
        }
        (_buffer, _length) = (buffer, (short)length);
    }

    /// <summary>The buffer set last, or null.</summary>
    public ushort[]? Buffer => _buffer;

    /// <summary>
    /// Writes the points of the line from (x1, y1) to (x2, y2) into the buffer: the first word is the sentinel before the first point
    /// is stored (so it stays when there is none, because the points are equal), each step stores its x and then its y, and when the
    /// bytes written reach the length the first word becomes the sentinel again and the line ends. Returns the buffer.
    /// </summary>
    /// <returns>the buffer (the original returns its far pointer)</returns>
    // orig: sub_18AFE exe 0xDEFE: the number of steps is the larger of the two distances (words, unsigned); the errors start at half of it
    // C: the distances and the steps are words (the axis helper negates a difference whose top bit is set, so a distance is the unsigned
    // distance modulo 65536); the error words are compared as signed words
    // C: the sentinel is written before the first point and overwritten by it: only an empty line or an overflow leaves it
    public ushort[] Generate(int x1, int y1, int x2, int y2)
    {
        var buffer = _buffer ?? throw new InvalidOperationException("No buffer has been set (sub_18B92 was not called).");
        var (distanceX, stepX) = LineWalk.Axis((ushort)x2, (ushort)x1);
        var (distanceY, stepY) = LineWalk.Axis((ushort)y2, (ushort)y1);
        var steps = Math.Max(distanceX, distanceY);
        buffer[0] = Sentinel;
        if (steps == 0)
        {
            return buffer;
        }
        var (x, y) = ((ushort)x1, (ushort)y1);
        short errorX = (short)(steps >> 1), errorY = errorX;
        var at = 0;
        for (var left = steps; left != 0; left--)
        {
            // orig: the step helper: each axis adds its distance to its error and moves when the error reaches the step count
            errorX = (short)(errorX + distanceX);
            if (errorX >= (short)steps)
            {
                x = (ushort)(x + stepX);
                errorX = (short)(errorX - steps);
            }
            errorY = (short)(errorY + distanceY);
            if (errorY >= (short)steps)
            {
                y = (ushort)(y + stepY);
                errorY = (short)(errorY - steps);
            }
            buffer[at / 2 + 1] = y;
            buffer[at / 2] = x;
            at = (ushort)(at + PointSize);
            if ((short)at >= _length)
            {
                buffer[0] = Sentinel;
                break;
            }
        }
        return buffer;
    }
}
