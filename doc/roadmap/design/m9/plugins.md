# Installing one plugin across multiple application targets

[Design conventions](../README.md#m9) · [M9 checklist](../../milestones/m9.md) · [Build selection](builds.md) · [Adapter contracts](extensions.md)

**Scheduled design for M9.0, M9c.1–3 and M9d.** One public ID, deterministic target selection and explicit overrides are agreed. File schemas, diagnostics, command spelling and bootstrap mechanics are proposed v1 fixtures. Freeze them against a clean consumer before shipping.

## Delivery order

Keep NuGet responsible for dependency resolution, version constraints, source policy, package download, caching and transitive lock files. Ravia maps public plugin intent to target-specific references and registration, checks capability metadata and reports conflicts. Reuse NuGet APIs for package metadata and version handling. The Ravia lock records adapter choices without duplicating the transitive dependency graph.

1. **M9c.1 and M9c.2** prove one exact public ID, selected-target restore and removal against a local feed. Use manual registration in D’s external fixture. Include required-target failure, optional fallback, repeatability and preservation of user-authored configuration.
2. **M9c.3 first** prove generated registration, launch and uninstall from a clean checkout. Assert one provider, no unrelated adapter, no orphaned generated permission and clean NativeAOT publish. Preserve basic diagnostics and existing CLI behavior throughout.
3. **After the core proof** expand discovery, richer compatibility reports, community adapter selection and advanced author tooling. Track these as follow-up work within M9c unless the [post-M9.1 decision](../../milestones/m9.md#m9c-reassessment) explicitly reschedules them. Do not mark an unverified feature complete.

## Worked example

A stock application targets Windows ARM64 and Android ARM64. Its author knows the public scanner package. The vendor supports both plus Windows x64. The author later adds Linux and learns that preview support is missing before launching the app.

```sh
ravia add Acme.BarcodeScanner --dry-run --json
ravia add Acme.BarcodeScanner
ravia plugin check --platform linux
```

On an empty app the second command chooses a compatible stable version from configured sources and writes the exact choice. The application owns this file at the common workspace root.

**ravia.plugins.json**

```json
{
  "plugins": {
    "Acme.BarcodeScanner": "2.4.0"
  }
}
```

The public NuGet package ships portable controls and the following metadata. It references no concrete desktop SDK. The adapter package can depend on that public package. Avoid a dependency cycle.

**ravia/ravia.plugin.json inside Acme.BarcodeScanner 2.4.0**

```json
{
  "schemaVersion": 1,
  "id": "Acme.BarcodeScanner",
  "version": "2.4.0",
  "platforms": {
    "windows": {
      "package": "Acme.BarcodeScanner.Windows",
      "version": "2.4.0",
      "rids": ["win-x64", "win-arm64"],
      "entryPoint": "Acme.Scanner.WindowsScannerPlugin",
      "permissions": ["Camera"]
    },
    "android": {
      "package": "Acme.BarcodeScanner.Android",
      "version": "2.4.0",
      "rids": ["android-arm64"],
      "entryPoint": "Acme.Scanner.AndroidScannerPlugin",
      "permissions": ["Camera"]
    }
  }
}
```

Use exact runtime IDs for native support. Never infer simulator support from device ARM64. A shared Apple adapter can be listed under both macOS and iOS with separate RIDs and permissions. A portable-only control needs no adapter. Give it an explicit portable kind so an accidental empty platform list on a native plugin fails validation.

Before schema freeze specify supported Ravia version ranges, minimum OS constraints, native asset kinds, options schema, required versus optional capabilities and simulator coverage. Test unsupported schema versions and conflicting metadata. Treat an absent OS entry as unsupported. Never guess a package by appending an OS name.

## Selection and overrides

| Application declaration | Result |
|---|---|
| Version string | Required on all declared application targets. |
| Object with version and optional true | Keep portable API where supported. Omit missing adapter and explain fallback. |
| Object with platforms allowlist | Outside scope install no adapter or permissions. Shared source still needs a portable API. |
| Explicit alternative adapter | Verify its compatibility metadata and source. Replace only the named OS mapping. |
| Manual registration | Preserve a supported opt-out from generation for that plugin. Keep package selection independent. |

Example for a community adapter on Linux. An application must explicitly choose a replacement. A community package cannot claim an existing plugin ID by discovery order.

```json
{
  "plugins": {
    "Acme.BarcodeScanner": {
      "version": "2.4.0",
      "adapters": {
        "linux": {
          "package": "Community.Acme.Scanner.Linux",
          "version": "1.1.0"
        }
      }
    }
  }
}
```

Require the replacement to advertise the same public contract and a compatible target in its own metadata. Validate its entry point before accepting the mapping. A service-only replacement must not imply a native preview. Distinguish application policy, missing package support, OS permission denial and disconnected hardware.

## Resolution transaction

1. Reuse [workspace discovery](../../../../src/Ravia.Cli/Commands/AddCommand.Workspace.cs). Identify app root, split library, heads, declared targets, central package policy and existing references. Require an explicit project when multiple apps match. Do not evaluate unrelated platform workloads to discover support.
2. Resolve a curated alias or exact public ID through configured NuGet sources. Preserve [existing feature aliases](../../../../src/Ravia.Cli/Commands/AddFeatureCatalog.cs). Return candidates and publishers for ambiguous names. Never install a similarly named package as a fallback.
3. Inspect the chosen package metadata as data. Check schema, package identity and version, supported targets, allowed permissions, options, provider identity and requirements. Reject arbitrary commands, source fragments, import paths and invalid identifiers. NuGet packages can contain executable build logic and remain trusted dependencies.
4. Calculate support for every declared target from metadata. Resolve only the requested build's adapters during restore. Reject conflicts with existing explicit references or central versions with both origins in the diagnostic. Report required gaps before editing. A future target added to an app must trigger a new compatibility check.
5. Produce one ordered change set for manifest, lock, mapping and generated permissions. Deduplicate identical requirements, preserve user-authored descriptions and remove only generated entries whose final owner is gone. Never log credentials from feeds. Dry run prints the same proposed edits without changing the workspace.
6. Validate all outputs before replacement. Serialize concurrent workspace edits, recheck input hashes and roll back on partial write failure. A repeated add of the same version leaves identical bytes. Ordinary build cannot select a newer release.

## Clean checkout and restore

**Proposed bootstrap for the first implementation.** Commit the application manifest, the resolver lock and a deterministic conditional props file. Install its explicit import once in each participating project through the template or adoption command. A package's own buildTransitive targets arrive too late to bootstrap the very first restore of that package. Source generation runs later still.

```text
Add/update or explicit sync
  metadata → validate all heads → lock → conditional props
Fresh clone
  project sets head + target → imports props → NuGet restore for selected graph
  → validate resolved assets → CNG registration and permissions → compile → publish
```

The mapping below illustrates just the split library and Windows adapter. The generator emits the analogous Android condition and direct public reference for single-project heads. Set the proposed role and RID inputs before importing the file. Escape values as XML and validate identifiers. Emit versionless references with corresponding central version entries under central management.

```xml
<Project>
  <ItemGroup Condition="'$(RaviaAppRole)' == 'Library'">
    <PackageReference Include="Acme.BarcodeScanner" Version="[2.4.0]" />
  </ItemGroup>
  <ItemGroup Condition="'$(RaviaAppRole)' == 'App' And
      ('$(RuntimeIdentifier)' == 'win-x64' Or '$(RuntimeIdentifier)' == 'win-arm64')">
    <PackageReference Include="Acme.BarcodeScanner.Windows" Version="[2.4.0]" />
  </ItemGroup>
</Project>
```

Keep mappings app-relative and stable across machines. The resolver lock records schema/resolver versions, normalized input digest, public package identity and content hash, exact adapter IDs and versions per supported RID, entry points, scoped permissions and explicit overrides. Record only portable metadata for inactive targets. Use normal NuGet locks for restored transitive graphs. Distinguish declared compatibility from verified packages. Never copy a local cache path, timestamp, secret or current machine default into the lock.

When an author edits JSON directly, the proposed Ravia CLI build path runs sync before invoking restore. For direct IDE or dotnet builds, validate drift using a workspace-owned bootstrap available on a clean checkout. If mappings are missing or stale, stop with `ravia plugin restore` and the affected inputs. Never compile against stale selections. Exercise this with deleted obj/bin, no CLI on PATH for a synchronized checkout, and a second offline build with warm caches. Keep the existing application usable if an attempted update fails.

## Static registration

E owns [CNG](../../../../src/Ravia.App/Cng) and the CLI. D owns the [plugin contracts](../../../../src/Ravia/App/IRaviaPlugin.cs). Resolve each entry point to a public constructible IRaviaPlugin type in the selected adapter assembly. Emit a typed direct call once per configured builder before Build. No runtime type loading. Example generated statement for Windows ARM64:

```csharp
builder.UsePlugin(new global::Acme.Scanner.WindowsScannerPlugin());
```

Keep registration order deterministic. Validate explicit dependencies before ordering unrelated plugins by canonical ID. Reject a dependency cycle or two unrelated providers claiming the same service or view key. Preserve existing manual Use calls during migration. Where arbitrary manual code cannot be proved equivalent, provide explicit manual mode and diagnose duplicate activation. Apply explicit app overrides last. Test direct Run, builder, generated mobile entry points, split heads and test hosts.

## Diagnostics and negative tests

| Proposed code | Trigger | Required report |
|---|---|---|
| RAVPLG001 | Unknown or ambiguous ID | Candidate IDs, sources and correction |
| RAVPLG002 | Invalid metadata or schema | Package, version, field path and supported schema |
| RAVPLG003 | Dependency conflict | Both origins and requested versions or keys |
| RAVPLG004 | Missing required target | Plugin, RID, supported RIDs and optional/override choices |
| RAVPLG005 | Stale mapping | Input mismatch and exact sync command |
| RAVPLG006 | Invalid provider | Assembly, type and required public contract |

Machine reports include schema version, plugin ID, resolved version, target results, sources, permissions, file edits and diagnostics. Preserve the existing [add report](../../../../src/Ravia.Cli/Commands/AddCommand.cs) or version it. Test noninteractive exit status, no partial edits on errors and no writes on dry run. Validate search/info, list, add, update, remove, check, restore and author verification independently.

## Release fixture

Use a local feed with public, Windows, Android and Linux replacement packages. Record feed requests. A Windows ARM64 restore must not fetch the Android adapter. Delete the Linux replacement and check the required error, then the optional fallback. Change the registration symbol and verify compile failure. Remove the plugin and prove the last generated camera permission disappears while an app-authored one survives. Install the same plugin in a second app using central package management. Repeat with Camera, Audio and WebView and publish a trimmed consumer on each supported runner. Record measured evidence separately from simulated resolver tests.
