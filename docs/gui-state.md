# GUI state: enable, disable, and async buttons

This document describes how a view is enabled or disabled, how a button runs an async command and
is disabled while it runs, and where a form sets all of its data-derived GUI state.

## Enabled and executing

Every view has these properties (set through `view.IsEnabled`, or `button.View.IsEnabled` for a
control, since controllers do not expose `Properties`):

| Property | Meaning |
| --- | --- |
| `IsEnabled` | Set by the application. Default `true`. |
| `IsExecuting` | Set by `Button` while its click command runs. Default `false`. |
| `IsEffectivelyEnabled` | Read only. `false` if this view or an ancestor is disabled or executing. |

A disabled view disables all of its descendants, so one panel can disable a whole group of
controls. A disabled view:

- Is drawn with the disabled look. Text is gray, buttons and inputs use a gray fill and outline,
  and rows have no background, so there is no hover or pressed look. The look comes from the theme
  condition `isEnabled` (see [Styles and themes](styles-and-themes.md)), which tests
  `IsEffectivelyEnabled`.
- Ignores input. Clicks, pans, mouse wheel scrolling, scroll bar dragging, and list and tree
  selection do nothing. See [Input and pointer events](input-events.md).

Enabled ancestors of a disabled view still receive input. For example, dragging on a disabled
button inside a scroll viewer still pans the scroll viewer.

Selection highlighting is not shown in a disabled list or tree, because the rows are transparent
when disabled. This is listed in [Future improvements](future-improvements.md).

## Button commands

`Button.Click` is a property holding one async handler, not an event. There is no sender and no
event args:

```csharp
buttonSave.Click = ButtonSave_Click;

async Task ButtonSave_Click()
{
    await SaveAsync();
}
```

For a handler that does no async work, use `ClickSync`:

```csharp
buttonClear.ClickSync(() => eventLogText.DataContext.Text = []);
```

While the command runs the button is disabled (`View.IsExecuting` is `true`), so a second click is
ignored and the button looks disabled. Return the task of any work that the button should wait for,
so the button stays disabled until it finishes. A handler that wants the button to stay enabled
can start a task and return at once.

A handler that throws shows a message box with `ERROR:` and the exception message, so the
programmer sees and fixes uncaught exceptions. Each error shows a new dialog. An
`OperationCanceledException` is ignored. Without an `AppWindow` the message is written with
`Debug.WriteLine`. The button is the only place that swallows an exception: a user did
something and the software failed, so the failure is shown to them. Exceptions anywhere else, such
as `SetGuiState`, are not caught and escape to the caller, until a master handler exists.

`Button` does not support long click.

## SetGuiState

`Controllable.SetGuiState()` is the one place where a form or control should set all of its GUI
state that is derived from data: `IsEnabled`, button text, visibility, and so on:

```csharp
public void SetGuiState()
{
    saveButton.View.IsEnabled = _allowedToSave;
    runStopButton.DataContext.Text = new TextLines(_isRunning ? "Stop" : "Start");
}
```

- It should be cheap and idempotent. Only set GUI state from the current data, and do not start
  operations.
- It must be `public` in the `.Control.cs` partial class, like `OnDetach`. A non-public method
  silently falls back to the no-op default, and the control is never called.
- Call `View.InvalidateGuiState()` whenever the data that it depends on changes. This is opt-in:
  nothing watches your data, so hook the data changed event yourself, usually in the constructor:

```csharp
_checkDisableTree.DataContext.PropertyChanged += (_, _) => View.InvalidateGuiState();
```

- `InvalidateGuiState` does not call `SetGuiState` at once. Before the next frame is measured,
  `SetGuiState` is called one time on this view's controller and on each ancestor's controller,
  children first, no matter how many times it was invalidated. It is safe to call it from every
  data changed event, or several times in one handler.
- `SetGuiState` is called once when a view is attached, so the initial state is set without any
  call at the end of the constructor.
- `Button` invalidates the button, and so its ancestors, when a click command starts and when it
  ends.
- Forgetting to call `InvalidateGuiState` is the usual mistake. If the GUI state does not follow
  the data, check that something invalidates it. This includes plain fields, which cannot notify:
  call `View.InvalidateGuiState()` after setting them. Calling it from a view that is not attached
  does nothing until the view is attached.
- A call made from inside `SetGuiState` (for example by a data changed event that it triggers)
  schedules another `SetGuiState` call on the next frame. Because `SetGuiState` is idempotent and
  the generated data setters skip equal values, this settles after one extra frame.
- An exception thrown by `SetGuiState` is not caught. It escapes from the frame, once, because the
  invalidation is cleared before the call.
