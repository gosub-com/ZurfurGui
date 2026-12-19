using ZurfurGui.Base;

namespace ZurfurGui.Windows;

/// <summary>
/// How a dialog was closed.  This is the result of <see cref="AppWindow.ShowDialog"/> and
/// <see cref="AppWindow.ShowMessageBox"/>.
/// </summary>
public enum DialogResult
{
    /// <summary>
    /// The application closed the dialog without a user choice.  This happens when the dialog
    /// control is hidden or detached, when the cancellation token is cancelled, or when the dialog
    /// could not be shown.
    /// </summary>
    ClosedByApp = 0,

    /// <summary>The user chose Cancel.</summary>
    Cancel,

    /// <summary>The user chose Ok.</summary>
    Ok,

    /// <summary>The user chose Yes.</summary>
    Yes,

    /// <summary>The user chose No.</summary>
    No
}

/// <summary>
/// The buttons shown by <see cref="AppWindow.ShowMessageBox"/>.  Buttons are always shown in the
/// order Ok, Yes, No, Cancel.  At least one and at most three buttons can be shown.
/// </summary>
[Flags]
public enum DialogButtons
{
    /// <summary>No buttons.  This is not valid for a message box.</summary>
    None = 0,

    /// <summary>The Ok button, which closes the dialog with <see cref="DialogResult.Ok"/>.</summary>
    Ok = 1,

    /// <summary>The Yes button, which closes the dialog with <see cref="DialogResult.Yes"/>.</summary>
    Yes = 2,

    /// <summary>The No button, which closes the dialog with <see cref="DialogResult.No"/>.</summary>
    No = 4,

    /// <summary>The Cancel button, which closes the dialog with <see cref="DialogResult.Cancel"/>.</summary>
    Cancel = 8,

    /// <summary>Ok and Cancel.</summary>
    OkCancel = Ok | Cancel,

    /// <summary>Yes and No.</summary>
    YesNo = Yes | No,

    /// <summary>Yes, No, and Cancel.</summary>
    YesNoCancel = Yes | No | Cancel
}

/// <summary>
/// Lets a dialog control close its own dialog.
/// </summary>
public static class DialogExtensions
{
    /// <summary>
    /// Closes the dialog that contains this control with the given result.  The control can be the
    /// dialog's content or any control inside it.  Does nothing if the control is not in an open
    /// dialog.  Returns true if a dialog was closed.
    /// </summary>
    public static bool CloseDialog(this Controllable control, DialogResult result)
    {
        return control.View.AppWindow?.CloseDialog(control, result) ?? false;
    }
}
