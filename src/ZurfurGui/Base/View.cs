using System.Diagnostics;
using ZurfurGui.Controls;
using ZurfurGui.Generated;
using ZurfurGui.Input;
using ZurfurGui.Layout;
using ZurfurGui.Platform;
using ZurfurGui.Property;
using ZurfurGui.Render;
using ZurfurGui.Styles;
using ZurfurGui.Windows;



namespace ZurfurGui.Base;

/// <summary>
/// Flags describing work that is pending for a view or its child views.
/// </summary>
public enum ViewFlags : short
{
    None = 0,
    Render = 1 << 1,
    Measure = 1 << 3,
    Style = 1 << 4,
    StyleChild = 1 << 5,
    Moved = 1 << 6,
    MovedChild = 1 << 7,
    ClientClipChanged = 1 << 8,
    GuiState = 1 << 9,
}

/// <summary>
/// Represents a node in the control tree and the view owned by a <see cref="Controllable"/>.
/// A view manages its layout, rendering, input state, and child views. It is one of the library's
/// main components. See <see href="../../../docs/architecture.md">docs/architecture.md</see> for
/// more about the control tree and the library architecture.
/// </summary>
public sealed class View
{
    // TBD: Should we be caching style lookups in the properties?
    internal const int PROPERTY_STYLE_CACHE_BEGIN = 10000;
    internal const int PROPERTY_STYLE_CACHE_END = 20000;

    internal static long s_measureCount {  get; private set; }

    /// <summary>
    /// All child views. 
    /// </summary>
    readonly List<View> _children = new List<View>();
    readonly List<IGestureRecognizer> _gestureRecognizers = [];

    /// <summary>
    /// View properties
    /// </summary>
    internal readonly Properties _properties = new();

    /// <summary>
    /// Raised when a stored view property changes. The event provides the strongly typed property metadata
    /// used by ZurfurGui, rather than only a property name.
    ///
    /// This is separate from <see cref="System.ComponentModel.INotifyPropertyChanged"/> because view
    /// properties are registered <see cref="PropertyKey{T}"/> instances and can be identified without
    /// string-based lookup or reflection. Use this event only when a control needs to react to a specific
    /// view-property change; ordinary data binding should continue to use INotifyPropertyChanged.
    /// </summary>
    public event Action<IPropertyKey>? PropertyChanged;

    /// <summary>
    /// Iterate and find child views.  Use AddChild (and friends) to modify the children
    /// </summary>
    public RoList<View> Children => new RoList<View>(_children);

    internal IReadOnlyList<IGestureRecognizer> GestureRecognizers => _gestureRecognizers;

    /// <summary>
    /// Parent view
    /// </summary>
    public View? Parent { get; private set; }

    /// <summary>
    /// The controller
    /// </summary>
    public Controllable Controller { get; private set; }

    /// <summary>
    /// When null, the control is treated as a panel.
    /// </summary>
    public Layoutable? Layout { get; set; }

    /// <summary>
    /// When null, the control is treated as a panel (i.e. render background &amp; border, performs hit testing, etc.)
    /// </summary>
    public Renderable? Render { get; set; }

    /// <summary>
    /// Desired size of view including margin, border, and padding. Calculated by the measure pass.
    /// </summary>
    public Size DesiredTotalSize { get; private set; }

    /// <summary>
    /// Desired size of view's content excluding margin, border, and padding. Calculated by the measure pass.
    /// </summary>
    public Size DesiredContentSize { get; private set; }

    /// <summary>
    /// Content rect inside the view, accounting for padding and border.
    /// Can be smaller than the DesiredContentSize.
    /// </summary>
    public Rect ContentRect { get; private set; }

    /// <summary>
    /// Position of view within parent as calculated by the arrange pass.
    /// </summary>
    public Point Position { get; private set; }

    /// <summary>
    /// Size of view in parent as calculated by the arrange pass.
    /// </summary>
    public Size Size { get; private set; }

    /// <summary>
    /// Location of view in device pixels as calculated by the arrange pass.
    /// </summary>
    public Point Origin { get; private set; }

    /// <summary>
    /// Location and size of view in device pixels as calculated by the arrange pass.
    /// </summary>
    public Rect OriginRect => new Rect(Origin, toDevice(Size));

    /// <summary>
    /// Scale of view, relative to device pixels as calculated by the arrange pass.
    /// </summary>
    public double Scale { get; private set; } = 1;

