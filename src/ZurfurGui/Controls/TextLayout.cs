using System.Globalization;
using System.Text;
using ZurfurGui.Base;
using ZurfurGui.Render;

namespace ZurfurGui.Controls;

/// <summary>
/// One piece of a source line produced by word wrapping.  The text is the source characters in
/// [Start, End) with zero-width spaces and soft hyphens removed, followed by a '-' if Hyphen is
/// set.  Width is the measured width of the text without trailing spaces.
/// </summary>
internal readonly record struct TextSegment(int Start, int End, bool Hyphen, double Width);

/// <summary>
/// A place where a line may be broken.  The line text ends at End, and the next line starts
/// at Next.  Pivot is the position that must be after the start of the line for the break to be
/// allowed (it prevents breaks that would leave an empty line or follow the first character).
/// </summary>
internal readonly record struct BreakOpportunity(int Pivot, int End, int Next, bool Hyphen);

/// <summary>
/// One drawn line of wrapped text.  X and Y are relative to the content rectangle (Y is the
/// line index times the line height).  X is always zero for now, it is kept for styled runs.
/// </summary>
internal readonly record struct TextRun(double X, double Y, string Text);

/// <summary>
/// Wraps text lines to a width and remembers the result so unchanged lines are not laid out
/// again.  Used by TextView when its mode is not None and the text does not fit.
/// </summary>
internal sealed class TextLayout
{
    const double FIT_TOLERANCE = 0.0001; // Don't wrap because of rounding errors
    const char ZERO_WIDTH_SPACE = '\u200B';
    const char SOFT_HYPHEN = '\u00AD';
    const char ZERO_WIDTH_JOINER = '\u200D';

    struct LineEntry
    {
        public string Source;
        public int FirstRun;
        public double MaxWidth;
    }

    TextLines? _source;
    double _width;
    string _fontName = "";
    double _fontSize;
    string _breakBefore = "";
    string _breakAfter = "";
    LineEntry[] _lines = [];
    int _lineCount;
    readonly List<TextSegment> _segments = [];
    readonly List<BreakOpportunity> _opportunities = [];

    /// <summary>Gets the drawn lines in order.  Run index times line height is its Y.</summary>
    public List<TextRun> Runs { get; } = [];

    /// <summary>Gets the width of the widest run.</summary>
    public double MaxWidth { get; private set; }

    /// <summary>
    /// Lays out the text for the given width and font.  Lines that are unchanged since the last
    /// call (and before the first changed line) are kept.  Returns true if the runs changed.
    /// </summary>
    public bool Update(
        TextLines source, double width, string fontName, double fontSize,
        string breakBefore, string breakAfter, MeasureContext measure, double lineHeight)
    {
        var keyChanged = width != _width || fontName != _fontName || fontSize != _fontSize
            || breakBefore != _breakBefore || breakAfter != _breakAfter;
        if (!keyChanged && ReferenceEquals(source, _source))
            return false;

        var first = 0;
        if (!keyChanged)
        {
            var count = Math.Min(_lineCount, source.Count);
            while (first < count && _lines[first].Source == source[first])
                first++;
            if (first == source.Count && first == _lineCount)
            {
                _source = source;
                return false;
            }
        }

        _source = source;
        _width = width;
        _fontName = fontName;
        _fontSize = fontSize;
        _breakBefore = breakBefore;
        _breakAfter = breakAfter;

        var firstRun = first < _lineCount ? _lines[first].FirstRun : Runs.Count;
        Runs.RemoveRange(firstRun, Runs.Count - firstRun);
        if (_lines.Length < source.Count)
            Array.Resize(ref _lines, Math.Max(source.Count, _lines.Length * 2));

        double Measure(string text) => measure.MeasureTextWidth(fontName, fontSize, text);
        for (var i = first; i < source.Count; i++)
        {
            var line = source[i];
            _segments.Clear();
            Break(line, width, Measure, breakBefore, breakAfter, _segments, _opportunities);

            var lineWidth = 0.0;
            _lines[i] = new LineEntry { Source = line, FirstRun = Runs.Count };
            foreach (var segment in _segments)
            {
                var text = SegmentText(line, segment, false);
                Runs.Add(new TextRun(0, Runs.Count * lineHeight, text));
                lineWidth = Math.Max(lineWidth, segment.Width);
            }
            _lines[i].MaxWidth = lineWidth;
        }
        _lineCount = source.Count;

        var maxWidth = 0.0;
        for (var i = 0; i < _lineCount; i++)
            maxWidth = Math.Max(maxWidth, _lines[i].MaxWidth);
        MaxWidth = maxWidth;
        return true;
    }

