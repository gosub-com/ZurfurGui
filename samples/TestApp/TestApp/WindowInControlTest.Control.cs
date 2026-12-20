namespace TestApp;

/// <summary>
/// Enables or disables both windows hosted in the Window In Control test form.
/// </summary>
public partial class WindowInControlTest
{
    /// <summary>
    /// Initializes the form and updates the windows when the checkbox changes.
    /// </summary>
    public WindowInControlTest()
    {
        InitializeControl();

        _checkDisableWindows.DataContext.PropertyChanged += (s, e) => View.InvalidateGuiState();
    }

    /// <summary>
    /// Sets both hosted windows' enabled state from the checkbox value.
    /// </summary>
    public void SetGuiState()
    {
        var isEnabled = _checkDisableWindows.DataContext.IsChecked != true;
        _windowCard.View.IsEnabled = isEnabled;
        _windowSmallWinTest.View.IsEnabled = isEnabled;
    }
}
