using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DarkSun.Host.Sdl;

/// <summary>
/// Finds the SDL 3 library on Linux: the file beside the program first (a release carries it), then the runtime package's name
/// (libSDL3.so.0, which Linux systems install without the development package), then libSDL3.so. On Windows the loader finds SDL3.dll beside the program.
/// </summary>
// DIVERGENCE: not in the original (platform plumbing)
internal static class SdlLibrary
{
    private static readonly string[] LinuxNames = ["libSDL3.so.0", "libSDL3.so"];

    [ModuleInitializer]
    internal static void Register() => NativeLibrary.SetDllImportResolver(typeof(SdlLibrary).Assembly, Resolve);

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != SdlNative.LibraryName || !OperatingSystem.IsLinux())
        {
            return IntPtr.Zero;
        }
        foreach (var file in LinuxNames)
        {
            if (NativeLibrary.TryLoad(Path.Combine(AppContext.BaseDirectory, file), out var beside) || NativeLibrary.TryLoad(file, assembly, path, out beside))
            {
                return beside;
            }
        }
        return IntPtr.Zero;
    }
}
