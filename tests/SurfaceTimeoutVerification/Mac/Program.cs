#if WINDOW_HOST
using Ravia.Host;
#endif
using Ravia.Verification.Timeout;

if (!OperatingSystem.IsMacOS()) return 1;
_ = System.Runtime.InteropServices.NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
#if EMBEDDED
return EmbeddedWindow.Run(args.Contains("--two-panels", StringComparer.Ordinal));
#else
return RaviaApp.Run(new WindowOptions("Timeout verification", 640, 620),
    new ComponentScene<RecoveryRoot>(new RecoveryRoot()));
#endif