    /// <summary>
    /// Visual rectangle bounds in view coordinates, set immediately after rendering.
    /// This includes only what is rendered by the control itself (including background),
    /// but not any child views. 
    /// </summary>
    public Rect VisualBounds { get; internal set; }

    public ViewFlags Flags { get; internal set; }
    public ViewFlags FlagsChild { get; internal set; }


    // TBD: Measure performance and remove if not needed.
    internal MeasureCache _measureCache;

    internal OsRenderBuffer _renderBufferBackground = OsRenderBuffer.Empty;
    internal OsRenderBuffer _renderBuffer = OsRenderBuffer.Empty;
    internal Rect _renderClientClip = new Rect(-1, -1, -1, -1);
    internal RenderResult _renderResult = RenderResult.Keep;

    internal struct MeasureCache
    {
        public Size Avaliable;

        public Rect FinalAtArrange;
        public Point OriginAtArrange;
        public double ScaleAtArrange;
        public Rect VisualDeviceBoundsAtLastRender;
        public bool VisibleAtLastRender;
    }


    /// <summary>
    /// Creates a view for the specified control.
    /// </summary>
    public View(Controllable control)
    {
        if (Workers.Worker.IsWorkerThread)
            throw new InvalidOperationException("Views can't be created on a worker thread");
        Controller = control;
    }

    /// <summary>
    /// Converts a point from view coordinates to device coordinates.
    /// </summary>
    public Point toDevice(Point p) => new Point(Origin.X + p.X * Scale, Origin.Y + p.Y * Scale);

    /// <summary>
    /// Converts a size from view coordinates to device coordinates.
    /// </summary>
    public Size toDevice(Size s) => Scale * s;

    /// <summary>
    /// Converts a rectangle from view coordinates to device coordinates.
    /// </summary>
    public Rect toDevice(Rect r) => new Rect(toDevice(r.Position), toDevice(r.Size));

    /// <summary>
    /// Converts a point from device coordinates to view coordinates.
    /// </summary>
    public Point toClient(Point p) => new Point((p.X - Origin.X) / Scale, (p.Y - Origin.Y) / Scale);

    /// <summary>
    /// Converts a size from device coordinates to view coordinates.
    /// </summary>
    public Size toClient(Size p) => p / Scale;

    /// <summary>
    /// Converts a rectangle from device coordinates to view coordinates.
    /// </summary>
    public Rect toClient(Rect r) => new Rect(toClient(r.Position), toClient(r.Size));

    /// <summary>
    /// Returns a string that identifies this view by its controller type and name.
    /// </summary>
    public override string ToString()
    {
        var name = GetProperty(Panel.Name);
        return $"{ControllerTypeName}: {(name == "" ? "(no name)" : name)}";
    }

    // The controller's generated type name, or its CLR type name for a hand-written controller
    string ControllerTypeName => (Controller as ZuiControllable)?.TypeName ?? Controller.GetType().Name;

    public string Name => GetProperty(Panel.Name);


    /// <summary>
    /// Alias for GetProperty(Panel.IsVisible)
    /// </summary>
    public bool IsVisible
    {
        get => GetProperty(Panel.IsVisible);
        set => SetProperty(Panel.IsVisible, value);
    }

    /// <summary>
    /// Returns TRUE if this view is visible, and all views to the root are visible
    /// </summary>
    public bool IsEffectivelyVisible
    {
        get
        {
            var view = this;
            while (view != null)
            {
                if (!view.IsVisible)
                    return false;
                view = view.Parent;
            }
            return true;
        }
    }


    /// <summary>
    /// Alias for GetProperty(Panel.IsEnabled).  A disabled view and its descendants are
    /// drawn disabled and ignore input.  See <see cref="IsEffectivelyEnabled"/>.
    /// </summary>
    public bool IsEnabled
    {
        get => GetProperty(Panel.IsEnabled);
        set => SetProperty(Panel.IsEnabled, value);
    }

    /// <summary>
    /// Alias for GetProperty(Panel.IsExecuting).  Set while an async command (e.g. a button
    /// click) is running, which disables this view and its descendants.
    /// </summary>
    public bool IsExecuting
    {
        get => GetProperty(Panel.IsExecuting);
        set => SetProperty(Panel.IsExecuting, value);
    }

