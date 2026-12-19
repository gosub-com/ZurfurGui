using ZurfurGui.Base;
using ZurfurGui.Controls;
using ZurfurGui.Property;

namespace ZurfurGui.Windows;

// Modal dialogs for the AppWindow.  Each dialog is a host panel in the _dialogWindows layer.  The host
// holds a Scrim, which blocks all input to the layers below, and a Window around the dialog content.
// Dialogs stack in the order they are shown, so a later dialog is on top of an earlier one.
public partial class AppWindow
{
    // An open dialog.  The dialog task completes when the dialog is closed.
    sealed class DialogEntry
    {
        public required Controllable Content { get; init; }
        public required Window Window { get; init; }
        public required View Host { get; init; }
        public required CancellationToken CancelToken { get; init; }
        public TaskCompletionSource<DialogResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // Open dialogs in the order they were shown (the last one is on top)
    readonly List<DialogEntry> _dialogs = new();

    /// <summary>
    /// Shows a control as a modal dialog.  A scrim covers the main app, all floating windows, and any
    /// other dialogs, so no input reaches them.  The control is wrapped in a window with no menu or
    /// close button, so the dialog is closed by calling <see cref="CloseDialog"/> (or
    /// <see cref="DialogExtensions.CloseDialog"/> from inside the dialog).
    /// </summary>
    /// <remarks>
    /// The returned task completes with the result passed to CloseDialog.  The application can also
    /// close the dialog by hiding the control, removing it from its parent, or cancelling the token.
    /// In those cases the task completes (it is not cancelled) with <see cref="DialogResult.ClosedByApp"/>
    /// within one frame.  Showing a dialog when one is already open puts the new dialog on top.  The
    /// control is detached from the dialog when it closes, so it can be shown again.
    /// </remarks>
    /// <param name="control">The dialog content.  It must not have a parent, and must not be in an open dialog.</param>
    /// <param name="title">The window title, or null to use the app's default dialog title.</param>
    /// <param name="cancelToken">Cancelling the token closes the dialog with ClosedByApp.</param>
    public Task<DialogResult> ShowDialog(
        Controllable control,
        string? title = null,
        CancellationToken cancelToken = default)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (control.View.Parent != null)
            throw new ArgumentException("ShowDialog: The control already has a parent.  It may be in "
                + "another dialog or window.", nameof(control));

        // An app that has already hidden the control or cancelled the token has already closed the dialog
        if (cancelToken.IsCancellationRequested || !control.View.IsVisible)
            return Task.FromResult(DialogResult.ClosedByApp);

        var window = new Window();
        window.View.SetProperty(Panel.Align, new AlignProp(AlignHorizontal.Center, AlignVertical.Center));
        window.menuButton.View.IsVisible = false;
        window.closeButton.View.IsVisible = false;
        window.resizeHandle.View.IsVisible = false;
        window.SetTitle(title != null ? new TextLines(title) : Properties.DialogTitle);
        window.LoadControl(control);

        var scrim = new Scrim();
        scrim.View.SetProperty(Panel.Align, new AlignProp(AlignHorizontal.Stretch, AlignVertical.Stretch));
        var host = new Panel();
        host.View.AddChild(scrim.View);
        host.View.AddChild(window.View);

        // A drag or other gesture that was started on a lower layer must not continue under the scrim
        if (_dialogs.Count == 0)
        {
            Renderer?.PointerRouter.CancelViewTree(_mainAppView.View);
            Renderer?.PointerRouter.CancelViewTree(_floatingWindows.View);
        }

        var entry = new DialogEntry
        {
            Content = control,
            Window = window,
            Host = host.View,
            CancelToken = cancelToken
        };
        _dialogs.Add(entry);
        _dialogWindows.View.AddChild(host.View);
        return entry.Completion.Task;
    }

    /// <summary>
    /// Closes the dialog that contains the given control with the given result.  The control can be
    /// the content passed to <see cref="ShowDialog"/> or any control inside it.  Returns false if the
    /// control is not in an open dialog, for example when it was already closed.  The first result
    /// wins.  Other dialogs are not affected.
    /// </summary>
    public bool CloseDialog(Controllable control, DialogResult result)
    {
        for (var view = control.View; view != null; view = view.Parent)
        {
            var entry = _dialogs.Find(e => e.Host == view);
            if (entry != null)
                return CloseDialogEntry(entry, result);
        }
        return false;
    }

    /// <summary>
    /// Shows a message box with a message and up to three buttons, and returns the button the user
    /// chose.  For a simple message, use <c>ShowMessageBox("Saved")</c>.  Buttons appear in the
    /// order Ok, Yes, No, Cancel.  Use the text parameters to relabel a button, for example
    /// Retry, Ignore, and Abort for Yes, No, and Cancel.  The result is still Yes, No, or Cancel.
    /// </summary>
    /// <param name="message">The message.  Use a newline to start a new line.</param>
    /// <param name="buttons">The buttons to show: at least one, and at most three.</param>
    /// <param name="title">The window title, or null to use the app's default dialog title.</param>
    /// <param name="okText">Replacement text for the Ok button, or null for "OK".</param>
    /// <param name="yesText">Replacement text for the Yes button, or null for "Yes".</param>
    /// <param name="noText">Replacement text for the No button, or null for "No".</param>
    /// <param name="cancelText">Replacement text for the Cancel button, or null for "Cancel".</param>
    /// <param name="cancelToken">Cancelling the token closes the message box with ClosedByApp.</param>
    public Task<DialogResult> ShowMessageBox(
        string message,
        DialogButtons buttons = DialogButtons.Ok,
        string? title = null,
        string? okText = null,
        string? yesText = null,
        string? noText = null,
        string? cancelText = null,
        CancellationToken cancelToken = default)
    {
        var dialog = new MessageBox();
        dialog.Configure(message, buttons, okText, yesText, noText, cancelText);
        return ShowDialog(dialog, title, cancelToken);
    }

    // Called before each frame is rendered.  Detects dialogs closed by the application, i.e. the dialog
    // control was hidden or detached, or its token was cancelled.  This checks every frame instead of
    // listening for events because a token is cancelled on whatever thread cancels it, but the view
    // tree is only safe to change on the UI thread, and because detaching the control would otherwise
    // remove the dialog in the middle of the detach.  The cost is that the dialog closes up to one
    // frame late, and while the browser pauses frames for a hidden tab.
    void CheckDialogs()
    {
        if (_dialogs.Count == 0)
            return;

        foreach (var entry in _dialogs.ToArray())
        {
            if (entry.CancelToken.IsCancellationRequested
                || entry.Content.View.Parent != entry.Window.ContentHost
                || entry.Host.Parent != _dialogWindows.View
                || !entry.Content.View.IsEffectivelyVisible)
            {
                CloseDialogEntry(entry, DialogResult.ClosedByApp);
            }
        }
    }

    // Removes the dialog and completes its task.  Does nothing if it is already closed.
    bool CloseDialogEntry(DialogEntry entry, DialogResult result)
    {
        if (!_dialogs.Remove(entry))
            return false;

        // Free the content so the app can show it again, unless the app has already moved it
        if (entry.Content.View.Parent == entry.Window.ContentHost)
            entry.Content.View.RemoveFromParent();
        entry.Host.RemoveFromParent();
        entry.Completion.TrySetResult(result);
        return true;
    }
}
