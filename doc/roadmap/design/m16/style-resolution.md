# Resolving component styles and named parts

[Design status and shared gates](../README.md) · [M16 checklist](../../milestones/m16.md) · [Contract and blocking tests](../../m16-global-styling.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M16 plan and its serial proofs before relying on them.

## A property-level oracle

**Locked.** A component automatically receives its target rule. A local override replaces only the properties it supplies. With the [three system files](stylesheet-language.md), mount this view once.

```razor
<Toolbar>
    <Button>Cancel</Button>
    <Button Variant="primary">Save</Button>
    <Button Class="px-5">Settings</Button>
</Toolbar>
<StyleScope Name="editor">
    <Button Variant="primary" Class="px-5">Apply</Button>
</StyleScope>
```

Read the table at rest, before platform safety adjustments. Utility names refer to the current token scale. Horizontal and vertical values are per edge.

| Target | Glass horizontal / vertical | Glass background | Compact horizontal / vertical |
|---|---|---|---|
| Cancel | px-4 / py-2 | translucent | 8 / 4 px |
| Save | px-4 / py-2 | brand | 8 / 4 px |
| Settings | px-5 / py-2 | translucent | px-5 / 4 px |
| Apply | px-5 / 4 px | brand | px-5 / 2 px |

All four Glass buttons retain the glass effect, border and 96 px minimum. Compact supplies width 120 px. A new resolve starts from framework defaults, so Glass-only effects and minimum disappear unless independently supplied. Toolbar styling does not leak to its children. The Accept button in an unrelated panel would still receive Button's own global rule.

## Merge algorithm

1. Resolve the qualified target, optional part, placement scope chain and selected variant via generated IDs. Keep this identity separate from mounted ID, event key and callback author. A third-party handwritten control publishes a stable manifest and consumes the same root patch through the public builder. No reflection or assembly scanning.
2. Within each applicable condition apply visual defaults → global base → outer through inner scopes → selected variant → local Class → explicit local Style. Preserve source order inside a rule and existing utility ranks inside each @apply group. Store separate presence and value data. An omitted border has no bit. An explicit zero sets a bit and writes zero.
3. For each present property replace only its destination field. Expand padding before merging. With scoped top/right/bottom/left 4/8/4/8, px-5 writes left and right only. An explicit local Style supplying only left = 0 leaves right at px-5. A plain zero-initialized style without presence metadata cannot encode this distinction. Preserve explicit reset information through StyleOverride lowering.
4. Evaluate base then active buckets in existing state and viewport order. Repeat the origin order within each bucket. A global hover color can still apply over a local base color. With matching hover buckets the local hover wins. Test global pl-4 against local p-2 at base, hover and md, including RTL. Predeclare equivalent Web layer ordering across assemblies.
5. Apply focus visibility, target minima, contrast and renderer fallbacks last. Expose the winning origin, condition, source span, resolved value and any forced adjustment to the inspector without per-frame string creation.

### A packaged handwritten target

**Proposed API.** The library publishes a Meter root and a fill part. The application imports its manifest at build time and writes `Acme/Meter { width: 120px; @part fill { background: var(--color-brand); } }`. Inside the mounted Meter override the intended order is shown below. The helper names describe the library's own code.

```csharp
var target = b.GetComponentStyle();
var root = ResolveMeterRoot(target, localOverrides);
DrawMeterRootAndFill(ref b, root, target);
```

The generated registration associates Meter's qualified type with the mounted component. ResolveMeterRoot applies the same masked merge as Razor. DrawMeterRootAndFill opts the fill into its published part once. The sample app sets width 160 locally. Expect width 160, brand fill, preserved focus and no accidental Panel rule on an internal container. Change the palette without recompiling the library. Compare the result against a generated equivalent and the M15 Button helper. Include source spans only in Debug origin metadata and strip it in production.

## Parts and opt-out

**Proposed API.** `<Slider Class="px-5" />` patches the root. `Slider { @part thumb { @apply rounded-full bg-brand; } }` patches only the advertised thumb. A private implementation Button must not pick up a second application Button rule accidentally. Require explicit public part registration and test a library refactor that changes private children.

Preserve a preexisting domain parameter such as Chip.Variant. Use StyleVariant for the independent style selector and reject duplicate style selectors. Unstyled removes visual defaults and application rules while retaining structure, focus, semantics and local values. Reject Unstyled with a named style variant. Test `backdrop-glass-none border-0` retaining the inner shadow, then `shadow-inner-none` clearing it.

## Acceptance

T1–T3/T5/T8. Compare generated Razor, handwritten and precompiled targets field by field. Test two distinct libraries exporting Button, nested scope restoration on throw, cached fragments with different placement, a deferred popup and a sibling outside the scope. Capture managed and Web results for the same state transitions. Treat different winning origins as failures even if today's palette makes their pixels identical.

## Implementation mapping

A9a (M16a.1), B9a (M16b), C9a (M16f.1), A9b (M16a.2), B9b (M16c), B9c (M16e.1), C9b (M16f.2), E9a (M16i), A9c (M16a.3), B9d (M16g.1), C9c (M16e.2), B9e (M16g.2), E9b (M16h), E9c (M16j). Follow the [slice order and ownership](../../milestones/m16.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
