using System.Runtime.InteropServices;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using ZurfurGui.Base;
using ZurfurGui.Input;
using ZurfurGui.Platform;
using Size = ZurfurGui.Base.Size;
using Point = ZurfurGui.Base.Point;

namespace ZurfurGui.Windows.Interop;

/// <summary>
/// Connects the Skia WinForms control's backing surface and native input to ZurfurGui.
/// </summary>
internal sealed class SkiaCanvas : OsCanvas, IDisposable
{
    readonly SKGLControl _control;
    readonly SkiaContext _context;
    readonly PointerWindow _pointerWindow;
    SKCanvas? _backingCanvas;
    SKSurface? _backingSurface;
    Size _deviceSize;
    Action<OsPointerEvent>? _pointerInput;
    Action<OsWheelEvent>? _wheelInput;
    bool _nativeContactActive;
    bool _disposed;

    public SkiaCanvas(SKGLControl control)
    {
        _control = control;
        _context = new SkiaContext(() => _backingCanvas
            ?? throw new InvalidOperationException("The Skia backing buffer is not initialized."));
        _pointerWindow = new PointerWindow(control, OnNativePointerMessage,
            (delta, point) => SendWheelEvent(point, delta, 0));
        control.MouseMove += Control_MouseMove;
        control.MouseDown += Control_MouseDown;
        control.MouseUp += Control_MouseUp;
        control.MouseLeave += Control_MouseLeave;
        control.MouseWheel += Control_MouseWheel;
        control.Disposed += Control_Disposed;
    }

    internal Size StyleSize => new(_control.ClientSize.Width, _control.ClientSize.Height);
    internal double DevicePixelRatio => _control.DeviceDpi / 96.0;
    public OsContext Context => _context;
    public Size? DevicePixelSize => _deviceSize;

    public Size DeviceSize
    {
        get => _deviceSize;
        set => throw new NotSupportedException("The WinForms control determines its device size.");
    }

    Size OsCanvas.StyleSize
    {
        get => StyleSize;
        set => throw new NotSupportedException("The WinForms control determines its client size.");
    }

    public bool HasFocus => _control.Focused;

    public Action<OsPointerEvent>? PointerInput
    {
        get => _pointerInput;
        set => _pointerInput = value;
    }

    public Action<OsWheelEvent>? WheelInput
    {
        get => _wheelInput;
        set => _wheelInput = value;
    }

    
    internal void BeginFrame(GRRecordingContext grContext, int width, int height)
        => EnsureBackingBuffer(grContext, width, height);

    static readonly SKPaint _blitPaint = new() { BlendMode = SKBlendMode.Src };

    internal void Present(SKCanvas targetCanvas)
    {
        if (_backingSurface is not null)
            targetCanvas.DrawSurface(_backingSurface, 0, 0, _blitPaint);
    }

    void EnsureBackingBuffer(GRRecordingContext grContext, int width, int height)
    {
        if (width <= 0 || height <= 0)
            return;
        if (_backingSurface != null && _deviceSize.Width == width && _deviceSize.Height == height)
            return;

        _backingSurface?.Dispose();

        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);

