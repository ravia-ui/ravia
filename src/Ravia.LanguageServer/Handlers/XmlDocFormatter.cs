using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Ravia.LanguageServer.Protocol;

namespace Ravia.LanguageServer.Handlers;

/// <summary>
/// Converts Roslyn <see cref="ISymbol.GetDocumentationCommentXml"/> payloads (including external NuGet
/// <c>.xml</c> documentation files) into clean Markdown for LSP hover and completion popups.
/// </summary>
internal static class XmlDocFormatter
{
    public static string? FormatSymbolDocumentation(ISymbol symbol, CancellationToken ct = default)
    {
        string? xml = symbol.GetDocumentationCommentXml(cancellationToken: ct);
        return FormatXml(xml);
    }

    public static LspMarkupContent? ToLspMarkup(ISymbol symbol, CancellationToken ct = default)
    {
        string? formatted = FormatSymbolDocumentation(symbol, ct);
        return string.IsNullOrWhiteSpace(formatted)
            ? null
            : new LspMarkupContent { Value = formatted! };
    }

    public static string? FormatXml(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            return null;
        }

        XElement root;
        try
        {
            XDocument doc = XDocument.Parse(xml!);
            if (doc.Root is null)
            {
                return null;
            }

            root = doc.Root;
        }
        catch
        {
            try
            {
                root = XElement.Parse("<root>" + xml + "</root>");
            }
            catch
            {
                return null;
            }
        }

        var sections = new List<string>(4);

        XElement? summary = string.Equals(root.Name.LocalName, "summary", StringComparison.Ordinal)
            ? root
            : root.Element("summary");
        if (summary is not null)
        {
            string text = RenderInlineContent(summary);
            if (text.Length > 0)
            {
                sections.Add(text);
            }
        }

        var paramLines = new List<string>();
        foreach (XElement paramEl in root.Elements("param"))
        {
            string? name = paramEl.Attribute("name")?.Value?.Trim();
            string desc = RenderInlineContent(paramEl);
            if (!string.IsNullOrEmpty(name) && desc.Length > 0)
            {
                paramLines.Add($"- `{name}`: {desc}");
            }
        }

        if (paramLines.Count > 0)
        {
            sections.Add("**Parameters**\n" + string.Join("\n", paramLines));
        }

        XElement? returns = root.Element("returns");
        if (returns is not null)
        {
            string retText = RenderInlineContent(returns);
            if (retText.Length > 0)
            {
                sections.Add("**Returns:** " + retText);
            }
        }

        XElement? remarks = root.Element("remarks");
        if (remarks is not null)
        {
            string remText = RenderInlineContent(remarks);
            if (remText.Length > 0)
            {
                sections.Add(remText);
            }
        }

        return sections.Count == 0 ? null : string.Join("\n\n", sections);
    }

    private static string RenderInlineContent(XElement element)
    {
        var sb = new StringBuilder(128);
        AppendNodes(sb, element.Nodes());
        return NormalizeWhitespace(sb.ToString());
    }

    private static void AppendNodes(StringBuilder sb, IEnumerable<XNode> nodes)
    {
        foreach (XNode node in nodes)
        {
            if (node is XText text)
            {
                sb.Append(text.Value);
            }
            else if (node is XElement el)
            {
                string local = el.Name.LocalName;
                switch (local)
                {
                    case "c":
                        sb.Append('`').Append(el.Value.Trim()).Append('`');
                        break;

                    case "code":
                        sb.Append("\n```csharp\n").Append(el.Value.Trim()).Append("\n```\n");
                        break;

                    case "see":
                    case "seealso":
                        {
                            string? cref = el.Attribute("cref")?.Value;
                            string? langword = el.Attribute("langword")?.Value;
                            string? href = el.Attribute("href")?.Value;
                            string inner = el.Value.Trim();
                            if (!string.IsNullOrEmpty(inner))
                            {
                                sb.Append('`').Append(inner).Append('`');
                            }
                            else if (!string.IsNullOrEmpty(langword))
                            {
                                sb.Append('`').Append(langword).Append('`');
                            }
                            else if (!string.IsNullOrEmpty(cref))
                            {
                                sb.Append('`').Append(FormatCref(cref!)).Append('`');
                            }
                            else if (!string.IsNullOrEmpty(href))
                            {
                                sb.Append(href);
                            }

                            break;
                        }

                    case "paramref":
                    case "typeparamref":
                        {
                            string? name = el.Attribute("name")?.Value?.Trim();
                            if (!string.IsNullOrEmpty(name))
                            {
                                sb.Append('`').Append(name).Append('`');
                            }

                            break;
                        }

                    case "para":
                        sb.Append("\n\n");
                        AppendNodes(sb, el.Nodes());
                        sb.Append("\n\n");
                        break;

                    default:
                        AppendNodes(sb, el.Nodes());
                        break;
                }
            }
        }
    }

    private static string FormatCref(string cref)
    {
        string s = cref.Trim();
        if (s.Length > 2 && s[1] == ':' && char.IsLetter(s[0]))
        {
            s = s.Substring(2);
        }

        int paren = s.IndexOf('(');
        string head = paren >= 0 ? s.Substring(0, paren) : s;
        int lastDot = head.LastIndexOf('.');
        if (lastDot > 0)
        {
            int prevDot = head.LastIndexOf('.', lastDot - 1);
            if (prevDot > 0)
            {
                return head.Substring(prevDot + 1);
            }
        }

        return head;
    }

    private static string NormalizeWhitespace(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string[] paragraphs = raw.Replace("\r\n", "\n").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries);
        var clean = new List<string>(paragraphs.Length);
        for (int i = 0; i < paragraphs.Length; i++)
        {
            string p = paragraphs[i].Trim();
            if (p.Length == 0)
            {
                continue;
            }

            if (p.StartsWith("```", StringComparison.Ordinal))
            {
                clean.Add(p);
                continue;
            }

            var sb = new StringBuilder(p.Length);
            bool prevSpace = false;
            for (int c = 0; c < p.Length; c++)
            {
                char ch = p[c];
                if (char.IsWhiteSpace(ch))
                {
                    if (!prevSpace)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                }
                else
                {
                    sb.Append(ch);
                    prevSpace = false;
                }
            }

            clean.Add(sb.ToString());
        }

        return string.Join("\n\n", clean);
    }
}
