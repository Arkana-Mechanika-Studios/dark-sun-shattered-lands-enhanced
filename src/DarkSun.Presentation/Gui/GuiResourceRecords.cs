using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Gui;

/// <summary>
/// The control, text box, accelerator and window resources of RESOURCE.GFF decoded into the records the ported GUI works on. The original loads each of these resources
/// straight into memory and uses the bytes as the record (the offsets named in <see cref="GuiControlRecord"/>, <see cref="GuiEbox"/> and <see cref="GuiOpenWindow"/> are offsets
/// into the resource); here each is read field by field from those offsets.
/// </summary>
// orig: the resources vm_resource_get sub_34A33 exe 0x29E33 hands to the window builder sub_3617E exe 0x2B57E: BUTN and APFM (a control record, 110 and 116 bytes), EBOX (a text box
// record, 168 bytes), ACCL (an accelerator table, read by sub_3BC4E exe 0x3104E) and WIND (the window record: origin +0x96, flags +0x9E, the window's own sub-record +0xA2, the name
// length +0xF2, the entry count +0xF3, the entries from +0x105 + the name length); tests: GuiResourceRecordsTests
// UNCERTAIN: the BUTN fields beyond the ones the ported initialiser and draw routines read are not decoded (the tail of the record holds the cells the window code writes)
public static class GuiResourceRecords
{
    private const int Flags = 0x0C;
    private const int DrawFlags = 0x0E;
    private const int Width = 0x28;
    private const int Height = 0x2A;
    private const int BitmapId = 0x2C;
    private const int SecondBitmapId = 0x34;
    private const int Caption = 0x3C;
    private const int Status = 0x58;
    private const int UserData = 0x62;
    private const int IconId = 0x64;
    private const int HoverId = 0x66;
    private const int DragX = 0x68;
    private const int DragY = 0x6A;
    private const int Hotkey = 0x6C;
    private const int Label = 0x6D;
    private const int IdAt = 8;

    // the window record: the window's own control sub-record starts at +0xA2 = +0x96 + the control's +0x0C
    private const int WindowFlags = 0x9E;
    private const int WindowBody = 0x96;
    private const int NameLength = 0xF2;
    private const int EntryCount = 0xF3;
    private const int Name = 0x105;
    private const int EntrySize = 30;

    // the text box record
    private const int EboxLineCapacity = 0x10;
    private const int EboxRecordCapacity = 0x12;
    private const int EboxPointCapacity = 0x14;
    private const int EboxTextSize = 0x16;
    private const int EboxEnterCommand = 0x18; // orig: the command the Enter key sends (GuiEbox.EnterCommand, read by sub_3CCE3); EBOX 4001 of the save dialog holds 4001
    private const int EboxControlFlags = 0x1A;
    private const int EboxControlDrawFlags = 0x1C;
    private const int EboxControlRectangle = 0x1E;
    private const int EboxControlBase = 0x0E; // orig: the text box record holds a control record from +0x0E (its flags +0x0C are at +0x1A): the pictures' ids are at +0x2C and +0x34 of it
    private const int EboxBounds = 0x7A;
    private const int EboxTextArea = 0x82;
    private const int EboxFlags = 0x96;

    // the accelerator table
    private const int AcceleratorCount = 0x0C;
    private const int AcceleratorFirst = 0x0E;
    private const int AcceleratorSize = 5;

    /// <summary>A BUTN or APFM resource as a control record at (0, 0): the window builder places it.</summary>
    /// <param name="resource">the resource bytes</param>
    /// <returns>the record, or null when the resource is too short to be one</returns>
    public static GuiControlRecord? Control(ReadOnlySpan<byte> resource)
    {
        if (resource.Length < Hotkey + 1)
        {
            return null;
        }
        var tag = Tag(resource, 0);
        var button = tag == GuiControlTag.Button;
        var afpm = tag == GuiControlTag.Apfm;
        return new GuiControlRecord(tag, Dword(resource, IdAt), 0, 0, Word(resource, Width), Word(resource, Height),
            Flags: (ushort)Word(resource, Flags), Status: (ushort)Word(resource, Status), UserData: afpm ? (uint)Dword(resource, UserData) : 0,
            DrawFlags: (ushort)Word(resource, DrawFlags), Caption: Text(resource.Slice(Caption, GuiControls.CaptionLength)), Hotkey: resource[Hotkey],
            BitmapId: (uint)Dword(resource, BitmapId), SecondBitmapId: (uint)Dword(resource, SecondBitmapId),
            HoverId: afpm ? Word(resource, HoverId) : 0, Label: button ? ButtonLabel(resource) : "",
            IconId: button ? (uint)Dword(resource, IconId) : 0,
            DragOffsetX: afpm ? (short)Word(resource, DragX) : 0, DragOffsetY: afpm ? (short)Word(resource, DragY) : 0);
    }