    /// <summary>
    /// Returns TRUE if this view and all views to the root are enabled and not executing.
    /// </summary>
    public bool IsEffectivelyEnabled
    {
        get
        {
            var view = this;
            while (view != null)
            {
                if (!view.IsEnabled || view.IsExecuting)
                    return false;
                view = view.Parent;
            }
            return true;
        }
    }

    /// <summary>
    /// Call when data that affects GUI state has changed.  Before the next frame is measured,
    /// <see cref="Controllable.SetGuiState"/> is called once on the controller of this view and each
    /// of its ancestors, children first.  Many calls in the same frame result in one
    /// <c>SetGuiState</c> call.  A call made from inside <c>SetGuiState</c> schedules another
    /// call on the next frame.  This is not called automatically (except when a view is attached
    /// and when a button command starts and ends), so hook a data changed event, for example
    /// <c>DataContext.PropertyChanged += (_, _) => View.InvalidateGuiState();</c>
    /// UI thread only.
    /// </summary>
    public void InvalidateGuiState()
    {
        SetFlags(ViewFlags.GuiState);
    }

    /// <summary>
    /// Get or set a list of active themes.  The theme is active for this and all child controls.
    /// </summary>
    public TextLines? ActiveThemes
    {
        get => TryGetProperty(Panel.ActiveThemes);
        set 
        {
            if (value != null)
                SetProperty(Panel.ActiveThemes, value);
            else
                RemoveProperty(Panel.ActiveThemes); 
        }
    }


    /// <summary>
    /// Call when a view's measurement becomes invalid and needs to be re-measured.
    /// NOTE: This is called automatically when properties that affect measurement are changed.
    /// </summary>
    public void InvalidateMeasure()
    {
        SetFlags(ViewFlags.Measure);
    }

    /// <summary>
    /// Call when a view's rendering becomes invalid and needs to be re-rendered.
    /// Note: This is called automatically when properties that affect rendering are changed.
    /// </summary>
    public void InvalidateRender()
    {
        SetFlags(ViewFlags.Render);
    }

    internal void InvalidateStyleCacheInternal()
    {
        // Find cached properties
        var keysToRemove = _properties
            .Select(k => k.key)
            .Where(k => k.IdAsInt >= PROPERTY_STYLE_CACHE_BEGIN && k.IdAsInt < PROPERTY_STYLE_CACHE_END)
            .ToArray();

        foreach (var key in keysToRemove)
        {
            var nonCachedKey = new PropertyKeyId(key.IdAsInt - PROPERTY_STYLE_CACHE_BEGIN);
            nonCachedKey.Info?.RefreshCacheProperty(this);
        }
    }

    /// <summary>
    /// Set the view flags (e.g. InvalidateMeasure, InvalidateRender, InvalidateStyle).  
    /// </summary>
    internal void SetFlags(ViewFlags flags)
    {
        // Always propagate to ancestors, even if this view already has the flags.  An invisible
        // view keeps stale flags (they are not cleared), so its parents may have been cleared
        // while it still has the flag set.
        Flags |= flags;
        var view = Parent;
        while (view != null && (view.FlagsChild & flags) != flags)
        {
            view.FlagsChild |= flags;
            view = view.Parent;
        }
    }

    public int PropertiesCount => _properties.Count;


    /// <summary>
    /// The newProps take precedence with the old ones used as a backup.
    /// </summary>
    internal void MergeOverwrite(Properties newProps)
    {
        foreach (var newProp in newProps)
        {
            if (newProp.key != Panel.ThemeTokens.Id)
            {
                var newPropValue = newProp.value;
                if (newPropValue != null && newPropValue is IMergable && _properties.TryGetById(newProp.key, out var oldPropValue))
                    newPropValue = ThemeManager.Merge(newPropValue, oldPropValue);

                if (newPropValue != null)
                {
                    _properties.SetById(newProp.key, newPropValue);
                    RaisePropertyChanged(newProp.key.Info!);
                }
            }
        }

        if (newProps.TryGet(Panel.ThemeTokens, out var newThemeTokens) && newThemeTokens != null)
        {
            if (_properties.TryGet(Panel.ThemeTokens, out var oldThemeTokens) && oldThemeTokens != null)
            {
                // Merge into old
                foreach (var newThemeToken in newThemeTokens)
                {
                    oldThemeTokens[newThemeToken.Key] = newThemeToken.Value;
                }
            }
            else
            {
                // No old props, just use the new ones
                _properties.Set(Panel.ThemeTokens, newThemeTokens);
                RaisePropertyChanged(Panel.ThemeTokens);
            }
        }
    }

