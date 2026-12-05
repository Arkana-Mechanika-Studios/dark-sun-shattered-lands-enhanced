using DarkSun.Presentation;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>The launcher window: shows a <see cref="LauncherForm"/> in an SDL window until the player plays or quits.</summary>
// DIVERGENCE: not in the original (the DOS game had no launcher)
internal static class Launcher
{
    /// <summary>Runs the launcher on the file's level of settings; on Play the settings are saved to <paramref name="path"/>.</summary>
    public static LauncherResult Run(HostSettings settings, string path, string? initialFolder)
    {
        if (!SDL_Init(InitVideo))
        {
            Console.Error.WriteLine($"SDL_Init: {Error()}");
            return LauncherResult.Quit;
        }
        try
        {
            // opens at the picture's own size (scale 1) and fits the window when it is resized or maximised, smoothly filtered (the display's event filter maps the mouse to the picture)
            using var display = new SdlDisplay(LauncherForm.Width, LauncherForm.Height, true, new DisplayOptions(false, 0, false, true, false) { OpeningScaleOverride = 1 }, systemCursor: true);
            var pixels = new uint[LauncherForm.Width * LauncherForm.Height];
            LauncherForm? form = null;
            string? Pick(string title) => FolderDialog.Pick(title, () =>
            {
                Pump(form!);
                if (form!.NeedsDraw)
                {
                    form.Draw(pixels);
                }
                display.Show(pixels);
            });
            form = new LauncherForm(settings, path, () => Pick("Choose the folder Dark Sun: Shattered Lands is installed in"), ClipboardText, initialFolder,
                LauncherContext.FromProgramFolder(), () => Pick("Choose the folder of your MT-32 ROM files"));
            while (form.Result is null)
            {
                if (!Pump(form))
                {
                    form.Quit();
                    break;
                }
                if (form.NeedsDraw)
                {
                    form.Draw(pixels);
                }
                display.Show(pixels);
                SDL_Delay(8);
            }
            if (form.SaveRequested && !settings.Save(path, out var error))
            {
                Console.Error.WriteLine($"Could not save {path}: {error}");
            }
            return form.Result ?? LauncherResult.Quit;
        }
        finally
        {
            SDL_Quit();
        }
    }

    /// <summary>Draws the form once into a hidden run and writes it as a PNG (a testing aid: <c>--launcher --snapshot OUT.png</c>).</summary>
    public static void Snapshot(HostSettings settings, string path, string? initialFolder, string output)
    {
        var form = new LauncherForm(settings, path, () => null, () => null, initialFolder, LauncherContext.FromProgramFolder());
        var pixels = new uint[LauncherForm.Width * LauncherForm.Height];
        form.Draw(pixels);
        PngWriter.WriteArgb(output, LauncherForm.Width, LauncherForm.Height, pixels);
    }

    private static string? ClipboardText()
    {
        var text = SDL_GetClipboardText();
        if (text == IntPtr.Zero)
        {
            return null;
        }
        var result = System.Runtime.InteropServices.Marshal.PtrToStringUTF8(text);
        SDL_free(text);
        return result;
    }

    // the display's event filter has already made the mouse points the form's pixels
    private static bool Pump(LauncherForm form)
    {
        while (SDL_PollEvent(out var e))
        {
            switch (e.Type)
            {
                case EventQuit:
                    return false;
                case EventKeyDown when ProblemReport.Take(e):
                    break;
                case EventMouseMotion:
                    form.Move((int)e.Motion.X, (int)e.Motion.Y);
                    break;
                case EventMouseButtonDown when e.Button.Button == ButtonLeft:
                    form.Down((int)e.Button.X, (int)e.Button.Y);
                    break;
                case EventMouseButtonUp when e.Button.Button == ButtonLeft:
                    form.Up((int)e.Button.X, (int)e.Button.Y);
                    break;
                case EventKeyDown:
                    form.Key(e.Keyboard.Symbol, e.Keyboard.Mod);
                    break;
                default:
                    break;
            }
        }
        return true;
    }
}
