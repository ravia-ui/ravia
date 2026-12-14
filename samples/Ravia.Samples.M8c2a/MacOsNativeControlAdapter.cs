using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Ravia.Host.MacOS;

namespace Ravia.Samples.M8c2a;

/// <summary>
/// Value-equatable props passed to <see cref="MacOsNativeControlAdapter"/> and diffed at 0 B steady-state GC.
/// </summary>
public readonly record struct NativeControlProps(string Title, double SliderValue, bool Enabled);

/// <summary>
/// Live interactive macOS AppKit <c>NSView</c> adapter (<c>NSTextField</c> + <c>NSSlider</c> + <c>NSButton</c>)
/// hosted over <see cref="Ravia.Bridge.NativeHostLayer.InteractiveOverlay"/> inside M8c2a Tab 6 (<c>NativeViewLab</c>).
/// </summary>
public sealed unsafe partial class MacOsNativeControlAdapter : MacOsNativeViewAdapter<NativeControlProps>
{
    private const string LibObjc = "/usr/lib/libobjc.A.dylib";
    private const string TargetClassName = "RaviaM8c2aNativeControlTarget";

    private static readonly Lock s_registryLock = new();
    private static readonly Dictionary<nint, MacOsNativeControlAdapter> s_targets = new();
    private static nint s_targetClass;

