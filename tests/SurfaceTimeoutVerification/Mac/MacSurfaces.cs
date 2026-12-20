using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Verification.Timeout;

internal sealed unsafe partial class ProbeSurface
{
    private const string Objc = "/usr/lib/libobjc.A.dylib";
    private static readonly ProbeSurface?[] Buttons = new ProbeSurface[8];
    private static nint s_buttonClass;
    private nint _handle;

    public nint NativeLayerHandle => Layer == NativeHostLayer.Underlay ? _handle : 0;
    public nint NativeViewHandle => Layer == NativeHostLayer.InteractiveOverlay ? _handle : 0;

    private void CreateMarker()
    {
        if (Layer == NativeHostLayer.Underlay)
        {
            _handle = Send(Class("CALayer"), Sel("new"));
            nint color = Send(Class("NSColor"), Sel("systemOrangeColor"));
            Set(_handle, Sel("setBackgroundColor:"), Send(color, Sel("CGColor")));
        }
        else
        {
            if (s_buttonClass == 0)
            {
                s_buttonClass = Allocate(Class("NSButton"), "RaviaTimeoutMarker", 0);
                if (s_buttonClass == 0 || !AddMethod(s_buttonClass, Sel("recordHit:"), &Record, "v@:@"))
                    throw new InvalidOperationException("Could not register marker button.");
                Register(s_buttonClass);
            }
            int index = Array.IndexOf(Buttons, null);
            if (index < 0) throw new InvalidOperationException("Too many live overlays.");
            _handle = Send(s_buttonClass, Sel("new"));
            Set(_handle, Sel("setTarget:"), _handle);
            Set(_handle, Sel("setAction:"), Sel("recordHit:"));
            Buttons[index] = this;
        }
        if (_handle == 0) throw new InvalidOperationException("Missing native marker.");
    }

    [UnmanagedCallersOnly]
    private static void Record(nint self, nint selector, nint sender)
    {
        foreach (var button in Buttons)
            if (button?._handle == self) button.Hit();
    }

    private void ReleaseMarker()
    {
        int index = Array.IndexOf(Buttons, this);
        if (index >= 0) Buttons[index] = null;
        Release(_handle, Sel("release"));
        _handle = 0;
    }

    [LibraryImport(Objc, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Class(string name);
    [LibraryImport(Objc, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Sel(string name);
    [LibraryImport(Objc, EntryPoint = "objc_allocateClassPair", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Allocate(nint parent, string name, nuint bytes);
    [LibraryImport(Objc, EntryPoint = "class_addMethod", StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool AddMethod(nint cls, nint selector, delegate* unmanaged<nint, nint, nint, void> imp, string types);
    [LibraryImport(Objc, EntryPoint = "objc_registerClassPair")]
    private static partial void Register(nint cls);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint obj, nint selector);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")]
    private static partial void Set(nint obj, nint selector, nint value);
    [LibraryImport(Objc, EntryPoint = "objc_msgSend")]
    private static partial void Release(nint obj, nint selector);
}
