# TextView Word Wrap

`TextView` can wrap long lines to the width it is given. Wrapping is off by default and costs
nothing for text that is not wrapped or that already fits.

## Using word wrap

Set `mode` on a `TextView` in `.zui` or in code. It is a view `property`.

| Mode | Behavior |
|------|----------|
| `None` | Each text line is drawn on one line and is never wrapped (default). |
| `Word` | Lines wider than the available width are wrapped at break opportunities. |

```
{
    $controller: "TextView",
    mode: "word",
    text: "A long paragraph that wraps to the available width."
}
```

In code:

```
textView.Properties.Mode = TextMode.Word;
```

Wrapping needs a bounded width. Put the text where its container limits the width, or give it a
`$sizeMax` or `$sizeRequest` width. `MessageBox` does this for its message text
(`$sizeMax: "width:400"`).

### Wrapping inside a ScrollViewer

A `ScrollViewer` that scrolls horizontally measures its content with an infinite width, so
nothing wraps. To wrap text in a scroll viewer, scroll vertically only:

```
{
    $controller: "ScrollViewer",
    scrollMode: "vertical",
    $content: [ { $controller: "TextView", mode: "word", text: "..." } ]
}
```

The test app log views do this at run time with the "Word Wrap" check box (it sets
`TextView.mode` and `ScrollViewer.scrollMode` together).

### Wrap rules

In order:

1. Each entry of `text` is a paragraph. Wrapping never joins paragraphs.
2. A paragraph that fits the available width is drawn as is.
3. A paragraph that does not fit is broken into lines. Each line holds as much text as fits.
4. Break opportunities are:
   - After a run of spaces. The spaces are not drawn at the wrap and do not count toward the width.
   - At a Zero-Width Space (U+200B). The character is removed.
   - At a Soft Hyphen (U+00AD). The character is removed, and a `-` is drawn if the line breaks
     there.
   - Before a character in `AppWindow.wrapBreakBefore` (default `([{`), unless it is first on
     the line or follows a space or another such character.
   - After a character in `AppWindow.wrapBreakAfter` (default `-/\?&.`), unless it is first on the
     line or follows a space, or is followed by a space, the end of the line, or another such
     character.
5. No-Break Space (U+00A0) and Non-Breaking Hyphen (U+2011) are never break opportunities.
6. If a word has no break opportunity that fits, it is split between characters. At least one
   character is placed on every line, so layout always makes progress (even for a width of zero).
7. If the available width is infinite, nothing is wrapped.

Examples with the default sets (each line shows the pieces for a narrow width):

| Text | Pieces |
|------|--------|
| `hello world foo bar` | `hello world`, `foo bar` |
| `a-/b` | `a-`, `/b` |
| `see (x) now` | `see`, `(x)`, `now` |
| `3.14159` | `3.`, `141`, `59` |
| `ab` + U+00AD + `cdef` | `ab-`, `cdef` |

### Break character sets

The sets are global to the application. They are `data` properties of the `AppWindow` and are
read and set through its data context:

```
appWindow.DataContext.WrapBreakAfter = "-/";
appWindow.DataContext.WrapBreakBefore = "(";
```

Changing a set re-wraps every `TextView` whose mode is not `None`, in the main view, floating
windows, and dialogs. Setting the same value does nothing. They are not theme tokens, so a theme
cannot set them. If `AppWindow.DataContext` is replaced, the re-wrap subscription is lost (the
same limitation as `ScrollViewer`).

### Notes

- The wrap width is the width the view is measured with. If a stretched view is later arranged
  wider than that (for example in a column), the text is not re-wrapped to the wider size.
- Text inside a `Button`, `CheckBox`, list item, tree node, and similar controls stays `None`.

### Known gaps