    /// <summary>
    /// Verify that the controller supports this property, or that it is attached.
    /// Throws on failure.
    /// </summary>
    void VerifyControllerProperty<T>(PropertyKey<T> key)
    {
        // Fast path
        if (key.PropertyType.IsAttached || key.OwnerType == Controller.GetType())
            return;

        VerifyControllerPropertyGeneric(key);
    }

    void VerifyControllerPropertyGeneric(IPropertyKey key)
    {
        if (key.PropertyType.IsAttached
            || key.OwnerType == Controller.GetType()
            || IsControllerOwner(key.OwnerType))
        {
            return;
        }

        throw new ArgumentException($"Property '{key.Name}' is not valid for view type '{ControllerTypeName}'", nameof(key));
    }

    bool IsControllerOwner(Type ownerType)
    {
        var controllerType = Controller.GetType();
        return ownerType.IsAssignableFrom(controllerType)
            || (ownerType.IsGenericTypeDefinition
                && controllerType.IsGenericType
                && ownerType == controllerType.GetGenericTypeDefinition());
    }

    /// <summary>
    /// Get a property from the view's property collection, or return null/default if not found.
    /// Do not resolve styles.
    /// </summary>
    public T? TryGetProperty<T>(PropertyKey<T> key)
    {
        VerifyControllerProperty(key);
        return _properties.Get(key);
    }

    /// <summary>
    /// Get a property or style (depending on property type) from the view's property collection, 
    /// or return the property default when not found.
    /// </summary>
    public T GetProperty<T>(PropertyKey<T> key)
    {
        if (!key.PropertyType.IsProperty)
            return GetStyle(key);
        VerifyControllerProperty(key);
        if (_properties.TryGet(key, out var value) && value is not null)
            return value;
        return key.StyleDefault;
    }

    /// <summary>
    /// Sets a property on this view and invalidates affected view state.
    /// </summary>
    public void SetProperty<T>(PropertyKey<T> key, T value)
    {
        VerifyControllerProperty(key);
        if (_properties.TryGet(key, out var oldValueMaybeNull) && oldValueMaybeNull is T oldValue && oldValue.Equals(value))
            return;

        SetFlags(key.Flags);
        _properties.Set(key, value);
        _properties.RemoveById(new PropertyKeyId(key.IdAsInt + PROPERTY_STYLE_CACHE_BEGIN));
        RaisePropertyChanged(key);
    }

    /// <summary>
    /// Sets a property by its identifier and invalidates affected view state.
    /// </summary>
    public void SetPropertyById(PropertyKeyId key, object value)
    {
        if (value is null)
            throw new ArgumentNullException(nameof(value), "Use RemovePropertyById instead of assigning null");
        var info = key.Info ?? throw new ArgumentException("Unknown property key", nameof(key));
        VerifyControllerPropertyGeneric(info);
        if (!info.Type.IsInstanceOfType(value))
            throw new ArgumentException($"The property '{info.Name}' must have type '{info.Type}', but has '{value.GetType()}'.", nameof(value));
        if (typeof(Delegate).IsAssignableFrom(info.Type))
            throw new ArgumentException("Use AddEvent for delegate types", nameof(key));
        if (_properties.TryGetById(key, out var oldValue) && oldValue.Equals(value))
            return;

        SetFlags(info.Flags);
        _properties.SetById(key, value);
        _properties.RemoveById(new PropertyKeyId(key.IdAsInt + PROPERTY_STYLE_CACHE_BEGIN));
        RaisePropertyChanged(info);
    }

    /// <summary>
    /// Determines whether this view stores the specified property.
    /// </summary>
    public bool ContainsProperty<T>(PropertyKey<T> key)
    {
        if (!key.PropertyType.IsAttached
            && key.OwnerType != Controller.GetType()
            && !IsControllerOwner(key.OwnerType))
        {
            return false;
        }

        return _properties.ContainsKey(key);
    }

    /// <summary>
    /// Removes the specified property from this view, if present.
    /// </summary>
    public void RemoveProperty<T>(PropertyKey<T> key)
    {
        VerifyControllerProperty(key);
        if (!_properties.ContainsKey(key))
            return;
        SetFlags(key.Flags);
        _properties.Remove(key);
        _properties.RemoveById(new PropertyKeyId(key.IdAsInt + PROPERTY_STYLE_CACHE_BEGIN));
        RaisePropertyChanged(key);
    }

