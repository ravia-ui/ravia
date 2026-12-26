using Ravia.Compiler.Assets;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

/// <summary>
/// Gives <c>&lt;Text&gt;</c> its meaning inside a <c>&lt;ThreeCanvas&gt;</c>: there it is the 3D text component of
/// <c>Ravia.Three.Addons</c>, and inside <c>&lt;Html&gt;</c> it is UI text again. It runs on the parsed document, so the
/// rest of the emitter sees an ordinary component tag. The same walk hands every tag to <see cref="ThreeGltfSources"/>.
/// Without <c>Ravia.Three.Addons</c> nothing changes.
/// </summary>
internal sealed class ThreeTextRewriter
{
    /// <summary>The tag a short 3D <c>&lt;Text&gt;</c> becomes.</summary>
    public const string TextTag = AddonsNamespace + "." + ShortTag;

    /// <summary>The tag as it is written.</summary>
    public const string ShortTag = "Text";

    private const string AddonsNamespace = "Ravia.Three.Addons.Components";
    private const string ThreeNamespace = "Ravia.Three.Components";

    private readonly RazorDocumentModel _doc;
    private readonly ComponentMetadataTable _components;
    private readonly List<RazorDiagnosticInfo> _diagnostics;
    private readonly List<RazorElementNode>? _shortTexts;
    private readonly AssetPackageTable? _assets;

    private ThreeTextRewriter(
        RazorDocumentModel doc,
        ComponentMetadataTable components,
        List<RazorDiagnosticInfo> diagnostics,
        List<RazorElementNode>? shortTexts,
        AssetPackageTable? assets)
    {
        _doc = doc;
        _components = components;
        _diagnostics = diagnostics;
        _shortTexts = shortTexts;
        _assets = assets;
    }

    /// <summary>
    /// The C# type of a tag that is the full name of a component. It starts at the global namespace, because a project's own
    /// namespace may contain a part with the same name (<c>Acme.Ravia.Viewer</c>). Other tags stay as they are.
    /// </summary>
    public static string TypeName(string tagName, in ComponentDescriptor component) =>
        !component.IsExternAliasOnly && component.Namespace.Length > 0 &&
        string.Equals(tagName, component.Namespace + "." + component.Name, StringComparison.Ordinal)
            ? "global::" + tagName
            : tagName;

    /// <summary>Messages about a short text name it <c>&lt;Text&gt;</c>, as in the file, and not by its full name.</summary>
    public static void NameTagsAsWritten(List<RazorDiagnosticInfo> diagnostics, List<RazorElementNode> shortTexts)
    {
        for (int i = 0; i < diagnostics.Count && shortTexts.Count > 0; i++)
        {
            RazorDiagnosticInfo found = diagnostics[i];
            if (shortTexts.Exists(text => IsAbout(found.Span, text)))
            {
                diagnostics[i] = new RazorDiagnosticInfo(
                    found.Id,
                    found.Span,
                    found.Arg0.Replace(TextTag, ShortTag),
                    found.Arg1?.Replace(TextTag, ShortTag));
            }
        }
    }

    /// <summary>
    /// A message about a text stands in its opening tag, or at a child that does not belong there. A child with the full
    /// name keeps it in messages about its own attributes.
    /// </summary>
    private static bool IsAbout(SourceSpan span, RazorElementNode text) =>
        IsInOpeningTag(span, text) ||
        text.Children.AsImmutableArray().Any(child => child is RazorElementNode element && element.TagName != TextTag
            ? IsInOpeningTag(span, element)
            : child.Span.StartOffset == span.StartOffset);

    private static bool IsInOpeningTag(SourceSpan span, RazorElementNode element)
    {
        SourceSpan last = element.Attributes.IsEmpty ? element.Span : element.Attributes[element.Attributes.Length - 1].Span;
        return span.StartOffset >= element.Span.StartOffset && span.StartOffset < last.StartOffset + last.Length;
    }

