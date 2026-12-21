using System.Diagnostics;
using ZurfurGui.Base;
using ZurfurGui.Input;
using ZurfurGui.Layout;
using ZurfurGui.Property;
using ZurfurGui.Render;

namespace ZurfurGui.Controls;

/// <summary>
/// Specifies how a TextView lays out its lines.
/// </summary>
public enum TextMode
{
    /// <summary>Each text line is drawn on one line and is never wrapped.</summary>
    None,

    /// <summary>Lines wider than the available width are wrapped at break opportunities.</summary>
    Word,
}

/// <summary>
/// Displays text lines using the configured font and color.
/// </summary>
public partial class TextView : Controllable, Layoutable, Renderable
{
    const double CLIP_ROUNDING_ERROR = 0.0001; // Don't clip because of rounding errors
    const int CLIENT_CLIP_EXTRA_LINES = 2;

    Size _lastMeasuredSize;
    int _renderedFirstLine;
    int _renderedLastLine;
    double _lastWrapWidth = double.NaN;


    // NOTE: Do not use _layout for simple cases because TextView is fundamental,
    //       used everywhere, and should remain efficient for simple cases. 
    TextLayout? _layout; // Null when the text is drawn as is (no wrap, or it fits)

    /// <summary>
    /// Initializes a text view and assigns its layout and rendering handlers.
    /// </summary>
    public TextView()
    {
        InitializeControl();
        View.Render = this;
        View.Layout = this;
    }


    Size Layoutable.MeasureView(View view, MeasureContext measure, Size available)
    {
        // Quick exit if text hasn't changed since last measure (and the wrap width is the same)
        var wrap = Properties.Mode != TextMode.None;
        if (!view.Flags.HasFlag(ViewFlags.Measure) && (!wrap || available.Width == _lastWrapWidth))
            return _lastMeasuredSize;

        var font =  view.GetProperty(FontProperty);
        var fontName = font.Name ?? "Arial";
        var fontSize = font.Size.Or(16.0);
        var text = DataContext.Text;
        var metrics = measure.GetFontMetrics(fontName, fontSize);

        var size = MeasureLines(measure, fontName, fontSize, metrics, text);
        _lastWrapWidth = available.Width;

        // Wrap only if there is a bounded width, the app window is known, and the text is too wide
        var width = available.Width;
        var appWindow = wrap && double.IsFinite(width) ? view.AppWindow : null;
        if (appWindow == null || text.Count == 0 || size.Width <= width + CLIP_ROUNDING_ERROR)
        {
            if (_layout != null)
            {
                _layout = null;
                ResetRender(view);
            }
            _lastMeasuredSize = size;
            return size;
        }

        // Break sets are only read here, so unwrapped and fitting text never touch them
        var appData = appWindow.DataContext;
        _layout ??= new TextLayout();
        if (_layout.Update(text, width, fontName, fontSize,
            appData.WrapBreakBefore, appData.WrapBreakAfter, measure, metrics.LineHeight))
        {
            ResetRender(view);
        }

        // Height = (lines - 1) * lineHeight + (ascent + descent) for last line
        var runCount = _layout.Runs.Count;
        _lastMeasuredSize = new Size(
            _layout.MaxWidth,
            (runCount - 1) * metrics.LineHeight + metrics.Ascent + metrics.Descent);
        return _lastMeasuredSize;
    }

    // Measures each text line on its own line (the original, unwrapped measure).
    static Size MeasureLines(
        MeasureContext measure, string fontName, double fontSize, FontMetrics metrics, TextLines text)
    {
        var maxWidth = text.Count == 0 ? 0 : text.Max(line => measure.MeasureTextWidth(fontName, fontSize, line));

        // Height = (lines - 1) * lineHeight + (ascent + descent) for last line
        var height = text.Count == 0 ? 0
            : (text.Count - 1) * metrics.LineHeight + metrics.Ascent + metrics.Descent;

        return new Size(maxWidth, height);
    }