    /// <summary>
    /// Removes the property identified by the specified identifier, if present.
    /// </summary>
    public void RemovePropertyById(PropertyKeyId key)
    {
        var info = key.Info ?? throw new ArgumentException("Unknown property key", nameof(key));
        VerifyControllerPropertyGeneric(info);
        if (typeof(Delegate).IsAssignableFrom(info.Type))
            throw new ArgumentException("Use RemoveEvent for delegate types", nameof(key));
        if (!_properties.TryGetById(key, out _))
            return;

        SetFlags(info.Flags);
        _properties.RemoveById(key);
        _properties.RemoveById(new PropertyKeyId(key.IdAsInt + PROPERTY_STYLE_CACHE_BEGIN));
        RaisePropertyChanged(info);
    }

    void RaisePropertyChanged(IPropertyKey property)
    {
        // A view that becomes hidden (directly or through an ancestor) can no longer be a gesture or capture target.
        // The router cancels this view and all of its descendants before listeners see the change.
        if (property.Id == Panel.IsVisible.Id && !IsVisible && AppWindow is AppWindow appWindow)
            appWindow.Renderer?.PointerRouter.CancelViewTree(this);

        PropertyChanged?.Invoke(property);
    }

    /// <summary>
    /// Return the property or style (property overrides style)
    /// </summary>
    T GetStyle<T>(PropertyKey<T> key)
    {
        VerifyControllerProperty(key);

        // Properties cached from style lookup below
        if (_properties.TryGetById(new PropertyKeyId(key.IdAsInt + PROPERTY_STYLE_CACHE_BEGIN),
                out var styledValue) && styledValue is T typedStyledValue)
        {
            return typedStyledValue;
        }

        var styledProperty = ThemeManager.FindStyle(this, key);

        // Cache the styled property for quick lookup above
        _properties.SetById(new PropertyKeyId(key.IdAsInt + PROPERTY_STYLE_CACHE_BEGIN), styledProperty!);

        return styledProperty;
    }

    internal void RefreshCacheProperty<T>(PropertyKey<T> key)
    {
        VerifyControllerProperty(key);
        var styledProperty = ThemeManager.FindStyle(this, key);

        // If cache did not change, no need to invalidate
        if (_properties.TryGetById(new PropertyKeyId(key.IdAsInt + PROPERTY_STYLE_CACHE_BEGIN),
                out var styledValue) && styledValue is T typedStyledValue
                && EqualityComparer<T>.Default.Equals(typedStyledValue, styledProperty))
        {
            return;
        }

        // Cache the new style property for quick lookup above
        _properties.SetById(new PropertyKeyId(key.IdAsInt + PROPERTY_STYLE_CACHE_BEGIN), styledProperty!);
        SetFlags(key.Flags);
    }

    /// <summary>
    /// Add an event to the property collection
    /// </summary>
    public void AddEvent<T>(PropertyKey<T> property, T ev) where T : Delegate
    {
        _properties.AddEvent(property, ev);
    }

    /// <summary>
    /// Remove an event from the property collection
    /// </summary>
    public void RemoveEvent<T>(PropertyKey<T> property, T ev) where T : Delegate
    {
        _properties.RemoveEvent(property, ev);
    }


