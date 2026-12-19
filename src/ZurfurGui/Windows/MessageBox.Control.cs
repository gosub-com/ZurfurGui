using ZurfurGui.Base;

namespace ZurfurGui.Windows;

/// <summary>
/// The content of a message box: a message and up to three buttons.  Use
/// <see cref="AppWindow.ShowMessageBox"/> to show one.  To show it yourself, call
/// <see cref="Configure"/> and then <see cref="AppWindow.ShowDialog"/>.
/// </summary>
public partial class MessageBox
{
    /// <summary>
    /// Creates a message dialog with no message and no buttons.  Call <see cref="Configure"/>.
    /// </summary>
    public MessageBox()
    {
        InitializeControl();

        buttonOk.Click += (s, e) => this.CloseDialog(DialogResult.Ok);
        buttonYes.Click += (s, e) => this.CloseDialog(DialogResult.Yes);
        buttonNo.Click += (s, e) => this.CloseDialog(DialogResult.No);
        buttonCancel.Click += (s, e) => this.CloseDialog(DialogResult.Cancel);
        ShowButtons(DialogButtons.None);
    }

    /// <summary>
    /// Sets the message and shows the requested buttons, in the order Ok, Yes, No, Cancel.
    /// A null text leaves the button's default text.
    /// </summary>
    /// <exception cref="ArgumentException">No buttons, or more than three, were requested.</exception>
    public void Configure(
        string message,
        DialogButtons buttons = DialogButtons.Ok,
        string? okText = null,
        string? yesText = null,
        string? noText = null,
        string? cancelText = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        var count = 0;
        for (var bits = (int)buttons; bits != 0; bits &= bits - 1)
            count++;
        if (count < 1 || count > 3 || (buttons & ~(DialogButtons.Ok | DialogButtons.YesNoCancel)) != 0)
            throw new ArgumentException("A message box needs one to three buttons", nameof(buttons));

        messageText.DataContext.Text = new TextLines(message);
        SetButtonText(buttonOk, okText);
        SetButtonText(buttonYes, yesText);
        SetButtonText(buttonNo, noText);
        SetButtonText(buttonCancel, cancelText);
        ShowButtons(buttons);
    }

    // Shows only the buttons in the given set
    void ShowButtons(DialogButtons buttons)
    {
        buttonOk.View.IsVisible = (buttons & DialogButtons.Ok) != 0;
        buttonYes.View.IsVisible = (buttons & DialogButtons.Yes) != 0;
        buttonNo.View.IsVisible = (buttons & DialogButtons.No) != 0;
        buttonCancel.View.IsVisible = (buttons & DialogButtons.Cancel) != 0;
    }

    // Replaces the button text when text is supplied
    static void SetButtonText(Controls.Button button, string? text)
    {
        if (text != null)
            button.DataContext.Text = new TextLines(text);
    }
}
