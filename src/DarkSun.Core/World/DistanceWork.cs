namespace DarkSun.Core.World;

/// <summary>
/// The cells the distance routine works in and leaves behind: for each axis the absolute difference and the sign of the difference
/// (the second point minus the first), and the first point. A later reader is the line-of-sight walk; nothing else uses them.
/// </summary>
// orig: the work words at 37B7:000B/000D (differences), 0011/0013 (signs) and 0017/0019 (the first point) that sub_1898C exe 0xDD8C
// writes through its axis helper sub_18A08 exe 0xDE08; the x cells are written before the 255 test and the y cells only after it passed
public sealed class DistanceWork
{
    public ushort AbsDx { get; set; }

    public ushort AbsDy { get; set; }

    public short SignX { get; set; }

    public short SignY { get; set; }

    public short SourceX { get; set; }

    public short SourceY { get; set; }
}
