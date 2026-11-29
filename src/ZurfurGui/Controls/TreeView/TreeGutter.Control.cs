using ZurfurGui.Base;
using ZurfurGui.Controls;
using ZurfurGui.Input;
using ZurfurGui.Property;
using ZurfurGui.Render;

namespace ZurfurGui.Controls.TreeView;

/// <summary>
/// How the expander of a node with children is drawn.
/// </summary>
public enum TreeExpanderStyle
{
    /// <summary>A box containing a plus (collapsed) or a minus (expanded).</summary>
    Box,

    /// <summary>A chevron pointing right (collapsed) or down (expanded).</summary>
    Chevron
}

/// <summary>
/// The shared drawing settings for a tree's line overlay and node gutters.
/// </summary>
internal sealed record TreeGutterStyle(
    double IndentWidth,
    bool ShowLines,
    bool ShowExpander,
    Color LineColor,
    double LineWidth,
    TreeExpanderStyle ExpanderStyle);

/// <summary>
/// The left side of a tree node row.  It draws the expander.  The <see cref="TreeView{Item}"/>
/// creates these and tells each one its position in the tree.
/// </summary>
internal sealed partial class TreeGutter : Renderable
{
    internal const double ExpanderSize = 9;

    int _depth;
    bool _hasChildren;
    bool _isExpanded;
    TreeGutterStyle _style = new(16, true, true, default, 1, TreeExpanderStyle.Box);

    /// <summary>
    /// Creates the gutter.
    /// </summary>
    public TreeGutter()
    {
        InitializeControl();
        View.Render = this;
    }

    /// <summary>
    /// Sets what the gutter draws and resizes it to fit the depth of the node.
    /// </summary>
    public void SetState(int depth, bool hasChildren, bool isExpanded, TreeGutterStyle style)
    {
        _depth = depth;
        _hasChildren = hasChildren;
        _isExpanded = isExpanded;
        _style = style;
        View.SetProperty(Panel.SizeRequest, new SizeProp((depth + 1) * style.IndentWidth, default));
        View.InvalidateRender();
    }

    /// <summary>
    /// Returns true if the device position is over the expander of a node that has children.
    /// </summary>
    public bool IsExpanderHit(Point devicePosition)
    {
        if (!_hasChildren || !_style.ShowExpander)
            return false;
        var p = View.toClient(devicePosition);
        var left = _depth * _style.IndentWidth;
        return p.X >= left && p.X < left + _style.IndentWidth && p.Y >= 0 && p.Y < View.Size.Height;
    }

    // Draws the expander.
    RenderResult Renderable.Render(View view, RenderContext context, Rect clientClip)
    {
        if (_style.LineColor.A == 0 || !_style.ShowExpander || !_hasChildren)
            return RenderResult.Discard;

        var brush = new Brush(_style.LineColor);
        DrawExpander(context, brush, _depth * _style.IndentWidth + _style.IndentWidth / 2,
            view.Size.Height / 2);
        return RenderResult.RenderedAll;
    }

    // Always false, so clicks go to the row behind the gutter.
    bool Renderable.IsHit(View view, HitTestContext context) => false;

    // Draws the box or chevron centered at the given point.
    void DrawExpander(RenderContext context, Brush brush, double cx, double cy)
    {
        var pen = new Pen(brush, _style.LineWidth);
        if (_style.ExpanderStyle == TreeExpanderStyle.Box)
        {
            var half = ExpanderSize / 2;
            context.StrokeRect(pen, cx - half, cy - half, ExpanderSize, ExpanderSize);
            context.StrokePolyLine(pen, [cx - 2.5, cy, cx + 2.5, cy]);
            if (!_isExpanded)
                context.StrokePolyLine(pen, [cx, cy - 2.5, cx, cy + 2.5]);
        }
        else if (_isExpanded)
            context.StrokePolyLine(pen, [cx - 3, cy - 1.5, cx, cy + 1.5, cx + 3, cy - 1.5]);
        else
            context.StrokePolyLine(pen, [cx - 1.5, cy - 3, cx + 1.5, cy, cx - 1.5, cy + 3]);
    }
}
