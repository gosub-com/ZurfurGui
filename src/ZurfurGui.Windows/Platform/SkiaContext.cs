using System.Diagnostics;
using SkiaSharp;
using ZurfurGui.Platform;
using Color = ZurfurGui.Base.Color;

namespace ZurfurGui.Windows.Interop;

/// <summary>
/// Replays ZurfurGui's canvas-like render commands onto a persistent Skia bitmap.
/// </summary>
internal sealed class SkiaContext : OsContext, IDisposable
{
    readonly Func<SKCanvas> _getCanvas;
    readonly Dictionary<int, string> _marshaledStrings = new();
    readonly Stack<int> _clipStack = new();
    readonly SKPaint _fillPaint = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    readonly SKPaint _strokePaint = new() { IsAntialias = true, Style = SKPaintStyle.Stroke };
    SKFont? _font;
    string? _fontName;
    double _fontSize;

    public SkiaContext(Func<SKCanvas> getCanvas)
    {
        _getCanvas = getCanvas;
        SetFont("Arial", 16);
    }

    void OsContext.MarshalString(string? value, int index)
    {
        if (value is null)
            _marshaledStrings.Remove(index);
        else
            _marshaledStrings[index] = value;
    }

    double OsContext.MeasureTextWidth(string fontName, double fontSize, string text)
    {
        if (text.Length == 0)
            return 0;

        SetFont(fontName, fontSize);
        return _font!.MeasureText(text);
    }

    ZurfurGui.Base.FontMetrics OsContext.GetFontMetrics(string fontName, double fontSize)
    {
        SetFont(fontName, fontSize);
        var metrics = _font!.Metrics;
        var ascent = -metrics.Ascent;
        var descent = metrics.Descent;
        return new ZurfurGui.Base.FontMetrics(ascent, descent, ascent + descent);
    }

    void OsContext.Present(OsRenderBuffer drawBuffer)
    {
        var buffer = drawBuffer.Commands;
        var length = drawBuffer.CommandsLength;
        var pc = 0;

        while (pc < length)
        {
            var (command, paramCount) = drawBuffer.GetCommand(pc);
            var pi = pc + 1;
            pc += paramCount + 1;

            switch (command)
            {
                case OsRenderCommand.SetStrokeColorWidth:
                    _strokePaint.Color = ToSkiaColor(
                        Color.ParseCss(_marshaledStrings[(int)buffer[pi]]) ?? new Color(0, 0, 0));
                    _strokePaint.StrokeWidth = (float)buffer[pi + 1];
                    break;
                case OsRenderCommand.SetFillColor:
                    _fillPaint.Color = ToSkiaColor(
                        Color.ParseCss(_marshaledStrings[(int)buffer[pi]]) ?? new Color(0, 0, 0));
                    break;
                case OsRenderCommand.SetFontNameSize:
                    SetFont(_marshaledStrings[(int)buffer[pi]], buffer[pi + 1]);
                    break;
                case OsRenderCommand.FillRect:
                    FillRect(buffer[pi], buffer[pi + 1], buffer[pi + 2], buffer[pi + 3],
                        buffer[pi + 4]);
                    break;
                case OsRenderCommand.StrokeRect:
                    StrokeRect(buffer[pi], buffer[pi + 1], buffer[pi + 2], buffer[pi + 3],
                        buffer[pi + 4]);
                    break;
                case OsRenderCommand.FillText:
                    _getCanvas().DrawText(_marshaledStrings[(int)buffer[pi]],
                        (float)buffer[pi + 1], (float)buffer[pi + 2], SKTextAlign.Left,
                        _font!, _fillPaint);
                    break;
                case OsRenderCommand.StrokePolyLine:
                    StrokePolyLine(buffer, pi, paramCount);
                    break;
                case OsRenderCommand.FillPolygon:
                    FillPolygon(buffer, pi, paramCount);
                    break;
                case OsRenderCommand.PushClip:
                    PushClip(buffer[pi], buffer[pi + 1], buffer[pi + 2], buffer[pi + 3]);
                    break;
                case OsRenderCommand.PopClip:
                    PopClip();
                    break;
                default:
                    Debug.Assert(false, $"Unsupported render command: {command}");
                    break;
            }
        }

        Debug.Assert(pc == length);
    }

    void SetFont(string fontName, double fontSize)
    {
        if (_fontName == fontName && _fontSize == fontSize)
            return;

        _fontName = fontName;
        _fontSize = fontSize;
        var typeface = SKTypeface.FromFamilyName(fontName);
        var font = new SKFont(typeface, (float)fontSize) { Subpixel = true };
        _font?.Dispose();
        _font = font;
        typeface.Dispose();
    }

    void FillRect(double x, double y, double width, double height, double radius)
    {
        var rect = CreateRect(x, y, width, height);
        if (radius > 0)
        {
            var safeRadius = Math.Min(radius, Math.Min(Math.Abs(width), Math.Abs(height)) / 2);
            _getCanvas().DrawRoundRect(rect, (float)safeRadius, (float)safeRadius, _fillPaint);
        }
        else
        {
            _getCanvas().DrawRect(rect, _fillPaint);
        }
    }

    void StrokeRect(double x, double y, double width, double height, double radius)
    {
        var rect = CreateRect(x, y, width, height);
        if (radius > 0)
        {
            var safeRadius = Math.Min(radius, Math.Min(Math.Abs(width), Math.Abs(height)) / 2);
            _getCanvas().DrawRoundRect(rect, (float)safeRadius, (float)safeRadius, _strokePaint);
        }
        else
        {
            _getCanvas().DrawRect(rect, _strokePaint);
        }
    }

    void StrokePolyLine(double[] points, int index, int length)
    {
        if (length < 4)
            return;

        using var path = CreatePath(points, index, length, false);
        _getCanvas().DrawPath(path, _strokePaint);
    }

    void FillPolygon(double[] points, int index, int length)
    {
        if (length < 6)
            return;

        using var path = CreatePath(points, index, length, true);
        _getCanvas().DrawPath(path, _fillPaint);
    }

    void PushClip(double x, double y, double width, double height)
    {
        var canvas = _getCanvas();
        _clipStack.Push(canvas.Save());
        canvas.ClipRect(CreateRect(x, y, width, height));
    }

    void PopClip()
    {
        if (_clipStack.Count == 0)
        {
            Debug.Assert(false, "PopClip called without matching PushClip");
            return;
        }

        _getCanvas().RestoreToCount(_clipStack.Pop());
    }

    static SKRect CreateRect(double x, double y, double width, double height) =>
        new((float)x, (float)y, (float)(x + width), (float)(y + height));

    static SKPath CreatePath(double[] points, int index, int length, bool close)
    {
        using var builder = new SKPathBuilder();
        builder.MoveTo((float)points[index], (float)points[index + 1]);
        for (var i = 2; i < length; i += 2)
            builder.LineTo((float)points[index + i], (float)points[index + i + 1]);
        if (close)
            builder.Close();
        return builder.Detach();
    }

    static SKColor ToSkiaColor(Color color) =>
        new((byte)color.R, (byte)color.G, (byte)color.B, (byte)color.A);

    public void Dispose()
    {
        _fillPaint.Dispose();
        _strokePaint.Dispose();
        _font?.Dispose();
    }
}
