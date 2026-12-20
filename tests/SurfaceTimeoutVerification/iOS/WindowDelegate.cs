#if WINDOW_HOST
using Ravia.Host;
using Ravia.Host.iOS;

namespace Ravia.Verification.Timeout;

/// <summary>Starts the standard UIKit window host.</summary>
[Register("TimeoutWindowDelegate")]
public sealed class WindowDelegate : IosRaviaAppDelegate
{
    /// <inheritdoc />
    protected override IRaviaScene CreateScene() => new ComponentScene<RecoveryRoot>(new RecoveryRoot());
}
#endif
