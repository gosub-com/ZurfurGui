using System.Diagnostics;
using ZurfurGui.Base;
using ZurfurGui.Input;

namespace ZurfurGui.Controls;

/// <summary>
/// A clickable button control. Assign <see cref="Click"/> (or call <see cref="ClickSync"/>) for button
/// activation instead of using low-level pointer events.  The button is disabled while its click
/// command is running.  See docs/gui-state.md.
/// </summary>
public partial class Button : Controllable
{
    /// <summary>
    /// The async command run when the button is clicked.  The button is disabled
    /// (<c>View.IsExecuting</c>) until the returned task completes.  A handler that throws shows an
    /// error message box.  A handler that wants the button to stay enabled can start a task and
    /// return at once.
    /// </summary>
    public Func<Task>? Click { get; set; }

    /// <summary>
    /// Initializes a button and registers its click gesture handler.
    /// </summary>
    public Button()
    {
        InitializeControl();
        View.AddGestureRecognizer(new ClickRecognizer(OnPointerClick));
    }

    /// <summary>
    /// Sets <see cref="Click"/> to a synchronous action.  The button is disabled while it runs.
    /// </summary>
    public void ClickSync(Action action)
    {
        Click = () =>
        {
            action();
            return Task.CompletedTask;
        };
    }

    // Starts the command without awaiting it.  RunClickAsync catches and reports every exception.
    private void OnPointerClick(object? sender, PointerEvent e)
    {
        _ = RunClickAsync();
    }

    // Runs the click command: disable the button, run the handler, then enable the button.
    private async Task RunClickAsync()
    {
        var handler = Click;
        if (handler == null || !View.IsEffectivelyEnabled)
            return;

        View.IsExecuting = true;
        View.InvalidateGuiState();
        try
        {
            await handler();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ReportException(ex);
        }
        finally
        {
            View.IsExecuting = false;
            View.InvalidateGuiState();
        }
    }

    // The only place exceptions are swallowed: a failed command is shown to the user, who did
    // something and saw the software fail.  The dialog is not awaited, and each error shows a new
    // dialog.  Exceptions anywhere else (e.g. SetGuiState) escape to the caller.
    private void ReportException(Exception exception)
    {
        var message = $"ERROR: {exception.Message}";
        if (View.AppWindow is { } appWindow)
            _ = appWindow.ShowMessageBox(message);
        else
            Debug.WriteLine(message);
    }
}
