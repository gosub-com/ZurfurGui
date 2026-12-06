using System.Reflection;
using System.Runtime.InteropServices.JavaScript;
using ZurfurGui.Browser.Interop;
using ZurfurGui.Render;
using ZurfurGui.Windows;
using ZurfurGui.Workers;

namespace ZurfurGui.Browser;

/// <summary>
/// Provides entry points for starting ZurfurGui in a browser host. See
/// <see href="../../docs/architecture.md">docs/architecture.md</see> for details about platform
/// hosting.
/// </summary>
public static partial class BrowserStart
{
    const string BROWSER_START_SCRIPT_NAME = "ZurfurGui.Browser.BrowserStart.js";

    /// <summary>
    /// Gets the embedded JavaScript module used to start the browser host.
    /// </summary>
    [JSExport]
    public static string GetBrowserStartScript()
    {
        return GetEmbeddedResourceString(BROWSER_START_SCRIPT_NAME);
    }

    private static string GetEmbeddedResourceString(string name)
    {
        try
        {
            var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            ArgumentNullException.ThrowIfNull(stream, $"Can't find resource file");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch
        {
            throw new ArgumentException($"Error loading embedded resource '{name}'");
        }
    }

    /// <summary>
    /// The first application argument when the application is started inside a web worker.
    /// </summary>
    const string WORKER_ARG = "--zurfur-worker";

    /// <summary>
    /// Starts the GUI on the canvas named by <c>args[0]</c> and begins rendering frames.  When
    /// the application is started inside a web worker (<c>args[0]</c> is the worker marker and
    /// <c>args[1]</c> is the worker name), no GUI is created.  Instead the worker methods are
    /// registered with <paramref name="initializeWorkers"/> and this function returns.
    /// </summary>
    /// <param name="args">The application arguments passed to <c>Main</c>.</param>
    /// <param name="mainAppEntry">The callback used to initialize the application window.</param>
    /// <param name="initializeWorkers">
    /// Registers the application's worker methods, normally <c>ZurfurMain.InitializeWorkers</c>.
    /// </param>
    public static void Start(string[] args, Action<AppWindow> mainAppEntry, Action initializeWorkers)
    {
        if (args.Length > 0 && args[0] == WORKER_ARG)
        {
            Worker.CurrentName = args.Length > 1 ? args[1] : "";
            Worker.PlatformFactory = _ => throw new NotSupportedException(
                "A worker can't create another worker");
            initializeWorkers();
            return;
        }

        Worker.PlatformFactory = BrowserWorker.Create;
        var canvasId = args[0];
        var lastSize = new Base.Size(-1, -1);
        var appWindow = Loader.Init(mainAppEntry);
        var window = new BrowserWindow();
        var canvas = new BrowserCanvas(canvasId, window);
        var renderer = new Renderer(window, canvas, appWindow);

        // On first render, allow an exception to percolate up and show an error message
        ScaleAndRender();
        BrowserWindow.RequestAnimationFrame(RetryScaleAndRender);
        return;

        void RetryScaleAndRender()
        {
            try
            {
                ScaleAndRender();
            }
            catch (Exception e)
            {
                Console.WriteLine($"Error while rendering: {e.Message}");
            }
            BrowserWindow.RequestAnimationFrame(RetryScaleAndRender);
        }

        void ScaleAndRender()
        {
            canvas.StyleSize = window.InnerSize;

            // Canvas size scales by device pixels
            var px = window.DevicePixelRatio;
            var deviceSize = canvas.DevicePixelSize;
            Base.Size size;
            if (deviceSize != null && deviceSize.Value.Width > 0 && deviceSize.Value.Height > 0)
            {
                // Pixel perfect
                size = deviceSize.Value;
            }
            else
            {
                // Close enough
                size = px * canvas.StyleSize;
            }
            if (size != lastSize)
                canvas.DeviceSize = size;
            lastSize = size;

            renderer.RenderFrame();
        }

    }
}