    // The drawn lines changed, so they must be drawn again even if the size is the same.
    void ResetRender(View view)
    {
        _renderedFirstLine = 0;
        _renderedLastLine = 0;
        view.InvalidateRender();
    }

    void Layoutable.ArrangeViews(View view, MeasureContext measure)
    {
        if (view.Children.Count != 0)
            throw new InvalidOperationException("Text layout does not support children");
    }

    RenderResult Renderable.Render(View view, RenderContext context, Rect clientClip)
    {
        var color = view.GetProperty(ColorProperty);
        var text = DataContext.Text;

        if (text.Count == 0 || color.A == 0)
        {
            _renderedFirstLine = 0;
            _renderedLastLine = 0;
            return RenderResult.Discard;
        }

        if (clientClip.IsEmpty)
        {
            _renderedFirstLine = 0;
            _renderedLastLine = 0;
            return RenderResult.RenderedClip;
        }

        var fontProp = view.GetProperty(FontProperty);
        var fontName = fontProp.Name ?? "Arial";
        var fontSize = fontProp.Size.Or(16.0);
        var metrics = context.MeasureContext.GetFontMetrics(fontName, fontSize);

        // Calculate range of lines to display (wrapped runs, or the text lines as is)
        var layout = _layout;
        var lineCount = layout?.Runs.Count ?? text.Count;
        var firstLine = 0;
        var lastLine = lineCount;
        if (metrics.LineHeight > 0)
        {
            firstLine = (int)Math.Floor((clientClip.Y - view.ContentRect.Y) / metrics.LineHeight);
            lastLine = (int)Math.Ceiling((clientClip.Bottom - view.ContentRect.Y) / metrics.LineHeight);
            firstLine = Math.Max(0, Math.Min(lineCount, firstLine));
            lastLine = Math.Max(firstLine, Math.Min(lineCount, lastLine));
        }

        // Re-use previous rendering if it's still valid
        if (!view.Flags.HasFlag(ViewFlags.Render)
            && firstLine >= _renderedFirstLine
            && lastLine <= _renderedLastLine)
        {
            return RenderResult.Keep;
        }

        // Draw a little above and below so we don't need to re-render on small scrolls
        var renderFirstLine = Math.Max(0, firstLine - CLIENT_CLIP_EXTRA_LINES);
        var renderLastLine = Math.Min(lineCount, lastLine + CLIENT_CLIP_EXTRA_LINES);
        _renderedFirstLine = renderFirstLine;
        _renderedLastLine = renderLastLine;

        // Clip if content size is larger than available size
        var contentSize = view.ContentRect.Size.Inflate(CLIP_ROUNDING_ERROR);
        if (contentSize.Width < view.DesiredContentSize.Width
            || contentSize.Height < view.DesiredContentSize.Height)
        {
            context.PushClip(view.ContentRect);
        }

        // Render visible lines
        var baselineY = view.ContentRect.Y + metrics.Ascent;
        var font = new Font(fontName, fontSize);
        var brush = new Brush(color);
        for (int i = renderFirstLine; i < renderLastLine; i++)
        {
            if (layout != null)
            {
                var run = layout.Runs[i];
                context.FillText(font, brush, run.Text, view.ContentRect.X + run.X, baselineY + run.Y);
            }
            else
            {
                var y = baselineY + i * metrics.LineHeight;
                context.FillText(font, brush, text[i], view.ContentRect.X, y);
            }
        }

        return renderFirstLine == 0 && renderLastLine == lineCount
            ? RenderResult.RenderedAll
            : RenderResult.RenderedClip;
    }

    bool Renderable.IsHit(View view, HitTestContext context)
    {
        var p = view.toClient(context.Contact.DevicePosition);
        return new Rect(new(0, 0), view.DesiredTotalSize).Contains(p);
    }



}

