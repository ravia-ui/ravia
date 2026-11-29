# Ravia UI Brand Assets

Official vector and raster brand assets for **Ravia UI** (`RAY-vee-ah` — **Ra**zor **via** GPU).

All lockup SVGs bake typography to font-independent `<path>` outlines and use unique variant-prefixed `<linearGradient>` IDs so multiple SVGs can be safely inlined on the same page without ID collisions.

## Asset Manifest

| File | Variant | Dimensions | Recommended Use |
| :--- | :--- | :--- | :--- |
| [`ravia-icon-dark.svg`](./ravia-icon-dark.svg) | Standalone icon (dark surface) | `256×256` (`85%` fill) | Dark favicons, dark UI chrome, social avatars |
| [`ravia-icon-light.svg`](./ravia-icon-light.svg) | Standalone icon (light surface) | `256×256` (`85%` fill) | Light favicons, light UI chrome |
| [`ravia-icon-mono.svg`](./ravia-icon-mono.svg) | Monochrome template (`currentColor`) | `256×256` (`85%` fill) | Menu-bar templates, badges, single-color print |
| [`ravia-lockup-horizontal-dark.svg`](./ravia-lockup-horizontal-dark.svg) | Horizontal lockup (dark surface) | `311×92` | Dark README hero, docs navbar |
| [`ravia-lockup-horizontal-light.svg`](./ravia-lockup-horizontal-light.svg) | Horizontal lockup (light surface) | `311×92` | Light README hero, docs navbar |
| [`ravia-lockup-stacked-dark.svg`](./ravia-lockup-stacked-dark.svg) | Stacked lockup (dark surface) | `217×292` | Dark splash screens, slides, cards |
| [`ravia-lockup-stacked-light.svg`](./ravia-lockup-stacked-light.svg) | Stacked lockup (light surface) | `217×292` | Light splash screens, slides, cards |
| [`ravia-appicon-1024.png`](./ravia-appicon-1024.png) | macOS App Icon (Apple HIG continuous squircle) | `1024×1024` | Desktop/mobile app bundles, showcase |
| [`ravia-nuget-icon-128.png`](./ravia-nuget-icon-128.png) | Full-bleed Obsidian package icon | `128×128` | NuGet `PackageIcon` (`Directory.Build.props`) |
| [`ravia-lockup-dark.png`](./ravia-lockup-dark.png) | Stacked presentation card (dark) | `1024×1024` | Social sharing, decks |
| [`ravia-lockup-light.png`](./ravia-lockup-light.png) | Stacked presentation card (light) | `1024×1024` | Social sharing, decks |
| [`ravia-lockup-horizontal-dark.png`](./ravia-lockup-horizontal-dark.png) | Horizontal banner (dark) | `1280×420` | Release banners, social headers |
| [`ravia-lockup-horizontal-light.png`](./ravia-lockup-horizontal-light.png) | Horizontal banner (light) | `1280×420` | Release banners, social headers |

## Color Specification

### Dark Surface (`#0A0D12`)
* **Arch & Wordmark:** `#FFFFFF` (0%) → `#F8FAFC` (68%) → `#E2E8F0` (100%)
* **Celeste-Mint Core:** `#5EEAD4` (0%) → `#34D399` (46%) → `#0D9488` (100%)
* **Specular Rim:** `#CCFBF1`

### Light Surface (`#F8FAFC` / `#FFFFFF`)
* **Arch & Wordmark:** `#243247` (0%) → `#0F172A` (55%) → `#090D16` (100%)
* **Celeste-Mint Core:** `#2DD4BF` (0%) → `#10B981` (48%) → `#047857` (100%)
* **Perimeter Edge:** `#047857` at `16%` opacity

## Typography
* **Primary Wordmark:** `SF Compact Rounded Bold` (title-case `Ravia`, optical 2D pair kerning; outlined in all lockup SVGs).
* **Open-Source Web / UI Heading Companion:** `Rubik SemiBold` or `Sora SemiBold`.
