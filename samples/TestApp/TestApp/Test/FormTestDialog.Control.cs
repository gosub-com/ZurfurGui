using ZurfurGui.Base;
using ZurfurGui.Controls;
using ZurfurGui.Windows;

namespace TestApp.Test;

/// <summary>
/// Manual test form for dialogs.  The top row shows each kind of message box, and the second row
/// shows stacked dialogs and the ways the app can close a dialog.  The log shows each dialog shown
/// and the result when it closes.
/// </summary>
public partial class FormTestDialog
{
    const int MAXIMUM_LOG_ENTRIES = 10000;

    // Initializes the form and attaches the button handlers.
    public FormTestDialog()
    {
        InitializeControl();

        buttonOk.Click = () => Show("Ok", a => a.ShowMessageBox("Just an Ok button."));
        buttonCancel.Click = () => Show("Cancel", a =>
            a.ShowMessageBox("Just a Cancel button.", DialogButtons.Cancel));
        buttonOkCancel.Click = () => Show("Ok/Cancel", a =>
            a.ShowMessageBox("Ok or Cancel?", DialogButtons.OkCancel));
        buttonYesNo.Click = () => Show("Yes/No", a =>
            a.ShowMessageBox("Yes or No?", DialogButtons.YesNo));
        buttonYesNoCancel.Click = () => Show("Yes/No/Cancel", a =>
            a.ShowMessageBox("Save changes?\nYes, No, or Cancel.", DialogButtons.YesNoCancel));
        buttonRetryIgnoreAbort.Click = () => Show("Retry/Ignore/Abort", a =>
            a.ShowMessageBox("The operation failed.", DialogButtons.YesNoCancel,
                yesText: "Retry", noText: "Ignore", cancelText: "Abort"));
        buttonCustomTitle.Click = () => Show("Custom Title", a =>
            a.ShowMessageBox("This message box has its own title.", title: "My Title"));

        buttonStacked.Click = ShowStacked;
        buttonToken.Click = ShowTokenCancelled;
        buttonHidden.Click = () => ShowThenChange("Set Invisible",
            "Closes after 1 second when it is set invisible.", c => c.View.IsVisible = false);
        buttonDetach.Click = () => ShowThenChange("Detach",
            "Closes after 1 second when it is detached.", c => c.View.RemoveFromParent());

        buttonClearLog.ClickSync(() => eventLogText.DataContext.Text = []);
        buttonThrowTestSync.ClickSync(() => throw new Exception("Exception escaped"));
        buttonThrowTestAsync.Click = ButtonThrowTestAsync_Click;
    }

    // Throws after an asynchronous delay to test exceptions from an async button handler.
    async Task ButtonThrowTestAsync_Click()
    {
        await Task.Delay(500);
        throw new Exception("Exception escaped");
    }

    // Shows two dialogs in a row to check that they stack, and that each returns its own result
    async Task ShowStacked()
    {
        var first = Show("Stack 1 Ok/Cancel", a =>
            a.ShowMessageBox("This is the first dialog.", DialogButtons.OkCancel));
        await Task.Delay(1000);
        var second = Show("Stack 2 Yes/No", a =>
            a.ShowMessageBox("This is the second dialog, on top.", DialogButtons.YesNo));
        await Task.WhenAll(first, second);
    }

    // Shows a dialog with no buttons that is closed by a token that is cancelled after 1 second
    async Task ShowTokenCancelled()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await Show("Cancel Token", a => a.ShowDialog(
            CreateContent("Closes after 1 second when the token is cancelled."), "Token", cancel.Token));
    }

    // Shows a dialog with no buttons, changes its content after 1 second, and waits for the result
    async Task ShowThenChange(string name, string message, Action<Controllable> change)
    {
        var content = CreateContent(message);
        var result = Show(name, a => a.ShowDialog(content, name));
        await Task.Delay(1000);
        AddLog($"CHANGE {name}");
        change(content);
        await result;
    }

    // Creates simple dialog content with no way for the user to close it
    static Controllable CreateContent(string message)
    {
        var text = new TextView();
        text.DataContext.Text = new TextLines(message);
        return text;
    }

    // Shows a dialog and logs the call and the result
    async Task<DialogResult> Show(string name, Func<AppWindow, Task<DialogResult>> show)
    {
        var app = View.AppWindow;
        if (app == null)
            return DialogResult.ClosedByApp;

        AddLog($"SHOW {name}");
        try
        {
            var result = await show(app);
            AddLog($"RESULT {name} = {result}");
            return result;
        }
        catch (Exception ex)
        {
            AddLog($"FAILED {name}: {ex.GetType().Name}: {ex.Message}");
            return DialogResult.ClosedByApp;
        }
    }

    // Appends an entry to the log while keeping it within the configured limit.
    void AddLog(string line)
    {
        var log = new List<string>(eventLogText.DataContext.Text ?? []);
        if (log.Count >= MAXIMUM_LOG_ENTRIES)
            log.RemoveAt(0);
        log.Add(line);
        eventLogText.DataContext.Text = new TextLines(log);
    }
}
