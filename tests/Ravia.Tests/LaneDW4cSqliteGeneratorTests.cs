using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Ravia.Sqlite;
using Ravia.Sqlite.Generators;
using Xunit;

namespace Ravia.Tests;

public sealed class LaneDW4cSqliteGeneratorTests
{
    [Fact]
    public void MF5_Diagnostics_RSQL001_To_RSQL006_And_IncrementalCaching()
    {
        // RSQL001: non-partial, abstract, generic, non-partial outer class.
        RunExpectError("RSQL001", """
            using Ravia.Sqlite;
            namespace TestNs;
            [RaviaSqlRow]
            public readonly record struct NonPartialRow(long Id);
            """);

        RunExpectError("RSQL001", """
            using Ravia.Sqlite;
            namespace TestNs;
            public class NonPartialOuter
            {
                [RaviaSqlRow]
                public partial record struct InnerRow(long Id);
            }
            """);

        RunExpectError("RSQL001", """
            using Ravia.Sqlite;
            namespace TestNs;
            [RaviaSqlRow]
            public abstract partial class AbstractRow { public long Id { get; set; } }
            """);

        RunExpectError("RSQL001", """
            using Ravia.Sqlite;
            namespace TestNs;
            [RaviaSqlRow]
            public partial class GenericRow<T> { public long Id { get; set; } }
            """);

        RunExpectError("RSQL001", """
            using Ravia.Sqlite;
            namespace TestNs;
            [RaviaSqlRow]
            public ref partial struct RefStructRow { public long Id { get; set; } }
            """);

        RunExpectError("RSQL001", """
            using Ravia.Sqlite;
            namespace TestNs;
            public partial class GenericOuter<T>
            {
                [RaviaSqlRow]
                public partial record struct NestedInGeneric(long Id);
            }
            """);

        RunExpectError("RSQL001", """
            using Ravia.Sqlite;
            namespace TestNs;
            public partial interface IOuterContainer
            {
                [RaviaSqlRow]
                public partial record struct NestedInInterface(long Id);
            }
            """);

        RunExpectError("RSQL001", """
            using Ravia.Sqlite;
            namespace TestNs;
            public ref partial struct RefOuter
            {
                [RaviaSqlRow]
                public partial record struct NestedInRefStruct(long Id);
            }
            """);

        // RSQL002: no parameterless or primary ctor; ignored required member; ignored primary ctor param; required field.
        RunExpectError("RSQL002", """
            using Ravia.Sqlite;
            namespace TestNs;
            [RaviaSqlRow]
            public partial class RequiredFieldRow
            {
                public required long Id;
                public string Title { get; set; } = "";
            }
            """);

        RunExpectError("RSQL002", """
            using Ravia.Sqlite;
            namespace TestNs;
            public class BaseRequiredHide
            {
                public required long BaseId { get; init; }
            }
            [RaviaSqlRow]
            public partial class DerivedHidesRequired : BaseRequiredHide
            {
                public new long BaseId { get; set; }
            }
            """);

        RunExpectError("RSQL002", """
            using Ravia.Sqlite;
            namespace TestNs;
            public class BaseRequiredRow
            {
                [RaviaSqlIgnore]
                public required long BaseId { get; init; }
            }
            [RaviaSqlRow]
            public partial class DerivedIgnoredBaseRequiredRow : BaseRequiredRow
            {
                public string Name { get; set; } = "";
            }
            """);
        RunExpectError("RSQL002", """
            using Ravia.Sqlite;
            namespace TestNs;
            [RaviaSqlRow]
            public partial class NoCtorRow
            {
                public NoCtorRow(long id) => Id = id;
                public long Id { get; set; }
            }
            """);

        RunExpectError("RSQL002", """
            using Ravia.Sqlite;
            namespace TestNs;
            [RaviaSqlRow]
            public partial class IgnoredRequiredRow
            {
                [RaviaSqlIgnore]
                public required long Id { get; init; }
                public string Name { get; set; } = "";
            }
            """);

        RunExpectError("RSQL002", """
            using Ravia.Sqlite;
            namespace TestNs;
            [RaviaSqlRow]
            public readonly partial record struct IgnoredPrimaryParam([RaviaSqlIgnore] long Id, string Title);
            """);

        // RSQL003: unsupported property/parameter type (decimal / Uri).
        RunExpectError("RSQL003", """
            using System;
            using Ravia.Sqlite;
            namespace TestNs;
            [RaviaSqlRow]
            public readonly partial record struct UnsupportedTypeRow(long Id, Uri Website);
            """);

        // RSQL004: ASCII case-insensitive duplicate column name collision ("id" vs "ID").
        RunExpectError("RSQL004", """
            using Ravia.Sqlite;
            namespace TestNs;
            [RaviaSqlRow]
            public readonly partial record struct DuplicateColRow(
                [RaviaSqlColumn("id")] long FirstId,
                [RaviaSqlColumn("ID")] long SecondId);
            """);

        // RSQL005: zero mapped columns.
        RunExpectError("RSQL005", """
            using Ravia.Sqlite;
            namespace TestNs;
            [RaviaSqlRow]
            public partial class EmptyRow
            {
                [RaviaSqlIgnore]
                public long Hidden { get; set; }
            }
            """);

        // RSQL006: [RaviaSqlRow] inside .ravia @code block emits RSQL006, while UI markup text / comments do NOT false-positive.
        var badRazor = new InMemoryAdditionalText(
            "Page.ravia",
            """
            <Col>
                <Text>Documentation mentions [RaviaSqlRow] safely in markup</Text>
            </Col>
            @code {
                // Comment mentioning [RaviaSqlRow] is ignored
                private const string Info = "[RaviaSqlRow]";
                [RaviaSqlRow]
                public readonly partial record struct BadInlineRow(long Id);
            }
            """);

        (ImmutableArray<Diagnostic> razorDiags, _) = RunGenerator("namespace TestNs;", [badRazor]);
        Diagnostic[] rsql006 = razorDiags.Where(static d => d.Id == "RSQL006").ToArray();
        Assert.Single(rsql006);

        // Markup-only mention, Razor comments, escaped @@code, and verbatim/raw interpolated strings emit 0 diagnostics.
        var cleanRazor = new InMemoryAdditionalText(
            "Clean.ravia",
            """"
            @* @code { [RaviaSqlRow] public partial record struct CommentedOut(long Id); } *@
            <Col>
                <Text>Live [RaviaSqlRow] showcase and @@code { [RaviaSqlRow] }</Text>
            </Col>
            @code {
                // [RaviaSqlRow] in comment only
                private string _label = "[RaviaSqlRow]";
                private string _interp = @$"escaped ""{{ [RaviaSqlRow] }}""";
                private string _raw = $$"""[RaviaSqlRow]""";
                private int _chained = map["k"][RaviaSqlRow];
            }
            """");

        (ImmutableArray<Diagnostic> cleanDiags, _) = RunGenerator("namespace TestNs;", [cleanRazor]);
        Assert.Empty(cleanDiags);

        // Multi-attribute lists, attribute target specifiers, comments, and @-escaped identifiers inside @code emit RSQL006.
        var trickyRazor = new InMemoryAdditionalText(
            "Tricky.ravia",
            """
            @code {
                [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto), RaviaSqlRow]
                public partial struct Row1(long Id);

                [type: /* comment */ @RaviaSqlRow]
                public partial struct Row2(long Id);

                [global::Ravia.Sqlite.RaviaSqlRowAttribute]
                public partial struct Row3(long Id);
            }
            """);

        (ImmutableArray<Diagnostic> trickyDiags, _) = RunGenerator("namespace TestNs;", [trickyRazor]);
        Assert.Equal(3, trickyDiags.Count(static d => d.Id == "RSQL006"));
    }

    [Fact]
    public void Generator_NestedTypes_PositionalRecord_SnakeCase_And_IncrementalCaching()
    {
        const string source = """
            using Ravia.Sqlite;
            namespace DemoApp;

