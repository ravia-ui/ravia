namespace Ravia.Tests;

public sealed partial class LaneEM9c1PluginResolutionTests
{
    internal static void CreateSplitPerOsWorkspace(string rootDir, bool includeLinux)
    {
        string sharedDir = Path.Combine(rootDir, "MyApp.Shared");
        string winDir = Path.Combine(rootDir, "MyApp.Windows");
        string androidDir = Path.Combine(rootDir, "MyApp.Android");
        string macDir = Path.Combine(rootDir, "MyApp.MacOS");
        Directory.CreateDirectory(sharedDir);
        Directory.CreateDirectory(winDir);
        Directory.CreateDirectory(androidDir);
        Directory.CreateDirectory(macDir);

        File.WriteAllText(Path.Combine(sharedDir, "MyApp.Shared.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaAppRole>Library</RaviaAppRole>
                <RaviaVersion>0.1.0-alpha.6</RaviaVersion>
              </PropertyGroup>
              <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
            </Project>
            """);

        File.WriteAllText(Path.Combine(winDir, "MyApp.Windows.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaAppRole>App</RaviaAppRole>
                <RaviaDesktopHost>Windows</RaviaDesktopHost>
              </PropertyGroup>
              <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
              <ItemGroup>
                <ProjectReference Include="../MyApp.Shared/MyApp.Shared.csproj" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(androidDir, "MyApp.Android.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0-android</TargetFramework>
                <RaviaAppRole>App</RaviaAppRole>
              </PropertyGroup>
              <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
              <ItemGroup>
                <ProjectReference Include="../MyApp.Shared/MyApp.Shared.csproj" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(macDir, "MyApp.MacOS.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaAppRole>App</RaviaAppRole>
                <RaviaDesktopHost>MacOS</RaviaDesktopHost>
              </PropertyGroup>
              <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
              <ItemGroup>
                <ProjectReference Include="../MyApp.Shared/MyApp.Shared.csproj" />
              </ItemGroup>
            </Project>
            """);

        string linuxProjEntry = string.Empty;
        if (includeLinux)
        {
            string linuxDir = Path.Combine(rootDir, "MyApp.Linux");
            Directory.CreateDirectory(linuxDir);
            File.WriteAllText(Path.Combine(linuxDir, "MyApp.Linux.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <RaviaAppRole>App</RaviaAppRole>
                    <RaviaDesktopHost>Linux</RaviaDesktopHost>
                  </PropertyGroup>
                  <Import Project="../ravia.plugins.generated.props" Condition="Exists('../ravia.plugins.generated.props')" />
                  <ItemGroup>
                    <ProjectReference Include="../MyApp.Shared/MyApp.Shared.csproj" />
                  </ItemGroup>
                </Project>
                """);
            linuxProjEntry = "\n  <Project Path=\"MyApp.Linux/MyApp.Linux.csproj\" />";
        }

        File.WriteAllText(Path.Combine(rootDir, "MyApp.slnx"), $"""
            <Solution>
              <Project Path="MyApp.Shared/MyApp.Shared.csproj" />
              <Project Path="MyApp.Windows/MyApp.Windows.csproj" />
              <Project Path="MyApp.Android/MyApp.Android.csproj" />
              <Project Path="MyApp.MacOS/MyApp.MacOS.csproj" />{linuxProjEntry}
            </Solution>
            """);
    }
}