    /// <summary>
    /// Called to measure the view and set DesiredSize.
    /// Invisible views do not measure children (i.e. a control that adds extra views to the
    /// view tree takes responsibility for making sure measurement works for that control)
    /// Similar to MeasureCore in WPF
    /// </summary>
    public void Measure(Size available, MeasureContext measure)
    {
        // No need to re-measure if the last measurement is still valid
        var needsMeasure = Flags.HasFlag(ViewFlags.Measure);
        var childNeedsMeasure = FlagsChild.HasFlag(ViewFlags.Measure);
        if (!needsMeasure && !childNeedsMeasure && available == _measureCache.Avaliable)
        {
            return;
        }

        // Quick exit if invisible
        if (!IsVisible)
        {
            DesiredContentSize = Size.Empty;
            DesiredTotalSize = Size.Empty;
            return;
        }

        _measureCache.Avaliable = available;
        s_measureCount++;

        // Include padding and border in the measurement
        var margin = GetProperty(Panel.Margin).Or(0);
        var padding = GetProperty(Panel.Padding).Or(0) + new Thickness(GetProperty(Panel.BorderWidth));
        var sizeRequest = GetProperty(Panel.SizeRequest);
        var sizeMin = GetProperty(Panel.SizeMin).Or(0).MaxZero;
        var sizeMax = GetProperty(Panel.SizeMax).Or(double.PositiveInfinity);
        var constrained = sizeRequest.Or(available.Deflate(margin)).Min(sizeMax).Max(sizeMin).Deflate(padding);

        // Measure children controls
        var newDesiredContentSize = MeasureLayout(measure, constrained);

        // Desired total view size includes padding and border
        // Clamp to view size constaints, then min(available)
        var newDesiredTotalSize = sizeRequest.Or(newDesiredContentSize.Inflate(padding))
            .Min(sizeMax).Max(sizeMin).Min(available).Inflate(margin).MaxZero;

        if (double.IsNaN(newDesiredTotalSize.Width) || double.IsNaN(newDesiredTotalSize.Height))
            throw new InvalidOperationException("Received NAN in Measure");
        if (double.IsInfinity(newDesiredTotalSize.Width) || double.IsInfinity(newDesiredTotalSize.Height))
            throw new InvalidOperationException("Received Infinity in Measure");

        if (newDesiredContentSize != DesiredContentSize || newDesiredTotalSize != DesiredTotalSize)
        {
            InvalidateRender();
            DesiredContentSize = newDesiredContentSize;
            DesiredTotalSize = newDesiredTotalSize;
        }
    }

    Size MeasureLayout(MeasureContext measure, Size constrained)
    {
        if (Layout is Layoutable layout)
            return layout.MeasureView(this, measure, constrained);
        else
            return LayoutPanel.MeasurePanel(this, measure, constrained);
    }

    /// <summary>
    /// Called to set the Position and Size of the control within the parent.
    /// Similar to ArrangeCore in WPF.
    /// </summary>
    public void Arrange(Rect final, MeasureContext measure)
    {
        // Quick exit if invisible
        if (!IsVisible)
            return;

        var margin = GetProperty(Panel.Margin).Or(0);
        var availableSize = final.Size.Deflate(margin);
        var align = GetProperty(Panel.Align);
        var alignHorizontal = align.Horizontal ?? AlignHorizontal.Stretch;
        var alignVertical = align.Vertical ?? AlignVertical.Stretch;

        var newSize = availableSize;
        if (alignHorizontal != AlignHorizontal.Stretch || double.IsInfinity(availableSize.Width))
            newSize.Width = Math.Min(availableSize.Width, DesiredTotalSize.Width - margin.Left - margin.Right);
        if (alignVertical != AlignVertical.Stretch || double.IsInfinity(availableSize.Height))
            newSize.Height = Math.Min(availableSize.Height, DesiredTotalSize.Height - margin.Top - margin.Bottom);

        // Clamp to view size constraints
        var sizeRequest = GetProperty(Panel.SizeRequest);
        var sizeMin = GetProperty(Panel.SizeMin).Or(0).MaxZero;
        var sizeMax = GetProperty(Panel.SizeMax).Or(double.PositiveInfinity);
        newSize = sizeRequest.Or(newSize).Min(sizeMax).Max(sizeMin);

        var padding = GetProperty(Panel.Padding).Or(0) + new Thickness(GetProperty(Panel.BorderWidth));
        var newContentRect = new Rect(0, 0, newSize.Width, newSize.Height).Deflate(padding);

        // Calculate position offsets based on layout bounds
        var x = final.X + margin.Left;
        switch (alignHorizontal)
        {
            case AlignHorizontal.Center:
                if (!double.IsPositiveInfinity(availableSize.Width))
                    x += (availableSize.Width - newSize.Width) / 2;
                break;

            case AlignHorizontal.Stretch:
                if (!double.IsPositiveInfinity(availableSize.Width) && availableSize.Width >= newSize.Width)
                    x += (availableSize.Width - newSize.Width) / 2;
                break;

            case AlignHorizontal.Right:
                if (!double.IsPositiveInfinity(availableSize.Width))
                    x += availableSize.Width - newSize.Width;
                break;
        }

        var y = final.Y + margin.Top;
        switch (alignVertical)
        {
            case AlignVertical.Center:
                if (!double.IsPositiveInfinity(availableSize.Height))
                    y += (availableSize.Height - newSize.Height) / 2;
                break;

            case AlignVertical.Stretch:
                if (!double.IsPositiveInfinity(availableSize.Height) && availableSize.Height >= newSize.Height)
                    y += (availableSize.Height - newSize.Height) / 2;
                break;

            case AlignVertical.Bottom:
                if (!double.IsPositiveInfinity(availableSize.Height))
                    y += availableSize.Height - newSize.Height;
                break;
        }

        var newPosition = new Vector(x, y) + GetProperty(Panel.VisualOffset).Or(0);
        var newScale = (Parent?.Scale ?? 1) * GetProperty(Panel.Magnification);
        var newOrigin = (Parent?.Origin ?? new()).ToVector + newScale * newPosition;

        // Invalidate if the size, scale, or content rect changed.
        if (final.Size != _measureCache.FinalAtArrange.Size
                || newScale != _measureCache.ScaleAtArrange
                || newSize != Size
                || newContentRect != ContentRect)
        {
            InvalidateRender();
        }

        ContentRect = newContentRect;
        Size = newSize;
        Position = newPosition;

        // No need to re-arrange children if nothing changed
        if (((Flags | FlagsChild) & ViewFlags.Measure) == ViewFlags.None
            && final == _measureCache.FinalAtArrange
            && newOrigin == _measureCache.OriginAtArrange
            && newScale == _measureCache.ScaleAtArrange)
        {
            return;
        }

        if (Origin != newOrigin || Scale != newScale)
            SetFlags(ViewFlags.Moved);

        _measureCache.FinalAtArrange = final;
        _measureCache.ScaleAtArrange = newScale;
        _measureCache.OriginAtArrange = newOrigin;
        Scale = newScale;
        Origin = newOrigin;

        // Arrange child views
        if (Layout is Layoutable layout)
            layout.ArrangeViews(Controller.View, measure);
        else
            LayoutPanel.ArrangePanel(Controller.View, measure);
    }