    /// <summary>
    /// Breaks one line (no new lines) into segments that fit the width, using the measure function
    /// to get text widths.  Break opportunities are spaces, zero-width spaces, soft hyphens, and
    /// the characters in before and after.  A word that has no opportunity that fits is split
    /// between characters.  Every segment has at least one character, so this always finishes.
    /// </summary>
    internal static List<TextSegment> Break(
        string line, double width, Func<string, double> measure, string before, string after)
    {
        var segments = new List<TextSegment>();
        Break(line, width, measure, before, after, segments, new List<BreakOpportunity>());
        return segments;
    }

    // Appends the segments of one line to the segments list.
    static void Break(
        string line, double width, Func<string, double> measure, string before, string after,
        List<TextSegment> segments, List<BreakOpportunity> opps)
    {
        if (line.Length == 0)
        {
            segments.Add(new TextSegment(0, 0, false, 0));
            return;
        }

        FindOpportunities(line, before, after, opps);
        var averageChar = 0.0;

        double Width(int start, int end, bool hyphen) =>
            measure(SegmentText(line, new TextSegment(start, end, hyphen, 0), true));
        bool Fits(int start, int end, bool hyphen) =>
            Width(start, end, hyphen) <= width + FIT_TOLERANCE;
        bool FitsOpp(int start, int index) => Fits(start, opps[index].End, opps[index].Hyphen);

        var start = 0;
        var firstOpp = 0;
        while (true)
        {
            // The rest fits, so we are done
            var restWidth = Width(start, line.Length, false);
            if (restWidth <= width + FIT_TOLERANCE)
            {
                segments.Add(new TextSegment(start, line.Length, false, restWidth));
                return;
            }
            if (start == 0)
                averageChar = restWidth / line.Length;

            while (firstOpp < opps.Count && opps[firstOpp].Pivot <= start)
                firstOpp++;

            // Estimate how many characters fit, then search outward for the last opportunity that fits
            var estimateChars = EstimateChars(width, averageChar);
            var estimate = FindOpportunityIndex(opps, firstOpp, start + estimateChars);
            var best = FindLastFit(firstOpp, opps.Count, estimate, index => FitsOpp(start, index));
            if (best >= firstOpp)
            {
                var opp = opps[best];
                var oppWidth = Width(start, opp.End, opp.Hyphen);
                segments.Add(new TextSegment(start, opp.End, opp.Hyphen, oppWidth));
                start = opp.Next;
                continue;
            }

            // Nothing fits, split the word between characters, at least one per line
            var end = FindLastFit(start + 1, line.Length + 1, start + estimateChars,
                end => Fits(start, end, false));
            end = Math.Max(end, start + 1);
            while (end < line.Length && end > start + 1 && !IsElementBoundary(line, end))
                end--;
            while (end < line.Length && !IsElementBoundary(line, end))
                end++;
            segments.Add(new TextSegment(start, end, false, Width(start, end, false)));

            // Like any other wrap, drop the spaces after the split, but keep trailing spaces
            start = end;
            if (start >= line.Length)
                return;
            var next = start;
            while (next < line.Length && line[next] == ' ')
                next++;
            if (next < line.Length)
                start = next;
        }
    }

    // Estimates how many characters fit in the width, at least 1.
    static int EstimateChars(double width, double averageChar)
    {
        if (averageChar <= 0 || double.IsNaN(width) || width <= 0)
            return 1;
        return (int)Math.Clamp(width / averageChar, 1, int.MaxValue / 4);
    }

