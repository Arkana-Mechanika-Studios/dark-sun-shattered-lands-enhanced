using System.Runtime.InteropServices;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// An SDL window and renderer showing a picture of a fixed size (320 x 200 for the game). The picture is placed by <see cref="DisplayLayout"/> (fit or a fixed scale, whole-number
/// factors, the 4:3 pixel aspect, letterboxing, nearest or linear filter), Alt+Enter toggles the desktop-size fullscreen, and the mouse events SDL queues are translated to picture
/// pixels in the SDL event filter, so every reader of the queue sees the picture's coordinates whatever the window's size or layout.
/// </summary>
internal sealed class SdlDisplay : IDisposable
{
    /// <summary>The factor the window opens at when nothing else is chosen.</summary>
    public const int Scale = 3;

    private readonly int _width;
    private readonly int _height;
    private readonly DisplayOptions _options;
    private IntPtr _screen;
    private bool _fullscreen;
    private volatile bool _toggleFullscreen;

    // the SDL event filter is process-wide: the newest display owns it (one window at a time in the game; the launcher's window is closed before the game's opens)
    private static SdlDisplay? s_current;
    private static readonly EventFilterProc s_filter = Filter;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte EventFilterProc(IntPtr userdata, IntPtr sdlEvent);

    /// <summary>
    /// Whether the system's own mouse cursor shows over the window (<c>--system-cursor</c>, off by default). The game draws its own cursor on the page, so the system one is hidden over the
    /// window's client area; SDL shows it again outside the window.
    /// </summary>
    // DIVERGENCE: not in the original (DOS has no system cursor)
    public static bool SystemCursor { get; set; }

    /// <summary>How a display made from now on shows its picture (the settings file or the command line; <see cref="DisplayOptions.Default"/> is the behaviour before the launcher).</summary>
    public static DisplayOptions Options { get; set; } = DisplayOptions.Default;

    /// <param name="systemCursor">shows the system cursor over this window whatever <see cref="SystemCursor"/> says (the launcher draws no cursor of its own)</param>
    public SdlDisplay(int width, int height, bool visible, DisplayOptions? options = null, bool systemCursor = false)
    {
        (_width, _height) = (width, height);
        _options = options ?? Options;
        IsVisible = visible;
        var (windowWidth, windowHeight) = DisplayLayout.OpeningSize(width, height, _options);
        _fullscreen = visible && _options.Fullscreen;
        // made hidden and shown once it has its size (SDL 3 centres a new window by itself)
        Window = SDL_CreateWindow("Dark Sun", windowWidth, windowHeight, WindowHidden | WindowResizable | WindowHighPixelDensity | (_fullscreen ? WindowFullscreen : 0));
        if (Window == IntPtr.Zero)
        {
            throw new InvalidOperationException($"SDL_CreateWindow: {Error()}");
        }
        FitToDisplayScale(windowWidth, windowHeight);
        Renderer = SDL_CreateRenderer(Window, IntPtr.Zero);
        if (Renderer == IntPtr.Zero)
        {
            throw new InvalidOperationException($"SDL_CreateRenderer: {Error()}");
        }
        _ = SDL_SetRenderVSync(Renderer, 1);
        if (visible)
        {
            _ = SDL_ShowWindow(Window);
        }
        _ = systemCursor || SystemCursor ? SDL_ShowCursor() : SDL_HideCursor();
        Vsync = VsyncOf(Renderer);
        if (RefreshRateOf(Window) is { } hz)
        {
            RefreshRate = hz;
        }
        s_current = this;
        SDL_SetEventFilter(Marshal.GetFunctionPointerForDelegate(s_filter), IntPtr.Zero);
        // a mouse event queued before the filter existed is in window units; the game never sees one
        SDL_FlushEvents(EventMouseMotion, EventMouseButtonUp);
    }

    // DIVERGENCE: not in the original (platform plumbing). The opening size is in picture pixels; on a scaled desktop (Windows at 150 %, a high-density screen) the
    // window is made that much larger, as the SDL 2 window looked when Windows stretched it, and kept inside the display's usable area with the same proportions
    private void FitToDisplayScale(int width, int height)
    {
        var scale = SDL_GetWindowDisplayScale(Window);
        var density = SDL_GetWindowPixelDensity(Window);
        if (scale <= 0 || density <= 0)
        {
            return;
        }
        double factor = scale / density;
        if (SDL_GetDisplayUsableBounds(SDL_GetDisplayForWindow(Window), out var usable) && usable.Width > 0 && usable.Height > 0)
        {
            factor = Math.Min(factor, Math.Min(usable.Width * 0.95 / width, usable.Height * 0.9 / height));
        }
        if (factor > 1.001)
        {
            _ = SDL_SetWindowSize(Window, (int)(width * factor), (int)(height * factor));
        }
    }

    /// <summary>Whether the renderer's present waits for the display's vertical blank (asked for when the renderer is made; a driver may refuse).</summary>
    public bool Vsync { get; }

    /// <summary>The refresh rate in Hz SDL reports for the display the window opened on (60 when it reports none).</summary>
    public int RefreshRate { get; } = 60;

    public bool IsVisible { get; }
    public IntPtr Window { get; }
    public IntPtr Renderer { get; }

    /// <summary>The picture's width.</summary>
    public int PictureWidth => _width;

    /// <summary>The picture's height.</summary>
    public int PictureHeight => _height;