            public partial class PageA
            {
                [RaviaSqlRow]
                public readonly partial record struct Row(
                    long Id,
                    [RaviaSqlColumn("custom_title")] string Title,
                    long UpdatedMs);
            }

            public partial class PageB
            {
                [RaviaSqlRow]
                public partial class Row
                {
                    public required long Id { get; init; }
                    public string DisplayName { get; init; } = string.Empty;
                }
            }
            """;

        CSharpCompilation compilation = CreateCompilation(source);
        var generator = new SqliteRowGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation outputComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);

        ImmutableArray<Diagnostic> compileErrors = outputComp.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        Assert.Empty(compileErrors);

        GeneratorDriverRunResult run1 = driver.GetRunResult();
        Assert.Equal(2, run1.GeneratedTrees.Length);
        string[] hints = run1.GeneratedTrees.Select(static t => Path.GetFileName(t.FilePath)).ToArray();
        Assert.Contains("DemoApp_PageA_Row.RaviaSqlRow.g.cs", hints);
        Assert.Contains("DemoApp_PageB_Row.RaviaSqlRow.g.cs", hints);

        // Explicit [RaviaSqlColumn("custom_title")] must NOT emit snake_case fallback, whereas UpdatedMs emits both.
        string pageASrc = run1.GeneratedTrees.Single(static t => t.FilePath.EndsWith("DemoApp_PageA_Row.RaviaSqlRow.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("GetRequiredOrdinal(\"custom_title\"u8);", pageASrc, StringComparison.Ordinal);
        Assert.Contains("GetRequiredOrdinal(\"UpdatedMs\"u8, \"updated_ms\"u8);", pageASrc, StringComparison.Ordinal);

        // Unrelated syntax tree addition reuses cached incremental outputs (MF-5 TrackedOutputSteps assertion).
        CSharpCompilation updatedComp = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace DemoApp { public sealed class Unrelated {} }"));
        driver = driver.RunGenerators(updatedComp);
        GeneratorDriverRunResult run2 = driver.GetRunResult();
        Assert.Empty(run2.Diagnostics);
        Assert.Equal(2, run2.GeneratedTrees.Length);

        GeneratorRunResult genRun2 = run2.Results[0];
        Assert.NotEmpty(genRun2.TrackedOutputSteps);
        foreach (KeyValuePair<string, ImmutableArray<IncrementalGeneratorRunStep>> stepGroup in genRun2.TrackedOutputSteps)
        {
            foreach (IncrementalGeneratorRunStep step in stepGroup.Value)
            {
                foreach ((object Value, IncrementalStepRunReason Reason) output in step.Outputs)
                {
                    Assert.True(
                        output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                        $"Expected Cached or Unchanged output step in '{stepGroup.Key}', got {output.Reason}.");
                }
            }
        }
    }

    [Fact]
    public void Round1_Generator_InheritedRequired_MultiPartPartial_KeywordIdentifiers_And_SnakeCaseCollision()
    {
        const string part1 = """
            using Ravia.Sqlite;
            namespace DemoApp;

