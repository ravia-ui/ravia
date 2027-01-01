using System.Runtime.Loader;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>M5a1TypographyRichTextSelectionTests</c> cases, used by more than one suite.</summary>
internal static partial class M5a1TypographyRichTextSelectionTestsSupport
{
    internal sealed class CollectibleDummyAlc() : AssemblyLoadContext("M5a1CollectibleTestAlc", isCollectible: true);
}
