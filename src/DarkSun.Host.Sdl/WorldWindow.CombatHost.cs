using System.Diagnostics;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Presentation;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

// The services combat calls, on the world window (a part of WorldWindow: the nested host reaches the window's own state).
internal sealed partial class WorldWindow
{
    /// <summary>The services combat calls, on this window.</summary>
    // orig: the services of combat call map section 5: sub_28D26 / sub_89FC8 (pumps), sub_292E1 / sub_284FD (redraw), sub_28F8D (the scroll to an actor, CameraScroll.ScrollToActor),
    // sub_5F861 (menu), sub_5FCAE (message window), sub_29C5F (sound), sub_45D1A (music)
    // DIVERGENCE: the sound and music of combat are not played (this window's combat host only notes the id in its status line)
    private sealed class WindowCombatHost(WorldWindow window) : ICombatHost
    {
        public void Pump() => window.Present();

        // orig: sub_89FC8 exe 0x82528 (42F2:002F): the actor's animation played to its end, the render loop's quantum of ticks and a redraw per pass (WorldPresentation.WaitAnimation, which the
        // power presentation and the traps wait through); a window without the presentation (no interface) pumps once
        public void Animate(int actor, int cycles)
        {
            if (window._session?.Presentation is { } presentation)
            {
                presentation.WaitAnimation(actor, cycles);
            }
            else
            {
                window.Present();
            }
        }

        // orig: sub_8A00B exe 0x8256B: the animation pass's redraws, without the clock wait (WorldUpdate.PumpAnimation)
        public void Passes(int count) => window._session?.Update.PumpAnimation((short)count);

        // orig: sub_89F7E exe 0x824DE -> sub_89975 exe 0x81ED5: a ranged attack's missile flies to its target
        public void Missile(int missile, int target) => window._session?.Presentation?.Missile(missile, target);

        // the scene redraw (sub_292E1, sub_284FD): the draw's effects on the world, then the present
        public void Redraw()
        {
            // orig: sub_292E1 exe 0x1E6E1 then sub_284FD exe 0x1D8FD: the scene draw's effects on the world come first (Viewport.Redraw: the deferred objects in the window get
            // their actors, an actor without a bitmap slot its bitmap through sub_30AFF), then the present. Native fight gpl148-r02: a creature cloned by the new round's script
            // (TurnOrder.NewRound) has its bitmap slot from the turn focus's redraw (sub_290D6 exe 0x1E4D6) in the same frame
            window._session?.World.Engine.View.Redraw();
            window.Present();
        }

        // the world scrolled the view to the actor (CameraScroll.ScrollToActor) when the window did not show it; this draws it
        public void CenterOn(int actor) => window.Present();

        // orig: the popup sub_5F861 exe 0x54F21 suspends the scene while it waits (sub_27B2A: the animations given up, the world off) and the caller sub_2871F resumes it (sub_27CC9, the animations
        // rebuilt) after the choice
        public int Menu(string title, IReadOnlyList<string> options)
        {
            var world = window.Session.World;
            world.SuspendScene();
            var chosen = window.Menu(title, options);
            world.ResumeScene();
            return chosen;
        }

        // orig: sub_5FCAE: the message window over the scene (the interface's); a window without the interface shows the text in the script window
        public void Message(string text)
        {
            if (window.Interface is { } ui)
            {
                ui.Message(text);
            }
            else
            {
                window.Message(text);
            }
        }

        public void Sound(int id) => window._status = $"sound {id}";

        public void Music(int id) => window._status = $"music {id}";
    }

    private void DrawWorld(IndexedCanvas canvas)
    {
        var view = Session.World.Engine.View;
        var member = Session.Clicks.Controlled is >= 0 and var m ? m : 0;
        if (_smoothing is { } smoothing && Session.View is RendererWorldView renderer)
        {
            // presentation only: the actors and the scroll drawn on the timeline of the world frames, one frame period behind the present
            var now = Stopwatch.GetTimestamp();
            smoothing.Sync(Session.World.Actors.CachedPosition, view.X, view.Y, now);
            smoothing.Present(now);
            var origin = smoothing.ViewOrigin;
            var cached = Session.World.Actors.CachedPosition;
            if (_trace is not null)
            {
                var at = cached(member);
                var offset = smoothing.ActorOffset(member, at.X, at.Y);
                _drawn = (at.X + offset.X, at.Y + offset.Y, at.X, at.Y, origin.X, origin.Y, view.X, view.Y, smoothing.RenderBehind);
            }
            renderer.Draw(canvas, Session.World, origin.X, origin.Y, actor => { var at = cached(actor); return smoothing.ActorOffset(actor, at.X, at.Y); });
        }
        else
        {
            if (_trace is not null)
            {
                var at = Session.World.Actors.CachedPosition(member);
                _drawn = (at.X, at.Y, at.X, at.Y, view.X, view.Y, view.X, view.Y, 1);
            }
            Session.View.Draw(canvas, Session.World, view.X, view.Y);
        }
        Interface?.Draw(_gui.Stack);
        // a character screen covers the frozen world, which shows through the transparent corners of its picture
        if (Screens is { Active: true })
        {
            Screens.Draw(canvas);
        }
        Automap?.Paint(_gui.Stack);
        if (SaveMenu is { Active: true, Window: { } selector })
        {
            // the selector is a window of the stack: the world's frame is under it, as under the interface's windows (Interface.Draw)
            _gui.Stack.Manager.ShowWindow(selector);
        }
    }

    private string Title()
    {
        var view = Session.World.Engine.View;
        var world = Session.World;
        return $"Dark Sun - {Session.RegionFile} ({view.X}, {view.Y}) [{CombatCommands.ModeName(world.Engine.Input.UpdateMode)}{(world.Registers.Mode != 0 ? ", combat" : "")}] {_status}{(Screens is { Status.Length: > 0 } ? " | " + Screens.Status : "")}";
    }
}