    /// <summary>Whether the window is in the desktop-size fullscreen mode.</summary>
    public bool Fullscreen => _fullscreen;

    /// <summary>The rectangle of the window's drawing area the picture occupies now.</summary>
    public (int X, int Y, int Width, int Height) Destination
    {
        get
        {
            _ = SDL_GetCurrentRenderOutputSize(Renderer, out var width, out var height);
            return DisplayLayout.Destination(width, height, _width, _height, _options);
        }
    }

    /// <summary>The picture pixel under a window point (window units, as SDL reports the mouse).</summary>
    public (int X, int Y) ToPicture(float windowX, float windowY)
    {
        _ = SDL_GetWindowSize(Window, out var windowWidth, out var windowHeight);
        _ = SDL_GetCurrentRenderOutputSize(Renderer, out var outputWidth, out var outputHeight);
        double x = windowX, y = windowY;
        if (windowWidth > 0 && windowHeight > 0 && (outputWidth != windowWidth || outputHeight != windowHeight))
        {
            // a high-density drawing area is larger than the window in SDL's mouse units
            (x, y) = (x * outputWidth / windowWidth, y * outputHeight / windowHeight);
        }
        return DisplayLayout.ToSource((int)Math.Floor(x), (int)Math.Floor(y), DisplayLayout.Destination(outputWidth, outputHeight, _width, _height, _options), _width, _height);
    }

    /// <summary>The picture pixel under the system mouse, when the mouse is over this window (the position the DOS mouse driver would report); false otherwise.</summary>
    public bool TryMousePicture(out int x, out int y)
    {
        SDL_PumpEvents();
        (x, y) = (0, 0);
        if (SDL_GetMouseFocus() != Window)
        {
            return false;
        }
        _ = SDL_GetMouseState(out var windowX, out var windowY);
        (x, y) = ToPicture(windowX, windowY);
        return true;
    }

    /// <summary>Asks for the fullscreen toggle (Alt+Enter); it happens at the next <see cref="Show"/>, not inside the event filter.</summary>
    public void RequestFullscreenToggle() => _toggleFullscreen = true;

    // the filter runs on the thread that queues the event (the main thread's message pump, or a test pushing events). Mouse events get picture coordinates in place; Alt+Enter is taken
    private static byte Filter(IntPtr userdata, IntPtr sdlEvent)
    {
        var display = s_current;
        if (display is null)
        {
            return 1;
        }
        var type = (uint)Marshal.ReadInt32(sdlEvent);
        switch (type)
        {
            case EventMouseMotion or EventMouseButtonDown or EventMouseButtonUp:
                // SDL_MouseMotionEvent and SDL_MouseButtonEvent both keep x and y as floats at the same offsets; they become whole picture pixels
                var (x, y) = display.ToPicture(ReadFloat(sdlEvent, MouseXOffset), ReadFloat(sdlEvent, MouseYOffset));
                Marshal.WriteInt32(sdlEvent, MouseXOffset, BitConverter.SingleToInt32Bits(x));
                Marshal.WriteInt32(sdlEvent, MouseYOffset, BitConverter.SingleToInt32Bits(y));
                return 1;
            case EventKeyDown:
                var key = Marshal.PtrToStructure<SdlKeyboardEvent>(sdlEvent);
                if (key.Symbol == SdlKeyReturn && (key.Mod & (ModLeftAlt | ModRightAlt)) != 0)
                {
                    if (key.Repeat == 0)
                    {
                        display.RequestFullscreenToggle();
                    }
                    return 0;
                }
                return 1;
            default:
                return 1;
        }
    }

    private static float ReadFloat(IntPtr at, int offset) => BitConverter.Int32BitsToSingle(Marshal.ReadInt32(at, offset));

    private const ushort ModLeftAlt = 0x0100;
    private const ushort ModRightAlt = 0x0200;

    /// <summary>Shows one picture of 0xAARRGGBB words (the picture's size) and presents it.</summary>
    public void Show(uint[] screen)
    {
        if (_toggleFullscreen)
        {
            _toggleFullscreen = false;
            if (IsVisible)
            {
                _fullscreen = !_fullscreen;
                _ = SDL_SetWindowFullscreen(Window, _fullscreen);
            }
        }
        if (_screen == IntPtr.Zero)
        {
            _screen = SDL_CreateTexture(Renderer, PixelFormatArgb8888, TextureAccessStatic, _width, _height);
            _ = SDL_SetTextureScaleMode(_screen, _options.Linear ? ScaleModeLinear : ScaleModeNearest);
        }
        _ = SDL_UpdateTexture(_screen, IntPtr.Zero, screen, _width * 4);
        _ = SDL_RenderClear(Renderer);
        var all = new SdlFRect { X = 0, Y = 0, Width = _width, Height = _height };
        var (x, y, width, height) = Destination;
        var to = new SdlFRect { X = x, Y = y, Width = width, Height = height };
        _ = SDL_RenderTexture(Renderer, _screen, ref all, ref to);
        _ = SDL_RenderPresent(Renderer);
    }

    public void Dispose()
    {
        if (ReferenceEquals(s_current, this))
        {
            SDL_SetEventFilter(IntPtr.Zero, IntPtr.Zero);
            s_current = null;
        }
        if (_screen != IntPtr.Zero)
        {
            SDL_DestroyTexture(_screen);
        }
        SDL_DestroyRenderer(Renderer);
        SDL_DestroyWindow(Window);
    }
}
