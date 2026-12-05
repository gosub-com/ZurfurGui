using ZurfurGui.Base;
using ZurfurGui.Input;
using ZurfurGui.Render;

namespace ZurfurGui.Controls;

/// <summary>
/// A box with an optional text label.  <c>IsChecked</c> in the data context is true when checked,
/// false when unchecked, and null when indeterminate.  Observe changes through
/// <c>DataContext.PropertyChanged</c>.  See <see href="../../../docs/controls.md">docs/controls.md</see>.
/// </summary>
public partial class CheckBox : Controllable, Renderable
{
    const double MARK_THICKNESS_RATIO = 0.14;

    /// <summary>
    /// Initializes a check box and registers its click handler.
    /// </summary>
    public CheckBox()
    {
        InitializeControl();
        View.Render = this;
        View.AddGestureRecognizer(new ClickRecognizer(OnPointerClick));
    }

    // Moves to the next state.  Unchecked and checked toggle.  Indeterminate becomes checked, or
    // unchecked when three states are allowed, so the three-state cycle is false, true, null.
    void OnPointerClick(object? sender, PointerEvent e)
    {
        var data = DataContext;
        data.IsChecked = data.IsChecked switch
        {
            false => true,
            true => data.IsThreeState ? null : false,
            null => !data.IsThreeState
        };
    }

    // Draws the box, and the check mark or indeterminate dash.  The label is a child view.
    RenderResult Renderable.Render(View view, RenderContext context, Rect clientClip)
    {
        var properties = Properties;
        var size = Math.Max(0, properties.BoxSize);
        if (size == 0)
            return RenderResult.Discard;

        var x = 0.0;
        var y = Math.Round((view.Size.Height - size) / 2);
        var box = new Rect(x, y, size, size);
        var radius = properties.BoxRadius;
        context.FillRect(properties.BoxFillColor, box, radius);
        context.StrokeRect(new Pen(properties.BoxStrokeColor, 1), box.Deflate(0.5), radius);

        var mark = new Pen(properties.MarkColor, Math.Max(1.5, size * MARK_THICKNESS_RATIO));
        switch (DataContext.IsChecked)
        {
            case true:
                context.StrokePolyLine(mark, [
                    x + size * 0.22, y + size * 0.52,
                    x + size * 0.42, y + size * 0.72,
                    x + size * 0.78, y + size * 0.30]);
                break;
            case null:
                context.StrokePolyLine(mark, [
                    x + size * 0.26, y + size * 0.50,
                    x + size * 0.74, y + size * 0.50]);
                break;
        }
        return RenderResult.RenderedAll;
    }

    // The whole view is hit, including the gap between the box and the label.
    bool Renderable.IsHit(View view, HitTestContext context)
    {
        var p = view.toClient(context.Contact.DevicePosition);
        return new Rect(new(), view.Size).Contains(p);
    }
}