            public class BaseEntity
            {
                public required long BaseId { get; init; }
                public string? SharedNote { get; set; }
            }

            [RaviaSqlRow]
            public partial class DerivedEntity : BaseEntity
            {
                public required string Title { get; init; }
            }

            public readonly partial record struct SplitRecord(long Id, string Label);

            [RaviaSqlRow]
            public partial class @event
            {
                public required long @default { get; init; }
                public string @params { get; set; } = string.Empty;
            }

            public record BasePositional([property: RaviaSqlColumn("base_id")] long Id);

            [RaviaSqlRow]
            public partial record DerivedPositional(long Id, string Label) : BasePositional(Id);

            [RaviaSqlRow]
            public partial class ProtectedInitRow
            {
                public long Id { get; protected init; }
                public string Note { get; private protected init; } = string.Empty;
            }

            [RaviaSqlRow]
            public partial class SnakeCollisionRow
            {
                public long UserId { get; init; }
                [RaviaSqlColumn("user_id")]
                public long LegacyUserId { get; init; }
            }
            """;

        const string part2 = """
            using Ravia.Sqlite;
            namespace DemoApp;

            [RaviaSqlRow]
            public partial record struct SplitRecord;
            """;

        CSharpCompilation compilation = CreateCompilation(part1)
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(part2));

        var generator = new SqliteRowGenerator();
        var cleanRazor = new InMemoryAdditionalText("View.ravia", "<Text>ok</Text>");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: [cleanRazor],
            driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation outputComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);

        ImmutableArray<Diagnostic> compileErrors = outputComp.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        Assert.Empty(compileErrors);

        GeneratorDriverRunResult run1 = driver.GetRunResult();
        Assert.Equal(6, run1.GeneratedTrees.Length);

        string derivedPosSrc = run1.GeneratedTrees.Single(static t => t.FilePath.EndsWith("DemoApp_DerivedPositional.RaviaSqlRow.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("GetRequiredOrdinal(\"base_id\"u8);", derivedPosSrc, StringComparison.Ordinal);
        Assert.Contains("new DerivedPositional(", derivedPosSrc, StringComparison.Ordinal);

        string protInitSrc = run1.GeneratedTrees.Single(static t => t.FilePath.EndsWith("DemoApp_ProtectedInitRow.RaviaSqlRow.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("Id = reader.GetInt64(ordinals[0]),", protInitSrc, StringComparison.Ordinal);

        string derivedSrc = run1.GeneratedTrees.Single(static t => t.FilePath.EndsWith("DemoApp_DerivedEntity.RaviaSqlRow.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("BaseId = ", derivedSrc, StringComparison.Ordinal);
        Assert.Contains("SharedNote = ", derivedSrc, StringComparison.Ordinal);
        Assert.Contains("Title = ", derivedSrc, StringComparison.Ordinal);

        string splitSrc = run1.GeneratedTrees.Single(static t => t.FilePath.EndsWith("DemoApp_SplitRecord.RaviaSqlRow.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("readonly partial record struct SplitRecord", splitSrc, StringComparison.Ordinal);
        Assert.Contains("new SplitRecord(", splitSrc, StringComparison.Ordinal);

        string keywordSrc = run1.GeneratedTrees.Single(static t => t.FilePath.EndsWith("DemoApp_event.RaviaSqlRow.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("partial class @event : global::Ravia.Sqlite.ISqlRowReader<@event>", keywordSrc, StringComparison.Ordinal);
        Assert.Contains("@default = ", keywordSrc, StringComparison.Ordinal);
        Assert.Contains("@params = ", keywordSrc, StringComparison.Ordinal);

        // SnakeCollisionRow: UserId must NOT emit "user_id" fallback because LegacyUserId claims "user_id".
        string collisionSrc = run1.GeneratedTrees.Single(static t => t.FilePath.EndsWith("DemoApp_SnakeCollisionRow.RaviaSqlRow.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("GetRequiredOrdinal(\"UserId\"u8);", collisionSrc, StringComparison.Ordinal);
        Assert.Contains("GetRequiredOrdinal(\"user_id\"u8);", collisionSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("GetRequiredOrdinal(\"UserId\"u8, \"user_id\"u8);", collisionSrc, StringComparison.Ordinal);
    }

    [Fact]
    public void EdgeCases_AllEnumTypes_GlobalNamespace_EscapedColumnLiterals_And_ModelInequality()
    {
        RunExpectError("RSQL001", """
            using Ravia.Sqlite;
            [RaviaSqlRow]
            public static partial class StaticRow { public static long Id { get; set; } }
            """);

        RunExpectError("RSQL002", """
            using Ravia.Sqlite;
            [RaviaSqlRow]
            public partial record struct EmptyColParam([RaviaSqlColumn("   ")] long Id);
            """);

        RunExpectError("RSQL002", """
            using Ravia.Sqlite;
            [RaviaSqlRow]
            public partial class EmptyColProp
            {
                [RaviaSqlColumn("   ")]
                public long Id { get; set; }
            }
            """);

        const string sourceV1 = """
            using System;
            using Ravia.Sqlite;

