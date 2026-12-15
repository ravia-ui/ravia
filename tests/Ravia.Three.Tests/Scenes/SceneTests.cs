// Ported from three.js r186 (test/unit/src/scenes/Scene.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing, isScene. Ravia additions: defaults and Copy/Clone (plan A9).

using Xunit;

namespace Ravia.Three.Tests.Scenes;

public sealed class SceneTests
{
    [Fact]
    public void Defaults()
    {
        var scene = new Scene();
        Assert.Equal("Scene", scene.Type);
        Assert.Null(scene.Background);
        Assert.Equal(0, scene.BackgroundBlurriness);
        Assert.Equal(1, scene.BackgroundIntensity);
        Assert.Equal(new Euler(), scene.BackgroundRotation);
        Assert.Equal(1, scene.EnvironmentIntensity);
        Assert.Equal(new Euler(), scene.EnvironmentRotation);
    }

    [Fact]
    public void CopyAndClone()
    {
        var scene = new Scene
        {
            Background = new Color(0xff8800),
            BackgroundBlurriness = 0.5f,
            BackgroundIntensity = 0.25f,
            EnvironmentIntensity = 2,
            Name = "world",
        };
        scene.BackgroundRotation.Y = 1;
        scene.EnvironmentRotation = (0.1f, 0.2f, 0.3f);
        scene.Add(new Group());

        Scene clone = scene.Clone();
        Assert.Equal(scene.Background, clone.Background);
        Assert.Equal(0.5f, clone.BackgroundBlurriness);
        Assert.Equal(0.25f, clone.BackgroundIntensity);
        Assert.Equal(2, clone.EnvironmentIntensity);
        Assert.Equal(scene.BackgroundRotation, clone.BackgroundRotation);
        Assert.Equal(scene.EnvironmentRotation, clone.EnvironmentRotation);
        Assert.Equal("world", clone.Name);
        Assert.IsType<Group>(clone.Children[0]);

        // A null source background keeps the target's (three.js only copies non-null backgrounds).
        var target = new Scene { Background = new Color(0x112233) };
        target.Copy(new Scene());
        Assert.Equal(new Color(0x112233), target.Background?.Color);
    }
}
