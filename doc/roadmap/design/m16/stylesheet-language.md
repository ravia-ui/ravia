# Stylesheet language and authoring reference

[Design status and shared gates](../README.md) · [M16 checklist](../../milestones/m16.md) · [Contract and blocking tests](../../m16-global-styling.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M16 plan and its serial proofs before relying on them.

## One application, three complete system files

**Proposed API.** The app owns the shared palette and tokens in `ravia.theme.css`. Keep the existing theme compiler's light and dark syntax. Extend its token table for non-color values. The shared block below supplies both schemes with the same base values until a dark override is declared.

```css
@theme {
    --color-brand: #2563EB;
    --color-content: #18181B;
    --spacing-control: 8px;
    --radius-control: 8px;
    --font-size-body: 14px;
}
```

`Styles/Default.ravia.css`

```css
.surface { border-width: 1px; border-radius: var(--radius-control); }
Button { @apply px-4 py-2; text-color: var(--color-content); }
Button.primary { background: var(--color-brand); }
Text { font-size: var(--font-size-body); }
Panel { @apply surface; }
Toolbar { gap: var(--spacing-control); }
@scope editor { Button { padding: 6px 12px; } }
```

`Styles/Glass.ravia.css`

```css
.glass {
    @apply backdrop-glass-md shadow-inner;
    background: #FFFFFF20;
    border-width: 1px;
    border-color: #FFFFFF40;
}
.surface { @apply glass; }
Button {
    @apply glass px-4 py-2 rounded-xl;
    min-width: 96px;
    text-color: var(--color-content);
    @apply hover:bg-brand/80;
}
Button.primary { background: var(--color-brand); }
Text { font-size: var(--font-size-body); }
Panel { @apply glass p-4; }
Toolbar { @apply glass; gap: 8px; }
Slider { @part thumb { @apply rounded-full bg-brand; } }
@scope editor { Button { padding: 4px 8px; } }
```

`Styles/Compact.ravia.css`

```css
@theme { --spacing-control: 4px; }
.surface { border-width: 0px; }
Button { padding: 4px 8px; width: 120px; text-color: var(--color-content); }
Button.primary { background: var(--color-brand); }
Text { font-size: 13px; }
Panel { @apply surface; }
Toolbar { gap: var(--spacing-control); }
@scope editor { Button { padding: 2px 6px; } }
```

Use these files with the [resolution fixture](style-resolution.md). Panel and Toolbar are sample published controls. A consumer can write `<Box Class="surface rounded-xl" />`. Only Glass uses the private helper glass. A direct reference to glass from shared markup would require a definition in every selectable provider. Supply built-in Default when omitted and validate the same public references against it.

## Grammar and property inventory

**Locked semantics, proposed spellings.** A bare Button names a known type. This keeps the common case short and statically checkable. A leading dot defines a reusable patch. A suffix selects a variant. Qualify an ambiguous library type as `Acme/Button`. Only explicitly published parts are addressable. There is no descendant search, arbitrary selector matching, specificity arithmetic or pseudo-class interpreter. Keep supported state and viewport utility prefixes.

| Family | Proposed names | Validation and impact |
|---|---|---|
| Dimensions | width, height, min-width, max-width, min-height, max-height | Logical px, percent or auto only where supported, layout |
| Spacing | padding, margin and individual edges, gap | Expand shorthands to edges, validate negative values by target, layout |
| Flex | flex-direction, align-items, justify-content | Typed supported enum cases, layout |
| Text | font-size, font-weight, line-height | Positive size, supported weights and metrics, remeasure |
| Paint | background, text-color, color, border-color | Semantic color or literal, color aliases text-color |
| Outline | border-width, border-radius | Nonnegative logical lengths, classify by actual layout effect |
| Effects | supported shadows and glass via existing utilities | Typed effect descriptors, distinct clear bits and platform fallback |

Generate compiler, completion, inspector and Web mappings from one schema. Record legal targets, units, reset bits, origin, impact and capability per entry before fan-out. A Style field alone does not make an executable callback, pointer or host resource authorable. Treat reflections as an optical effect approximated by supported borders, translucency and highlights. **Deferred** physical reflections and new shaders.

## Build and rejection tests

Consume AdditionalFiles incrementally. Normalize system names, build symbol tables, resolve same-kind token aliases after overrides, expand @apply as an acyclic graph and emit typed patches. Retain semantic color slots and existing slot limits. Non-color tokens use nonnegative px with positive font sizes. Dark overrides affect colors only. Preserve JSON and no-style generation.

T1/T3/T8. Reject duplicate normalized names, a utility/class collision, missing public class or variant, ambiguous imports, unknown part, cyclic helpers, mixed token kinds, non-finite size and duplicate aliases in one declaration list. Report file, span, bad value and correction. Change one private helper and verify dependent output. Package the compiler with a separately built control and compile all three systems.

## Implementation mapping

A9a (M16a.1), B9a (M16b), C9a (M16f.1), B9b (M16c), B9c (M16e.1), C9c (M16e.2), B9e (M16g.2), E9b (M16h), E9c (M16j). Follow the [slice order and ownership](../../milestones/m16.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