        // budgeted: false ensures Skia doesn't evict the persistent dirty-rect buffer from its resource cache
        _backingSurface = SKSurface.Create(grContext, budgeted: false, info);
        _backingCanvas = _backingSurface.Canvas;
        _backingCanvas.Clear(SKColors.Black);
        _deviceSize = new Size(width, height);
    }

    void Control_MouseMove(object? sender, MouseEventArgs e)
    {
        if (!_nativeContactActive)
            _pointerInput?.Invoke(CreatePointerEvent("pointermove", e));
    }

    void Control_MouseDown(object? sender, MouseEventArgs e)
    {
        if (!_nativeContactActive)
            _pointerInput?.Invoke(CreatePointerEvent("pointerdown", e));
    }

    void Control_MouseUp(object? sender, MouseEventArgs e)
    {
        if (!_nativeContactActive)
            _pointerInput?.Invoke(CreatePointerEvent("pointerup", e, true));
    }

    void Control_MouseLeave(object? sender, EventArgs e) =>
        _pointerInput?.Invoke(new OsPointerEvent("pointerleave", new(-1, -1))
        {
            Buttons = MapButtons(System.Windows.Forms.Control.MouseButtons),
            Modifiers = MapModifiers(System.Windows.Forms.Control.ModifierKeys),
            Device = PointerDeviceKind.Mouse
        });

    void Control_MouseWheel(object? sender, MouseEventArgs e) =>
        SendWheelEvent(e.Location, 0, -e.Delta);

    void SendWheelEvent(System.Drawing.Point clientPoint, double deltaX, double deltaY)
    {
        var modifiers = MapModifiers(System.Windows.Forms.Control.ModifierKeys);
        if ((modifiers & PointerModifiers.Control) != 0)
            return;

        const double wheelDelta = 120;
        var scale = WheelEvent.UnitsPerNotch / wheelDelta;
        _wheelInput?.Invoke(new OsWheelEvent(new(clientPoint.X, clientPoint.Y),
            deltaX * scale, deltaY * scale)
        {
            Buttons = MapButtons(System.Windows.Forms.Control.MouseButtons),
            Modifiers = modifiers,
            Device = PointerDeviceKind.Mouse
        });
    }

    void OnNativePointerMessage(OsPointerEvent pointerEvent, bool isTerminal)
    {
        _nativeContactActive = !isTerminal;
        _pointerInput?.Invoke(pointerEvent);
        if (isTerminal)
            _nativeContactActive = false;
    }

    static OsPointerEvent CreatePointerEvent(string type, MouseEventArgs e, bool isUp = false)
    {
        var changedButton = MapButton(e.Button);
        var buttons = MapButtons(System.Windows.Forms.Control.MouseButtons);
        if (isUp)
            buttons &= ~changedButton;
        else
            buttons |= changedButton;

        return new OsPointerEvent(type, new(e.X, e.Y))
        {
            Buttons = buttons,
            ChangedButton = changedButton,
            Modifiers = MapModifiers(System.Windows.Forms.Control.ModifierKeys),
            Device = PointerDeviceKind.Mouse
        };
    }

    static PointerButtons MapButtons(MouseButtons value)
    {
        var buttons = PointerButtons.None;
        if ((value & MouseButtons.Left) != 0) buttons |= PointerButtons.Left;
        if ((value & MouseButtons.Right) != 0) buttons |= PointerButtons.Right;
        if ((value & MouseButtons.Middle) != 0) buttons |= PointerButtons.Middle;
        if ((value & MouseButtons.XButton1) != 0) buttons |= PointerButtons.Back;
        if ((value & MouseButtons.XButton2) != 0) buttons |= PointerButtons.Forward;
        return buttons;
    }

    static PointerButtons MapButton(MouseButtons value) => value switch
    {
        MouseButtons.Left => PointerButtons.Left,
        MouseButtons.Right => PointerButtons.Right,
        MouseButtons.Middle => PointerButtons.Middle,
        MouseButtons.XButton1 => PointerButtons.Back,
        MouseButtons.XButton2 => PointerButtons.Forward,
        _ => PointerButtons.None
    };

    static PointerModifiers MapModifiers(Keys value)
    {
        var modifiers = PointerModifiers.None;
        if ((value & Keys.Shift) != 0) modifiers |= PointerModifiers.Shift;
        if ((value & Keys.Control) != 0) modifiers |= PointerModifiers.Control;
        if ((value & Keys.Alt) != 0) modifiers |= PointerModifiers.Alt;
        if ((value & (Keys.LWin | Keys.RWin)) != 0) modifiers |= PointerModifiers.Meta;
        return modifiers;
    }

    void Control_Disposed(object? sender, EventArgs e) => Dispose();

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _control.MouseMove -= Control_MouseMove;
        _control.MouseDown -= Control_MouseDown;
        _control.MouseUp -= Control_MouseUp;
        _control.MouseLeave -= Control_MouseLeave;
        _control.MouseWheel -= Control_MouseWheel;
        _control.Disposed -= Control_Disposed;
        _pointerWindow.Dispose();
        _context.Dispose();
        _backingCanvas?.Dispose();
    }

    sealed class PointerWindow : NativeWindow, IDisposable
    {
        const int WmPointerUpdate = 0x0245;
        const int WmPointerDown = 0x0246;
        const int WmPointerUp = 0x0247;
        const int WmPointerCancel = 0x0248;
        const int WmMouseHorizontalWheel = 0x020E;

        readonly Control _control;
        readonly Action<OsPointerEvent, bool> _pointerInput;
        readonly Action<int, System.Drawing.Point> _horizontalWheel;

        public PointerWindow(Control control, Action<OsPointerEvent, bool> pointerInput,
            Action<int, System.Drawing.Point> horizontalWheel)
        {
            _control = control;
            _pointerInput = pointerInput;
            _horizontalWheel = horizontalWheel;
            AssignHandle(control.Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmMouseHorizontalWheel)
            {
                var delta = (short)((m.WParam.ToInt64() >> 16) & 0xffff);
                var screenX = (short)(m.LParam.ToInt64() & 0xffff);
                var screenY = (short)((m.LParam.ToInt64() >> 16) & 0xffff);
                _horizontalWheel(delta,
                    _control.PointToClient(new System.Drawing.Point(screenX, screenY)));
            }

            if (m.Msg is WmPointerDown or WmPointerUpdate or WmPointerUp or WmPointerCancel)
            {
                var pointerId = (uint)(m.WParam.ToInt64() & 0xffff);
                if (TryCreatePointerEvent(m.Msg, pointerId, out var pointerEvent,
                    out var isTerminal))
                    _pointerInput(pointerEvent, isTerminal);
            }

            base.WndProc(ref m);
        }

        bool TryCreatePointerEvent(int message, uint pointerId,
            out OsPointerEvent pointerEvent, out bool isTerminal)
        {
            pointerEvent = null!;
            isTerminal = message is WmPointerUp or WmPointerCancel;
            if (!GetPointerType(pointerId, out var pointerType)
                || !GetPointerInfo(pointerId, out var info))
                return false;

            var device = pointerType switch
            {
                2 => PointerDeviceKind.Touch,
                3 => PointerDeviceKind.Pen,
                _ => PointerDeviceKind.Unknown
            };
            if (device == PointerDeviceKind.Unknown)
                return false;

            var clientPoint = _control.PointToClient(
                new System.Drawing.Point(info.Location.X, info.Location.Y));
            var kind = message switch
            {
                WmPointerDown => "pointerdown",
                WmPointerUp => "pointerup",
                WmPointerCancel => "pointercancel",
                _ => "pointermove"
            };

            pointerEvent = new OsPointerEvent(kind, new Point(clientPoint.X, clientPoint.Y))
            {
                Device = device,
                Timestamp = info.Time,
                ContactId = (int)pointerId,
                Buttons = MapPointerButtons(info.Flags, device),
                ChangedButton = GetChangedButton(message, device),
                Modifiers = MapModifiers(System.Windows.Forms.Control.ModifierKeys)
            };
            return true;
        }

        static PointerButtons MapPointerButtons(uint flags, PointerDeviceKind device)
        {
            if (device == PointerDeviceKind.Touch)
                return (flags & 0x4) != 0 ? PointerButtons.Left : PointerButtons.None;

            var buttons = PointerButtons.None;
            if ((flags & 0x10) != 0) buttons |= PointerButtons.Left;
            if ((flags & 0x20) != 0) buttons |= PointerButtons.Right;
            if ((flags & 0x40) != 0) buttons |= PointerButtons.Middle;
            if ((flags & 0x80) != 0) buttons |= PointerButtons.Back;
            if ((flags & 0x100) != 0) buttons |= PointerButtons.Forward;
            return buttons;
        }

        static PointerButtons GetChangedButton(int message, PointerDeviceKind device) =>
            device == PointerDeviceKind.Touch && message is WmPointerDown or WmPointerUp
                ? PointerButtons.Left
                : PointerButtons.None;

        [DllImport("user32.dll")]
        static extern bool GetPointerType(uint pointerId, out uint pointerType);

        [DllImport("user32.dll")]
        static extern bool GetPointerInfo(uint pointerId, out PointerInfo pointerInfo);

        [StructLayout(LayoutKind.Sequential)]
        struct PointerInfo
        {
            public uint Type;
            public uint Id;
            public uint FrameId;
            public uint Flags;
            public IntPtr SourceDevice;
            public IntPtr Target;
            public NativePoint Location;
            public NativePoint HimetricLocation;
            public NativePoint RawLocation;
            public NativePoint RawHimetricLocation;
            public uint Time;
            public uint HistoryCount;
            public uint InputData;
            public uint KeyStates;
            public ulong PerformanceCount;
            public uint ButtonChangeType;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativePoint
        {
            public int X;
            public int Y;
        }

        public void Dispose() => ReleaseHandle();
    }
}