    // Returns the index of the first opportunity at or after the position, clamped to the list.
    static int FindOpportunityIndex(List<BreakOpportunity> opps, int firstOpp, int position)
    {
        var lo = firstOpp;
        var hi = opps.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (opps[mid].End < position)
                lo = mid + 1;
            else
                hi = mid;
        }
        return Math.Clamp(lo, firstOpp, Math.Max(firstOpp, opps.Count - 1));
    }

    // Finds the last index in [first, end) where fits is true, assuming fits is true up to some
    // index and false after.  Starts at the estimate and gallops outward, then bisects.  Returns
    // first - 1 if none fit.
    static int FindLastFit(int first, int end, int estimate, Func<int, bool> fits)
    {
        if (first >= end)
            return first - 1;

        estimate = Math.Clamp(estimate, first, end - 1);
        int lo, hi; // lo fits (or first - 1), hi does not fit (or end)
        var step = 1;
        if (fits(estimate))
        {
            lo = estimate;
            while (true)
            {
                var probe = lo + step;
                if (probe >= end)
                {
                    hi = end;
                    break;
                }
                if (fits(probe))
                {
                    lo = probe;
                    step *= 2;
                }
                else
                {
                    hi = probe;
                    break;
                }
            }
        }
        else
        {
            hi = estimate;
            while (true)
            {
                var probe = hi - step;
                if (probe < first)
                {
                    lo = first - 1;
                    break;
                }
                if (fits(probe))
                {
                    lo = probe;
                    break;
                }
                hi = probe;
                step *= 2;
            }
        }

        while (hi - lo > 1)
        {
            var mid = lo + (hi - lo) / 2;
            if (fits(mid))
                lo = mid;
            else
                hi = mid;
        }
        return lo;
    }

    // Scans a line for places it may be broken, in increasing order.
    static void FindOpportunities(
        string line, string before, string after, List<BreakOpportunity> opps)
    {
        opps.Clear();
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == ' ')
            {
                // Break after a run of spaces
                var j = i + 1;
                while (j < line.Length && line[j] == ' ')
                    j++;
                if (j < line.Length)
                    AddOpportunity(opps, new(i, i, j, false));
                i = j - 1;
            }
            else if (c == ZERO_WIDTH_SPACE)
            {
                AddOpportunity(opps, new(i, i, i + 1, false));
            }
            else if (c == SOFT_HYPHEN)
            {
                AddOpportunity(opps, new(i, i, i + 1, true));
            }
            else if (i > 0 && line[i - 1] != ' ')
            {
                var prev = line[i - 1];
                if (before.Contains(c) && !before.Contains(prev))
                    AddOpportunity(opps, new(i, i, i, false));

                if (after.Contains(c) && i + 1 < line.Length
                    && line[i + 1] != ' ' && !after.Contains(line[i + 1]))
                {
                    AddOpportunity(opps, new(i, i + 1, i + 1, false));
                }
            }
        }
    }

    // Adds an opportunity.  When two end at the same place, keep the one that removes characters
    // (soft hyphen, zero-width space or spaces) so the line text stays correct.
    static void AddOpportunity(List<BreakOpportunity> opps, BreakOpportunity opp)
    {
        if (opps.Count > 0 && opps[^1].End == opp.End)
        {
            var last = opps[^1];
            if (opp.Next > last.Next || (opp.Hyphen && !last.Hyphen))
                opps[^1] = opp;
            return;
        }
        opps.Add(opp);
    }

    // Returns the text of a segment with zero-width spaces and soft hyphens removed, and a hyphen
    // added if the segment ends at a soft hyphen.  Trailing spaces are removed for measuring.
    static string SegmentText(string line, TextSegment segment, bool trimEnd)
    {
        var span = line.AsSpan(segment.Start, segment.End - segment.Start);
        if (trimEnd)
            span = span.TrimEnd(' ');

        string text;
        if (span.IndexOfAny(ZERO_WIDTH_SPACE, SOFT_HYPHEN) < 0)
        {
            text = span.ToString();
        }
        else
        {
            var sb = new StringBuilder(span.Length);
            foreach (var c in span)
            {
                if (c != ZERO_WIDTH_SPACE && c != SOFT_HYPHEN)
                    sb.Append(c);
            }
            text = sb.ToString();
        }
        return segment.Hyphen ? text + "-" : text;
    }

    // True if a line may be split before the character at the position (not inside a surrogate
    // pair, and not before a combining mark or joiner).
    static bool IsElementBoundary(string line, int position)
    {
        if (position <= 0 || position >= line.Length)
            return true;

        var c = line[position];
        if (char.IsLowSurrogate(c) && char.IsHighSurrogate(line[position - 1]))
            return false;
        if (c == ZERO_WIDTH_JOINER)
            return false;

        var category = char.IsSurrogate(c)
            ? CharUnicodeInfo.GetUnicodeCategory(line, position)
            : CharUnicodeInfo.GetUnicodeCategory(c);
        return category != UnicodeCategory.NonSpacingMark
            && category != UnicodeCategory.SpacingCombiningMark
            && category != UnicodeCategory.EnclosingMark;
    }
}