- No Unicode line break rules (UAX #14). Chinese, Japanese, Korean and emoji sequences are not
  given break opportunities (a very long run is still split between characters as a last resort).
- No dictionary hyphenation. Only explicit soft hyphens produce hyphens, and the hyphen is always
  an ASCII `-`.
- No bidirectional text, and tabs are not handled.
- A paragraph that fits is drawn with the old algorithm, so a soft hyphen or zero-width space in it
  is drawn as the raw character, while in a wrapped paragraph they are removed. Fonts normally
  draw them as nothing, but a platform may draw a box.
- No maximum line count or ellipsis. No caret or selection mapping from drawn lines back to source
  offsets (needed later for `TextEdit`).
- The break sets are per application, not per `TextView`.
- Only trailing spaces are dropped at a wrap. Runs of spaces inside a line are preserved.

<!-- INTERNAL -->

## Implementation Section

### Files

| File | Role |
|------|------|
| `src/ZurfurGui/Controls/TextView.zui` | Declares `mode` (`TextMode`, `bind: "property"`, `flags: "render,measure"`, default `TextMode.None`). |
| `src/ZurfurGui/Controls/TextView.Control.cs` | `TextMode` enum, measure and render. Owns the `TextLayout`. |
| `src/ZurfurGui/Controls/TextLayout.cs` | Break scan, line placement, reuse of unchanged lines. |
| `src/ZurfurGui/Windows/AppWindow.zui` | Declares `wrapBreakBefore` and `wrapBreakAfter` (`bind: "data"`, with defaults). |
| `src/ZurfurGui/Windows/AppWindow.Control.cs` | Listens for changes to the sets and invalidates wrapping text. |
| `src/ZurfurGui/Loader.cs` | `[JsonSerializable(typeof(TextMode))]` so `mode: "word"` loads from `.zui`. |

### Measure

`TextView.MeasureView` (the `available` argument is really the constrained content size from
`View.Measure`: margin, size limits and padding are already applied):

1. Quick exit if the `Measure` flag is clear. In a wrapping mode the exit also requires the width
   to equal `_lastWrapWidth`, because `View.Measure` calls `MeasureView` again when only the
   available size changed, and the old exit would return a stale size.
2. Run the original measure, now `MeasureLines`, unchanged. This is the whole cost for mode
   `None`, for infinite width, and for text that fits.
3. Wrap only if the mode is not `None`, the width is finite, `view.AppWindow` is not null, the
   text is not empty, and `size.Width > width + CLIP_ROUNDING_ERROR`. The tolerance stops a
   floating point difference from wrapping text that really fits. The break sets are read only
   here.
4. Otherwise `_layout` is set to null (and render invalidated if it was not null) and the
   `MeasureLines` size is returned.
5. When wrapping, call `TextLayout.Update`. The size is the layout's `MaxWidth` and
   `(runCount - 1) * LineHeight + Ascent + Descent`. Every branch stores `_lastMeasuredSize`.

Whenever the layout is created, changed, or dropped, `ResetRender` clears the rendered line range
and calls `InvalidateRender`. This is required: `View.Measure` only invalidates render when the
desired size changes, and a new wrap can leave the size identical while the drawn lines differ.

### Render

The visible range arithmetic is the old one (`LineHeight` times a line index), over
`layout.Runs.Count` when there is a layout and over `text.Count` otherwise. A run is drawn at
`ContentRect.X + run.X`, `baselineY + run.Y`. The clip rule is unchanged: clip when the content
rectangle is smaller than `DesiredContentSize`.

### TextLayout

State: the key (`TextLines`, width, font name, font size, both break sets), a `LineEntry[]`
(source string, index of its first run, max width) and one flat `List<TextRun>`.
`TextRun(X, Y, Text)` has `Y = runIndex * lineHeight`; `X` is always 0 and is kept for styled runs.

`Update` returns false when nothing changed. Otherwise:

- If any key field changed, start at line 0. Otherwise find the first source line that differs
  (`string ==` checks reference equality first). Truncate `Runs` at that line's `FirstRun` and
  lay out from there. Appending a line reuses every earlier run. Lines after a changed line are
  not reused.
- Each source line is broken by `Break`, and the segments become runs.

`Break(line, width, measure, before, after)` is a pure static function (the `measure` delegate
returns the width of a string), so it can be tested without a renderer. It works in these steps:

1. `FindOpportunities` scans the line once into a list of `BreakOpportunity(Pivot, End, Next,
   Hyphen)`. The line text ends at `End`, the next line starts at `Next`, and the opportunity can
   be used only when `Pivot > start` (so it never leaves an empty line and never breaks after the
   first character of a line). Spaces use `c == ' '`, not `char.IsWhiteSpace`, because that is
   true for U+00A0.
   - Space run `[a,b)`: `End = a`, `Next = b`. Skipped when the run is at the end of the line.
   - U+200B at `i`: `End = i`, `Next = i + 1`.
   - U+00AD at `i`: same, with `Hyphen` set.
   - Before at `i`: `End = Next = i`.
   - After at `i`: `End = Next = i + 1`, `Pivot = i`.
   - Two opportunities with the same `End` are merged by `AddOpportunity`, keeping the one that
     removes characters (larger `Next`, or the soft hyphen), so the line text stays correct.
2. The greedy loop. If the rest of the line fits (measured without trailing spaces) emit it and
   stop. Otherwise estimate how many characters fit (average character width of the whole line),
   pick the opportunity nearest that position, and find the last opportunity whose text fits
   with `FindLastFit`: test the estimate, gallop outward in doubling steps, then bisect. This is
   about 2-4 `MeasureTextWidth` calls per drawn line, and each measures the whole candidate
   substring, so kerning and ligatures are right.
3. If no opportunity fits, split between characters with the same `FindLastFit`, then move the
   split to a text element boundary (`IsElementBoundary`: never inside a surrogate pair, before a
   combining mark, or before a zero-width joiner). At least one element is placed.
4. After any wrap the spaces that follow are skipped, so continuation lines do not start with a
   space. Spaces at the start of a source line are preserved, and trailing spaces on the last
   line are kept in the text but excluded from the fit test.

`SegmentText` builds the text of a segment: it removes U+200B and U+00AD (only copying the string
if it contains one) and appends `-` if the segment ends at a soft hyphen. The fit test measures
this cleaned text, so the hyphen is counted.

### AppWindow invalidation

`AppWindow` subscribes to `DataContext.PropertyChanged` in its constructor. When
`WrapBreakBefore` or `WrapBreakAfter` changes it walks `View` and its descendants and calls
`InvalidateMeasure()` on every `TextView` whose mode is not `None`. The walk is needed because
measure invalidation only propagates up (`FlagsChild`), not down, and the style flags do not help
because the sets are not styles. It is rare and O(views). The layout key also contains both
strings, so a stale layout is impossible even if an invalidation were missed.

### Data defaults

The `.zui` default is a C# expression, so the second default is written
`"\"-/\\\\?&.\""` (JSON escape of a C# escape). The generated `AppWindowData` assigns
`"-/\\?&."` and `"([{"`. `ZuiEmit.NormalizeDefaultValue` leaves a default that starts with a quote
unchanged, so no generator change was needed.


### Notes for continuing development

- **Non-monotonic widths.** `FindLastFit` assumes the text width grows with the opportunity
  index. A soft hyphen candidate adds a `-`, so it can be wider than the next candidate. The
  search still returns a candidate that fits, but in rare cases not the best one. Fixing it would
  need a short linear scan after the bisection.
- **Estimate.** The estimate uses the average character width of the whole paragraph (measured
  once, at line start 0). A better estimate (the average of the remaining text) would save a
  probe or two on very uneven text. The cost is already small because widths are cached in the
  `MeasureContext` LRU, which is trimmed to the previous frame's use plus 1000 entries.
- **Reuse.** Only the unchanged prefix of lines is reused. Reusing lines after an edited line, or
  reusing runs across width changes, are listed as future work.
- **Markdown modes.** `Md1`, `Md2` need several styled runs per visual line. `TextRun.X` is there
  for that, but the visible range lookup in `Render` assumes one run per visual line
  (`Y = index * LineHeight`) and has to become a search, and `TextRun` needs a style field.
- **Unicode line breaking.** Replace `FindOpportunities` (only) to add UAX #14, CJK and emoji
  handling. The greedy loop and `FindLastFit` do not care where the opportunities come from.
- **Stretched views.** `View.Arrange` can make a view wider than its measured width without
  re-measuring, so text is not re-wrapped. Fixing it needs a re-measure after arrange.
- **Per-view break sets, max lines, ellipsis, and source offset mapping** for selection and
  carets (needed for `TextEdit`) are not done. The `LineEntry` and `TextRun` arrays are the right
  place to add source offsets.
- **Subscription.** If `AppWindow.DataContext` is replaced, the `PropertyChanged` subscription in
  `AppWindow` is lost. Re-subscribe where the data context is replaced if that becomes possible.
- **Invisible views** keep the `Measure` flag set after a break set change until they are shown,
  which is intended.
- **Tests.** The easiest first tests are on `TextLayout.Break` (a fixed-width measure is enough):
  the cases in the examples table, an empty line, a width of zero or less, a leading and trailing
  space run, and `( (`, `"-x"` and `a-/b`. A test project would also need `InternalsVisibleTo`
  for `TextLayout`, `TextSegment` and `BreakOpportunity`, which are `internal`.
