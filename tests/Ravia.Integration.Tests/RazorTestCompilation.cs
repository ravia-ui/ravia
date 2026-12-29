using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Ravia.Integration.Tests;

/// <summary>The base compilation of <c>RazorParserTests</c> in Ravia.Compiler.Tests, for the generator cases that also run <c>dotnet build</c>.</summary>
internal static class RazorTestCompilation
{
    internal static CSharpCompilation Create(params SyntaxTree[] extraTrees)
    {
        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(FrameArena).Assembly.Location),
        };

        string runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string sysRuntime = Path.Combine(runtimeDir, "System.Runtime.dll");
        if (File.Exists(sysRuntime))
        {
            refs.Add(MetadataReference.CreateFromFile(sysRuntime));
        }

        string sysCollections = Path.Combine(runtimeDir, "System.Collections.dll");
        if (File.Exists(sysCollections))
        {
            refs.Add(MetadataReference.CreateFromFile(sysCollections));
        }

        string sysComponentModel = Path.Combine(runtimeDir, "System.ComponentModel.dll");
        if (File.Exists(sysComponentModel))
        {
            refs.Add(MetadataReference.CreateFromFile(sysComponentModel));
        }

        string sysObjectModel = Path.Combine(runtimeDir, "System.ObjectModel.dll");
        if (File.Exists(sysObjectModel))
        {
            refs.Add(MetadataReference.CreateFromFile(sysObjectModel));
        }

        return CSharpCompilation.Create(
            assemblyName: "TestRazorAssembly",
            syntaxTrees: extraTrees,
            references: refs,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));
    }
}
