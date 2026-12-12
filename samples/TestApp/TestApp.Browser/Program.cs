using ZurfurGui.Browser;

namespace TestApp.Browser;


public static class Program
{
    /// <summary>
    /// Called from Javascript with args[0] as the canvas to draw on.  Inside a web worker, args[0]
    /// is the worker marker and no GUI is created.
    /// </summary>
    private static void Main(string[] args)
    {
        Console.WriteLine($"C# Main called args: '{string.Join(" ", args)}'");

        // A web worker doesn't run MainApp, so register the worker methods here
        ZurfurMain.InitializeWorkers();
        BrowserStart.Start(args, ZurfurMain.MainApp);
    }
}