    /// <summary>
    /// Returns <paramref name="doc"/> itself if it has no short 3D text and no model to connect. Spans are kept. Without
    /// <paramref name="assets"/> models are left alone.
    /// </summary>
    public static RazorDocumentModel Rewrite(
        RazorDocumentModel doc,
        ComponentMetadataTable components,
        List<RazorDiagnosticInfo> diagnostics,
        List<RazorElementNode>? shortTexts = null,
        AssetPackageTable? assets = null)
    {
        if (!components.TryResolveComponent(TextTag, doc.Namespace, doc.Usings, out _))
        {
            return doc;
        }

        EquatableArray<RazorNode> nodes = doc.RootNodes;
        return new ThreeTextRewriter(doc, components, diagnostics, shortTexts, assets).RewriteList(ref nodes, inScene: false)
            ? doc with { RootNodes = nodes }
            : doc;
    }

    private bool RewriteList(ref EquatableArray<RazorNode> nodes, bool inScene, RazorElementNode? parent = null)
    {
        List<RazorNode>? changed = null;
        for (int i = 0; i < nodes.Length; i++)
        {
            RazorNode node = nodes[i];
            RazorNode next = node is RazorElementNode element ? RewriteElement(element, inScene, parent) : RewriteNode(node, inScene);
            if (changed is null && !ReferenceEquals(node, next))
            {
                changed = new List<RazorNode>(nodes.Length);
                for (int j = 0; j < i; j++)
                {
                    changed.Add(nodes[j]);
                }
            }

            changed?.Add(next);
        }

        if (changed is null)
        {
            return false;
        }

        nodes = EquatableArray<RazorNode>.FromList(changed);
        return true;
    }

    private RazorNode RewriteNode(RazorNode node, bool inScene)
    {
        switch (node)
        {
            case RazorIfNode ifNode:
                return RewriteIf(ifNode, inScene);
            case RazorForEachNode forEachNode:
                EquatableArray<RazorNode> eachBody = forEachNode.Body;
                return RewriteList(ref eachBody, inScene) ? forEachNode with { Body = eachBody } : node;
            case RazorForNode forNode:
                EquatableArray<RazorNode> forBody = forNode.Body;
                return RewriteList(ref forBody, inScene) ? forNode with { Body = forBody } : node;
            case RazorSwitchNode switchNode:
                return RewriteSwitch(switchNode, inScene);
            default:
                return node;
        }
    }

    private RazorIfNode RewriteIf(RazorIfNode node, bool inScene)
    {
        bool changed = false;
        var branches = new List<RazorIfBranch>(node.Branches.Length);
        for (int i = 0; i < node.Branches.Length; i++)
        {
            RazorIfBranch branch = node.Branches[i];
            EquatableArray<RazorNode> body = branch.Body;
            if (RewriteList(ref body, inScene))
            {
                branch = branch with { Body = body };
                changed = true;
            }

            branches.Add(branch);
        }

        EquatableArray<RazorNode> elseBody = node.ElseBody;
        changed |= RewriteList(ref elseBody, inScene);
        return changed
            ? node with { Branches = EquatableArray<RazorIfBranch>.FromList(branches), ElseBody = elseBody }
            : node;
    }

    private RazorSwitchNode RewriteSwitch(RazorSwitchNode node, bool inScene)
    {
        bool changed = false;
        var sections = new List<RazorSwitchSection>(node.Sections.Length);
        for (int i = 0; i < node.Sections.Length; i++)
        {
            RazorSwitchSection section = node.Sections[i];
            EquatableArray<RazorNode> body = section.Body;
            if (RewriteList(ref body, inScene))
            {
                section = section with { Body = body };
                changed = true;
            }

            sections.Add(section);
        }

        return changed ? node with { Sections = EquatableArray<RazorSwitchSection>.FromList(sections) } : node;
    }

    private RazorElementNode RewriteElement(RazorElementNode element, bool inScene, RazorElementNode? parent)
    {
        bool isShortText = inScene && string.Equals(element.TagName, ShortTag, StringComparison.Ordinal) && !IsSlot(element, parent);
        if (isShortText || string.Equals(element.TagName, TextTag, StringComparison.Ordinal))
        {
            CheckWords(element, inScene);
        }

        if (isShortText)
        {
            _shortTexts?.Add(element);
        }

        if (_assets is { } assets && !IsSlot(element, parent))
        {
            element = ThreeGltfSources.Rewrite(element, _doc, _components, assets, _diagnostics);
        }

        EquatableArray<RazorNode> children = element.Children;
        bool changed = RewriteList(ref children, IsSceneInside(element.TagName, inScene), element);
        return isShortText
            ? element with { TagName = TextTag, Children = children }
            : changed ? element with { Children = children } : element;
    }

