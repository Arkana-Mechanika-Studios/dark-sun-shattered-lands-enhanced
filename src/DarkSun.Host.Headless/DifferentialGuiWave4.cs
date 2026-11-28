using DarkSun.Core.Frontend;
using System.Reflection;
using System.Text.Json.Nodes;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>Product-method adapter for the fourth GUI differential batch (contracts/differential/gui-v1-wave4-10 and gui-v1-wave4-edges): 10 guarded cursor, menu, editor, window and blink functions, with unexpected callbacks and collateral mutations rejected.</summary>
// orig: gui4_* entries (sub_3964D, sub_3988F, sub_39FF8, sub_3A070, sub_37F0D, sub_37F78, sub_3CCE3, sub_3D774, sub_36E4A, sub_3D6AB); tests: DifferentialGuiWave3Tests
internal static class DifferentialGuiWave4
{
    public static bool Supports(string key)=>key.StartsWith("gui4_",StringComparison.Ordinal);
    static GuiDrawServices Draw()=>new(Reject<IGuiDrawContext>(),Reject<IGuiCursor>(),new GuiColors(),Reject<IGuiWidgetPainter>(),Reject<IGuiTextPainter>());
    static GuiEboxHighlight Highlight()=>new(Reject<IGuiSurfaceOps>(),Reject<IGuiCursor>());
    static GuiRectangle Rect(JsonObject s,string n)
    {var v=s[n]!.AsArray().Select(x=>checked((short)x!.GetValue<long>())).ToArray();return new(v[0],v[1],v[2],v[3]);}

