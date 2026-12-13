using Xunit;

// Several Ravia.Three settings are process-wide like their three.js counterparts (Object3D.DefaultUp,
// Object3D.DefaultMatrixAutoUpdate, Euler.DefaultOrder, ColorManagement.Enabled), and ported tests change them
// temporarily. Run the test classes one at a time so no test observes another test's temporary settings.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
