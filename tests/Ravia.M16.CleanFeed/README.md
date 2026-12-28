# M16 clean-feed styling fixture

These projects prove that an application can style a control it only knows from a NuGet package.
They are not part of `RaviaUi.slnx`, because they restore Ravia from a packed feed.
`tools/verify-nuget-m16-styles.sh` copies them outside the repository and builds them there.

| Project | Purpose |
|---|---|
| `Acme.StyledControls` | Control library. References only `Ravia` and `Ravia.Compiler`. The script adds `AcmeControls.cs` from `tests/Ravia.M16.FixtureLib` |
| `StyledConsumerApp` | Application with the Default, Glass and Compact design systems. Installs the library as a package |
| `StyledConsumerApp.Tests` | Headless tests against the packed runtime |

`AcmeStyleManifest.cs` is deliberately not copied. Its handwritten attributes would stop the packed
compiler from generating `RaviaStyleManifest.g.cs`, which is one of the things this fixture checks.
