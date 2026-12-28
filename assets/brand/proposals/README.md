# Ravia UI identity proposals

## Skim refinements

[Compare the upper-right corners](./skim-studies/comparison.png) · [Check IDE and package sizes on both themes](./skim-studies/sizes.png)

![Three ways to balance Skim’s mint dot with the silver sweep, with Reveal and the original Skim for reference](./skim-studies/comparison.png)

| Study | How the top resolves | Assets |
| --- | --- | --- |
| [06A Edge](./skim-studies/06a-edge/) | The sweep ends in a short horizontal edge and a vertical side. The silhouette stays open and reads cleanly at 16 px. | [NuGet](./skim-studies/06a-edge/nuget-128.png) · [IDE](./skim-studies/06a-edge/ide/) |
| [06B Curl](./skim-studies/06b-curl/) | The silver blade curls back toward the mint dot. The top of the fold aligns with the top of the dot, framing the space between them. | [NuGet](./skim-studies/06b-curl/nuget-128.png) · [IDE](./skim-studies/06b-curl/ide/) |
| [06C Corner](./skim-studies/06c-corner/) | A separate corner suggests the edge of a screen. It frames the dot most explicitly and has three shapes to read at small sizes. | [NuGet](./skim-studies/06c-corner/nuget-128.png) · [IDE](./skim-studies/06c-corner/ide/) |
| | | |

Each folder includes light, dark and monochrome SVGs, horizontal and stacked layouts, a banner, a square app master, a package tile and compact icons. The reference designs remain in [05 Reveal](./05-reveal/) and [06 Skim](./06-skim/).

## Symbol studies

[Compare the three symbols with the previous R](./compare-03-06.png) · [See the symbols at full size](./symbols.png)

![Manta, Reveal and Skim with the same wordmark, package tiles, compact file icons and silhouettes](./symbols.png)

The three studies share the same lettering and palette. Each starts with a different way to picture a Razor component reaching the GPU.

| Study | Idea | What stands out |
| --- | --- | --- |
| [04 Manta](./04-manta/) | A Razor page folds into a gliding manta ray. The mint wings reveal a silver underside. “Ray” also echoes the first syllable of Ravia. | The swept tail makes the silhouette easy to pick out in one color. At 16 px the tail is thicker and the fold uses a single mint fill. |
| [05 Reveal](./05-reveal/) | Lift the mint page and there is bare metal just underneath. The space between the two surfaces follows the curl of the page. | The rounded square fills a file icon well. Its two surfaces stay distinct at 16 px. |
| [06 Skim](./06-skim/) | A point of light skims the edge of a blade, tracing a path from code to the screen. | The circle keeps the most recognizable part of the current identity. The rising edge suggests motion. |

The large marks use reflections. The IDE drawings use flat fills. Each folder includes light, dark and single-color SVGs, horizontal and stacked layouts, an editable banner, a 128 px package tile, a 1024 px app master and compact icons for Rider and VS Code. The size strip in the [preview](./symbols.png) shows 16, 24 and 32 px at 100% zoom.

| Application | Manta | Reveal | Skim |
| --- | --- | --- | --- |
| NuGet | [Tile](./04-manta/nuget-128.png) | [Tile](./05-reveal/nuget-128.png) | [Tile](./06-skim/nuget-128.png) |
| IDE | [Icons](./04-manta/ide/) | [Icons](./05-reveal/ide/) | [Icons](./06-skim/ide/) |
| Release | [Banner](./04-manta/banner.svg) | [Banner](./05-reveal/banner.svg) | [Banner](./06-skim/banner.svg) |

## Earlier proposals

[Arc and Single Pass identity guide](./Ravia-Identity.pdf) · [Compare Arc and Single Pass](./comparison.png) · [Current brand](../README.md)

### 03 Single Pass

**Razor on bare metal.** The top of the R curls like a page. A strip of reflected light follows the fold down into the leg, and the original mint dot becomes a droplet. The silver finish sits on obsidian in dark mode. On light backgrounds the same shape uses graphite.

![Single Pass with NuGet and editor mockups and a size strip from 16 to 64 pixels](./single-pass.png)

#### Choose an icon

| Use | Artwork | Detail |
| --- | --- | --- |
| Rider file tree | [Light](./03-single-pass/ide/raviaFile.svg) · [Dark](./03-single-pass/ide/raviaFile_dark.svg) | A flat, two-color drawing on a 16 px grid. Wider gaps keep the droplet separate at 16–32 px. |
| VS Code activity bar | [Monochrome](./03-single-pass/ide/raviaInspectorActivity.svg) | 24 px with `currentColor` for tinting. |
| NuGet package list | [128 px PNG](./03-single-pass/nuget-128.png) | Rounded obsidian tile with the silver R. Its background keeps the same contrast in both themes. |
| App launcher | [1024 px PNG](./03-single-pass/app-1024.png) | Square master with extra room for a platform mask. |
| Larger standalone mark | [Light](./03-single-pass/icon-light.svg) · [Dark](./03-single-pass/icon-dark.svg) · [Mono](./03-single-pass/icon-mono.svg) | Use the full fold and reflection at 48 px and up. |
| Documentation and releases | [Light](./03-single-pass/horizontal-light.svg) · [Dark](./03-single-pass/horizontal-dark.svg) · [Banner](./03-single-pass/banner.svg) | Use the horizontal logo from 112 px wide. The banner enlarges the page curl. |

The editor and package examples are mockups. All files here are proposals. The active icons and package references are unchanged.

#### Visual system

- Use obsidian `#0A0D12` and silver `#F8FAFC` for the main surfaces. Keep celeste `#5EEAD4` and mint `#34D399` for the droplet and accents. On white, use the darker graphite and emerald drawing.
- Leave a quarter of the symbol’s height clear around logos in layouts. The file icons include their own inset. Use the stacked logo from 96 px wide.
- The lettering is original vector artwork. Use Inter Semibold for headings, Inter Regular for prose and IBM Plex Mono Medium for code and labels.

![Single Pass banner with the top of the R enlarged to show the fold](./03-single-pass/banner.svg)

### 01 Arc

[Arc](./01-arc/) keeps the circular mint dot and rounded arch of the [current logo](../ravia-lockup-horizontal-light.svg). A small notch defines the leg of the R. The ripple motif repeats the space between the circle and arch.

![Arc banner with mint ripples on navy](./01-arc/banner.svg)
