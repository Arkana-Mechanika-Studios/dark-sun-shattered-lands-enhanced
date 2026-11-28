using System.Buffers.Binary;
using DarkSun.Core.Cinematics;
using DarkSun.Core.Frontend;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The keyboard and mouse drivers of the original, fed by SDL events: each event becomes the record the driver would have appended to the input queue
/// (<see cref="InputQueue"/>), with the BIOS keyboard values of a US layout and the mouse driver's condition bits in the 320 x 200 screen.
/// </summary>
// orig: the keyboard handler exe 0x35625 (m3_chunk_035625, run from the IRQ1 entry 0x355FF after the BIOS handler): the shift state (INT 16h function 2) is compared with the
// last one (DS:3CF0); a change appends a ten-byte record {1, 10, 0, (0 for a press or 8 for a release) << 8 | the changed bits, DX}; then every key in the BIOS buffer (INT 16h
// functions 1 and 0) appends {1, 10, 0, AX = scan code << 8 | ASCII, the shift state read by exe 0x3555B}; delivery needs DS:3CEF = 1. The mouse callback exe 0x3573D (INT 33h
// function 0Ch, mask 0x7F) appends the fourteen-byte record {2, 14, 0, CX = x, DX = y, AX = condition, DI = the condition again}; delivery needs DS:3CF3 = 1. The appends
// are sub_3FE5A (InputQueue.Append); the readers are GuiPoll.Poll and GuiManager.HandleMouse. Tests: SdlInputTests
// UNCERTAIN: DX of a shift-change record: the original leaves the register as it was when the interrupt came (stale); here the new shift state, as for a key.
// DIVERGENCE: the BIOS translates the PC scan codes of the keyboard controller; here the SDL scancode (the physical key, so the layout is the US one the original ran on) goes through
// the same tables of the BIOS (plain, shifted, ctrl, alt, num lock and caps lock). Keys the BIOS buffers no value for (the shift keys, the lock keys, print screen, pause) append
// no key record. The pointer's x is the 320-wide screen x with the granularity of 2 the DOS mouse driver shows in mode 13h (the maintainers' notes (not published): the DOSBox-X comparison); the coordinates
// come from SDL already in the logical 320 x 200 size of the window (SDL_RenderSetLogicalSize), clamped to the screen.
internal sealed class SdlInput(InputQueue queue, byte initialShift = 0)
{
    /// <summary>The kind word of a keyboard record.</summary>
    public const ushort KeyKind = 1;

    /// <summary>The kind word of a mouse record.</summary>
    public const ushort MouseKind = 2;

    /// <summary>The size of a keyboard record in bytes.</summary>
    public const int KeyRecordSize = 10;

    /// <summary>The size of a mouse record in bytes.</summary>
    public const int MouseRecordSize = 14;

    /// <summary>The mouse condition bits of the INT 33h callback.</summary>
    public const ushort Moved = 1, LeftPress = 2, LeftRelease = 4, RightPress = 8, RightRelease = 0x10, MiddlePress = 0x20, MiddleRelease = 0x40;

    /// <summary>The BIOS shift state bits (INT 16h function 2).</summary>
    public const byte RightShift = 1, LeftShift = 2, Control = 4, Alt = 8, NumLock = 0x20, CapsLock = 0x40;


    // SDL key modifier bits
    private const ushort ModLeftShift = 0x0001, ModRightShift = 0x0002, ModLeftCtrl = 0x0040, ModRightCtrl = 0x0080;
    private const ushort ModLeftAlt = 0x0100, ModRightAlt = 0x0200, ModNum = 0x1000, ModCaps = 0x2000;

    private byte _shift = initialShift;
    private int _x = Screen320.Width / 2;
    private int _y = Screen320.Height / 2;

    /// <summary>Whether keyboard records are appended (DS:3CEF).</summary>
    public bool KeysEnabled { get; set; } = true;

    /// <summary>Whether mouse records are appended (DS:3CF3).</summary>
    public bool MouseEnabled { get; set; } = true;

    /// <summary>The records the queue refused (it was full or not installed).</summary>
    public int Dropped { get; private set; }