            public enum EByte : byte { A = 1 }
            public enum ESByte : sbyte { A = -1 }
            public enum EShort : short { A = -2 }
            public enum EUShort : ushort { A = 2 }
            public enum EInt : int { A = -3 }
            public enum EUInt : uint { A = 3 }
            public enum ELong : long { A = -4 }
            public enum EULong : ulong { A = 4 }

            [RaviaSqlRow]
            public readonly partial struct GlobalAllEnumsRow
            {
                [RaviaSqlColumn("col\"q\\t\t\r\n")]
                public EByte B { get; init; }
                public ESByte? Sb { get; init; }
                public EShort S { get; init; }
                public EUShort? Us { get; init; }
                public EInt I { get; init; }
                public EUInt? Ui { get; init; }
                public ELong L { get; init; }
                public EULong? Ul { get; init; }
                public byte[] Raw { get; init; }
                public DateTimeOffset Dt { get; init; }
                public Guid Gid { get; init; }
            }

            [RaviaSqlRow]
            public partial record class ClassRecordRow(long Id, string Name);
            """;

        const string sourceV2 = """
            using System;
            using Ravia.Sqlite;

            public enum EByte : byte { A = 1 }
            public enum ESByte : sbyte { A = -1 }
            public enum EShort : short { A = -2 }
            public enum EUShort : ushort { A = 2 }
            public enum EInt : int { A = -3 }
            public enum EUInt : uint { A = 3 }
            public enum ELong : long { A = -4 }
            public enum EULong : ulong { A = 4 }

