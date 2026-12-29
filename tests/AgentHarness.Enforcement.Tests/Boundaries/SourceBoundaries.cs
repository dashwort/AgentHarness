using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;

namespace AgentHarness.Enforcement.Tests.Boundaries;

internal static class SourceBoundaries
{
    internal static string[] FindDependencies(IEnumerable<(string Layer, string Text)> sources,
        string from, string forbidden)
    {
        var trees = sources.Select(source => (source.Layer, Tree: CSharpSyntaxTree.ParseText(source.Text))).ToArray();

        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));

        var compilation = CSharpCompilation.Create("BoundaryCheck", trees.Select(item => item.Tree), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var forbiddenTrees = trees.Where(item => item.Layer == forbidden).Select(item => item.Tree).ToHashSet();

        var violations = new List<string>();

        foreach (var item in trees.Where(item => item.Layer == from))
        {
            var model = compilation.GetSemanticModel(item.Tree);

            foreach (var name in item.Tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>())
            {
                var symbol = model.GetSymbolInfo(name).Symbol;

                var type = symbol as INamedTypeSymbol ?? symbol?.ContainingType;

                if (type?.DeclaringSyntaxReferences.Any(reference => forbiddenTrees.Contains(reference.SyntaxTree)) == true)
                {
                    violations.Add(type.ToDisplayString());
                }
            }
        }

        var result = violations.Distinct().Order().ToArray();

        return result;
    }
}
