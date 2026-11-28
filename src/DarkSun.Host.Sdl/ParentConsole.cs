using System.Runtime.InteropServices;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The program is a windowed program on Windows (no console window opens with the game). Started from a terminal, it attaches to the
/// terminal's console so that --version, the command modes and the messages are written there; with its output redirected to a file or
/// a pipe nothing changes (the handles are already valid). On other systems the program always has its terminal, if any.
/// </summary>
internal static class ParentConsole
{
    private const int AttachParentProcess = -1;
    private const int StdOutputHandle = -11;

    public static void Attach()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        var handle = GetStdHandle(StdOutputHandle);
        if (handle != IntPtr.Zero && handle != new IntPtr(-1))
        {
            return;
        }
        AttachConsole(AttachParentProcess);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int handle);
}