            [RaviaSqlRow]
            public readonly partial struct GlobalAllEnumsRow
            {
                [RaviaSqlColumn("col_v2")]
                public EByte B { get; init; }
                public ESByte? Sb { get; init; }
                public EShort S { get; init; }
                public EUShort? Us { get; init; }
                public EInt I { get; init; }
                public EUInt? Ui { get; init; }
                public ELong L { get; init; }
                public EULong? Ul { get; init; }
                public byte[] Raw { get; init; }
                public DateTimeOffset Dt { get; init; }
                public Guid Gid { get; init; }
            }

            [RaviaSqlRow]
            public partial record class ClassRecordRow(long Id, string? Name);
            """;

        CSharpCompilation comp1 = CreateCompilation(sourceV1);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new SqliteRowGenerator().AsSourceGenerator()],
            driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out Compilation out1, out ImmutableArray<Diagnostic> diags1);
        Assert.Empty(diags1);
        Assert.Empty(out1.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        // Second incremental run with modified column name + nullability exercises model inequality paths.
        CSharpCompilation comp2 = CreateCompilation(sourceV2);
        driver = driver.RunGeneratorsAndUpdateCompilation(comp2, out Compilation out2, out ImmutableArray<Diagnostic> diags2);
        Assert.Empty(diags2);
        Assert.Empty(out2.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal(2, driver.GetRunResult().GeneratedTrees.Length);
    }

    private static void RunExpectError(string expectedId, string source)
    {
        (ImmutableArray<Diagnostic> diags, _) = RunGenerator(source);
        Assert.Contains(diags, d => d.Id == expectedId && d.Severity == DiagnosticSeverity.Error);
    }

    private static (ImmutableArray<Diagnostic> Diagnostics, GeneratorDriverRunResult Result) RunGenerator(
        string source,
        IEnumerable<AdditionalText>? additionalTexts = null)
    {
        CSharpCompilation compilation = CreateCompilation(source);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new SqliteRowGenerator().AsSourceGenerator()],
            additionalTexts: additionalTexts ?? Array.Empty<AdditionalText>());
        driver = driver.RunGenerators(compilation);
        GeneratorDriverRunResult result = driver.GetRunResult();
        return (result.Diagnostics, result);
    }

    private static CSharpCompilation CreateCompilation(string source)
    {
        var refs = new List<MetadataReference>();
        foreach (string path in ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator))
        {
            if (!string.IsNullOrEmpty(path))
            {
                refs.Add(MetadataReference.CreateFromFile(path));
            }
        }

        refs.Add(MetadataReference.CreateFromFile(typeof(RaviaSqlRowAttribute).Assembly.Location));

        return CSharpCompilation.Create(
            assemblyName: "RaviaSqliteGenTests",
            syntaxTrees: [CSharpSyntaxTree.ParseText(source)],
            references: refs,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
    }

    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(content, Encoding.UTF8);
    }
}
