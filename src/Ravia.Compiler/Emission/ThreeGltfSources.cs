using Ravia.Compiler.Assets;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

/// <summary>
/// Connects a <c>&lt;Gltf Src="…" /&gt;</c> of <c>Ravia.Three.Addons</c> to the assets of the project: it passes the generated
/// resolver and checks a literal source. An element with its own <c>Loader</c> or <c>Assets</c> stays as it is, because these may
/// serve packages the compiler does not know.
/// </summary>
internal static class ThreeGltfSources
{
    // ModelAddress of Ravia.Three.Addons refuses these, also when they are escaped.
    private static readonly char[] s_refused = ['%', ':', '?', '#'];
    private const string AddonsNamespace = "Ravia.Three.Addons.Components";
    private const string Scheme = "asset://";
    private const string Resolver = "global::Ravia.GeneratedAssets.ModelAssets.Open";

    /// <summary>Returns <paramref name="element"/> itself if it is no such element or needs nothing. Spans are kept.</summary>
    public static RazorElementNode Rewrite(
        RazorElementNode element,
        RazorDocumentModel doc,
        ComponentMetadataTable components,
        AssetPackageTable assets,
        List<RazorDiagnosticInfo> diagnostics)
    {
        string name = element.TagName.Substring(element.TagName.LastIndexOf('.') + 1);
        if (!string.Equals(name, "Gltf", StringComparison.Ordinal) ||
            !components.TryResolveComponent(element.TagName, doc.Namespace, doc.Usings, out ComponentDescriptor component) ||
            !string.Equals(component.Namespace, AddonsNamespace, StringComparison.Ordinal))
        {
            return element;
        }

        int source = Find(element, "Src");
        int loader = Find(element, "Loader");
        int resolver = Find(element, "Assets");
        if (loader >= 0 && resolver >= 0)
        {
            Report(element.Attributes[resolver].Span, "A <Gltf> takes either Loader or Assets. The loader already has its assets.");
        }

        if (source < 0 || loader >= 0 || resolver >= 0)
        {
            return element;
        }

        RazorAttributeNode src = element.Attributes[source];
        if (assets.ModelResolverMissing)
        {
            Report(src.Span, "A <Gltf> reads the assets of this project through a resolver. Set <RaviaModelResolver>true</RaviaModelResolver> in the project file, or pass Loader.");
            return element;
        }

        var attributes = new List<RazorAttributeNode>(element.Attributes.Length + 1);
        attributes.AddRange(element.Attributes.AsImmutableArray());
        attributes[source] = Resolve(src);
        attributes.Add(new RazorAttributeNode("Assets", RazorAttributeValueKind.Expression, Resolver, src.Span, src.ValueSpan));
        return element with { Attributes = EquatableArray<RazorAttributeNode>.FromList(attributes) };

        void Report(SourceSpan span, string message) => diagnostics.Add(new RazorDiagnosticInfo("RAV004", span, message));

        RazorAttributeNode Resolve(RazorAttributeNode attribute)
        {
            string raw = attribute.Value.Trim();
            bool hasScheme = raw.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase);
            if (attribute.ValueKind == RazorAttributeValueKind.Expression || raw.Length == 0 ||
                (!hasScheme && raw.IndexOf("://", StringComparison.Ordinal) >= 0))
            {
                return attribute;
            }

            string path = RazorCodeEmitter.NormalizeAssetPath(Uri.UnescapeDataString(hasScheme ? raw.Substring(Scheme.Length) : raw));
            if (assets.TryResolveAssetPackageAndPath(path, defaultPackageId: null, out string? package, out string? logicalName))
            {
                if (logicalName!.IndexOfAny(s_refused) >= 0)
                {
                    Report(attribute.Span, $"The model '{logicalName}' cannot be loaded, because its name contains one of % : ? #. Rename the file.");
                    return attribute;
                }

                // The runtime takes only the full form with an escaped path, but the table also knows the project's short form.
                string escaped = string.Join("/", logicalName.Split('/').Select(Uri.EscapeDataString));
                return attribute with { Value = Scheme + package + "/" + escaped };
            }

            _ = assets.TryResolveAssetUri(path, doc.ComponentName, out _, out _, out string suggestion);
            diagnostics.Add(new RazorDiagnosticInfo("RAV021", attribute.Span, path, suggestion));
            return attribute;
        }
    }

    private static int Find(RazorElementNode element, string name)
    {
        for (int i = 0; i < element.Attributes.Length; i++)
        {
            if (string.Equals(element.Attributes[i].Name, name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }
}
