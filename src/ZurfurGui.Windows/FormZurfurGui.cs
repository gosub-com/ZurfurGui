using SkiaSharp.Views.Desktop;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ZurfurGui.Render;
using ZurfurGui.Windows;
using ZurfurGui.Windows.Interop;

namespace ZurfurGui.Windows;

/// <summary>
/// Hosts a ZurfurGui application in a SkiaSharp-backed Windows Forms window.
/// </summary>
public partial class FormZurfurGui : Form
{
    readonly SkiaWindow _window;
    readonly SkiaCanvas _canvas;
    readonly Renderer _render;
    readonly double[] _magnifications =
        [0.25, 0.33, 0.5, 0.66, 0.75, 0.8, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4, 5];
    int _magnificationIndex = 7;
    DateTime _showInfo;
    CancellationTokenSource _cts;
    Task _vsyncTask = Task.CompletedTask;


    /// <summary>
    /// Blocks the current thread until the next vertical blanking interval (VSync) of the display.
    /// </summary>
    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    /// <summary>
    /// Initializes the SkiaSharp Windows Forms host and its ZurfurGui application window.
    /// </summary>
    /// <param name="mainAppEntry">The callback used to initialize the application window.</param>
    public FormZurfurGui(Action<AppWindow> mainAppEntry)
    {
        InitializeComponent();
        _cts = new CancellationTokenSource();
        var appWindow = Loader.Init(mainAppEntry);
        _canvas = new SkiaCanvas(skiaMain);
        _window = new SkiaWindow(this, _canvas);
        _render = new Renderer(_window, _canvas, appWindow);
        skiaMain.PaintSurface += SkiaMain_PaintSurface;
    }

    /// <summary>
    /// Start rendering after form is shown
    /// </summary>
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);

        if (_vsyncTask.IsCompleted)
        {
            skiaMain.MakeCurrent();
            skiaMain.Context?.SwapInterval = 0;
            var token = _cts.Token;
            _vsyncTask = Task.Run(() => VSyncLoop(token));
        }
    }

    private void VSyncLoop(CancellationToken token)
    {
        int isRendering = 0;

        while (!token.IsCancellationRequested)
        {
            // Block on the background thread until the DWM / monitor VSync
            if (DwmFlush() != 0)
                Thread.Sleep(16); // Fallback to ~60Hz if DwmFlush fails

            // Skip this tick if the GUI thread is still painting the previous frame
            if (!token.IsCancellationRequested
                && skiaMain.IsHandleCreated && !skiaMain.IsDisposed
                && Interlocked.CompareExchange(ref isRendering, 1, 0) == 0)
            {
                try
                {
                    skiaMain.BeginInvoke(() =>
                    {
                        try
                        {
                            if (!token.IsCancellationRequested && !skiaMain.IsDisposed)
                            {
                                skiaMain.Invalidate();
                                skiaMain.Update();
                            }
                        }
                        catch (Exception ex)
                        {
                            Debug.Assert(false);
                            Console.WriteLine($"Error during rendering: {ex.Message}");
                        }
                        finally
                        {
                            Interlocked.Exchange(ref isRendering, 0);
                        }
                    });
                }
                catch (Exception ex)
                {
                    Interlocked.Exchange(ref isRendering, 0);
                    Debug.Assert(false);
                    Console.WriteLine($"Error during rendering: {ex.Message}");
                }
            }
        }
    }

    /// <summary>
    /// Form closing, request to cancel present thread
    /// </summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel)
        {
            _cts.Cancel();
            _ = _vsyncTask.ContinueWith(_ => _cts.Dispose(), TaskScheduler.Default);
        }
    }


    private void SkiaMain_MouseWheel(object? sender, MouseEventArgs e)
    {
        if ((Control.ModifierKeys & Keys.Control) != Keys.Control)
            return;

        if (e.Delta < 0)
            _magnificationIndex = Math.Max(0, _magnificationIndex - 1);
        else
            _magnificationIndex = Math.Min(_magnifications.Length - 1, _magnificationIndex + 1);

        _window.Magnification = _magnifications[_magnificationIndex];
        labelInfo.Text = $"Magnification: {_magnifications[_magnificationIndex] * 100:F0}%";
        labelInfo.Visible = true;
        _showInfo = DateTime.UtcNow;
    }

    private void SkiaMain_PaintSurface(object? sender, SKPaintGLSurfaceEventArgs e)
    {
        try
        {
            var target = e.BackendRenderTarget;
            if (target.Width <= 0 || target.Height <= 0)
                return;

            _canvas.BeginFrame(e.Surface.Context, target.Width, target.Height);
            _render.RenderFrame();
            _canvas.Present(e.Surface.Canvas);
            labelInfo.Visible = DateTime.UtcNow - _showInfo < TimeSpan.FromSeconds(2);
        }
        catch (Exception ex)
        {
            Debug.Assert(false);
            _showInfo = DateTime.UtcNow;
            labelInfo.Text = $"ERROR: {ex.Message}";
            labelInfo.Visible = true;
            Console.WriteLine($"Error during rendering: {ex.Message}");
        }
    }
}