    public static long Invoke(string key,JsonObject a,JsonObject s)
    {
        key=key[5..];
        if(key is "draw_locked" or "erase_locked" or "set_bitmap_locked" or "repaint_no_bitmap")
        {
            var c=new GuiCursor<object>(Reject<IGuiCursorSurfaces<object>>(),Reject<IGuiCursorHandlers>(),new GuiPointerState(),new GuiColors());
            if(key=="repaint_no_bitmap")
            {var before=Snapshot(c);c.RepaintPageFlipped();if(before!=Snapshot(c))throw new InvalidDataException("Null bitmap repaint mutated cursor");return 0;}
            c.DrawLocked=ReadShort(s,"draw_locked");c.EraseLocked=ReadShort(s,"erase_locked");c.PageFlipping=ReadShort(s,"flipping");c.ShownPage=ReadShort(s,"shown");c.WorkPage=ReadShort(s,"work");c.Page=ReadShort(s,"page");
            if(key=="set_bitmap_locked")
            {
                c.DefaultBitmap=Token(ReadUInt(s,"default_bitmap"));c.Bitmap=Token(ReadUInt(s,"bitmap"));c.OwnsBitmap=false;c.Frame=unchecked((short)(ushort)ReadUInt(s,"frame"));
                var before=Snapshot(c,"<Bitmap>k__BackingField","<OwnsBitmap>k__BackingField","<Frame>k__BackingField");
                var result=c.SetBitmap(Token(ReadUInt(a,"bitmap")),checked((ushort)ReadNumber(a,"frame")));
                if(before!=Snapshot(c,"<Bitmap>k__BackingField","<OwnsBitmap>k__BackingField","<Frame>k__BackingField"))throw new InvalidDataException("Unmapped cursor mutation");
                s["bitmap"]=Pointer(c.Bitmap);s["owns_bitmap"]=c.OwnsBitmap?1:0;s["frame"]=(ushort)c.Frame;return result;
            }
            var unchanged=Snapshot(c);if(key=="draw_locked")c.Draw();else c.Erase();
            if(unchanged!=Snapshot(c))throw new InvalidDataException("Locked body mutated cursor");return 0;
        }
        if(key is "free_leaf_submenus" or "prepare_empty_bitmaps")
        {
            var child=new GuiMenu();var root=new GuiMenu {Id=ReadUInt(s,"m0_id"),Bounds=Rect(s,"m0_bounds"),Selected=ReadShort(s,"m0_selected")};
            for(var i=0;i<ReadNumber(s,"m0_count");i++)
            {
                var p=$"m0_i{i}_";var link=ReadUInt(s,p+"link");
                root.Add(new GuiMenuItem("",Rect(s,p+"bounds"),checked((ushort)ReadNumber(s,p+"flags")),link,
                    key=="prepare_empty_bitmaps"?child:null,checked((ushort)ReadNumber(s,p+"command")),BitmapId:ReadUInt(s,p+"bitmap")));
            }
            var before=DifferentialOwnedState.Snapshot(root);var childBefore=DifferentialOwnedState.Snapshot(child);
            var result=key=="free_leaf_submenus"?root.FreeSubmenus():root.PrepareBitmaps(Reject<IGuiResources>());
            if(before!=DifferentialOwnedState.Snapshot(root) || childBefore!=DifferentialOwnedState.Snapshot(child))throw new InvalidDataException("Menu preparation/release mutated owned tree");
            return result;
        }
        if(key=="key_control_only")
        {
            var box=new GuiEbox();var h=Highlight();h.PendingCommand=checked((ushort)ReadNumber(s,"pending_command"));
            var draw=Draw();var errors=new GuiErrorState();var before=DifferentialOwnedState.Snapshot(box);var hs=Snapshot(h,"<PendingCommand>k__BackingField");
            var result=box.HandleKey(checked((ushort)ReadNumber(a,"key")),Reject<IGuiFontMetrics>(),draw,h,0,errors);
            if(before!=DifferentialOwnedState.Snapshot(box) || hs!=Snapshot(h,"<PendingCommand>k__BackingField") || errors.Code!=0)throw new InvalidDataException("Unmapped control-key mutation");
            s["pending_command"]=h.PendingCommand;return result;
        }
        if(key=="scroll_hidden")
        {
            var box=new GuiEbox {SelectedLine=ReadShort(s,"selected_line"),Window=new GuiOpenWindow(new GuiControls([])) {Flags=4}};
            SetProperty(box.LineHeights,"Count",checked((int)ReadNumber(s,"line_count")));box.ScrollCache.FirstLine=ReadShort(s,"first_line");
            var before=DifferentialOwnedState.Snapshot(box,"<SelectedLine>k__BackingField","<ScrollCache>k__BackingField");
            var cache=DifferentialOwnedState.Snapshot(box.ScrollCache,"<FirstLine>k__BackingField");var draw=Draw();var h=Highlight();var hs=Snapshot(h);var errors=new GuiErrorState();
            box.ScrollBack(ReadShort(a,"count"),draw,h,0,errors);
            if(before!=DifferentialOwnedState.Snapshot(box,"<SelectedLine>k__BackingField","<ScrollCache>k__BackingField") ||
               cache!=DifferentialOwnedState.Snapshot(box.ScrollCache,"<FirstLine>k__BackingField") || hs!=Snapshot(h) || errors.Code!=0)throw new InvalidDataException("Unmapped hidden scroll mutation");
            s["selected_line"]=(short)box.SelectedLine;s["first_line"]=box.ScrollCache.FirstLine;return 0;
        }
        if(key=="deactivate_empty")
        {
            var draw=Draw();var windows=new GuiWindowList();var target=new GuiKeyTarget();var interaction=new GuiInteraction();var clips=new GuiClipState(draw.Context);
            var pointer=new GuiPointerState();var h=Highlight();var errors=new GuiErrorState();
            var cursor=new GuiCursor<object>(Reject<IGuiCursorSurfaces<object>>(),Reject<IGuiCursorHandlers>(),pointer,draw.Colors);
            var manager=new GuiManager(new(windows,target,interaction,clips,new GuiWindowClips(windows,clips,draw.Context),draw,cursor,pointer,h,
                Reject<IGuiSurfaceOps>(),Reject<IGuiFontMetrics>(),errors,Reject<IGuiDisplay>(),319));
            var window=new GuiOpenWindow(new GuiControls([]));
            string State()=>string.Join("|",DifferentialOwnedState.Snapshot(window),DifferentialOwnedState.Snapshot(windows),DifferentialOwnedState.Snapshot(target),DifferentialOwnedState.Snapshot(interaction),
                Snapshot(clips),DifferentialOwnedState.Snapshot(pointer),Snapshot(h),Snapshot(cursor),DifferentialOwnedState.Snapshot(errors),DifferentialOwnedState.Snapshot(draw.Colors));
            var before=State();var result=manager.DeactivateWindow(window);if(before!=State())throw new InvalidDataException("Empty window deactivation mutated state");return result;
        }
        if(key=="blink_refused_queue")
        {
            var h=Highlight();h.Mode=ReadShort(s,"mode");var queue=new InputQueue(64) {Installed=false};SetProperty(queue,"Error",checked((ushort)ReadNumber(s,"queue_error")));
            var blink=new HighlightBlink(h,queue) {OnDuration=ReadShort(s,"on_duration"),OffDuration=ReadShort(s,"off_duration"),Counter=checked((ushort)ReadNumber(s,"counter")),Paused=ReadShort(s,"paused")};
            var hs=Snapshot(h,"<Mode>k__BackingField");var qs=DifferentialOwnedState.Snapshot(queue,"<Error>k__BackingField");var result=blink.Tick();
            if(hs!=Snapshot(h,"<Mode>k__BackingField") || qs!=DifferentialOwnedState.Snapshot(queue,"<Error>k__BackingField") ||
                blink.OnDuration!=ReadShort(s,"on_duration") || blink.OffDuration!=ReadShort(s,"off_duration") || blink.Paused!=ReadShort(s,"paused"))throw new InvalidDataException("Unmapped blink mutation");
            s["mode"]=h.Mode;s["counter"]=blink.Counter;s["queue_error"]=queue.Error;return result;
        }
        throw new NotSupportedException(key);
    }
}
