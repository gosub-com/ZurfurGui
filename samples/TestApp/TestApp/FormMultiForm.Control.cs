namespace TestApp;

/// <summary>
/// Controls the enable state of the content in the multi-form demonstration.
/// </summary>
public partial class FormMultiForm
{
    /// <summary>
    /// Initializes the form and updates its content state when the checkbox changes.
    /// </summary>
    public FormMultiForm()
    {
        InitializeControl();

        _checkDisableContent.DataContext.PropertyChanged += (s, e) => View.InvalidateGuiState();
    }

    /// <summary>
    /// Enables or disables the top-level content based on the checkbox state.
    /// </summary>
    public void SetGuiState()
    {
        var isEnabled = _checkDisableContent.DataContext.IsChecked != true;
        _controlCardPogacar.View.IsEnabled = isEnabled;
        _controlCardVingegaard.View.IsEnabled = isEnabled;
        _myCardCavendish.View.IsEnabled = isEnabled;
        _panelSmallWinTest.View.IsEnabled = isEnabled;
        _panelSearch.View.IsEnabled = isEnabled;
        _panelStatusColors.View.IsEnabled = isEnabled;
    }
}