    /// <summary>Whether the tag names a <c>RenderFragment</c> parameter of the component around it.</summary>
    private bool IsSlot(RazorElementNode element, RazorElementNode? parent) =>
        parent is not null &&
        _components.TryResolveComponent(
            parent.TagName,
            _doc.Namespace,
            _doc.Usings,
            [.. parent.Attributes.AsImmutableArray().Select(static a => a.Name)],
            out ComponentDescriptor component,
            out _) &&
        component.TryGetFragment(element.TagName, out _);

    /// <summary>
    /// A canvas starts a scene and <c>&lt;Html&gt;</c> leaves it. An app's own component with such a name does neither. An
    /// <c>&lt;Html&gt;</c> that cannot be resolved (a missing <c>@using</c>) still leaves the scene, so that its own error is
    /// the only one.
    /// </summary>
    private bool IsSceneInside(string tagName, bool inScene)
    {
        string name = tagName.Substring(tagName.LastIndexOf('.') + 1);
        bool isCanvas = string.Equals(name, "ThreeCanvas", StringComparison.Ordinal);
        if (!isCanvas && !string.Equals(name, "Html", StringComparison.Ordinal))
        {
            return inScene;
        }

        if (!_components.TryResolveComponent(tagName, _doc.Namespace, _doc.Usings, out ComponentDescriptor component))
        {
            return isCanvas && inScene;
        }

        return string.Equals(component.Namespace, isCanvas ? ThreeNamespace : AddonsNamespace, StringComparison.Ordinal) ? isCanvas : inScene;
    }

    private void CheckWords(RazorElementNode element, bool inScene)
    {
        for (int i = 0; i < element.Attributes.Length; i++)
        {
            if (string.Equals(element.Attributes[i].Name, "Value", StringComparison.Ordinal))
            {
                if (FindWords(element.Children) is { } words)
                {
                    Report(words.Span, "Put the words of a 3D <Text> in Value.");
                }

                return;
            }
        }

        Report(element.Span, inScene
            ? "A <Text> inside a <ThreeCanvas> is 3D text and needs a Value, for example <Text Value=\"Pump\" />. UI text belongs inside <Html> or in a component of its own."
            : "A 3D <Text> needs a Value, for example Value=\"Pump\".");
    }

    private void Report(SourceSpan span, string message) => _diagnostics.Add(new RazorDiagnosticInfo("RAV004", span, message));

    /// <summary>The first word or expression directly inside a 3D text, also behind <c>@if</c> and loops. 3D elements are allowed.</summary>
    private static RazorNode? FindWords(EquatableArray<RazorNode> nodes)
    {
        for (int i = 0; i < nodes.Length; i++)
        {
            RazorNode? found = nodes[i] switch
            {
                RazorTextNode text => string.IsNullOrWhiteSpace(text.Text) ? null : text,
                RazorExpressionNode or RazorLineBreakNode => nodes[i],
                RazorElementNode { TagName: "ChildContent" } content => FindWords(content.Children),
                RazorForEachNode forEachNode => FindWords(forEachNode.Body),
                RazorForNode forNode => FindWords(forNode.Body),
                RazorIfNode ifNode => FindWords(ifNode),
                RazorSwitchNode switchNode => FindWords(switchNode),
                _ => null,
            };
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static RazorNode? FindWords(RazorIfNode node)
    {
        for (int i = 0; i < node.Branches.Length; i++)
        {
            if (FindWords(node.Branches[i].Body) is { } found)
            {
                return found;
            }
        }

        return FindWords(node.ElseBody);
    }

    private static RazorNode? FindWords(RazorSwitchNode node)
    {
        for (int i = 0; i < node.Sections.Length; i++)
        {
            if (FindWords(node.Sections[i].Body) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
