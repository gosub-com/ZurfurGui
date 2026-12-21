# Controls

This guide gives a short introduction to the controls provided by ZurfurGui. Controls are declared in
ZUI JSON5 files and loaded into generated C# controller classes. A view with named controls gets fields
for those controls in its generated controller, and application behavior can be added in the matching
`.Control.cs` partial class.

For generated data and binding behavior, see [Property Binding](property-binding.md).

## Application setup

Applications call generated `InitializeControls` before creating controls. Use
`SetMainappWindow` for the main content and `ShowWindow` for additional windows. See
[Initialization](initialization.md) for the startup example, and
[Windows, Dialogs, and the Main App Window](windows-and-dialogs.md) for floating windows and modal
dialogs.

## ZUI controls

### Panel

`Panel` is a general-purpose container. Use its `$content` section to contain other controls and use
`$layout` to arrange those controls. Common layouts include `Row`, `Column`, and `Dock`.

Every view has `IsVisible`, `IsEnabled`, and `IsExecuting` properties. A disabled panel disables all
of its children, so set `IsEnabled` on a named panel to disable a group of controls. See
[GUI state](gui-state.md).

```
{
    $controller: "Panel",
    $layout: "Row",
    $content: [
        { $controller: "TextView", text: "Name:" },
        { $controller: "Button", text: "Edit" }
    ]
}
```

When no `$layout` is specified, `Panel` uses its default layout and arranges each child independently.
Set the qualified `"Panel.Offset"` property on a child to shift its layout position. Its positive right
and bottom edges contribute to the Panel's measured extent:

```
{
    $controller: "Panel",
    $content: [
        {
            $controller: "Window",
            Panel.Offset: "x:24,y:32"
        }
    ]
}
```

Negative offsets do not move the Panel's `(0, 0)` content origin and may place content outside its
measured bounds.
Custom layouts such as `Row`, `Column`, and `Dock` do not use `Panel.Offset`.

### Window

`Window` provides window chrome around parent-supplied content. Its template includes a title bar, close
control, and resize handle. Parent `$content` is placed in the clipped `_windowContent` area. Set the
`title` data property in JSON; it defaults to `"(not set)"` when omitted.

```
{
    $controller: "Window",
    $namespace: "MyApp",
    $use: ["ZurfurGui.Windows"],
    title: "Settings",
    $content: [
        {
            $controller: "Panel",
            $layout: "Column",
            $content: [
                { $controller: "TextView", text: "Settings content" }
            ]
        }
    ]
}
```

For a standard floating window, use `AppWindow.ShowWindow` to wrap a control in a `Window` and set its
title from C#:

```csharp
app.ShowWindow(new SettingsView(), "Settings", location: new PointProp(24, 32));
```

The optional `location` sets the window's `Panel.Offset`. Dragging the window updates the same position. Use
`$visualOffset` to move a view without changing the measured content extent.

The window content area clips overflow but does not scroll automatically. Put a `ScrollViewer` in the
content when the window body needs to scroll. The title bar remains outside that content area.

### TextView

`TextView` displays text. Its `text` property can be a string or an array of lines. Use styles and layout
properties to control its appearance and position.

```
{
    $controller: "TextView",
    text: "Hello"
}
```

`TextView.mode` selects how lines are laid out:

| Mode | Behavior |
|------|----------|
| `None` | Each text line is drawn on one line and is never wrapped (default). |
| `Word` | Lines wider than the available width are wrapped at break opportunities. |

```
{
    $controller: "TextView",
    mode: "word",
    text: "A long paragraph that wraps to the available width."
}
```

Wrapping needs a bounded width (it does nothing in a horizontally scrolling `ScrollViewer`).

Text always wraps after spaces. The other break characters are application-wide `AppWindow` data
properties. A line may break before a character in `WrapBreakBefore` (default `([{`) and after a
character in `WrapBreakAfter` (default `-/\?&.`). Set them from code through the data context, and
every wrapping `TextView` is wrapped again:

```csharp
appWindow.DataContext.WrapBreakAfter = "-/";
appWindow.DataContext.WrapBreakBefore = "(";
```

See [Word wrap](word-wrap.md) for the rules, known gaps, and how it works.

### Button

`Button` displays a clickable button. Set its `text` property in ZUI. Give it a `$name` when application
code needs to access it from the generated controller.

```
{
    $name: "buttonSave",
    $controller: "Button",
    text: "Save"
}
```

Assign the button's `Click` handler in the view's `.Control.cs` partial class. `Click` is a property
holding one async handler (`Func<Task>`), not an event. Use it instead of low-level pointer events:

