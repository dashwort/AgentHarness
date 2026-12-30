using System.Collections.Immutable;
using AgentHarness.Enforcement.Tests.Support;
using AgentHarness.Architecture;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis;
using Xunit;

namespace AgentHarness.Enforcement.Tests.Readability;

public class ArchitectureTests
{
    [Theory]
    [InlineData("namespace AgentHarness.Ports; interface Sample {}", "AH007")]
    [InlineData("namespace AgentHarness.Ports; class Sample { string M() => System.IO.File.ReadAllText(\"x\"); }", "AH008")]
    public async Task ReportsViolation(string source, string rule)
    {
        Assert.Contains(await Analyze(source), diagnostic => diagnostic.Id == rule);
    }

    [Theory]
    [InlineData("class Bad { State Edit(State value) => value with { Stop = 3 }; }", true)]
    [InlineData("class Reader { int Read(State value) => value.Stop; }", false)]
    public async Task DetectsUnauthorizedStateReplacement(string body, bool invalid)
    {
        var state = CSharpSyntaxTree.ParseText("namespace AgentHarness.Domain; public record State(int Stop);");

        var code = CSharpSyntaxTree.ParseText("using AgentHarness.Domain; " + body);

        var result = await AnalyzeTrees("AgentHarness.Application", state, code);

        Assert.Equal(invalid, result.Any(d => d.Id == "ARH001"));
    }

    [Theory]
    [InlineData("name == BuiltinToolNames.ReadFile", true)]
    [InlineData("name is \"read_file\"", true)]
    [InlineData("role == Role.Read", false)]
    public async Task RequiresCapabilityBasedPolicy(string expression, bool invalid)
    {
        var contract = CSharpSyntaxTree.ParseText("""
            namespace AgentHarness.Domain;
            public static class BuiltinToolNames { public const string ReadFile = "read_file"; }
            public enum Role { Read, Write }
            """);

        var code = CSharpSyntaxTree.ParseText("using AgentHarness.Domain; namespace AgentHarness.Application; " +
            "class Policy { bool CanBatch(string name, Role role) => " + expression + "; }");

        var result = await AnalyzeTrees("AgentHarness.Application", contract, code);

        Assert.Equal(invalid, result.Any(d => d.Id == "ARH002"));
    }

    [Fact]
    public async Task RejectsOutboundImplementationInsideCore()
    {
        var port = CSharpSyntaxTree.ParseText("interface IStore {}", path: "Outbound/IStore.cs");

        var implementation = CSharpSyntaxTree.ParseText("class Store : IStore {}", path: "Application/Store.cs");

        var diagnostics = await AnalyzeTrees("AgentHarness.Application", port, implementation);

        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "AH009");
    }

    [Fact]
    public async Task AllowsInboundImplementationInsideCore()
    {
        var port = CSharpSyntaxTree.ParseText("interface IRun {}", path: "Inbound/IRun.cs");

        var implementation = CSharpSyntaxTree.ParseText("class Run : IRun {}", path: "Application/Run.cs");

        Assert.Empty(await AnalyzeTrees("AgentHarness.Application", port, implementation));
    }

    [Theory]
    [InlineData("namespace AgentHarness.Ports; interface ISample {}", "Outbound/ISample.cs")]
    [InlineData("namespace AgentHarness.Adapters.Tools; class Sample {}", "Tools/Files/Sample.cs")]
    public async Task AcceptsReadableCode(string source, string file)
    {
        Assert.Empty(await Analyze(source, file));
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string source, string file = "Sample.cs")
    {
        var tree = CSharpSyntaxTree.ParseText(source, path: file);

        string assembly = "AgentHarness.Ports";

        if (file.StartsWith("Tools/", StringComparison.Ordinal))
        {
            assembly = "AgentHarness.Adapters";
        }

        var diagnostics = await AnalyzeTrees(assembly, tree);

        return diagnostics;
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeTrees(string assembly, params SyntaxTree[] trees)
    {
        var compilation = CSharpCompilation.Create(assembly, trees,
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Assert.DoesNotContain(compilation.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);

        var analyzer = new ArchitectureAnalyzer();

        var analyzerOptions = new AnalyzerOptions([], new TestAnalyzerConfigOptionsProvider());

        var diagnostics = await compilation.WithAnalyzers([analyzer], analyzerOptions).GetAnalyzerDiagnosticsAsync();

        return diagnostics;
    }
}
