using System.Diagnostics;
using System.Net.Http.Headers;
using ZurfurGui.Base;
using ZurfurGui.Controls;
using ZurfurGui.Input;
using ZurfurGui.Property;
using ZurfurGui.Render;
using ZurfurGui.Styles;

namespace ZurfurGui.Windows;

/// <summary>
/// The AppWindow is either the main browser window, or a canvas inside a web page,
/// or the computer desktop when running as a native applications.   It is the root 
/// of the view tree and holds global app state.
/// 
/// It holds all the other windows:
///     MainAppView: The background app contained in the browser, canvas, or desktop application.
///     FloatingWindows: Windows that can be moved around by the user, and popup panels.
///     DialogWindows: Modal dialogs, each with its own scrim, always on top of everything else.
///     
/// Use View.AppWindow to get access to this object.
/// </summary>
public partial class AppWindow : Controllable, Renderable
{
    readonly bool DRAW_TEST_PATTERN = false;

    internal Renderer? Renderer { get; private set; }

    /// <summary>
    /// Gets the latest data for currently tracked pointer contacts.
    /// </summary>
    public IReadOnlyList<PointerContact> PointerContacts =>
        Renderer?.PointerRouter.GetContacts() ?? Array.Empty<PointerContact>();

    /// <summary>
    /// Gets currently captured pointer contacts and the views that own their capture.
    /// </summary>
    public IReadOnlyList<CapturedPointerContact> CapturedPointerContacts =>
        Renderer?.PointerRouter.GetCapturedContacts() ?? Array.Empty<CapturedPointerContact>();

    /// <summary>
    /// Triggered before rendering each frame
    /// </summary>
    public event EventHandler? PreRenderFrame;
    internal void CallPreRenderFrame()
    {
        CheckDialogs();
        PreRenderFrame?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Gets the device pixel ratio (DPR) of the window, which includes the user's zoom.  Layout units
    /// are magnified by this to get device pixels.  Returns 1 before the first frame.
    /// </summary>
    public double DevicePixelRatio
    {
        get
        {
            var dpr = Renderer?.DevicePixelRatio ?? 0;
            return dpr > 0 ? dpr : 1;
        }
    }

    /// <summary>
    /// Gets the movement slop in device pixels for a pointer device: how far a contact may move from
    /// where it went down and still be a stationary press.  Touch uses a larger value than mouse and
    /// pen.  The theme values are in layout units and are scaled by the DPR.
    /// </summary>
    public double GetMovementSlop(PointerDeviceKind device) =>
        (device == PointerDeviceKind.Touch ? Properties.MovementSlopTouch : Properties.MovementSlopMouse)
        * DevicePixelRatio;


    /// <summary>
    /// Create main AppWindow
    /// </summary>
    public AppWindow()
    {
        InitializeControl();
        View.Render = this;
        DataContext.PropertyChanged += OnAppWindowDataChanged;
    }


    /// <summary>
    /// Set the main app window
    /// </summary>
    public void SetMainappWindow(Controllable control)
    {
        _mainAppView.View.ClearChildren();
        _mainAppView.View.AddChild(control.View);
    }

    /// <summary>
    /// Show a control inside a window container.
    /// Call RemoveFromParent on the returned view to close the floating panel.  
    /// TBD: Some of these properties should represent initial location settings, then they dissapear.
    /// </summary>
    public Window ShowWindow(
        Controllable control,
        string? title = null,
        PointProp? location = null,  
        AlignProp ?align = null, 
        ThicknessProp? margin = null, 
        SizeProp? sizeRequst = null)
    {
        var window = new Window();
        window.View.SetProperty(Panel.Align, align ?? new(AlignHorizontal.Left, AlignVertical.Top));
        if (location != null)
            window.View.SetProperty(Panel.Offset, location.Value);
        if (margin != null)
            window.View.SetProperty(Panel.Margin, margin.Value);
        if (sizeRequst != null)
            window.View.SetProperty(Panel.SizeRequest, sizeRequst.Value);
        if (title != null)
            window.SetTitle(title);

        window.LoadControl(control);
        _floatingWindows.View.AddChild(window.View);
        return window;
    }

    /// <summary>
    /// Show a plain panel (no window chrome) at the given screen-space offset. 
    /// Used for dropdowns and tooltips. Remove the view when done.
    /// Call RemoveFromParent on the returned view to close the floating panel.  
    /// </summary>
    public View ShowFloatingPanel(Controllable control, PointProp location)
    {
        control.View.SetProperty(Panel.Align, new(AlignHorizontal.Left, AlignVertical.Top));
        control.View.SetProperty(Panel.VisualOffset, location);
        _floatingWindows.View.AddChild(control.View);
        return control.View;
    }

    /// <summary>
    /// Called by renderer so we can display some stats
    /// </summary>
    internal void SetAppWindowGlobals(Renderer renderer)
    {
        Renderer = renderer;
    }

    // Re-wrap all wrapping text when the break character sets change.
    void OnAppWindowDataChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppWindowData.WrapBreakBefore)
            || e.PropertyName == nameof(AppWindowData.WrapBreakAfter))
        {
            InvalidateWrappedText(View);
        }
    }

    // Invalidate the measure of every TextView below the view that has a wrap mode.  Measure
    // invalidation does not propagate down, so the tree has to be walked.
    static void InvalidateWrappedText(View view)
    {
        if (view.Controller is TextView { Properties.Mode: not TextMode.None })
            view.InvalidateMeasure();

        foreach (var child in view.Children)
            InvalidateWrappedText(child);
    }

    bool Renderable.IsHit(View view, HitTestContext context)
    {
        return false;
    }

    RenderResult Renderable.Render(View view, RenderContext context, Rect clientClip)
    {
        if (!DRAW_TEST_PATTERN)
            return RenderResult.Discard;

        var left = 15;
        var top = 50;
        var ls = 26;

        // Draw background numbers to check sizing
        var fillColor = new Color(0x80, 0x80, 0xF0);
        var font = new Font("sans-serif", 16);
        for (var i = 0; i < 30; i++)
        {
            for (var j = 0; j < 30; j++)
            {
                var x = i * 50;
                var y = j * 20;
                context.FillText(font, fillColor, $"{x / 10},{y / 10}", x, y);
            }
        }

        // Big "M.M."
        context.FillText(new Font("sans-serif", 500), fillColor, $"M.M.", left, top + 17 * ls);

        // Squares to compare with Big "M.M."
        var sx = 500;
        context.StrokeRect(new Pen(Colors.Red, 1), 10 + sx, 10, 50, 50);
        context.StrokeRect(new Pen(Colors.Green, 2), 60 + sx, 60, 50, 50);
        context.StrokeRect(new Pen(Colors.Blue, 3), 110 + sx, 110, 50, 50);
        context.StrokeRect(new Pen(new Color(255, 255, 0), 8), 160 + sx, 60, 50, 50);
        context.StrokeRect(new Pen(new Color(255, 0, 255), 16), 210 + sx, 10, 50, 50);
        return RenderResult.RenderedAll;
    }

}
