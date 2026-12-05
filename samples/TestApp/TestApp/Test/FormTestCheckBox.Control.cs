using ZurfurGui.Base;
using ZurfurGui.Controls;

namespace TestApp.Test;

/// <summary>
/// Test form for the check box.  It shows the state of whichever check box changed last.
/// </summary>
public partial class FormTestCheckBox
{
    /// <summary>
    /// Initializes the form and listens for check state changes.
    /// </summary>
    public FormTestCheckBox()
    {
        InitializeControl();
        Watch(_checkTwoState, "Two-state");
        Watch(_checkPreset, "Preset");
        Watch(_checkNullTwoState, "Null two-state");
        Watch(_checkThreeState, "Three-state");
        Watch(_checkNoText, "No text");
        Watch(_checkMultiline, "Multiline");
    }

    // Shows the new state in the status text whenever the check box's IsChecked changes.
    void Watch(CheckBox checkBox, string name)
    {
        checkBox.DataContext.PropertyChanged += (sender, e) =>
        {
            if (e.PropertyName != "IsChecked")
                return;
            var state = checkBox.DataContext.IsChecked switch
            {
                true => "checked",
                false => "unchecked",
                null => "indeterminate"
            };
            _status.DataContext.Text = new TextLines($"{name}: {state}");
        };
    }
}