    private nint _targetInstance;
    private nint _headerLabel;
    private nint _textField;
    private nint _slider;
    private nint _button;
    private int _nativeClicks;
    private double _liveSliderValue = 42.0;
    private int _propsUpdateCount;
    private bool _applyingProps;

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CGPoint(double x, double y)
    {
        public readonly double X = x;
        public readonly double Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CGSize(double width, double height)
    {
        public readonly double Width = width;
        public readonly double Height = height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CGRect(double x, double y, double width, double height)
    {
        public readonly CGPoint Origin = new(x, y);
        public readonly CGSize Size = new(width, height);
    }

    /// <summary>Registry view key for M8c2a's macOS native control showcase.</summary>
    public const string ViewKey = "m8c2a.native-control";

    /// <summary>Number of clicks delivered by the native AppKit <c>NSButton</c>.</summary>
    public int NativeClickCount => _nativeClicks;

    /// <summary>Latest slider value reported by the native AppKit <c>NSSlider</c>.</summary>
    public double LiveSliderValue => _liveSliderValue;

    /// <summary>Number of non-redundant <see cref="OnPropsUpdated"/> deliveries.</summary>
    public int PropsUpdateCount => _propsUpdateCount;

    /// <inheritdoc />
    protected override nint CreateNsView()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return 0;
        }

        _ = NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _);
        nint pool = AutoreleasePoolPush();
        try
        {
            nint selAlloc = RegisterSelector("alloc");
            nint selInitWithFrame = RegisterSelector("initWithFrame:");
            nint selAddSubview = RegisterSelector("addSubview:");
            nint selSetWantsLayer = RegisterSelector("setWantsLayer:");

            nint container = MsgSend_IntPtr_CGRect(
                MsgSend_IntPtr(GetClass("NSView"), selAlloc),
                selInitWithFrame,
                new CGRect(0, 0, 560, 260));
            MsgSend_Void_Bool(container, selSetWantsLayer, true);

            nint targetClass = EnsureTargetClassRegistered();
            _targetInstance = MsgSend_IntPtr(MsgSend_IntPtr(targetClass, selAlloc), RegisterSelector("init"));
            lock (s_registryLock)
            {
                s_targets[_targetInstance] = this;
            }

            // Header label (non-editable NSTextField)
            _headerLabel = MsgSend_IntPtr_CGRect(
                MsgSend_IntPtr(GetClass("NSTextField"), selAlloc),
                selInitWithFrame,
                new CGRect(16, 212, 520, 26));
            MsgSend_Void_Bool(_headerLabel, RegisterSelector("setEditable:"), false);
            MsgSend_Void_Bool(_headerLabel, RegisterSelector("setBezeled:"), false);
            MsgSend_Void_Bool(_headerLabel, RegisterSelector("setDrawsBackground:"), false);
            nint lightTextColor = MsgSend_IntPtr_4Double(
                GetClass("NSColor"),
                RegisterSelector("colorWithSRGBRed:green:blue:alpha:"),
                0.90,
                0.93,
                0.97,
                1.0);
            if (lightTextColor != 0)
            {
                MsgSend_Void_IntPtr(_headerLabel, RegisterSelector("setTextColor:"), lightTextColor);
            }

            MsgSend_Void_IntPtr(_headerLabel, RegisterSelector("setStringValue:"), CreateNSString("AppKit NSView Overlay (NSTextField + NSSlider + NSButton)"));
            MsgSend_Void_IntPtr(container, selAddSubview, _headerLabel);

            // Editable NSTextField (verifies D9 Field Editor firstResponder preservation)
            _textField = MsgSend_IntPtr_CGRect(
                MsgSend_IntPtr(GetClass("NSTextField"), selAlloc),
                selInitWithFrame,
                new CGRect(16, 160, 520, 28));
            MsgSend_Void_IntPtr(_textField, RegisterSelector("setPlaceholderString:"), CreateNSString("Type directly in AppKit NSTextField (Field Editor focus check)"));
            MsgSend_Void_IntPtr(container, selAddSubview, _textField);

            // Interactive NSSlider
            _slider = MsgSend_IntPtr_CGRect(
                MsgSend_IntPtr(GetClass("NSSlider"), selAlloc),
                selInitWithFrame,
                new CGRect(16, 108, 520, 24));
            MsgSend_Void_Double(_slider, RegisterSelector("setMinValue:"), 0.0);
            MsgSend_Void_Double(_slider, RegisterSelector("setMaxValue:"), 100.0);
            MsgSend_Void_Double(_slider, RegisterSelector("setDoubleValue:"), _liveSliderValue);
            MsgSend_Void_IntPtr(_slider, RegisterSelector("setTarget:"), _targetInstance);
            MsgSend_Void_IntPtr(_slider, RegisterSelector("setAction:"), RegisterSelector("onSliderChanged:"));
            MsgSend_Void_IntPtr(container, selAddSubview, _slider);

            // Interactive NSButton
            _button = MsgSend_IntPtr_CGRect(
                MsgSend_IntPtr(GetClass("NSButton"), selAlloc),
                selInitWithFrame,
                new CGRect(16, 48, 260, 36));
            MsgSend_Void_Nint(_button, RegisterSelector("setBezelStyle:"), 1); // NSBezelStyleRounded
            MsgSend_Void_IntPtr(_button, RegisterSelector("setTitle:"), CreateNSString("Native AppKit Button"));
            MsgSend_Void_IntPtr(_button, RegisterSelector("setTarget:"), _targetInstance);
            MsgSend_Void_IntPtr(_button, RegisterSelector("setAction:"), RegisterSelector("onButtonClicked:"));
            MsgSend_Void_IntPtr(container, selAddSubview, _button);

            return container;
        }
        finally
        {
            AutoreleasePoolPop(pool);
        }
    }

    /// <inheritdoc />
    protected override void OnPropsUpdated(in NativeControlProps previous, in NativeControlProps next, bool isInitial)
    {
        _propsUpdateCount++;
        if (!OperatingSystem.IsMacOS() || NsViewHandle == 0)
        {
            return;
        }

        _applyingProps = true;
        nint pool = AutoreleasePoolPush();
        try
        {
            if (_button != 0 && (isInitial || !string.Equals(previous.Title, next.Title, StringComparison.Ordinal)))
            {
                MsgSend_Void_IntPtr(_button, RegisterSelector("setTitle:"), CreateNSString(next.Title));
            }

            if (_button != 0 && (isInitial || previous.Enabled != next.Enabled))
            {
                MsgSend_Void_Bool(_button, RegisterSelector("setEnabled:"), next.Enabled);
            }

            if (_slider != 0 && (isInitial || previous.Enabled != next.Enabled))
            {
                MsgSend_Void_Bool(_slider, RegisterSelector("setEnabled:"), next.Enabled);
            }

            if (_slider != 0 && (isInitial || Math.Abs(previous.SliderValue - next.SliderValue) > 1e-4))
            {
                _liveSliderValue = next.SliderValue;
                MsgSend_Void_Double(_slider, RegisterSelector("setDoubleValue:"), next.SliderValue);
            }

            if (_textField != 0 && (isInitial || previous.Enabled != next.Enabled))
            {
                MsgSend_Void_Bool(_textField, RegisterSelector("setEnabled:"), next.Enabled);
            }
        }
        finally
        {
            AutoreleasePoolPop(pool);
            _applyingProps = false;
        }
    }

    /// <inheritdoc />
    protected override void DisposeNativeView()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        if (_button != 0)
        {
            MsgSend_Void_IntPtr(_button, RegisterSelector("setTarget:"), 0);
            ReleaseObjC(_button);
            _button = 0;
        }

        if (_slider != 0)
        {
            MsgSend_Void_IntPtr(_slider, RegisterSelector("setTarget:"), 0);
            ReleaseObjC(_slider);
            _slider = 0;
        }

        if (_textField != 0)
        {
            ReleaseObjC(_textField);
            _textField = 0;
        }

        if (_headerLabel != 0)
        {
            ReleaseObjC(_headerLabel);
            _headerLabel = 0;
        }

        nint target = _targetInstance;
        _targetInstance = 0;
        if (target != 0)
        {
            lock (s_registryLock)
            {
                _ = s_targets.Remove(target);
            }

            ReleaseObjC(target);
        }
    }

    private static nint EnsureTargetClassRegistered()
    {
        lock (s_registryLock)
        {
            if (s_targetClass != 0)
            {
                return s_targetClass;
            }

            nint existing = GetClass(TargetClassName);
            if (existing != 0)
            {
                s_targetClass = existing;
                return existing;
            }

            nint superClass = GetClass("NSObject");
            nint cls = AllocateClassPair(superClass, TargetClassName, 0);
            if (cls != 0)
            {
                delegate* unmanaged[Cdecl]<nint, nint, nint, void> buttonImp = &OnButtonClickedThunk;
                delegate* unmanaged[Cdecl]<nint, nint, nint, void> sliderImp = &OnSliderChangedThunk;
                _ = AddMethod(cls, RegisterSelector("onButtonClicked:"), (nint)buttonImp, "v@:@");
                _ = AddMethod(cls, RegisterSelector("onSliderChanged:"), (nint)sliderImp, "v@:@");
                RegisterClassPair(cls);
                s_targetClass = cls;
            }

            return s_targetClass;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnButtonClickedThunk(nint self, nint selector, nint sender)
    {
        _ = selector;
        _ = sender;
        try
        {
            MacOsNativeControlAdapter? adapter;
            lock (s_registryLock)
            {
                _ = s_targets.TryGetValue(self, out adapter);
            }

            adapter?.HandleNativeButtonClick();
        }
        catch
        {
            // Never allow managed exceptions to unwind across Objective-C boundaries.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSliderChangedThunk(nint self, nint selector, nint sender)
    {
        _ = selector;
        try
        {
            MacOsNativeControlAdapter? adapter;
            lock (s_registryLock)
            {
                _ = s_targets.TryGetValue(self, out adapter);
            }

            if (adapter is not null && sender != 0)
            {
                double value = MsgSend_Double(sender, RegisterSelector("doubleValue"));
                adapter.HandleNativeSliderChanged(value);
            }
        }
        catch
        {
            // Never allow managed exceptions to unwind across Objective-C boundaries.
        }
    }

    private void HandleNativeButtonClick()
    {
        _nativeClicks++;
        UpdateHeaderStatus();
        NotifyStateChanged();
    }

    private void HandleNativeSliderChanged(double value)
    {
        if (_applyingProps)
        {
            return;
        }

        _liveSliderValue = value;
        UpdateHeaderStatus();
        NotifyStateChanged();
    }

    private void UpdateHeaderStatus()
    {
        if (!OperatingSystem.IsMacOS() || _headerLabel == 0)
        {
            return;
        }

        nint pool = AutoreleasePoolPush();
        try
        {
            MsgSend_Void_IntPtr(
                _headerLabel,
                RegisterSelector("setStringValue:"),
                CreateNSString($"AppKit NSView Overlay · clicks={_nativeClicks} · slider={_liveSliderValue:F0}"));
        }
        finally
        {
            AutoreleasePoolPop(pool);
        }
    }

    private static nint CreateNSString(string text)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes((text ?? string.Empty) + "\0");
        fixed (byte* ptr = utf8)
        {
            return MsgSend_IntPtr_Utf8(GetClass("NSString"), RegisterSelector("stringWithUTF8String:"), ptr);
        }
    }

    [LibraryImport(LibObjc, EntryPoint = "objc_autoreleasePoolPush")]
    private static partial nint AutoreleasePoolPush();

    [LibraryImport(LibObjc, EntryPoint = "objc_autoreleasePoolPop")]
    private static partial void AutoreleasePoolPop(nint pool);

    [LibraryImport(LibObjc, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetClass(string name);

    [LibraryImport(LibObjc, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint RegisterSelector(string name);

    [LibraryImport(LibObjc, EntryPoint = "objc_allocateClassPair", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint AllocateClassPair(nint superclass, string name, nuint extraBytes);

    [LibraryImport(LibObjc, EntryPoint = "objc_registerClassPair")]
    private static partial void RegisterClassPair(nint cls);

    [LibraryImport(LibObjc, EntryPoint = "class_addMethod", StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool AddMethod(nint cls, nint selector, nint imp, string types);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial nint MsgSend_IntPtr(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial nint MsgSend_IntPtr_CGRect(nint receiver, nint selector, CGRect rect);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial nint MsgSend_IntPtr_Utf8(nint receiver, nint selector, byte* utf8NullTerminated);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial void MsgSend_Void_IntPtr(nint receiver, nint selector, nint arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial void MsgSend_Void_Bool(nint receiver, nint selector, [MarshalAs(UnmanagedType.U1)] bool arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial void MsgSend_Void_Double(nint receiver, nint selector, double arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial void MsgSend_Void_Nint(nint receiver, nint selector, nint arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial double MsgSend_Double(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial nint MsgSend_IntPtr_4Double(nint receiver, nint selector, double a0, double a1, double a2, double a3);
}
