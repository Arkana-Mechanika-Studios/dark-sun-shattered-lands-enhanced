using System.Runtime.InteropServices;

namespace DarkSun.Host.Sdl;

/// <summary>The few SDL 3 entry points the host uses. SDL 3 answers true for success where SDL 2 answered 0; its C bool is one byte.</summary>
internal static class SdlNative
{
    /// <summary>The library name the imports use (SDL3.dll on Windows; <see cref="SdlLibrary"/> finds libSDL3.so.0 on Linux).</summary>
    internal const string LibraryName = "SDL3";

    internal const uint InitVideo = 0x00000020;
    internal const ulong WindowFullscreen = 0x0000000000000001;
    internal const ulong WindowHidden = 0x0000000000000008;
    internal const ulong WindowResizable = 0x0000000000000020;
    internal const ulong WindowHighPixelDensity = 0x0000000000002000;
    internal const int TextureAccessStatic = 0;
    internal const uint PixelFormatArgb8888 = 0x16362004;
    internal const int ScaleModeNearest = 0;
    internal const int ScaleModeLinear = 1;
    internal const uint EventQuit = 0x100;
    internal const uint EventKeyDown = 0x300;
    internal const uint EventKeyUp = 0x301;
    internal const uint EventMouseMotion = 0x400;
    internal const uint EventMouseButtonDown = 0x401;
    internal const uint EventMouseButtonUp = 0x402;
    internal const int SdlKeyReturn = 13;
    internal const int SdlKeyEscape = 27;
    internal const int SdlKeyF5 = 1073741886;
    internal const int SdlKeyF9 = 1073741890;
    internal const int SdlKeySpace = 32;
    internal const int SdlKeyHome = 1073741898;
    internal const int SdlKeyPageUp = 1073741899;
    internal const int SdlKeyEnd = 1073741901;
    internal const int SdlKeyPageDown = 1073741902;
    internal const int SdlKeyN = 110;
    internal const int SdlKeyP = 112;
    internal const int SdlKeyRight = 1073741903;
    internal const int SdlKeyLeft = 1073741904;
    internal const int SdlKeyDown = 1073741905;
    internal const int SdlKeyUp = 1073741906;
    internal const byte ButtonLeft = 1;
    internal const byte ButtonMiddle = 2;
    internal const byte ButtonRight = 3;

    /// <summary>Mirrors the SDL_FRect: a rectangle by its left, top, width and height.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlFRect
    {
        internal float X;
        internal float Y;
        internal float Width;
        internal float Height;
    }

    /// <summary>Mirrors the SDL_KeyboardEvent: a key press or release (SDL 3 puts the scancode, key and modifiers in the event itself).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlKeyboardEvent
    {
        internal uint Type;
        internal uint Reserved;
        internal ulong Timestamp;
        internal uint WindowId;
        internal uint Which;
        internal int Scancode;
        internal uint Key;
        internal ushort Mod;
        internal ushort Raw;
        internal byte Down;
        internal byte Repeat;

        /// <summary>
        /// The key's symbol without the modifiers, as SDL 2 reported it ('a' with Shift held, not 'A'). SDL 3's <see cref="Key"/> is the shifted symbol; the host's
        /// translations were written for the unshifted one.
        /// </summary>
        internal readonly int Symbol => (int)SDL_GetKeyFromScancode(Scancode, 0, true);
    }

    /// <summary>Mirrors the SDL_MouseMotionEvent: the pointer moved (window coordinates, as floats).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlMouseMotionEvent
    {
        internal uint Type;
        internal uint Reserved;
        internal ulong Timestamp;
        internal uint WindowId;
        internal uint Which;
        internal uint State;
        internal float X;
        internal float Y;
        internal float XRelative;
        internal float YRelative;
    }

    /// <summary>Mirrors the SDL_MouseButtonEvent: a mouse button pressed or released (window coordinates, as floats).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlMouseButtonEvent
    {
        internal uint Type;
        internal uint Reserved;
        internal ulong Timestamp;
        internal uint WindowId;
        internal uint Which;
        internal byte Button;
        internal byte Down;
        internal byte Clicks;
        internal byte Padding;
        internal float X;
        internal float Y;
    }

    /// <summary>The byte offsets of x and y in both SDL_MouseMotionEvent and SDL_MouseButtonEvent.</summary>
    internal const int MouseXOffset = 28, MouseYOffset = 32;

    /// <summary>Mirrors the SDL_Event: the 128-byte event union, read by its type field.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 128)]
    internal struct SdlEvent
    {
        [FieldOffset(0)]
        internal uint Type;

        [FieldOffset(0)]
        internal SdlKeyboardEvent Keyboard;

        [FieldOffset(0)]
        internal SdlMouseMotionEvent Motion;

        [FieldOffset(0)]
        internal SdlMouseButtonEvent Button;
    }

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_Init(uint flags);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SDL_Quit();

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr SDL_GetError();

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr SDL_CreateWindow([MarshalAs(UnmanagedType.LPUTF8Str)] string title, int width, int height, ulong flags);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SDL_DestroyWindow(IntPtr window);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_ShowWindow(IntPtr window);

    /// <summary>The flag of a message box that shows an error.</summary>
    internal const uint MessageBoxError = 0x10;

    /// <summary>The flag of a message box that shows a warning.</summary>
    internal const uint MessageBoxWarning = 0x20;

