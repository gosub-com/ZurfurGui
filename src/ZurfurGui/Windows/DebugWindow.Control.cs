using System.Security.Cryptography;
using ZurfurGui.Base;
using ZurfurGui.Controls;
using ZurfurGui.Platform;
using ZurfurGui.Render;

namespace ZurfurGui.Windows;

/// <summary>
/// Displays rendering, frame timing, and memory statistics for the application window.
/// </summary>
public partial class DebugWindow : Controllable
{
    Renderer.RendererStats _prevRenderStatsOneSecond;
    Renderer.RendererStats _prevRenderStatsFrame;

    string _line1 = "";
    string _line2 = "";

    string _line3 = "";
    double _fps = 0;

    /// <summary>
    /// Initializes a debug window and its statistics display.
    /// </summary>
    public DebugWindow()
    {
        InitializeControl();
    }


    void Controllable.OnAttach()
    {
        View.AppWindow!.PreRenderFrame += DebugWindow_PreRenderFrame;
    }
    void Controllable.OnDetach()
    {
        View.AppWindow!.PreRenderFrame -= DebugWindow_PreRenderFrame;
    }

    private void DebugWindow_PreRenderFrame(object? sender, EventArgs e)
    {
        if (View.AppWindow?.Renderer is not { } renderer)
            return;

        // Update some stats once per second
        var s = renderer.Stats;
        if (renderer.FpsUpdatedOnceASecond)
        {
            var diff = s - _prevRenderStatsOneSecond;
            if (diff.FrameCount == 0)
                return;

            var ivfc = 1.0 / diff.FrameCount;

            var totalMs = diff.TotalMs * ivfc;
            var measureMs = diff.MeasureMs * ivfc;
            var renderMs = diff.RenderMs * ivfc;
            var compositeMs = diff.CompositeMs * ivfc;
            var presentMs = diff.PresentMs * ivfc;
            var measureCount = diff.MeasureCount * ivfc;
            var renderCount = diff.RenderCount * ivfc;
            var compositeCount = diff.CompositeCount * ivfc;
            var presentBufferCount = diff.PresentBufferCount * ivfc;

            _fps = diff.FrameCount;
            _line1 = $"{_fps}, ms={totalMs:F1} ({measureMs:F2}, {renderMs:F2}, {compositeMs:F2}, {presentMs:F2})";
            _line2 = $"Meas={measureCount:F0}, Render={renderCount:F0}, Comp={compositeCount:F0}, Buff={presentBufferCount:F0}";
            _line3 = $"GC: {GC.CollectionCount(2)}, {GC.CollectionCount(1)}, {GC.CollectionCount(0)}, "
                + $"Mem={GC.GetTotalMemory(false) / 1024 / 1024} MB, DPR={renderer.Window.DevicePixelRatio:F2}";

            // Old stuff
            //$"DPR={_window.DevicePixelRatio:F2}, CDS={canvasDeviceSize:F2}, CSS={canvasStyleSize:F2}",
            //$"WIS={_window.InnerSize}, DPS={_canvas.DevicePixelSize?.ToString() ?? "?"}",
            //$"Screen size: ({_window.ScreenSize}), focus={_canvas.HasFocus}",
            //$"Text: {cStatsDiff.FillText}, Rects: {cStatsDiff.FillRect + cStatsDiff.StrokeRect}, Clips: {cStatsDiff.PushClips}",

            // Show once per second stuff
            _statsView.DataContext.Text = [
                $"{s.FrameCount}: {_line1}",
                _line2,
                _line3,
            ];
            _prevRenderStatsOneSecond = s;
        }
        
        if (_updateEveryFrame.DataContext.IsChecked == true)
        {
            var diff = s - _prevRenderStatsFrame;
            if (diff.FrameCount == 0)
                return;

            var ivfc = 1.0 / diff.FrameCount;
            var measureCount = diff.MeasureCount * ivfc;
            var renderCount = diff.RenderCount * ivfc;
            var compositeCount = diff.CompositeCount * ivfc;
            var presentBufferCount = diff.PresentBufferCount * ivfc;

            _statsView.DataContext.Text = [
                $"{s.FrameCount}: {_line1}",
            _line2 = $"Meas={measureCount:F0}, Render={renderCount:F0}, Comp={compositeCount:F0}, Buff={presentBufferCount:F0}",
            _line3,
            ];
        }
        _prevRenderStatsFrame = s;




    }
}
