using ZurfurGui.Base;
using ZurfurGui.Platform;
using Size = ZurfurGui.Base.Size;

namespace ZurfurGui.Windows.Interop;

/// <summary>
/// Supplies WinForms window metrics to the renderer.
/// </summary>
internal sealed class SkiaWindow : OsWindow
{
    readonly Form _form;
    readonly SkiaCanvas _canvas;
    public double Magnification { get; set; } = 1;

    public SkiaWindow(Form form, SkiaCanvas canvas)
    {
        _form = form;
        _canvas = canvas;
    }

    public double DevicePixelRatio => _canvas.DevicePixelRatio * Magnification;

    public Size InnerSize => _canvas.StyleSize;

    public Size OuterSize => new(_form.Width, _form.Height);

    public Size? ScreenSize => new(
        Screen.PrimaryScreen?.Bounds.Width ?? 0,
        Screen.PrimaryScreen?.Bounds.Height ?? 0);

    public Size? AvailScreenSize => _canvas.StyleSize;
}
