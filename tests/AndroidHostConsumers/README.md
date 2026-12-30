# Android host compatibility checks

Run from the repository root with the Android workload, SDK, NDK and arm64 Rust target used by the mobile gate. These checks use separate temporary build directories. Run them one at a time.

The validation plan expects the pre-split feed in `artifacts/nuget-previous` and the current feed from `make pack` in `artifacts/nuget`. Run all three probes with `make check-android-consumers PREVIOUS_FEED=artifacts/nuget-previous`. For a previous feed stored elsewhere, pass its path as `PREVIOUS_FEED`. To run the probes separately, use the commands below.

```sh
python3 -B tools/validation/cleanup.py gate -- python3 -B tests/AndroidHostConsumers/verify.py lean

python3 -B tools/validation/cleanup.py gate -- python3 -B tests/AndroidHostConsumers/verify.py pack

python3 -B tools/validation/cleanup.py gate -- python3 -B tests/AndroidHostConsumers/verify.py legacy \
  --previous-feed /path/to/previous-feed --feed /path/to/current-feed
```

**Lean** publishes an arm64 NativeAOT activity with a single project reference to Core. It checks the restore graph, assets, resolved compile references and signed APK and AAB for a playback or compatibility dependency. Both archives must contain one engine.

**Pack** directly packs the opt-in Audio plugin and compatibility host without the repository script's entry-project property. It checks dependency metadata and verifies the source build outputs remain untouched. It also evaluates the playback adapter's direct and SDK-added project references to confirm that only Android Core inherits the Three engine setting.

**Legacy** uses two complete local feeds built at the repository package version. Build the first from the last revision before the Android split and the second from the candidate. Each restore uses its own empty packages folder. NuGet resolves Ravia exclusively from that feed and external dependencies from the local NuGet cache. Populate external dependencies first by restoring the Android solution and publishing the mobile samples.

The check compares App and host dependency groups and uses strict .NET SDK API compatibility checks, including forwarded types. It builds a managed probe against the previous host, runs it, replaces its dependencies and runs the same executable again. The desktop CLR can exercise builder registration and type identity without starting Android. The updated source consumer uses only the App metapackage and publishes a CNG-generated activity with the current assemblies. Both archives must pass the mobile NativeAOT inspection.

Publishing does not exercise device behavior. On Android the generated activity checks the secure player's surface contract and displays synthetic NV12 color bars. Verify real hardware decoding, secure presentation, pause, resume, rotation and disposal separately on a supported device.
