namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The window callbacks that only draw one picture of the interface's table: the character screens' background, the six-cell container's picture and
/// the two pictures of the object action window.
/// </summary>
// orig: overlay 175 sub_74F40 exe 0x6BD80, overlay 158 sub_65270 exe 0x5AFB0, overlay 162 sub_68BD0 exe 0x5EC90 and sub_68BF0 exe 0x5ECB0 (all matched C);
// tests: WindowPicturesTests
public sealed class WindowPictures(GameWorld world, PieceBitmaps pieces)
{
    /// <summary>The picture that is the background of the character screens.</summary>
    public const int ScreenBackground = 1;

    /// <summary>The picture of the six-cell container window's control.</summary>
    public const int ContainerPicture = 9;

    /// <summary>The first picture of the object action window.</summary>
    public const int ActionFirstPicture = 0xA;

    /// <summary>The second picture of the object action window.</summary>
    public const int ActionSecondPicture = 0x10;

    private readonly PieceBitmaps _pieces = pieces ?? throw new ArgumentNullException(nameof(pieces));

    /// <summary>The world whose screens' refresh word decides the background.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The background callback of the character screens: the background is drawn at the screen's origin unless the "refresh" word is set.</summary>
    /// <returns>0</returns>
    // orig: sub_74F40 exe 0x6BD80 (matched): DS:1A59 zero, then sub_7BC93(1, 0, 0, 0) (the C source writes the four words as the longs 1L and 0L)
    // checked against the disassembly: two dword pushes, 1 and 0
    public int DrawScreenBackground()
    {
        if (!World.Screens.PortraitClickRunning)
        {
            _pieces.Draw(ScreenBackground, 0, 0, 0);
        }
        return 0;
    }

    /// <summary>The draw callback of the six-cell container window's control: picture 9 at the window object's origin.</summary>
    /// <param name="left">the word at +150 of the window object</param>
    /// <param name="top">the word at +152 of the window object</param>
    /// <returns>0</returns>
    // orig: sub_65270 exe 0x5AFB0 (matched): sub_7BC93(9, the words at +150 and +152 of the object, 0)
    // UNCERTAIN: the two words are taken to be the origin, as PieceBitmaps.DrawWindowBackground takes them
    public int DrawContainerPicture(int left, int top)
    {
        _pieces.Draw(ContainerPicture, left, top, 0);
        return 0;
    }

    /// <summary>The first draw callback of the object action window: picture 0xA at the object's origin.</summary>
    /// <returns>0</returns>
    // orig: sub_68BD0 exe 0x5EC90 (matched): sub_7BC93(0xA, the words at +150 and +152, 0)
    // UNCERTAIN: which control of the action window each of its two callbacks serves is not read; they differ in the picture only
    public int DrawActionFirst(int left, int top)
    {
        _pieces.Draw(ActionFirstPicture, left, top, 0);
        return 0;
    }

    /// <summary>The second draw callback of the object action window: picture 0x10 at the object's origin.</summary>
    /// <returns>0</returns>
    // orig: sub_68BF0 exe 0x5ECB0 (matched): sub_7BC93(0x10, the words at +150 and +152, 0)
    public int DrawActionSecond(int left, int top)
    {
        _pieces.Draw(ActionSecondPicture, left, top, 0);
        return 0;
    }
}
