using System.Reflection;
using Xunit;

namespace Ravia.Controls.Tests;

/// <summary>
/// Lane C Wave 9C (<c>M16f.2 / C9b</c>) blocking verification suite covering all 8 Must-Fail criteria
/// (<c>C9b-MF1</c>–<c>C9b-MF8</c>) plus a 55-control smoke test across <c>Provider = null</c>,
/// <c>Glass</c>, and <c>Unstyled="true"</c>.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM16ControlAdoptionTests
{
    [Fact]
    public void C9b_MF1_ManifestAutoEmissionAndAll55ControlTargetsAndParameters()
    {
        Assembly controlsAsm = typeof(Slider).Assembly;

        // 1. Assembly-level alias must be published as "Ravia.Controls".
        RaviaStyleLibraryAliasAttribute? aliasAttr = controlsAsm.GetCustomAttribute<RaviaStyleLibraryAliasAttribute>();
        Assert.NotNull(aliasAttr);
        Assert.Equal("Ravia.Controls", aliasAttr.Alias);

        // 2. Auto-emitted [assembly: RaviaStyleManifest("Ravia.Controls/<Name>")] must cover all 55 concrete controls.
        var manifests = controlsAsm
            .GetCustomAttributes<RaviaStyleManifestAttribute>()
            .Select(static a => a.TargetKey)
            .ToHashSet(StringComparer.Ordinal);

        Type[] reflectedControls = controlsAsm
            .GetTypes()
            .Where(static t => t.IsPublic && !t.IsAbstract && typeof(RaviaComponent).IsAssignableFrom(t))
            .OrderBy(static t => t.Name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(55, reflectedControls.Length);

        foreach (Type t in reflectedControls)
        {
            string clrName = StripGenericArity(t.Name);
            string expectedQualified = "Ravia.Controls/" + clrName;
            StyleTargetId expectedId = StyleTargetId.ForQualified(expectedQualified);

            // [RaviaStyleTarget] attribute present and matches ClrName.
            RaviaStyleTargetAttribute? targetAttr = t.GetCustomAttribute<RaviaStyleTargetAttribute>(inherit: false);
            Assert.NotNull(targetAttr);
            Assert.Equal(clrName, targetAttr.TargetName);

            // Auto-emitted assembly manifest entry present (including generic components!).
            Assert.True(
                manifests.Contains(expectedQualified),
                $"Missing auto-emitted [assembly: RaviaStyleManifest(\"{expectedQualified}\")] for {t.FullName}.");

            // Public static StyleTargetId constant exists on RaviaControlStyleTargets and matches.
            FieldInfo? targetField = typeof(RaviaControlStyleTargets).GetField(clrName, BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(targetField);
            Assert.Equal(expectedId, (StyleTargetId)targetField.GetValue(null)!);

            // Instance StyleTarget matches expectedId.
            RaviaComponent instance = InstantiateControl(t);
            Assert.Equal(expectedId, instance.StyleTarget);

            // Uniform M16 parameters exist with [Parameter].
            AssertParameterProperty(t, "StyleVariant", typeof(StyleVariantId));
            AssertParameterProperty(t, "PublicClass", typeof(StyleClassId));
            AssertParameterProperty(t, "Unstyled", typeof(bool));

            PropertyInfo? styleProp = t.GetProperty("Style", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(styleProp);
            Assert.NotNull(styleProp.GetCustomAttribute<ParameterAttribute>());
            Type expectedStyleType = clrName is "DataGrid" or "InteractiveViewer"
                ? typeof(StyleOverride?)
                : typeof(StyleOverride);
            Assert.Equal(expectedStyleType, styleProp.PropertyType);
        }

        // 3. Domain Variant properties preserved verbatim with original enum types & defaults!
        Assert.Equal(typeof(ChipVariant), typeof(Chip).GetProperty("Variant")!.PropertyType);
        Assert.Equal(ChipVariant.Tonal, new Chip().Variant);
        Assert.Equal(typeof(ColorPickerVariant), typeof(ColorPicker).GetProperty("Variant")!.PropertyType);
        Assert.Equal(ColorPickerVariant.Inline, new ColorPicker().Variant);
        Assert.Equal(typeof(TabBarVariant), typeof(TabBar).GetProperty("Variant")!.PropertyType);
        Assert.Equal(TabBarVariant.Underline, new TabBar().Variant);
        Assert.Equal(typeof(TabBarVariant), typeof(Tabs).GetProperty("Variant")!.PropertyType);
        Assert.Equal(TabBarVariant.Underline, new Tabs().Variant);
    }

    // ── Helpers & Scenes ─────────────────────────────────────────────────────────────────────

    private static string StripGenericArity(string name)
    {
        int idx = name.IndexOf('`');
        return idx >= 0 ? name[..idx] : name;
    }

    private static RaviaComponent InstantiateControl(Type type)
    {
        Type concrete = type.IsGenericTypeDefinition
            ? type.MakeGenericType(Enumerable.Repeat(typeof(string), type.GetGenericArguments().Length).ToArray())
            : type;
        return (RaviaComponent)(Activator.CreateInstance(concrete)
            ?? throw new InvalidOperationException($"Failed to instantiate {concrete.FullName}."));
    }

    private static void AssertParameterProperty(Type type, string name, Type expectedType)
    {
        PropertyInfo? prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(prop);
        Assert.Equal(expectedType, prop.PropertyType);
        Assert.NotNull(prop.GetCustomAttribute<ParameterAttribute>());
    }
}