- `InvalidateGuiState` and `SetGuiState` are for the UI thread only. See
  [Threading](architecture.md#threading).

The sample forms `FormTestWorker`, `FormTestSynthesizer`, `FormTestTreeView` and `FormTestListBox`
are examples. Each has "Disable" check boxes that set a form field and invalidate the GUI state.

<!-- INTERNAL -->

## Implementation Section

### Properties and the style cache

`Panel.zui` declares `$isEnabled` and `$isExecuting` as attached Bool properties with the
`styleChild` flag. When one changes, `View.SetProperty` clears the view's cached style and the
renderer clears the cached styles of all descendants on the next frame. This is why the `TextView`
inside a button greys out too.

`IsEffectivelyEnabled` walks to the root each time it is read. It has no cache. It is only read
when a style is calculated (and style results are cached by the existing style cache), and when
input is routed, so a cache would add more risk than it saves.

### Input gating

A disabled view is skipped at three points in `src/ZurfurGui/Input`:

- `GestureArena.CreateCandidates` skips the recognizers of a disabled view. This covers
  `ClickRecognizer` (Button, CheckBox, ComboBox, list rows, tree headers) and `PanRecognizer`
  (ScrollViewer, Window).
- `PointerRouter.SendPointerEvent` skips disabled views in both the preview and bubble loops. This
  covers `ScrollBar`, which uses raw pointer events and capture.
- `PointerRouter.WheelInput` skips disabled views, which covers the `ScrollViewer` mouse wheel.

Hover and pressed state still update, and `PointerEntered`, `PointerExited`, and
`PointerCaptureLost` are still delivered. The disabled theme conditions come first in the tokens,
so hover and pressed have no visible effect. Gestures that are already running are not cancelled
when a view becomes disabled. `IsExecuting` flips inside the click callback, so cancelling there
would be re-entrant. `Button` rechecks `IsEffectivelyEnabled` when the click fires.

### Button pipeline

`OnPointerClick` starts `RunClickAsync` without awaiting it. `RunClickAsync` returns if there is no
handler or the button is not effectively enabled, sets `IsExecuting`, calls
`View.InvalidateGuiState()`, and awaits the handler inside a `try`. In a `finally` it clears
`IsExecuting` and invalidates again. The `SetGuiState` calls happen before the next frame, so the
button looks disabled from the next frame on, not at once. Every exception from the handler goes
through `ReportException`, which shows a message box without awaiting it.

The handler is started synchronously by the click callback. A handler that needs a browser user
gesture, such as `AudioDevice.OpenAsync`, can call it before its first `await`.

Awaited call buttons stay disabled while their call runs, so one button can no longer queue
several calls on a busy worker. Different buttons still can.

### SetGuiState pipeline

- `ViewFlags.GuiState` is set on the invalidated view and propagates into `FlagsChild` of every
  ancestor, through `View.SetFlags`, like `Measure`. Many invalidations of the same view cost
  almost nothing.
- `Renderer.RenderFrame` calls `FlushGuiState` on the root once per frame, after
  `AppWindow.CallPreRenderFrame` and before Measure, so layout changes made by `SetGuiState` land
  in the same frame. The walk descends only into children whose `FlagsChild` has the flag, and
  calls a view when it or a descendant is flagged, children first. This is why an ancestor's
  `SetGuiState` runs when a descendant is invalidated.
- The flush clears a view's flags before calling it, so an exception escapes once, not on every
  frame. It does not skip invisible views, because `SetGuiState` may be what makes them visible.
- `Renderer.ClearFlagsTree` keeps the `GuiState` bits when it clears the other flags, so an
  invalidation during rendering is not lost. The invisible views it skips keep their flags too.
- There is no "flushing" guard. An invalidation made during a flush sets the flag again and is
  handled on the next frame, so an invalidation is never lost. Attaching a view during a flush
  (for example a message box) flags the new view the same way.
- Every controller has a `SetGuiState` (the default is an empty method), and a flagged view calls
  it unconditionally. There is no generator support or reflection, and the cost of calling an
  empty default is negligible.
- `View.AddChild` attaches views with `SendAttachMessages`, which invalidates the GUI state of
  each attached view. `AddChild` clears the child's own flags first, so an invalidation made
  before the view was attached is replaced by this one.
- Nothing subscribes to `PropertyChanged` for you. Opt-in avoids calling every form for every
  property change, such as scroll offsets that change on every frame. The generated data setters
  already skip assignments of an equal value.
- An invalidation from a parent's `SetGuiState` that changes data a child's `SetGuiState` reads
  is not seen by the child in that pass, because children are called first. The invalidation is
  handled on the next frame, so the child is one frame late.
- Not verified by tests. There is no test project for the library.

### Theme tokens

`ThemeManager.ThemeConditionMatches` has an `isEnabled` case that returns `IsEffectivelyEnabled`.
`!isEnabled ? <gray>;` is the first condition in `color.text.primary`, `color.text.on-primary`,
`color.interactive.primary.stroke`, `.background`, `color.checkbox.box.background`,
`color.input.background`, `.stroke`, and the item and row background tokens, in all four themes.
The text uses one gray, `#808080`. `opacity.disabled` is unused.

### Pitfalls and future work

- Forms and panels draw no background, so the disabled input colors only apply to the input
  surfaces and controls.
- A captured view that becomes disabled during a drag does not receive pointer-up. It still gets
  `PointerCaptureLost` when capture ends.
- `IsWindowActive` is registered with the key name `$isWindowInactive`. This is not fixed here.
- Long click, an analyzer for a non-public `SetGuiState`, and two shades of disabled gray are
  listed in [Future improvements](future-improvements.md).

