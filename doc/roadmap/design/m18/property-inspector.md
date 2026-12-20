# Typed property inspection and custom editors

[Design status and shared gates](../README.md) · [M18 checklist](../../milestones/m18.md) · [Contract and blocking tests](../../m18-drawing-visualization.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M18 plan and its serial proofs before relying on them.

## Authoring surface

**Proposed API.** An app opts a model into compile-time inspection. The inspector remains usable without the other Studio packages. It can display any supported model, including an application-owned timeline clip.

```csharp
[Inspectable]
public partial class MaterialSettings
{
    [System.ComponentModel.DataAnnotations.Range(0, 1)]
    public float Roughness { get; set; }
    public bool Visible { get; set; }
    public string Name { get; set; } = "";
    public float EffectiveRoughness => Visible ? Roughness : 0;
}
```

```razor
<PropertyInspector Target="@SelectedMaterial" />
```

**Locked.** Generate descriptors in the model's assembly. Ship the incremental generator as an analyzer only. Bind typed accessors statically. Keep the active target separate from reusable descriptor metadata.

## Inspector reference

**Implementation choice for Studio.** Selecting Curve A binds its MaterialSettings instance. This view shows a scrub from 0.25 to 0.75 before release. Name is the editable material name. The header uses stable selection context so editing the name does not replace the target.

```text
┌───────────────────────────────────────────────────────────────────────────────┐
│ Properties     /     Material 07                  Selected object    Curve A  │
├───────────────────────────┬───────────────────────────────────────────────────┤
│ ▾ Surface                 │                                                   │
│   Visible                 │ [x]                                               │
│   Roughness               │ [────────●───]    0.75    (preview)               │
│   Effective roughness     │ 0.75   read only                                  │
│ ▾ Identity                │                                                   │
│   Name                    │ [Satin blue                         ]             │
├───────────────────────────┴───────────────────────────────────────────────────┤
│ Enter commit     Esc restore     Tab next field                               │
└───────────────────────────────────────────────────────────────────────────────┘
```

- Bind the slider and numeric value to one typed property transaction. Updating either refreshes the other without a second preview callback. With Visible checked, Effective roughness follows the preview. Clearing Visible changes the derived value to zero and preserves the editable Roughness.
- While previewing, press Escape. Both editable presentations and the derived value return to 0.25. Repeat and release. One Undo restores all three. Switching selection during a preview cancels against the old model before displaying the next model.
- Type 1.25 in the numeric field. On attempted commit retain the last valid model value and show an inline range message associated with that field. Keep focus available for correction. A read-only row exposes its name and value without accepting edit commands.
- At narrow widths put the label above its editor. Preserve the active edit and tab order. Keep the title visible as the property list scrolls. A collapsed group should remove hidden controls from traversal and return focus to the group header if needed.

B11b can exercise the behavior with a local typed fixture. E11a connects the real drawing selection after the package lanes merge.

## Generated access and validation

Illustrative lowering for a single property. A typed descriptor binds these functions at build time with the label, stable member ID, group, range and chosen editor. The generated setter is invoked only after validation.

```csharp
static float ReadRoughness(MaterialSettings target) => target.Roughness;
static void WriteRoughness(MaterialSettings target, float value)
    => target.Roughness = value;
```

Enumerate public readable instance properties at compile time. Skip static properties and indexers. Treat init-only, getter-only and inaccessible setters as read-only. Diagnose an invalid range, unsupported editable member or ambiguous editor at the member span. A nested struct requires a writable chain. Read the parent value, mutate the copy, then assign each containing value back to its owner. Reject an unrepresentable chain. For reference cycles track the active path and enforce a depth bound.

| Type | Default editor | Guard |
|---|---|---|
| Boolean | Switch | disabled for read-only |
| Number | NumericField or ranged Slider | validate bounds and finite values |
| Enum | generated typed Select | preserve exact typed values without boxing |
| String | TextInput | preserve IME and text undo |
| Color, vector, date | ColorPicker, grouped numeric fields, picker | commit the aggregate once |
| Nested object, collection | bounded group, virtualized rows | stable path and item identity |

## Third-party editor and transaction

**Implementation choice.** Register an explicit typed factory for a member before default type mapping. An angle editor can display degrees while storing radians. Give it typed read, preview, commit and cancel operations, a label, validation and a stable target/member key. Two equally applicable explicit mappings require a diagnostic. Reuse M16 part styling. Avoid runtime scans, object-valued setters, per-row descriptor creation and captured lambdas.

Walk Roughness from 0.25 to 0.75. Start one optional app history transaction on first preview. Validate before applying each value, update the selected material and invalidate affected views. On release commit once. Undo restores 0.25. Escape restores without adding history. Switching selection mid-scrub cancels against the original target before binding the new one. Ignore stale callbacks even if both targets have a Roughness member. A rejected edit must preserve the last valid value and expose an accessible error.

## Acceptance

T5–T8. Generate and inspect the sample from a clean packed consumer. Assert a read-only EffectiveRoughness row, typed enum changes, nested copy-back, cycle limits and bounded visible rows in a large collection. Replay text composition, keyboard traversal, target replacement and one undo in Studio. Publish NativeAOT with no runtime generator dependency or trim warnings. Measure repeated getter, setter, scrub and render paths after warm-up.

## Implementation mapping

B11a (M18e.1), B11b (M18e.2), B11d (M18g), D11b (M18g.2), E11a (M18f), E11b (M18h). Follow the [slice order and ownership](../../milestones/m18.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
