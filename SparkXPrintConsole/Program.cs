using System.ComponentModel;
using System.Diagnostics;

namespace SparkXPrintConsole;

static class Program
{
    private const int MaxChecks = 20;
    private static readonly TimeSpan CheckPause = TimeSpan.FromMilliseconds(250);

    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main()
    {
        if (ShowOpenConsole()) return;

        // To customize application configuration such as set high DPI settings or default font,
        // see https://aka.ms/applicationconfiguration.
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }

    /// <summary>
    /// Shows the console that is already open, if there is one: two of them would write the same files,
    /// and tell the end of every print twice.
    /// </summary>
    private static bool ShowOpenConsole()
    {
        for (var i = 0; i < MaxChecks && FindOlderInstance() is { } console; i++)
        {
            if (console.MainWindowHandle != IntPtr.Zero)
            {
                DesktopStatus.BringToFront(console.MainWindowHandle);
                return true;
            }
            Thread.Sleep(CheckPause); // It is still opening, or closing
        }
        return false;
    }

    /// <summary>The same program, started before this one. A copy in another folder has files of its own.</summary>
    private static Process? FindOlderInstance()
    {
        using var current = Process.GetCurrentProcess();
        return Process.GetProcessesByName(current.ProcessName).FirstOrDefault(other =>
        {
            try
            {
                return string.Equals(other.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)
                    && (other.StartTime, other.Id).CompareTo((current.StartTime, current.Id)) < 0;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                return false; // Of another user, or closed in the meantime
            }
        });
    }
}