```csharp
public partial class MainView
{
    public MainView()
    {
        InitializeControl();
        buttonSave.Click = ButtonSave_Click;
    }

    private async Task ButtonSave_Click()
    {
        // Execute the save operation.
    }
}
```

For a handler with no async work, use `buttonSave.ClickSync(() => Save());`. The button is disabled
while its command runs, and an uncaught exception shows an error message box. Set `IsEnabled` on
`buttonSave.View` to disable the button. See [GUI state](gui-state.md).

### CheckBox

`CheckBox` displays a box with a text label. Set `isChecked` and `text` in ZUI. `isChecked` is data
of type `?Bool`: `true` shows a check mark, `false` shows an empty box, and `null` shows an
indeterminate dash. It defaults to `false`.

```
{
    $name: "checkSave",
    $controller: "CheckBox",
    text: "Save automatically",
    isChecked: true
}
```

Clicking the box or its label changes `IsChecked`. A two-state check box toggles between `false` and
`true`, and a `null` value becomes `true` on the next click. Set `isThreeState` to `true` to cycle
through `false`, `true`, and `null`.

`CheckBox` has no click event. Because `isChecked` is data, read or write `DataContext.IsChecked`
and subscribe to `DataContext.PropertyChanged`:

```csharp
checkSave.DataContext.PropertyChanged += (_, e) =>
{
    if (e.PropertyName == "IsChecked")
        Save = checkSave.DataContext.IsChecked == true;
};
```

The box is styled with `boxSize`, `boxRadius`, `boxStrokeColor`, `boxFillColor`, and `markColor`. The
theme tokens are `color.checkbox.box.stroke`, `color.checkbox.box.background` (which reacts to hover
and pressed), and `color.checkbox.mark`. Because `isChecked` is data, it has no view property, so
theme conditions cannot test the check state.

Limitations: there is no keyboard or focus support. The label gap is kept when
`text` is empty. If `isThreeState` is turned off while `IsChecked` is `null`, the box stays
indeterminate until it is clicked.

### Scrim

`Scrim` displays a themed, full-screen overlay for transient UI such as dropdowns, menus, and modal
content. Its background uses the active theme's `color.surface.overlay.scrim` token.

Call `Show` with the current `AppWindow` to display the Scrim. It returns the `View` added to the
floating-window layer. Subscribe to `Dismissed` to close the transient UI, then remove the returned view
from its parent:

```csharp
View? scrimView = null;
var scrim = new Scrim();
scrim.Dismissed += (_, _) => scrimView?.RemoveFromParent();
scrimView = scrim.Show(appWindow);
```

The caller owns the Scrim's lifetime. Remove its returned view when the transient UI closes. Also remove
it when the owning control is detached. Content displayed above the Scrim should be added as a separate
floating panel rather than as a child of the Scrim, so clicks on that content do not dismiss the Scrim.
Modal dialogs use their own Scrim in a separate layer; see
[Windows, Dialogs, and the Main App Window](windows-and-dialogs.md).

### ScrollBar

`ScrollBar` displays and changes a numeric scroll value between its `minimum` and `maximum` values. Its
`value` property is data, so application code can read or change it through the generated `DataContext`.

Scrollbars are commonly managed by `ScrollViewer` rather than created directly. Direct scrollbar usage
is useful when an application needs to provide its own scrolling behavior. Set `expandOnHover` to
`true` to use the compact appearance until the scrollbar is hovered, pressed, or dragged. For automatic
scrollbar behavior, see [ScrollViewer](scroll-viewer.md).

### ScrollViewer

`ScrollViewer` displays content through a clipped viewport and provides horizontal and vertical
scrolling. Put the content to scroll in its `$content` section. The combined visible offset is available
through `ScrollOffset`.

For layout, scrolling, scrollbar visibility, range behavior, and detailed usage, see
[ScrollViewer](scroll-viewer.md).

### ListBox

`ListBox<Item>` displays a vertically scrolling list with optional single or multiple selection. Its
items are data objects, and `SelectionChanged` reports changes to the selected items. For item types,
selection APIs, runtime collection updates, and custom items, see [ListBox](list-box.md).

### ComboBox

`ComboBox<Item>` displays a single-selection dropdown. Populate its generated `DataContext.Items`
collection with item data objects and set `DataContext.SelectedIndex` to select an item.

For population, selection, and custom item renderers, see [ComboBox](combo-box.md).

### TreeView

`TreeView<Item>` displays a vertically scrolling tree with optional single or multiple selection.
For item types, selection APIs, runtime collection updates, and custom items, see [ListBox](list-box.md).

