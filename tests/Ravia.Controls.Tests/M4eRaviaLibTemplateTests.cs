using System.Reflection;
using Xunit;

namespace Ravia.Controls.Tests;

public sealed class M4eRaviaLibTemplateTests
{
    [Fact]
    public void RaviaControls_DogfoodsRaviaAssetPackageAttribute_AndExposesEmbeddedMarkIcon()
    {
        Assembly controlsAsm = typeof(AdaptiveScaffold).Assembly;
        RaviaAssetPackageAttribute? pkgAttr = controlsAsm.GetCustomAttributes<RaviaAssetPackageAttribute>()
            .FirstOrDefault(static a => string.Equals(a.PackageId, "Ravia.Controls", StringComparison.Ordinal));

        Assert.NotNull(pkgAttr);
        Assert.NotNull(pkgAttr!.AnchorType);
        Assert.Equal(controlsAsm, pkgAttr.AnchorType.Assembly);
        Assert.Contains("assets/icons/ravia-mark.svg", pkgAttr.Assets);

        RaviaIconAsset icon = RaviaIconAsset.FromEmbedded(pkgAttr.AnchorType.Assembly, "assets/icons/ravia-mark.svg");
        Assert.True(icon.IsValid);
        Assert.False(icon.PathUtf8.IsEmpty);
    }
}