    /// <summary>
    /// Find exactly one view by name.  Throws an exception if none (or multiples) are found
    /// </summary>
    public View FindByName(string name)
    {
        var views = FindAllByName(name);
        if (views.Count == 0)
            throw new ArgumentException($"Can't find view named '{name}'");
        if (views.Count > 1)
            throw new ArgumentException($"Found multiple views names '{name}'");
        return views[0];
    }

    /// <summary>
    /// TBD: This needs to be a lot better, to support components, etc.
    /// https://dev.to/marcel-goldammer/dynamic-ids-in-angular-components-1b6n
    /// </summary>
    public List<View> FindAllByName(string name)
    {
        var views = new List<View>();
        FindAllByName(name, views);
        return views;
    }

    void FindAllByName(string name, List<View> views)
    {
        if (GetProperty(Panel.Name) == name)
            views.Add(this);
        foreach (var view in Children)
            view.FindAllByName(name, views);
    }

    /// <summary>
    /// Adds a view as a child of this view.
    /// </summary>
    /// <param name="child">The view to add. It must not already have a parent.</param>
    public void AddChild(View child)
    {
        if (child.Parent != null)
            throw new ArgumentException("AddChild: Parent must be null");
        if (child.Controller.GetType() == typeof(AppWindow))
            throw new InvalidOperationException("AddChild: AppWindow cannot be added to the view tree");
        child.Parent = this;
        _children.Add(child);
        SetFlags(ViewFlags.Render | ViewFlags.Measure | ViewFlags.Moved);
        child.Flags = ViewFlags.None;
        child.SetFlags(ViewFlags.Render | ViewFlags.Measure | ViewFlags.MovedChild | ViewFlags.StyleChild);
        if (AppWindow != null)
            SendAttachMessages(child);
    }

    void SendAttachMessages(View view)
    {
        view.Controller.OnAttach();

        view.InvalidateGuiState();
        foreach (var child in view.Children)
            SendAttachMessages(child);
    }

    /// <summary>
    /// Remove this view from the parent (thereby removing it from the view tree).  
    /// </summary>
    public void RemoveFromParent()
    {
        Parent?.RemoveChild(this);
    }

    /// <summary>
    /// Remove a child view from this view (thereby removing it from the view tree).  
    /// </summary>
    public void RemoveChild(View view)
    {
        var index = _children.IndexOf(view);
        if (index >= 0)
            RemoveChild(index);
    }

