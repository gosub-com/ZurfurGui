# Windows, Dialogs, and the Main App Window

`AppWindow` is the root of every ZurfurGui application. It hosts the application's main content,
floating windows, and modal dialogs, and the platform entry points (`WinStart` and `BrowserStart`)
hand one to your startup callback. It is made of three layers, drawn from bottom to top:

| Layer | Holds | Input |
|---|---|---|
| Main app | The control passed to `SetMainappWindow` | Normal |
| Floating windows | Windows from `ShowWindow`, plus dropdowns and their scrim | Normal |
| Dialogs | Modal dialogs from `ShowDialog` and `ShowMessageBox` | Blocks all layers below |

## Initializing the main app window

The platform entry point creates the `AppWindow` and calls your callback. Set the main content
there and optionally show floating windows. See [Initialization](initialization.md) for the full
startup sequence.

```csharp
public static void MainApp(AppWindow app)
{
    InitializeControls();
    app.SetMainappWindow(new MyMainForm());
    app.ShowWindow(new SettingsView(), "Settings", location: new PointProp(24, 32));
}
```

`SetMainappWindow` replaces the main content. Keep the `AppWindow` (for example in a static field or
a constructor parameter) so any control can show a dialog later.

## Floating windows

`ShowWindow` wraps a control in a `Window` (title bar, menu button, close button, and resize handle)
and adds it to the floating-window layer. The optional `title`, `location`, `align`, `margin`, and
`sizeRequst` arguments set the initial placement. It returns the `Window`; call `RemoveFromParent`
on `window.View` to close it. The user can drag a window by its title bar and click it to bring it
to the front. See [Controls](controls.md#window) for the `Window` control itself.

`ShowFloatingPanel` adds a plain control with no chrome at a screen location. It is used for
dropdowns and tooltips.

## Dialogs

`ShowDialog` shows any control as a modal dialog and returns a task that completes when the dialog
closes:

```csharp
var result = await app.ShowDialog(new LoginForm(), "Sign In");
if (result == DialogResult.Ok)
    SignIn();
```

The control is wrapped in a window with the standard chrome, but without a menu button, close
button, or resize handle, so the user can only leave through the dialog's own buttons. The dialog
can still be dragged by its title bar. A scrim covers the main app, every floating window, and any
other dialog, so no pointer input reaches them. The title defaults to the application's dialog
title, which is the string `Message` unless the app changes it (see [Dialog title](#dialog-title)).

### Closing a dialog

`DialogResult` is a simple enum:

| Value | Meaning |
|---|---|
| `ClosedByApp` | The app closed the dialog (hide, detach, or cancellation token) |
| `Cancel` | The user chose Cancel |
| `Ok` | The user chose Ok |
| `Yes` | The user chose Yes |
| `No` | The user chose No |

Buttons can show any text, so `Yes`, `No`, and `Cancel` can mean Retry, Ignore, and Abort. A dialog
that needs more than a result passes extra data through its own properties, which the caller can
read after the `await`.

The dialog's buttons close it by calling `CloseDialog` on any control inside the dialog:

```csharp
void ButtonOk_Click() => this.CloseDialog(DialogResult.Ok);
// buttonOk.ClickSync(ButtonOk_Click);
```

`CloseDialog` finds the dialog that contains the control, so the dialog does not need a reference to
the `AppWindow`. It returns false if the control is not in an open dialog. The first result wins, so
a second call has no effect. The app can also call `app.CloseDialog(control, result)`.

The app can close a dialog without the user in any of these ways. The task completes (it is not
cancelled) with `ClosedByApp`:

| Method | Example |
|---|---|
| Cancellation token | `app.ShowDialog(control, cancelToken: cts.Token)` then `cts.Cancel()` |
| Hide the control | `control.View.IsVisible = false` |
| Detach the control | `control.View.RemoveFromParent()` |

If the token is already cancelled, or the control is already hidden, `ShowDialog` returns
`ClosedByApp` without showing anything. The control must not already have a parent, and it is
detached again when the dialog closes, so the same control can be shown again.

Closing is detected once per frame, just before rendering, so a dialog closed by the app disappears
up to one frame later. A browser tab in the background does not render frames, so the result of
a cancellation token or hide is delayed until the tab is visible again.

### Stacking dialogs

Showing a dialog while another is open puts the new one on top, with its own scrim over the earlier
dialog. Closing the top dialog reveals the one beneath it. Each task completes with its own result,
in whatever order the dialogs are closed.

```csharp
var first = app.ShowMessageBox("Delete the file?", DialogButtons.YesNo);
await Task.Delay(1000);
var second = app.ShowMessageBox("Really?", DialogButtons.YesNo);
```

### Dialog title

When `ShowDialog` or `ShowMessageBox` is called without a title, the window uses the
application's dialog title. Change it once at startup:

```csharp
app.DataContext.DialogTitle = new TextLines("My App");
```

## Message boxes

`ShowMessageBox` shows a built-in `MessageBox` with a message and one to three buttons:

```csharp
await app.ShowMessageBox("Saved");                                     // Ok
if (await app.ShowMessageBox("Overwrite?", DialogButtons.OkCancel) == DialogResult.Ok)
    Overwrite();
```

`DialogButtons` is a flags enum with the values `Ok`, `Yes`, `No`, and `Cancel`, plus the combinations
`OkCancel`, `YesNo`, and `YesNoCancel`. Buttons always appear in the order Ok, Yes, No, Cancel. It
throws `ArgumentException` unless one to three buttons are requested.

The parameters after `buttons` are all optional, so name the ones you need:

| Parameter | Use |
|---|---|
| `title` | Window title. Null (the default) uses the application's dialog title. |
| `okText`, `yesText`, `noText`, `cancelText` | Replace the text of a button. |
| `cancelToken` | Closes the message box with `ClosedByApp` when cancelled. |

```csharp
var result = await app.ShowMessageBox("The upload failed.", DialogButtons.YesNoCancel,
    yesText: "Retry", noText: "Ignore", cancelText: "Abort");
```

The result is still `Yes`, `No`, or `Cancel`, whatever text the button shows. A message may contain
`\n` for line breaks, but long lines are not wrapped.

## Known gaps

- There is no keyboard input in the library yet, so Enter and Esc do not close a dialog.
- A ComboBox dropdown that is open when a dialog is shown is not closed. It is dimmed by the
  dialog scrim and is still open when the dialog closes.
- Message text is not word wrapped.

<!-- INTERNAL -->

## Implementation Section

### Layers

`AppWindow.zui` has three sibling panels, and later children draw on top and are hit first:

| Field | Purpose |
|---|---|
| `_mainAppView` | The main content from `SetMainappWindow` |
| `_floatingWindows` | `ShowWindow` windows, `ShowFloatingPanel` panels, and ComboBox/menu scrims |
| `_dialogWindows` | One host panel per open dialog |

Dialogs get their own layer, rather than going into the floating-window layer, because clicking a
floating window moves it to the end of its parent's children (`View.BringToFront`). A dialog in that
layer could be covered by a window the user clicks.

### Dialog host

`ShowDialog` builds one host `Panel` per dialog, containing a full-size `Scrim` and a centered
`Window`. The window's `menuButton`, `closeButton`, and `resizeHandle` are public named controls
(no leading underscore in `Window.zui`) and are made invisible. Because every dialog has its own
host:

- A later scrim dims earlier dialogs, and its input blocking covers them.
- `Window.BringToFront` re-parents only within the host, so a click on a dialog title bar can never
  raise it above a newer dialog.
- Closing a dialog removes exactly one host.

The `Scrim` receives the pointer input that would otherwise reach the layers below. It only raises
`Dismissed` when clicked, and nothing subscribes to it for a dialog, so a click does nothing.

When the first dialog opens, `PointerRouter.CancelViewTree` is called for the main app and floating
window layers. This cancels any capture or gesture that started below, such as a window drag or a
slider drag, so it cannot continue under the scrim. Later dialogs do not need this, since the dialog
layer already blocks input to everything beneath it.

### Close detection

`AppWindow.CallPreRenderFrame` calls `CheckDialogs` before raising `PreRenderFrame`. Each open dialog
is closed with `ClosedByApp` when any of these is true:

- Its token is cancelled.
- The content is no longer a child of `window.ContentHost`.
- The host is no longer a child of `_dialogWindows`.
- The content is not `IsEffectivelyVisible`.

Polling avoids two problems that events have:

- A `CancellationTokenSource` timeout or `Cancel` call runs on a thread-pool thread, but the view
  tree can only be changed on the UI thread. A callback would have to marshal to the UI thread
  anyway.
- Closing from inside a control's detach notification would remove the host while the child is
  being removed, which re-enters `RemoveChild` and calls `OnDetach` twice.

The cost is up to one frame of latency, and no detection while the browser pauses
`requestAnimationFrame` for a hidden tab. Frames render continuously on both platforms, so there is
no idle state to wake up from. Result completion uses
`TaskCreationOptions.RunContinuationsAsynchronously`, so the awaiting code never runs inside
`CheckDialogs` or `CloseDialog`.

`CloseDialogEntry` removes the entry from `_dialogs` first, which makes every close path idempotent.
It detaches the content only if it is still in the dialog's window, so an app that has already moved
the control keeps it.

### Dialog title

`AppWindow.zui` declares `dialogTitle` as a `styledData` property of type `TextLines`, bound to the
theme variable `dialog.title` in `ZurfurBase.zth`. The generated `DataContext` default is also
`Message`. Setting `app.DataContext.DialogTitle` updates the view property, and `ShowDialog` reads it
through `Properties.DialogTitle`. Because `DataContext` is synced to the view when it is created, the
theme variable is probably never the effective source. This has not been verified.

### MessageBox

`MessageBox.zui` is a dock layout with a `messageText` `TextView` and a row of four fixed buttons
named `buttonOk`, `buttonYes`, `buttonNo`, and `buttonCancel`. Controls are created by parameterless
factories (`() => new T()`), so the message and buttons are applied by `Configure` instead of
constructor parameters. `Configure` sets the text and visibility of each button. Each button's
`Click` (set with `ClickSync`) calls `this.CloseDialog(result)`, the same extension an app dialog uses.

When a `Button` click command throws, the button shows a message box with `ERROR:` and the exception
message by calling `ShowMessageBox` without awaiting it. Each error shows a new dialog, and dialogs
stack. See [GUI state](gui-state.md).

### Pitfalls and future work

- Keyboard Enter and Esc handling needs keyboard input in the library first.
- An open ComboBox dropdown is not closed when a dialog opens. The dropdown scrim is in the
  floating-window layer, so the dialog scrim covers it, but it remains after the dialog closes.
- `TextView` does not wrap, so `MessageBox` splits on `\n` only.
- A dialog is centered with `Center` alignment but is not sized or clamped to the app window, so
  a very large dialog control can extend past the window edge.

