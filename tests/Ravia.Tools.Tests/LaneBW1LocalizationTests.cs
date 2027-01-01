using System.Xml.Linq;
using Xunit;
using static Ravia.Tests.LaneBW1LocalizationTestsSupport;

namespace Ravia.Tools.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneBW1LocalizationTests
{
    [Fact]
    public void MustFail8_RaviaAppTargets_DefaultIcuFalse_AndLinkedModeLockstepSync()
    {
        // 1. Verify Ravia.App.targets defaults desktop InvariantGlobalization to false (still overridable via == '').
        string targetsPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Ravia.App", "buildTransitive", "Ravia.App.targets"));
        XDocument doc = XDocument.Load(targetsPath);
        XElement? invProp = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "InvariantGlobalization");
        Assert.NotNull(invProp);
        Assert.Equal("false", invProp!.Value.Trim(), ignoreCase: true);
        Assert.Contains("'$(InvariantGlobalization)' == ''", invProp.Attribute("Condition")?.Value ?? string.Empty, StringComparison.Ordinal);

        // 2. Verify linked mode synchronizes SetCulture, CultureEpoch, and fallback keys in lockstep without split-brain.
        var shared = new RaviaLocalization("en")
            .AddCulture("en", new() { ["legacy.key"] = "Legacy EN" })
            .AddCulture("pl", new() { ["legacy.key"] = "Legacy PL" });
        var linked = new TestCompiledCatalog(shared);

        Assert.Equal("Title", linked.PageTitle.ToString());
        Assert.Equal("Legacy EN", linked["legacy.key"]);

        uint epochBefore = linked.CultureEpoch;
        Assert.True(linked.SetCulture("pl"));
        Assert.Equal("pl", shared.CurrentCulture);
        Assert.Equal(shared.CultureEpoch, linked.CultureEpoch);
        Assert.True(linked.CultureEpoch > epochBefore);
        Assert.Equal("Tytuł", linked.PageTitle.ToString());
        Assert.Equal("Legacy PL", linked["legacy.key"]);

        // 3. Verify linked.ObserverCount mirrors shared.ObserverCount on subscribe/unsubscribe.
        var obs = new TestObserver();
        Assert.Equal(0, shared.ObserverCount);
        Assert.Equal(shared.ObserverCount, linked.ObserverCount);
        linked.Subscribe(obs);
        Assert.Equal(1, shared.ObserverCount);
        Assert.Equal(shared.ObserverCount, linked.ObserverCount);
        linked.Unsubscribe(obs);
        Assert.Equal(0, shared.ObserverCount);
        Assert.Equal(shared.ObserverCount, linked.ObserverCount);
    }

    private sealed class TestObserver : IRaviaObserver
    {
        public void OnObservableChanged()
        {
        }
    }
}
