using DarkSun.Core.Frontend;
using DarkSun.Presentation.Gui.Interface;
using DarkSun.Presentation;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>Product-method adapter for the third GUI differential batch (contracts/differential/gui-v1-wave3-20, the maintainers' notes (not published)): 20 quiet-path functions. Each case builds the owned product objects from the typed state, calls the product method with every drawing/resource service rejecting, checks no unmapped owned state changed, and writes the exit state back.</summary>
// orig: gui3_* entries (sub_39628, sub_3986A, sub_39AF0, sub_39B1B, sub_2849C, sub_284BD, sub_3BF5E, sub_2D35F, sub_3F36C, sub_1F145, sub_212AB, sub_1F62E, sub_357AE, sub_6BD48, sub_87910, sub_38ACF, sub_38665, sub_3AFB3, sub_3AF56, sub_3D733); tests: DifferentialGuiWave3Tests
internal static class DifferentialGuiWave3
{
    public static bool Supports(string key) => key.StartsWith("gui3_",StringComparison.Ordinal);
    static GuiCursor<object> Cursor(JsonObject s) => new(Reject<IGuiCursorSurfaces<object>>(),Reject<IGuiCursorHandlers>(),new GuiPointerState(),new GuiColors())
    { DrawLocked=ReadShort(s,"draw_locked"),EraseLocked=ReadShort(s,"erase_locked"),PageFlipping=ReadShort(s,"flipping"),
      ShownPage=ReadShort(s,"shown"),WorkPage=ReadShort(s,"work"),Page=ReadShort(s,"page") };
    static void ReadCursor(JsonObject s,GuiCursor<object> c)
    { s["draw_locked"]=c.DrawLocked;s["erase_locked"]=c.EraseLocked;s["flipping"]=c.PageFlipping;s["shown"]=c.ShownPage;s["work"]=c.WorkPage;s["page"]=c.Page; }

    public static long Invoke(string key,JsonObject a,JsonObject s)
    {
        key=key[5..];
        if(key.StartsWith("cursor_") || key.StartsWith("display_"))
        {
            var c=Cursor(s);var before=Snapshot(c,"<DrawLocked>k__BackingField","<EraseLocked>k__BackingField","<PageFlipping>k__BackingField","<ShownPage>k__BackingField","<WorkPage>k__BackingField","<Page>k__BackingField");
            long result=0;
            switch(key)
            {
                case "cursor_draw_pages":c.DrawIfPagesAgree();break;
                case "cursor_erase_pages":c.EraseIfPagesAgree();break;
                case "cursor_draw_on_page":result=c.DrawOnPage(ReadShort(a,"requested_page"));break;
                case "cursor_erase_on_page":result=c.EraseOnPage(ReadShort(a,"requested_page"));break;
                default:
                    var hold=new GuiDisplayHold<object>(c);SetProperty(hold,"Count",checked((sbyte)ReadNumber(s,"hold_count")));
                    if(key=="display_hold")hold.Hold();else if(key=="display_release_held")hold.Release(ReadNumber(a,"force")!=0);else throw new NotSupportedException(key);
                    s["hold_count"]=hold.Count;break;
            }
            if(before!=Snapshot(c,"<DrawLocked>k__BackingField","<EraseLocked>k__BackingField","<PageFlipping>k__BackingField","<ShownPage>k__BackingField","<WorkPage>k__BackingField","<Page>k__BackingField"))throw new InvalidDataException("Unmapped cursor mutation");
            ReadCursor(s,c);return result;
        }
        if(key.StartsWith("idle_"))
        {
            var h=new GuiEboxHighlight(Reject<IGuiSurfaceOps>(),Reject<IGuiCursor>());
            var blink=new HighlightBlink(h,new InputQueue(64));
            var idle=new GuiIdle(h,blink,()=>ReadUInt(s,"clock")) { TickCounter=ReadUInt(s,"counter"),Mask=ReadUInt(s,"mask"),LastClock=ReadUInt(s,"last_clock") };
            var untouched=Snapshot(h);
            if(key=="idle_tick")idle.Tick();else if(key=="idle_timed")idle.Idle();else throw new NotSupportedException(key);
            if(untouched!=Snapshot(h))throw new InvalidDataException("Idle changed highlight");
            s["counter"]=idle.TickCounter;s["mask"]=idle.Mask;s["last_clock"]=idle.LastClock;return 0;
        }
        if(key=="pending")
        {
            var g=new GraphicsSurfaces(0x9000,0xff00);var c=new DrawContext(g) {DrawSurface=ReadShort(s,"draw_surface")};
            SetProperty(c,"PendingImage",ReadShort(s,"pending_image"));SetProperty(c,"PendingImageCopy",ReadShort(s,"pending_copy"));SetProperty(c,"PendingFlag",ReadShort(s,"pending_flag"));
            var untouched=DifferentialOwnedState.Snapshot(c,"<DrawSurface>k__BackingField","<PendingImage>k__BackingField","<PendingImageCopy>k__BackingField","<PendingFlag>k__BackingField");
            c.SetPending(ReadShort(a,"image"),ReadShort(a,"surface"),ReadShort(a,"flag"));
            if(untouched!=DifferentialOwnedState.Snapshot(c,"<DrawSurface>k__BackingField","<PendingImage>k__BackingField","<PendingImageCopy>k__BackingField","<PendingFlag>k__BackingField"))throw new InvalidDataException("Unmapped pending mutation");
            s["draw_surface"]=c.DrawSurface;s["pending_image"]=c.PendingImage;s["pending_copy"]=c.PendingImageCopy;s["pending_flag"]=c.PendingFlag;return 0;
        }
        if(key.StartsWith("text_"))
        {
            var surfaces=new GraphicsSurfaces(0x9000,0xff00);var engine=new TextEngine(surfaces,new SurfaceCanvases(surfaces));
            var engineBefore=DifferentialOwnedState.Snapshot(engine,"<Context>k__BackingField");
            if(key=="text_position")
            {
                var c=new TextContext {X=ReadShort(s,"x"),Y=ReadShort(s,"y")};engine.SetContext(c);
                var before=DifferentialOwnedState.Snapshot(c,"<X>k__BackingField","<Y>k__BackingField");
                engine.SetPosition(ReadShort(a,"x"),ReadShort(a,"y"));
                if(!ReferenceEquals(engine.Context,c) || engineBefore!=DifferentialOwnedState.Snapshot(engine,"<Context>k__BackingField") ||
                   before!=DifferentialOwnedState.Snapshot(c,"<X>k__BackingField","<Y>k__BackingField"))throw new InvalidDataException("Unmapped text context mutation");
                s["x"]=c.X;s["y"]=c.Y;return 0;
            }
            var first=new TextContext();var second=new TextContext();
            TextContext? Context(uint p) => p switch {0=>null,0x80000000=>first,0x80000100=>second,_=>throw new InvalidDataException("Context identity")};
            uint Pointer(TextContext? c) => c is null?0:ReferenceEquals(c,first)?0x80000000:ReferenceEquals(c,second)?0x80000100:throw new InvalidDataException("New context identity");
            engine.Context=Context(ReadUInt(s,"context_pointer"));
            if(key=="text_context_set")engine.SetContext(Context(ReadUInt(a,"new_pointer")));
            else if(key!="text_context_get")throw new NotSupportedException(key);
            var answer=Pointer(engine.Context);s["context_pointer"]=answer;return key=="text_context_get"?answer:0;
        }
        if(key=="move_caret_unequal")
        {
            var box=new GuiEbox();var before=DifferentialOwnedState.Snapshot(box);
            var result=box.MoveCaretWhenEqual(Reject<IGuiFontMetrics>(),ReadShort(a,"position"),ReadShort(a,"check"));
            if(before!=DifferentialOwnedState.Snapshot(box))throw new InvalidDataException("Unequal caret guard mutated box");
            return result;
        }
        var corners=ReadWords(s,"corners");var inner=ReadWords(s,"inner");
        var tag=key=="cycle_button"?GuiControlTag.Button:key=="find_control"?(ReadUInt(a,"tag")==0x4d465041?GuiControlTag.Apfm:GuiControlTag.Button):GuiControlTag.Apfm;
        var id=a.ContainsKey("id")?checked((int)ReadNumber(a,"id")):0;
        var control=new GuiControlRecord(tag,id,corners[0],corners[1],ReadShort(s,"width"),ReadShort(s,"height"),
            Flags:checked((ushort)ReadNumber(s,"flags")),Status:checked((ushort)ReadNumber(s,"status")),UserData:ReadUInt(s,"user"),
            Callback:Token(ReadUInt(s,"callback")),DrawFlags:checked((ushort)ReadNumber(s,"draw_flags")),
            BitmapId:ReadUInt(s,"bitmap_id"),Bitmap:Token(ReadUInt(s,"bitmap_pointer")),SecondBitmapId:ReadUInt(s,"second_id"),SecondBitmap:Token(ReadUInt(s,"second_pointer")),
            Inner:new(inner[0],inner[1],inner[2],inner[3]),StoredRectangle:new(corners[0],corners[1],corners[2],corners[3]));
        var controls=new GuiControls([control]);long returned=0;
        switch(key)
        {
            case "find_control":returned=ReferenceEquals(controls.Find(tag,id),control)?0x80001000:0;break;
            case "control_data":GuiControls.SetControlData(controls,id,ReadUInt(a,"value"),checked((int)ReadNumber(a,"mask")));break;
            case "cycle_button":controls.CycleButton(id,ReadShort(a,"flag"));break;
            case "release_empty_bitmaps":returned=controls.ReleaseBitmaps(control,_=>throw new InvalidDataException("Resource release requested"));break;
            case "frame_quiet":returned=controls.DrawFrame(control,ReadShort(a,"mode"),new GuiColors(),Reject<IGuiWidgetPainter>(),Reject<IGuiTextPainter>());break;
            case "draw_control_quiet":returned=controls.DrawControl(control,new QuietPainter(controls));break;
            case "place_no_resources":returned=controls.Place(control,Token(ReadUInt(a,"new_callback")),ReadShort(a,"left"),ReadShort(a,"top"),new QuietPainter(controls));break;
            default:throw new NotSupportedException(key);
        }
        var after=controls.All.Single();
        if(after with {Flags=control.Flags,Status=control.Status,UserData=control.UserData,Callback=control.Callback,Left=control.Left,Top=control.Top,StoredRectangle=control.StoredRectangle}!=control)
            throw new InvalidDataException("Unmapped control mutation");
        if(controls.StateChanged is not null)throw new InvalidDataException("Unexpected redraw hook");
        s["flags"]=after.Flags;s["status"]=after.Status;s["user"]=after.UserData;s["callback"]=Pointer(after.Callback);
        PutNumbers(s,"corners",new[]{after.Rectangle.Left,after.Rectangle.Top,after.Rectangle.Right,after.Rectangle.Bottom});
        return returned;
    }

    sealed class QuietPainter(GuiControls controls):IGuiControlPainter
    {
        public bool Initialize(GuiControlRecord control)
        {if(control.BitmapId!=0 || control.SecondBitmapId!=0)throw new InvalidDataException("Resource setup requested");return false;}
        public bool Draw(GuiControlRecord control,int mode) => controls.DrawFrame(control,mode,new GuiColors(),Reject<IGuiWidgetPainter>(),Reject<IGuiTextPainter>())!=0;
    }
}

/// <summary>A proxy handler that rejects every call: the quiet profiles must not reach drawing or resource services.</summary>
public class RejectCalls:DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod,object?[]? args) => throw new InvalidDataException("Unexpected external GUI call: "+targetMethod?.Name);
}
