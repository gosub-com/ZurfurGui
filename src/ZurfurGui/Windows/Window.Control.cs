using ZurfurGui.Base;
using ZurfurGui.Controls;
using ZurfurGui.Input;
using ZurfurGui.Property;
using ZurfurGui.Render;

namespace ZurfurGui.Windows;

/// <summary>
/// A window is a wrapper to hold a component intended to be shown over the main app window.
/// It could be modal or modeless, and could cover the app completely when modal or can
/// be moved by the user when modeless.  The content is displayed inside a client area.
/// </summary>
public partial class Window : Controllable
{
    // Draws the window resize affordance without exposing a separate control type.
    private sealed class ResizeHandleTriangle : Renderable
    {
        // Draws a triangle in the resize handle's lower-right corner.
        public RenderResult Render(View view, RenderContext context, Rect clientClip)
        {
            var points = new double[]
            {
                view.Size.Width, 0,
                view.Size.Width, view.Size.Height,
                0, view.Size.Height
            };
            context.FillPolygon(new Brush(view.GetProperty(Panel.BorderColor)), points);
            return RenderResult.RenderedAll;
        }

        // Makes the full resize handle area available for pointer input.
        public bool IsHit(View view, HitTestContext context)
        {
            var position = view.toClient(context.Contact.DevicePosition);
            return new Rect(new(), view.Size).Contains(position);
        }
    }

    /// <summary>
    /// Initializes a window and registers its move, resize, and close interactions.
    /// </summary>
    public Window()
    {
        InitializeControl();
        resizeHandle.View.Render = new ResizeHandleTriangle();

        // Click on any control brings window to foreground
        View.AddEvent(Panel.PreviewPointerDown, (s, e) =>
        {
            View.BringToFront();
        });

        // Drag window events
        var titleBarPan = _titleBar.View.AddGestureRecognizer(new PanRecognizer(
            new PanOptions { MouseButtons = PointerButtons.Left | PointerButtons.Right, Flick = false, Slop = 0 }));
        titleBarPan.PanMoved += _titleBar_PanMoved;

        var contentPan = _windowContent.View.AddGestureRecognizer(
            new PanRecognizer(new PanOptions { Flick = false }));
        contentPan.PanMoved += _windowContent_PanMoved;

        var resizePan = resizeHandle.View.AddGestureRecognizer(new PanRecognizer(
            new PanOptions { MouseButtons = PointerButtons.Left | PointerButtons.Right, Flick = false, Slop = 0 }));
        resizePan.PanMoved += _resizeHandle_PanMoved;

        closeButton.View.AddGestureRecognizer(
            new ClickRecognizer((s, e) => View.RemoveFromParent()));
    }

    /// <summary>
    /// Receives parent-supplied content in the _windowContent.
    /// The loader adds parent-supplied content to ContentHost, so this control only needs to provide the host.
    /// </summary>
    public View ContentHost => _windowContent.View;


    /// <summary>
    /// Set the window contents to the given Controllable's View. 
    /// </summary>
    public void LoadControl(Controllable control)
    {
        _windowContent.View.ClearChildren();
        _windowContent.View.AddChild(control.View);
    }

    // Move the window as the title bar is panned
    void _titleBar_PanMoved(object? s, PanEventArgs e)
    {
        MoveWindow(ToParentVector(e.Delta));
    }

    // Move the window when the user pans its content.
    void _windowContent_PanMoved(object? s, PanEventArgs e)
    {
        MoveWindow(ToParentVector(e.Delta));
    }

    // Converts a recognizer displacement from device pixels to the window parent's layout units.
    Vector ToParentVector(Point displacement)
    {
        var scale = View.Parent?.Scale ?? 1;
        return new Vector(displacement.X / scale, displacement.Y / scale);
    }

    // Applies a drag or flick displacement in the window parent's coordinate space.
    void MoveWindow(Vector displacement)
    {
        View.SetProperty(Panel.Offset, View.GetProperty(Panel.Offset).Or(0) + displacement);
    }

    // Resize the window as the handle is panned
    void _resizeHandle_PanMoved(object? s, PanEventArgs e)
    {
        var diff = ToParentVector(e.Delta);

        // Update window offset
        var size = View.GetProperty(Panel.SizeRequest).Or(View.Size) + diff;
        var sizeMax = View.GetProperty(Panel.SizeMax).Or(double.PositiveInfinity);
        var sizeMin = View.GetProperty(Panel.SizeMin).Or(0).MaxZero;
        View.SetProperty(Panel.SizeRequest, size.Min(sizeMax).Max(sizeMin));
    }


    /// <summary>
    /// TBD: Needs to be an actual property
    /// </summary>
    public bool IsWindowWrappingVisible
    {
        get => _windowTitle.View.IsVisible;
        set
        {
            _windowTitle.View.IsVisible = value;
            resizeHandle.View.IsVisible = value;
        }
    }

    /// <summary>
    /// Set the window content
    /// </summary>
    public void SetContent(View content)
    {
        _windowContent.View.ClearChildren();
        _windowContent.View.AddChild(content);
    }

    /// <summary>
    /// Set the window title
    /// </summary>
    public void SetTitle(string title)
    {
        _titleText.DataContext.Text = new TextLines([title]);
    }

    /// <summary>
    /// Set the window title from text lines
    /// </summary>
    public void SetTitle(TextLines title)
    {
        _titleText.DataContext.Text = title;
    }

}
