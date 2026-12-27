namespace Ravia.Cli.Commands;

/// <summary>
/// Canonical primitive-only <c>ravia.theme.css</c> and <c>Styles/*.ravia.css</c> templates scaffolded by
/// <c>ravia styles init</c> (targets built-in Ravia primitives only so arbitrary user projects compile with zero <c>RAV094</c>).
/// </summary>
internal static class StylesTemplates
{
    public static readonly string[] DefaultSystems = ["Default", "Glass", "Compact"];

    public const string ThemeCss = """
        @theme {
            --color-brand: #2563EB;
            --color-content: #18181B;
            --color-on-brand: #FFFFFF;
            --spacing-control: 8px;
            --spacing-card: 16px;
            --spacing-toolbar: var(--spacing-control);
            --radius-control: 8px;
            --radius-card: 12px;
            --font-size-body: 14px;
            --font-size-title: 18px;
        }

        @theme dark {
            --color-brand: #60A5FA;
            --color-content: #F4F4F5;
            --color-on-brand: #09090B;
        }
        """;

    public const string DefaultSystemCss = """
        .surface {
            border-width: 1px;
            border-radius: var(--radius-card);
            padding: var(--spacing-card);
        }

        Button {
            @apply px-4 py-2;
            border-radius: var(--radius-control);
            text-color: var(--color-content);
        }

        Button.primary {
            background: var(--color-brand);
            text-color: var(--color-on-brand);
        }

        Text {
            font-size: var(--font-size-body);
        }

        Box {
            border-radius: var(--radius-control);
        }

        @scope editor {
            Button {
                padding: 6px 12px;
            }
        }
        """;

    public const string GlassSystemCss = """
        @theme {
            --spacing-control: 10px;
            --radius-control: 12px;
            --radius-card: 14px;
        }

        .glass {
            @apply backdrop-glass-md shadow-inner;
            background: #FFFFFF20;
            border-width: 1px;
            border-color: #FFFFFF40;
        }

        .surface {
            @apply glass;
            border-radius: var(--radius-card);
            padding: var(--spacing-card);
        }

        Button {
            @apply glass px-4 py-2 rounded-xl;
            min-width: 96px;
            text-color: var(--color-content);
            @apply hover:bg-brand/95 hover:text-on-brand;
        }

        Button.primary {
            background: var(--color-brand);
            text-color: var(--color-on-brand);
            @apply hover:bg-brand/95 hover:text-on-brand;
        }

        Text {
            font-size: var(--font-size-body);
        }

        Box {
            border-radius: var(--radius-card);
        }

        @scope editor {
            Button {
                padding: 4px 8px;
            }
        }
        """;

    public const string CompactSystemCss = """
        @theme {
            --spacing-control: 4px;
            --spacing-card: 10px;
            --radius-control: 4px;
            --radius-card: 6px;
            --font-size-body: 13px;
            --font-size-title: 16px;
        }

        .surface {
            border-width: 0px;
            border-radius: var(--radius-card);
            padding: var(--spacing-card);
        }

        Button {
            padding: 4px 8px;
            width: 120px;
            border-radius: var(--radius-control);
            text-color: var(--color-content);
        }

        Button.primary {
            background: var(--color-brand);
            text-color: var(--color-on-brand);
        }

        Text {
            font-size: var(--font-size-body);
        }

        Box {
            border-radius: var(--radius-control);
        }

        @scope editor {
            Button {
                padding: 2px 6px;
            }
        }
        """;

    public static bool TryNormalizeSystemName(string raw, out string canonicalName)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "default":
                canonicalName = "Default";
                return true;
            case "glass":
                canonicalName = "Glass";
                return true;
            case "compact":
                canonicalName = "Compact";
                return true;
            default:
                canonicalName = string.Empty;
                return false;
        }
    }

    public static string GetSystemCss(string canonicalName) => canonicalName switch
    {
        "Default" => DefaultSystemCss,
        "Glass" => GlassSystemCss,
        "Compact" => CompactSystemCss,
        _ => throw new ArgumentOutOfRangeException(nameof(canonicalName), canonicalName, "Unsupported built-in example design system."),
    };
}