    /// <summary>The flag of a message box that shows information.</summary>
    internal const uint MessageBoxInformation = 0x40;

    /// <summary>SDL_ShowSimpleMessageBox: a modal box (<see cref="MessageBoxError"/> or <see cref="MessageBoxInformation"/>); it works before SDL_Init and with no window (0).</summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_ShowSimpleMessageBox(uint flags, [MarshalAs(UnmanagedType.LPUTF8Str)] string title,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string message, IntPtr window);

    /// <summary>SDL_ShowCursor: shows the system cursor (over the SDL window).</summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_ShowCursor();

    /// <summary>SDL_HideCursor: hides the system cursor over the SDL window; SDL shows it again outside.</summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_HideCursor();

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_SetWindowTitle(IntPtr window, [MarshalAs(UnmanagedType.LPUTF8Str)] string title);

    /// <summary>SDL_CreateRenderer: the name picks a driver; null lets SDL choose.</summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr SDL_CreateRenderer(IntPtr window, IntPtr name);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SDL_DestroyRenderer(IntPtr renderer);

    /// <summary>SDL_SetRenderVSync: 1 waits for every vertical blank, 0 waits for none.</summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_SetRenderVSync(IntPtr renderer, int vsync);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_GetRenderVSync(IntPtr renderer, out int vsync);

    /// <summary>SDL_GetDisplayForWindow: the display the window is on (0 on failure).</summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint SDL_GetDisplayForWindow(IntPtr window);

    /// <summary>SDL_GetCurrentDisplayMode: SDL's own SDL_DisplayMode (display, format, width, height, pixel density, refresh rate as a float at byte 20, ...); null on failure.</summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr SDL_GetCurrentDisplayMode(uint display);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_GetDisplayUsableBounds(uint display, out SdlRect bounds);

    /// <summary>SDL_GetWindowDisplayScale: the display's content scale relative to the window's size (the pixel density times the desktop's scaling); 0 on failure.</summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern float SDL_GetWindowDisplayScale(IntPtr window);

    /// <summary>SDL_GetWindowPixelDensity: drawing-area pixels per window unit (2 on a high-density Wayland or macOS screen); 0 on failure.</summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern float SDL_GetWindowPixelDensity(IntPtr window);

    /// <summary>Mirrors the SDL_Rect: a rectangle by its left, top, width and height.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SdlRect
    {
        internal int X;
        internal int Y;
        internal int Width;
        internal int Height;
    }

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint SDL_GetMouseState(out float x, out float y);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr SDL_GetMouseFocus();

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SDL_PumpEvents();

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr SDL_CreateTexture(IntPtr renderer, uint format, int access, int width, int height);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_SetTextureScaleMode(IntPtr texture, int scaleMode);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SDL_DestroyTexture(IntPtr texture);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_UpdateTexture(IntPtr texture, IntPtr rectangle, uint[] pixels, int pitch);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_RenderClear(IntPtr renderer);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_RenderTexture(IntPtr renderer, IntPtr texture, ref SdlFRect source, ref SdlFRect destination);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_RenderPresent(IntPtr renderer);

    /// <summary>SDL_GetCurrentRenderOutputSize: the drawing area in pixels (larger than the window size on a high-density screen).</summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_GetCurrentRenderOutputSize(IntPtr renderer, out int width, out int height);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_GetWindowSize(IntPtr window, out int width, out int height);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_SetWindowSize(IntPtr window, int width, int height);

    /// <summary>SDL_SetWindowFullscreen: true makes the window fill its display at the desktop's own mode (no mode change), false gives back the window.</summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_SetWindowFullscreen(IntPtr window, [MarshalAs(UnmanagedType.U1)] bool fullscreen);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SDL_SetEventFilter(IntPtr filter, IntPtr userdata);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SDL_FlushEvents(uint minimumType, uint maximumType);

    /// <summary>SDL_PushEvent: true when the event was queued, false when the filter dropped it or it failed.</summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_PushEvent(ref SdlEvent @event);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr SDL_GetClipboardText();

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SDL_free(IntPtr memory);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SDL_PollEvent(out SdlEvent @event);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SDL_Delay(uint milliseconds);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern ushort SDL_GetModState();

    /// <summary>SDL_GetKeyFromScancode: the key a scancode gives under a modifier state; <paramref name="keyEvent"/> applies the options SDL uses for key events (Latin letters on any layout).</summary>
    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint SDL_GetKeyFromScancode(int scancode, ushort modifiers, [MarshalAs(UnmanagedType.U1)] bool keyEvent);

    internal static string Error() => Marshal.PtrToStringUTF8(SDL_GetError()) ?? "unknown SDL error";

    /// <summary>The refresh rate in whole Hz of the display a window is on; null when SDL reports none.</summary>
    internal static int? RefreshRateOf(IntPtr window)
    {
        var display = SDL_GetDisplayForWindow(window);
        var mode = display == 0 ? IntPtr.Zero : SDL_GetCurrentDisplayMode(display);
        if (mode == IntPtr.Zero)
        {
            return null;
        }
        var hz = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(mode, 20));
        return hz > 0 ? (int)Math.Round(hz) : null;
    }

    /// <summary>Whether a renderer's present waits for the vertical blank.</summary>
    internal static bool VsyncOf(IntPtr renderer) => SDL_GetRenderVSync(renderer, out var vsync) && vsync != 0;
}
