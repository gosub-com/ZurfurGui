using ZurfurGui.WinForms;

namespace TestApp.WinForms;

internal static class Program
{
    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main()
    {
        WinStart.Start(ZurfurMain.MainApp);
    }
}