using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AgentHarness.Architecture;

/// <summary>Checks AgentHarness port, folder and dependency boundaries.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ArchitectureAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor StateOwner = Rule("ARH001", "Apply a session fact through SessionTransitions instead of replacing State in '{0}'");

    private static readonly DiagnosticDescriptor ToolPolicy = Rule("ARH002", "Use trusted registration metadata to route '{0}' in generic execution policy");

    private static readonly DiagnosticDescriptor Placement = Rule("AH007", "Place '{0}' under {1}");
    private static readonly DiagnosticDescriptor Dependency = Rule("AH008", "Move '{0}' behind an outbound port in Core and implement it in Adapters");

    private static readonly DiagnosticDescriptor OutboundPort = Rule("AH009", "Implement outbound port '{0}' in Adapters instead of Core");
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Placement, Dependency, OutboundPort, StateOwner, ToolPolicy];

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

        context.EnableConcurrentExecution();

        context.RegisterSyntaxNodeAction(CheckPlacement, SyntaxKind.ClassDeclaration, SyntaxKind.StructDeclaration,
            SyntaxKind.InterfaceDeclaration, SyntaxKind.EnumDeclaration, SyntaxKind.RecordDeclaration,
            SyntaxKind.RecordStructDeclaration);

        context.RegisterSyntaxNodeAction(CheckState, SyntaxKind.WithExpression, SyntaxKind.ObjectCreationExpression,
            SyntaxKind.ImplicitObjectCreationExpression);

        context.RegisterCompilationStartAction(RegisterCoreChecks);
    }

    private static void CheckState(SyntaxNodeAnalysisContext context)
    {
        var type = context.SemanticModel.GetTypeInfo(context.Node, context.CancellationToken).Type;

        if (type?.ToDisplayString() != "AgentHarness.Domain.State")
        {
            return;
        }

        var owner = context.ContainingSymbol?.ContainingType?.ToDisplayString();

        if (owner is "AgentHarness.Domain.SessionTransitions" or "AgentHarness.Domain.SessionRecovery" or "AgentHarness.Domain.UsageLedger")
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(StateOwner, context.Node.GetLocation(), owner));
    }

    private static void CheckPlacement(SyntaxNodeAnalysisContext context)
    {
        var type = (BaseTypeDeclarationSyntax)context.Node;

        CheckFolder(context, type, type.Identifier.ValueText);
    }

    private static DiagnosticDescriptor Rule(string id, string message)
    {
        var result = new DiagnosticDescriptor(id, message, message, "Readability", DiagnosticSeverity.Error, true);

        return result;
    }

    private static void CheckFolder(SyntaxNodeAnalysisContext context, BaseTypeDeclarationSyntax type, string name)
    {
        string? project = context.Compilation.AssemblyName;

        string folder = ProjectFolder(context, type.SyntaxTree);

        string[] allowed = project switch
        {
            "AgentHarness.Ports" when type is InterfaceDeclarationSyntax => ["Inbound/", "Outbound/"],
            "AgentHarness.Adapters" => ["Models/", "CodeExecution/", "Security/", "Tools/", "SessionStorage/", "SkillCatalog/"],
            _ => []
        };

        if (allowed.Length > 0 && !allowed.Any(prefix => folder.StartsWith(prefix, StringComparison.Ordinal)))
        {
            string destinations = string.Join(" or ", allowed);

            context.ReportDiagnostic(Diagnostic.Create(Placement, type.Identifier.GetLocation(), name, destinations));

        }
    }

    private static string ProjectFolder(SyntaxNodeAnalysisContext context, SyntaxTree tree)
    {
        string path = tree.FilePath.Replace('\\', '/');

        context.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.ProjectDir", out var root);

        if (root != null && path.StartsWith(root.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            path = path.Substring(root.Length);

        }

        var result = path.Substring(0, path.LastIndexOf('/') + 1);

        return result;
    }

    private static void RegisterCoreChecks(CompilationStartAnalysisContext context)
    {
        if (context.Compilation.AssemblyName is "AgentHarness.Application" or "AgentHarness.Domain")
        {
            var names = context.Compilation.GetTypeByMetadataName("AgentHarness.Domain.BuiltinToolNames");

            var reserved = names?.GetMembers().OfType<IFieldSymbol>().Select(f => f.ConstantValue)
                .OfType<string>().ToImmutableHashSet(StringComparer.Ordinal);

            if (reserved != null)
            {
                context.RegisterSyntaxNodeAction(node => CheckToolName(node, reserved),
                    SyntaxKind.IdentifierName, SyntaxKind.StringLiteralExpression);
            }
        }

        if (context.Compilation.AssemblyName is "AgentHarness.Domain" or "AgentHarness.Application" or "AgentHarness.Ports")
        {
            context.RegisterSyntaxNodeAction(CheckDependency, SyntaxKind.IdentifierName, SyntaxKind.GenericName);

            context.RegisterSyntaxNodeAction(CheckPortImplementation, SyntaxKind.SimpleBaseType);

        }
    }

    private static void CheckToolName(SyntaxNodeAnalysisContext context, ImmutableHashSet<string> reserved)
    {
        string? owner = context.ContainingSymbol?.ContainingType?.ToDisplayString();

        bool planning = owner is "AgentHarness.Application.PlanTool" or "AgentHarness.Application.TaskPlans" or "AgentHarness.Application.PlanCoordinator";

        bool mapping = owner is "AgentHarness.Domain.BuiltinToolNames" or "AgentHarness.Application.ContextManager";

        if (planning || mapping)
        {
            return;
        }

        var value = context.SemanticModel.GetConstantValue(context.Node, context.CancellationToken);

        if (value.HasValue && value.Value is string name && reserved.Contains(name))
        {
            context.ReportDiagnostic(Diagnostic.Create(ToolPolicy, context.Node.GetLocation(), name));
        }
    }

    private static void CheckPortImplementation(SyntaxNodeAnalysisContext context)
    {
        var baseType = (SimpleBaseTypeSyntax)context.Node;

        if (baseType.Parent?.Parent is InterfaceDeclarationSyntax)
        {
            return;
        }

        var contract = context.SemanticModel.GetTypeInfo(baseType.Type, context.CancellationToken).Type;

        if (contract?.TypeKind != TypeKind.Interface)
        {
            return;

        }

        if (contract.ContainingNamespace.ToDisplayString() == "AgentHarness.Ports.Outbound")
        {
            context.ReportDiagnostic(Diagnostic.Create(OutboundPort, baseType.GetLocation(), contract.Name));

            return;
        }

        foreach (var declaration in contract.DeclaringSyntaxReferences)
        {
            string folder = ProjectFolder(context, declaration.SyntaxTree);

            if (folder.StartsWith("Outbound/", StringComparison.Ordinal))
            {
                context.ReportDiagnostic(Diagnostic.Create(OutboundPort, baseType.GetLocation(), contract.Name));

            }
        }
    }

    private static void CheckDependency(SyntaxNodeAnalysisContext context)
    {
        var symbol = context.SemanticModel.GetSymbolInfo(context.Node, context.CancellationToken).Symbol;

        var type = symbol as INamedTypeSymbol ?? symbol?.ContainingType;

        string? name = type?.ToDisplayString();

        string[] forbidden = ["System.IO.File", "System.IO.Directory", "System.IO.FileInfo", "System.IO.DirectoryInfo",
            "System.IO.FileStream", "System.Net.Http.HttpClient", "System.Diagnostics.Process", "System.Net.Sockets.Socket"];

        if (type != null && name != null && forbidden.Contains(name))
        {
            context.ReportDiagnostic(Diagnostic.Create(Dependency, context.Node.GetLocation(), type.Name));

        }
    }
}
