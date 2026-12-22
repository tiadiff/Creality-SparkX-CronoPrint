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
        // To customize application configuration such as set high DPI settings or default font,
        // see https://aka.ms/applicationconfiguration.
        ApplicationConfiguration.Initialize();

        for (var i = 0; i < MaxChecks && !UserData.TryLock(); i++)
        {
            if (ShowOpenConsole()) return;
            Thread.Sleep(CheckPause); // It is still opening, or closing
        }
        Application.Run(new MainForm());
    }

    /// <summary>Shows the console that is already working on the same data. False when it has no window.</summary>
    private static bool ShowOpenConsole()
    {
        using var console = UserData.FindOwner();
        try
        {
            if (console == null || console.MainWindowHandle == IntPtr.Zero) return false;

            // Another copy of the program, for example the version before this one
            var path = console.MainModule?.FileName;
            if (path != null && !string.Equals(path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    $"È già aperta un'altra copia della console:\n{path}\n\nUsa gli stessi dati di questa: chiudila, poi riapri questa.",
                    DesktopStatus.DefaultTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            DesktopStatus.BringToFront(console.MainWindowHandle);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return false; // Closed in the meantime, or of an administrator
        }
    }
}