    /// <summary>
    /// Remove a child view from this view (thereby removing it from the view tree).  
    /// </summary>
    public void RemoveChild(int index)
    {
        var child = _children[index];
        Debug.Assert(child.Parent == this);
        if (child.AppWindow is AppWindow appWindow)
        {
            // Cancel gestures and capture while the child is still attached, so the router can reach it
            appWindow.Renderer?.PointerRouter.CancelViewTree(child);
            if (child.IsEffectivelyVisible)
                ExpandRemovedChildDirtyRect(child);
            SendDetachMessages(child);
        }
        _children.RemoveAt(index);
        child.Parent = null;

        // Like AddChild: the remaining children must be measured and arranged again, even when
        // this was the last child.  Without this the desired size of this view stays stale.
        SetFlags(ViewFlags.Render | ViewFlags.Measure | ViewFlags.Moved);
    }

    static void ExpandRemovedChildDirtyRect(View view)
    {
        if (view.IsVisible)
        {
            Renderer.s_removedChildDirtyRectDevice 
                = Renderer.s_removedChildDirtyRectDevice.Union(view.toDevice(view.VisualBounds));
            foreach (var child in view.Children)
                ExpandRemovedChildDirtyRect(child);

        }
    }

    /// <summary>
    /// Remove all children views from this view (thereby removing them from the view tree).  
    /// </summary>
    public void ClearChildren()
    {
        while (_children.Count > 0)
            RemoveChild(_children.Count - 1);
    }

    void SendDetachMessages(View view)
    {
        foreach (var child in view.Children)
            SendDetachMessages(child);
        view.Controller.OnDetach();
    }


    /// <summary>
    /// Moves this view to the end of its parent's child list so it is drawn in front of siblings.
    /// </summary>
    public void BringToFront()
    {
        var parent = Parent;
        if (parent == null)
            throw new ArgumentException("BringToFront: Parent view cannot be null");
        var i = parent.Children.FindIndex(v => v == this);
        if (i < 0)
            throw new ArgumentException("BringToFront: Parent does not contain this view");
        parent._children.RemoveAt(i);
        parent._children.Add(this);
        SetFlags(ViewFlags.MovedChild);
    }


    /// <summary>
    /// Walks up the tree to find the main AppWindow.  Returns null if this view is not attached to the tree.
    /// </summary>
    public AppWindow? AppWindow
    {
        get
        {
            var view = this;
            while (view != null)
            {
                if (view.Controller is AppWindow appWindow)
                    return appWindow;
                view = view.Parent;
            }
            return null;
        }
    }

    /// <summary>
    /// Sets or releases pointer capture for the specified contact.
    /// Calling this from a raw pointer handler takes precedence over pending gesture recognizers for that contact.
    /// </summary>
    public void SetCapture(PointerContactKey contactKey, bool capture)
    {
        if (AppWindow is not AppWindow appWindow)
        {
            if (!capture)
                return;
            throw new InvalidOperationException("View is not attached to main tree");
        }

        var pointerRouter = appWindow.Renderer?.PointerRouter;
        if (pointerRouter is null)
        {
            if (capture)
                throw new InvalidOperationException("Cannot capture a contact when pointer input is not active.");
            return;
        }

        pointerRouter.SetCapture(this, contactKey, capture);
    }

    /// <summary>
    /// Attaches a gesture recognizer to this view and returns it. The recognizer is considered for every contact
    /// whose hit path includes this view. Adding a recognizer that is already attached has no effect.
    /// </summary>
    public T AddGestureRecognizer<T>(T recognizer) where T : IGestureRecognizer
    {
        ArgumentNullException.ThrowIfNull(recognizer);
        if (!_gestureRecognizers.Contains(recognizer))
            _gestureRecognizers.Add(recognizer);
        return recognizer;
    }

    /// <summary>
    /// Detaches a gesture recognizer from this view and cancels any of its sessions that are still active.
    /// </summary>
    public void RemoveGestureRecognizer(IGestureRecognizer recognizer)
    {
        if (!_gestureRecognizers.Remove(recognizer))
            return;

        AppWindow?.Renderer?.PointerRouter?.CancelRecognizer(recognizer, this);
    }

    /// <summary>
    /// Releases all pointer contacts currently captured by this view.
    /// </summary>
    public void ClearCaptures()
    {
        if (AppWindow?.Renderer?.PointerRouter is { } pointerRouter)
            pointerRouter.ClearCaptures(this);
    }

}