    /// <summary>The pointer as the driver reports it.</summary>
    public (int X, int Y) Pointer => (_x, _y);

    /// <summary>The shift state the keyboard driver last saw (DS:3CF0).</summary>
    public byte Shift => _shift;

    /// <summary>The BIOS shift state of an SDL modifier word.</summary>
    public static byte ShiftState(ushort mod)
    {
        byte state = 0;
        state |= (mod & ModRightShift) != 0 ? RightShift : (byte)0;
        state |= (mod & ModLeftShift) != 0 ? LeftShift : (byte)0;
        state |= (mod & (ModLeftCtrl | ModRightCtrl)) != 0 ? Control : (byte)0;
        state |= (mod & (ModLeftAlt | ModRightAlt)) != 0 ? Alt : (byte)0;
        state |= (mod & ModNum) != 0 ? NumLock : (byte)0;
        state |= (mod & ModCaps) != 0 ? CapsLock : (byte)0;
        return state;
    }

    /// <summary>The current SDL modifier state as a BIOS shift state (the driver's initial one).</summary>
    public static byte CurrentShift() => ShiftState(SDL_GetModState());

    /// <summary>Translates one SDL event; events that are not keyboard or mouse events are ignored.</summary>
    /// <returns>whether the event appended a record</returns>
    public bool Handle(in SdlEvent e)
    {
        switch (e.Type)
        {
            case EventKeyDown:
                return Key(e.Keyboard.Scancode, e.Keyboard.Mod, true);
            case EventKeyUp:
                return Key(e.Keyboard.Scancode, e.Keyboard.Mod, false);
            case EventMouseMotion:
                return Move((int)e.Motion.X, (int)e.Motion.Y);
            case EventMouseButtonDown:
                return Button(e.Button.Button, true, (int)e.Button.X, (int)e.Button.Y);
            case EventMouseButtonUp:
                return Button(e.Button.Button, false, (int)e.Button.X, (int)e.Button.Y);
            default:
                return false;
        }
    }

    /// <summary>
    /// A key went down or up. A change of the shift state appends its record first; a key press that has a BIOS value appends its record.
    /// </summary>
    /// <param name="scancode">the SDL scancode</param>
    /// <param name="mod">the SDL modifier word after the event</param>
    public bool Key(int scancode, ushort mod, bool down)
    {
        var any = false;
        var shift = ShiftState(mod);
        if (shift != _shift)
        {
            var changed = (byte)(_shift ^ shift);
            var pressed = (shift & changed) != 0;
            var word = (ushort)((pressed ? 0 : 8) << 8 | changed);
            _shift = shift;
            any |= AppendKey(word, shift);
        }
        if (down && Translate(scancode, shift) is { } key)
        {
            any |= AppendKey(key, shift);
        }
        return any;
    }

    /// <summary>The BIOS key word of an SDL key symbol under a US layout: the named keys, and a printable character by the key that types it (null for anything else).</summary>
    public static ushort? KeyWordOf(int symbol)
    {
        switch (symbol)
        {
            case SdlKeyEscape: return BiosKey.Escape;
            case SdlKeyReturn: return BiosKey.Enter;
            case SdlKeyUp: return BiosKey.Up;
            case SdlKeyDown: return BiosKey.Down;
            case 8: return BiosKey.Backspace;
        }
        if (symbol is < 32 or >= 127)
        {
            return null;
        }
        for (var scancode = 4; scancode < 100; scancode++)
        {
            foreach (var shift in new[] { (byte)0, SdlInput.LeftShift })
            {
                if (SdlInput.Translate(scancode, shift) is { } word && (word & 0xFF) == symbol)
                {
                    return word;
                }
            }
        }
        return null;
    }

    /// <summary>A BIOS key word (scan code high, character low) as a key record under the current shift state.</summary>
    public bool KeyWord(ushort word) => AppendKey(word, _shift);

    /// <summary>Puts the pointer where the mouse driver would report it before any movement: no record is appended.</summary>
    public void Place(int x, int y) => (_x, _y) = (Math.Clamp(x, 0, Screen320.Width - 1) & ~1, Math.Clamp(y, 0, Screen320.Height - 1));

