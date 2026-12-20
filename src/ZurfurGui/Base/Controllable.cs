namespace ZurfurGui.Base;

/// <summary>
/// The application-facing contract of a control.  Every control has a <see cref="View"/> and may
/// react to being attached to the visual tree.  The members used only by the ZUI source generator
/// live in <see cref="Generated.ZuiControllable"/>, which the generated code implements.
/// It is one of the library's main components.
/// See <see href="../../../docs/architecture.md">docs/architecture.md</see> for more about the control
/// tree and the library architecture.
/// </summary>
public interface Controllable
{
    /// <summary>
    /// Sets a data property by name.  Returns true if the property was set successfully, false otherwise.
    /// </summary>
    bool SetDataProperty(string name, object? value) { return false; }

    /// <summary>
    /// The main control view.  Each control must have a MainView, that is readonly (i.e. never changes)
    /// </summary>
    View View { get; }

    /// <summary>
    /// The view that receives content supplied by the control's parent.
    /// By default, parent content is added to the control's main view.
    /// </summary>
    View ContentHost => View;

    /// <summary>
    /// Called after being attached to the visual tree
    /// </summary>
    void OnAttach() { }

    /// <summary>
    /// Called when the view is removed from a visual tree that is attached to an AppWindow.
    /// Runs while the view is still attached (its Parent and AppWindow are still valid), and
    /// children are notified before their parent.
    /// </summary>
    void OnDetach() { }

    /// <summary>
    /// The one place where a form or control should set all of its GUI state that is derived from data:
    /// <c>IsEnabled</c>, button text, visibility and so on.  For example:
    /// <c>saveButton.View.IsEnabled = _allowedToSave; runStopButton.Text = _isRunning ? "Stop" : "Start";</c>
    /// <para>
    /// It should be cheap and idempotent: only set GUI state from the current data, and do not start
    /// operations.
    /// </para>
    /// <para>
    /// It is called once when the view is attached, and once per frame (before layout) after
    /// <see cref="View.InvalidateGuiState"/> is called on the view or on one of its descendants.
    /// This is opt-in: nothing watches the data, so call <c>View.InvalidateGuiState()</c> whenever the
    /// data changes, usually by hooking a data changed event, for example:
    /// <c>DataContext.PropertyChanged += (_, _) => View.InvalidateGuiState();</c>
    /// <see cref="Controls.Button"/> also invalidates before and after a click command.
    /// </para>
    /// <para>
    /// An implementation must be <c>public</c> in the <c>.Control.cs</c> partial class, like
    /// <see cref="OnDetach"/>.  A non-public method silently falls back to this no-op default,
    /// and the control is never called.
    /// </para>
    /// </summary>
    void SetGuiState() { }

}
