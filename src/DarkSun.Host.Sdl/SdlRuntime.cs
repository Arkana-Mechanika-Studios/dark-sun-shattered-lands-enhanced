using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>Runs a command with SDL's video system started.</summary>
internal static class SdlRuntime
{
    /// <summary>Starts SDL's video system, runs the body, and shuts SDL down again; a failed start is reported on the console and gives exit code 1.</summary>
    /// <param name="body">the command, which answers its exit code</param>
    public static int Run(Func<int> body)
    {
        if (!SDL_Init(InitVideo))
        {
            Console.Error.WriteLine($"SDL_Init: {Error()}");
            return 1;
        }
        try
        {
            return body();
        }
        finally
        {
            SDL_Quit();
        }
    }
}