    /// <summary>An EBOX resource as a text box with its control record.</summary>
    /// <returns>the resource, or null when the bytes are too short to be one</returns>
    public static GuiEboxResource? Ebox(ReadOnlySpan<byte> resource)
    {
        if (resource.Length < EboxFlags + 2)
        {
            return null;
        }
        var left = (short)Word(resource, EboxControlRectangle);
        var top = (short)Word(resource, EboxControlRectangle + 2);
        var right = (short)Word(resource, EboxControlRectangle + 4);
        var bottom = (short)Word(resource, EboxControlRectangle + 6);
        var control = new GuiControlRecord(GuiControlTag.Ebox, Dword(resource, IdAt), left, top, right - left + 1, bottom - top + 1,
            Flags: (ushort)Word(resource, EboxControlFlags), DrawFlags: (ushort)Word(resource, EboxControlDrawFlags),
            BitmapId: (uint)Dword(resource, EboxControlBase + BitmapId), SecondBitmapId: (uint)Dword(resource, EboxControlBase + SecondBitmapId));
        var box = new GuiEbox
        {
            LineCapacity = Word(resource, EboxLineCapacity),
            RecordCapacity = Word(resource, EboxRecordCapacity),
            PointCapacity = Word(resource, EboxPointCapacity),
            TextSize = Word(resource, EboxTextSize),
            Bounds = Rectangle(resource, EboxBounds),
            TextArea = Rectangle(resource, EboxTextArea),
            Flags = (ushort)Word(resource, EboxFlags),
            EnterCommand = (ushort)Word(resource, EboxEnterCommand),
            ControlId = control.Id,
        };
        return new GuiEboxResource(box, control);
    }

    /// <summary>An ACCL resource as an accelerator table.</summary>
    /// <returns>the table, or null when the bytes are too short for the entries they count</returns>
    public static GuiAcceleratorTable? Accelerators(ReadOnlySpan<byte> resource)
    {
        if (resource.Length < AcceleratorFirst)
        {
            return null;
        }
        var count = Word(resource, AcceleratorCount);
        if (AcceleratorFirst + count * AcceleratorSize > resource.Length)
        {
            return null;
        }
        var entries = new GuiAccelerator[count];
        for (var k = 0; k < count; k++)
        {
            var at = AcceleratorFirst + k * AcceleratorSize;
            entries[k] = new GuiAccelerator((ushort)Word(resource, at + 1), (short)Word(resource, at + 3));
        }
        return new GuiAcceleratorTable(entries);
    }

    /// <summary>A WIND resource as a window: its id, flags, name, its own sub-record (size, pictures and look flags) and the entries of its template, none of them loaded yet.</summary>
    /// <returns>the window, or null when the bytes are too short for the entries they count</returns>
    public static GuiOpenWindow? Window(ReadOnlySpan<byte> resource)
    {
        if (resource.Length < Name)
        {
            return null;
        }
        var nameLength = resource[NameLength];
        var count = resource[EntryCount];
        var first = Name + nameLength;
        if (first + count * EntrySize > resource.Length)
        {
            return null;
        }
        var window = new GuiOpenWindow(new GuiControls([]))
        {
            Id = (uint)Dword(resource, IdAt),
            Flags = (ushort)Word(resource, WindowFlags),
            Title = Encoding.Latin1.GetString(resource.Slice(Name, nameLength)),
        };
        window.Body = new GuiControlRecord(GuiControlTag.Window, Dword(resource, IdAt), 0, 0, Word(resource, WindowBody + Width), Word(resource, WindowBody + Height),
            Flags: (ushort)Word(resource, WindowBody + Flags), DrawFlags: (ushort)Word(resource, WindowBody + DrawFlags),
            BitmapId: (uint)Dword(resource, WindowBody + BitmapId), SecondBitmapId: (uint)Dword(resource, WindowBody + SecondBitmapId));
        for (var k = 0; k < count; k++)
        {
            var at = first + k * EntrySize;
            window.Entries.Add(new GuiWindowEntry(Tag(resource, at + 4), (uint)Dword(resource, at + 8))
            {
                Left = (short)Word(resource, at + 0x0C),
                Top = (short)Word(resource, at + 0x0E),
                Right = (short)Word(resource, at + 0x10),
                Bottom = (short)Word(resource, at + 0x12),
                Flags = (ushort)Word(resource, at + 0x1C),
            });
        }
        return window;
    }

    private static GuiRectangle Rectangle(ReadOnlySpan<byte> resource, int at) =>
        new((short)Word(resource, at), (short)Word(resource, at + 2), (short)Word(resource, at + 4), (short)Word(resource, at + 6));

    private static string Tag(ReadOnlySpan<byte> resource, int at) => Encoding.Latin1.GetString(resource.Slice(at, 4));

    private static int Word(ReadOnlySpan<byte> resource, int at) => BinaryPrimitives.ReadUInt16LittleEndian(resource[at..]);

    private static int Dword(ReadOnlySpan<byte> resource, int at) => BinaryPrimitives.ReadInt32LittleEndian(resource[at..]);

    private static string Text(ReadOnlySpan<byte> bytes)
    {
        var end = bytes.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? bytes : bytes[..end]);
    }

    // the label of a button: a length byte and the characters, kept as long as the length byte says (the ported initialiser measures and copies it up to a terminator, and the label
    // setter fills as many characters as the length byte gives, so the header button of the character screens, 20 zero bytes, keeps its room)
    private static string ButtonLabel(ReadOnlySpan<byte> resource)
    {
        if (resource.Length <= Label)
        {
            return "";
        }
        var length = Math.Min((int)resource[Label], resource.Length - Label - 1);
        return Encoding.Latin1.GetString(resource.Slice(Label + 1, length));
    }
}