    /// <summary>The pointer moved to a window position (already in the 320 x 200 screen).</summary>
    public bool Move(int x, int y) => Mouse(0, x, y);

    /// <summary>A mouse button went down or up at a position.</summary>
    public bool Button(byte button, bool down, int x, int y)
    {
        var bit = button switch
        {
            ButtonLeft => down ? LeftPress : LeftRelease,
            ButtonRight => down ? RightPress : RightRelease,
            ButtonMiddle => down ? MiddlePress : MiddleRelease,
            _ => (ushort)0,
        };
        return bit != 0 && Mouse(bit, x, y);
    }

    private bool Mouse(ushort condition, int x, int y)
    {
        x = Math.Clamp(x, 0, Screen320.Width - 1) & ~1;
        y = Math.Clamp(y, 0, Screen320.Height - 1);
        if (x != _x || y != _y)
        {
            condition |= Moved;
        }
        (_x, _y) = (x, y);
        if (condition == 0 || !MouseEnabled)
        {
            return false;
        }
        var record = new byte[MouseRecordSize];
        BinaryPrimitives.WriteUInt16LittleEndian(record, MouseKind);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(2), MouseRecordSize);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(6), (ushort)x);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(8), (ushort)y);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(10), condition);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(12), condition);
        return Append(record);
    }

    private bool AppendKey(ushort key, byte shift)
    {
        if (!KeysEnabled)
        {
            return false;
        }
        var record = new byte[KeyRecordSize];
        BinaryPrimitives.WriteUInt16LittleEndian(record, KeyKind);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(2), KeyRecordSize);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(6), key);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(8), shift);
        return Append(record);
    }

    private bool Append(byte[] record)
    {
        if (queue.Append(record) == 0)
        {
            return true;
        }
        Dropped++;
        return false;
    }

    // ---- the BIOS translation: the key word (scan code << 8 | ASCII) of an SDL scancode under a shift state, null for a key the BIOS buffers nothing for

    // the SDL scancodes the translation groups (SDL_scancode.h): the function keys, the gray editing and cursor keys (Insert, Home, PageUp, Delete, End, PageDown, Right,
    // Left, Down, Up) and the keypad (divide, multiply, minus, plus, enter, 1 to 9, 0, period)
    private const int ScancodeFirst = 4;
    private const int ScancodeF1 = 58;
    private const int ScancodeF12 = 69;
    private const int ScancodeInsert = 73;
    private const int ScancodeUp = 82;
    private const int ScancodeKeypadDivide = 84;
    private const int ScancodeKeypadMultiply = 85;
    private const int ScancodeKeypadMinus = 86;
    private const int ScancodeKeypadPlus = 87;
    private const int ScancodeKeypadEnter = 88;
    private const int ScancodeKeypad1 = 89;
    private const int ScancodeKeypad0 = 98;
    private const int ScancodeKeypadPeriod = 99;
    private const int FunctionKeysBeforeEleven = 10;

    // the scan codes with Control and with Alt of the gray keys, by SDL scancode from Insert: Insert, Home, PageUp, Delete, End, PageDown, Right, Left, Down, Up
    private static readonly int[] GrayControlCodes = [0x92, 0x77, 0x84, 0x93, 0x75, 0x76, 0x74, 0x73, 0x91, 0x8D];
    private static readonly int[] GrayAltCodes = [0xA2, 0x97, 0x99, 0xA3, 0x9F, 0xA1, 0x9D, 0x9B, 0xA0, 0x98];

    // the PC scan codes of the SDL scancodes 4..100 (0 for a key without one here)
    private static readonly byte[] PcScan = BuildPcScan();

    // ASCII by PC scan code 0..0x35 for the main block, plain and shifted (0 for none)
    private const string Plain = "\0\u001b1234567890-=\b\tqwertyuiop[]\r\0asdfghjkl;'`\0\\zxcvbnm,./";
    private const string Shifted = "\0\u001b!@#$%^&*()_+\b\0QWERTYUIOP{}\r\0ASDFGHJKL:\"~\0|ZXCVBNM<>?";

    /// <summary>The BIOS key word of an SDL scancode under a BIOS shift state; null when the BIOS buffers no key for it.</summary>
    public static ushort? Translate(int scancode, byte shift)
    {
        if (scancode < ScancodeFirst || scancode >= ScancodeFirst + PcScan.Length || PcScan[scancode - ScancodeFirst] == 0)
        {
            return null;
        }
        var scan = PcScan[scancode - ScancodeFirst];
        var shiftHeld = (shift & (RightShift | LeftShift)) != 0;
        var ctrl = (shift & Control) != 0;
        var alt = (shift & Alt) != 0;
        var caps = (shift & CapsLock) != 0;
        var numLock = (shift & NumLock) != 0;

        // function keys: F1..F10 then F11, F12
        if (scancode >= ScancodeF1 && scancode <= ScancodeF12)
        {
            var n = scancode - ScancodeF1;
            var (plain, shiftedBase, ctrlBase, altBase) = n < FunctionKeysBeforeEleven ? (0x3B, 0x54, 0x5E, 0x68) : (0x85, 0x87, 0x89, 0x8B);
            var index = n < FunctionKeysBeforeEleven ? n : n - FunctionKeysBeforeEleven;
            var code = alt ? altBase : ctrl ? ctrlBase : shiftHeld ? shiftedBase : plain;
            return (ushort)((code + index) << 8);
        }

        // the keypad
        if (scancode >= ScancodeKeypadDivide && scancode <= ScancodeKeypadPeriod)
        {
            return Keypad(scancode, scan, shiftHeld, ctrl, alt, numLock);
        }

        // the gray cursor keys and the editing keys: no ASCII
        if (scancode >= ScancodeInsert && scancode <= ScancodeUp)
        {
            return (ushort)(GrayCode(scancode, ctrl, alt, scan) << 8);
        }

        if (scan <= 0x35)
        {
            return MainBlock(scan, shiftHeld, ctrl, alt, caps);
        }
        // the space bar
        return scan == 0x39 ? (ushort)(0x3900 | (alt ? 0 : 0x20)) : null;
    }

    private static ushort MainBlock(byte scan, bool shiftHeld, bool ctrl, bool alt, bool caps)
    {
        var letter = Plain[scan] is >= 'a' and <= 'z';
        var upper = letter ? shiftHeld != caps : shiftHeld;
        var ascii = (byte)(upper ? Shifted[scan] : Plain[scan]);
        if (alt)
        {
            // alt+digit row gives the extended codes 0x78..0x83, every other key keeps its scan code with no ASCII
            return (ushort)((scan is >= 0x02 and <= 0x0D ? scan + 0x76 : scan) << 8);
        }
        if (ctrl)
        {
            if (letter)
            {
                ascii = (byte)(Plain[scan] - 'a' + 1);
            }
            else
            {
                switch (scan)
                {
                    case 0x1A: ascii = 0x1B; break;   // ctrl+[
                    case 0x2B: ascii = 0x1C; break;   // ctrl+\
                    case 0x1B: ascii = 0x1D; break;   // ctrl+]
                    case 0x07: ascii = 0x1E; break;   // ctrl+6
                    case 0x0C: ascii = 0x1F; break;   // ctrl+-
                    case 0x03: ascii = 0; break;      // ctrl+2
                    case 0x0E: ascii = 0x7F; break;   // ctrl+backspace
                    case 0x1C: ascii = 0x0A; break;   // ctrl+enter
                    case 0x0F: return 0x9400;         // ctrl+tab
                    default: break;
                }
            }
        }
        else if (scan == 0x0F && shiftHeld)
        {
            return 0x0F00;                            // shift+tab
        }
        return (ushort)(scan << 8 | ascii);
    }

    // the scan code of a gray editing or cursor key by SDL scancode: plain, ctrl and alt variants
    private static int GrayCode(int sdl, bool ctrl, bool alt, byte plain)
    {
        return alt ? GrayAltCodes[sdl - ScancodeInsert] : ctrl ? GrayControlCodes[sdl - ScancodeInsert] : plain;
    }

    private static ushort? Keypad(int sdl, byte scan, bool shiftHeld, bool ctrl, bool alt, bool numLock)
    {
        switch (sdl)
        {
            case ScancodeKeypadDivide: return (ushort)(0x3500 | (alt ? 0 : '/'));       // /
            case ScancodeKeypadMultiply: return (ushort)(0x3700 | (alt ? 0 : '*'));       // *
            case ScancodeKeypadMinus: return (ushort)(0x4A00 | (alt ? 0 : '-'));       // -
            case ScancodeKeypadPlus: return (ushort)(0x4E00 | (alt ? 0 : '+'));       // +
            case ScancodeKeypadEnter: return (ushort)(0x1C00 | (alt ? 0 : ctrl ? 0x0A : 0x0D));   // enter
        }
        // 89..97 are 1..9, 98 is 0, 99 is the period
        var digits = numLock != shiftHeld;
        if (digits && !alt && !ctrl)
        {
            var ascii = sdl == ScancodeKeypadPeriod ? '.' : sdl == ScancodeKeypad0 ? '0' : (char)('1' + (sdl - ScancodeKeypad1));
            return (ushort)(scan << 8 | ascii);
        }
        // the keypad as cursor keys (num lock off): 89 End, 90 Down, 91 PageDown, 92 Left, 93 the centre key (5), 94 Right, 95 Home, 96 Up, 97 PageUp, 98 Insert, 99 Delete
        var edit = sdl switch { 89 => 77, 90 => 81, 91 => 78, 92 => 80, 94 => 79, 95 => 74, 96 => 82, 97 => 75, ScancodeKeypad0 => ScancodeInsert, ScancodeKeypadPeriod => 76, _ => 0 };
        if (edit == 0)
        {
            return (ushort)(scan << 8);                    // the centre key: its scan code, no ASCII
        }
        return (ushort)(GrayCode(edit, ctrl, alt, scan) << 8);
    }

    private static byte[] BuildPcScan()
    {
        var map = new byte[97];                            // SDL scancodes 4..100
        void Set(int sdl, int pc) => map[sdl - 4] = (byte)pc;
        // letters: A..Z by their keyboard rows
        var letters = new[] { 0x1E, 0x30, 0x2E, 0x20, 0x12, 0x21, 0x22, 0x23, 0x17, 0x24, 0x25, 0x26, 0x32, 0x31, 0x18, 0x19, 0x10, 0x13, 0x1F, 0x14, 0x16, 0x2F, 0x11, 0x2D, 0x15, 0x2C };
        for (var k = 0; k < 26; k++)
        {
            Set(4 + k, letters[k]);
        }
        for (var k = 0; k < 9; k++)
        {
            Set(30 + k, 0x02 + k);                         // 1..9
        }
        Set(39, 0x0B);                                     // 0
        Set(40, 0x1C); Set(41, 0x01); Set(42, 0x0E); Set(43, 0x0F); Set(44, 0x39);
        Set(45, 0x0C); Set(46, 0x0D); Set(47, 0x1A); Set(48, 0x1B); Set(49, 0x2B); Set(50, 0x2B);
        Set(51, 0x27); Set(52, 0x28); Set(53, 0x29); Set(54, 0x33); Set(55, 0x34); Set(56, 0x35);
        for (var k = 0; k < 10; k++)
        {
            Set(58 + k, 0x3B + k);                         // F1..F10
        }
        Set(68, 0x57); Set(69, 0x58);                      // F11, F12
        // gray keys: Insert, Home, PageUp, Delete, End, PageDown, Right, Left, Down, Up
        Set(73, 0x52); Set(74, 0x47); Set(75, 0x49); Set(76, 0x53); Set(77, 0x4F); Set(78, 0x51);
        Set(79, 0x4D); Set(80, 0x4B); Set(81, 0x50); Set(82, 0x48);
        // the keypad: / * - + enter 1..9 0 .
        Set(84, 0x35); Set(85, 0x37); Set(86, 0x4A); Set(87, 0x4E); Set(88, 0x1C);
        var pad = new[] { 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49 };
        for (var k = 0; k < 9; k++)
        {
            Set(89 + k, pad[k]);
        }
        Set(98, 0x52); Set(99, 0x53); Set(100, 0x56);
        return map;
    }
}
