using ZurfurGui.Windows;

namespace ZurfurGui.Windows;

/// <summary>
/// Provides the entry point for starting ZurfurGui with the SkiaSharp WinForms host.
/// </summary>
public static class WinStart
{
    /// <summary>
    /// Initializes the SkiaSharp WinForms host and runs the application window.
    /// </summary>
    /// <param name="mainAppEntry">The callback used to initialize the application window.</param>
    public static void Start(Action<AppWindow> mainAppEntry)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        Application.Run(new FormZurfurGui(mainAppEntry));
    }
}
