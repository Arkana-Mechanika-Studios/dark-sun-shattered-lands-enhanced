namespace DarkSun.Host.Sdl;

/// <summary>Reads the command line's options.</summary>
internal static class CommandLine
{
    /// <summary>The word after the option's name, or null when the option is missing or last.</summary>
    /// <param name="args">the command line</param>
    /// <param name="name">the option's name, for example "--save"</param>
    public static string? Option(string[] args, string name) => Array.IndexOf(args, name) is var at && at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
}
