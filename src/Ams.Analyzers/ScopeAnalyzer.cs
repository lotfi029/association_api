using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ams.Analyzers;

/// <summary>
/// AMS0002: errors on a member access resolving to <c>DbSet&lt;Employee&gt;</c> or
/// <c>DbSet&lt;Leave&gt;</c> (i.e. <c>dbContext.Employees</c> / <c>dbContext.Leaves</c>) inside a
/// method whose containing type implements a CQRS handler interface
/// (<c>BuildingBlocks.Messaging.ICommandHandler</c>/<c>IQueryHandler</c>, either arity), when that
/// method's body carries no invocation named <c>ApplyScope</c> or <c>EnsureInScopeAsync</c> (H8's
/// <c>ScopeGuard</c> helper for by-id write paths - see below).
/// <para>
/// <b>Why this exists, and why it is new here rather than ported.</b> Association's own
/// <c>ScopeExtensions.ApplyScope</c> is call-by-convention there too - nothing in its own
/// no-tests build stops a handler from forgetting it. In the WPF app a missed call leaks to one
/// desktop user. Behind this project's HTTP endpoint it leaks the whole workforce (CLAUDE.md's
/// "Business rules" section; see H8 in <c>HR-IDENTITY-MODULE-PLAN.md</c>). That asymmetry is what
/// justifies a build-breaking check that Association itself does not have.
/// </para>
/// <para>
/// <b>Matches by simple type name, not by a reference to <c>Hr.Domain.Employee</c>/<c>Leave</c>.</b>
/// This analyzer project cannot reference <c>Hr.Domain</c> (an analyzer is loaded into the compiler
/// of whatever project references it as an <c>Analyzer</c> item, never the reverse), so it pattern-
/// matches <c>DbSet&lt;T&gt;</c> where <c>T.Name</c> is exactly <c>"Employee"</c> or <c>"Leave"</c>.
/// This is a real, if narrow, risk of a false positive should an unrelated type of either name ever
/// appear in this solution - acceptable for a single-module codebase where both names are unique.
/// </para>
/// <para>
/// <b>A deliberate carve-out (e.g. <c>Leave.Cancel</c>, which must not call <c>ApplyScope</c> -
/// see H16) is suppressed with a standard Roslyn <c>#pragma warning disable AMS0002</c> or
/// <c>[SuppressMessage]</c>, with the reason recorded in <c>PROGRESS.md</c></b> so a bare
/// suppression does not read as an unexplained escape hatch.
/// </para>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ScopeAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AMS0002";

    private static readonly ImmutableHashSet<string> ScopedSetTypeNames = ImmutableHashSet.Create(
        "Employee", "Leave");

    // EnsureInScopeAsync added at H8: a write-path handler that needs a second, separately-
    // tracked fetch calls ScopeGuard.EnsureInScopeAsync (which itself calls ApplyScope, just in a
    // different method) rather than chaining ApplyScope inline - without this, that handler's own
    // unscoped second fetch would be a false positive, since scoping did happen, just one call
    // frame away. Matches AMS0001's H3 precedent (RequireAuthorization added as a second, real
    // gate the original design missed) rather than a loosening of the rule.
    private static readonly ImmutableHashSet<string> ScopeGateMethodNames = ImmutableHashSet.Create(
        "ApplyScope", "EnsureInScopeAsync");

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "Handler query over Employee/Leave must call ApplyScope",
        messageFormat: "'{0}' reads {1} inside a handler whose method body never calls ApplyScope - " +
                       "a Manager must not read outside their departments, even with an explicit id",
        category: "Design",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Every handler that queries Employee or Leave rows must narrow the result " +
                      "with ApplyScope, or an out-of-scope caller sees the whole workforce - " +
                      "CLAUDE.md's manager-scope rule, H8 in HR-IDENTITY-MODULE-PLAN.md.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSyntaxNodeAction(AnalyzeMemberAccess, SyntaxKind.SimpleMemberAccessExpression);
    }

    private static void AnalyzeMemberAccess(SyntaxNodeAnalysisContext context)
    {
        var memberAccess = (MemberAccessExpressionSyntax)context.Node;

        if (context.SemanticModel.GetSymbolInfo(memberAccess, context.CancellationToken).Symbol is not IPropertySymbol property)
        {
            return;
        }

        if (property.Type is not INamedTypeSymbol { Name: "DbSet" } dbSetType || dbSetType.TypeArguments.Length != 1)
        {
            return;
        }

        string elementTypeName = dbSetType.TypeArguments[0].Name;
        if (!ScopedSetTypeNames.Contains(elementTypeName))
        {
            return;
        }

        MethodDeclarationSyntax? containingMethod = memberAccess.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
        if (containingMethod is null || containingMethod.Body is null && containingMethod.ExpressionBody is null)
        {
            return;
        }

        if (!IsHandlerHandleAsyncMethod(containingMethod, context.SemanticModel, context.CancellationToken))
        {
            return;
        }

        SyntaxNode methodContent = (SyntaxNode?)containingMethod.Body ?? containingMethod.ExpressionBody!;
        if (CallsApplyScope(methodContent))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule, memberAccess.GetLocation(), containingMethod.Identifier.Text, $"DbSet<{elementTypeName}>"));
    }

    private static bool CallsApplyScope(SyntaxNode methodContent) =>
        methodContent.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Any(invocation => invocation.Expression switch
            {
                MemberAccessExpressionSyntax memberAccess => ScopeGateMethodNames.Contains(memberAccess.Name.Identifier.Text),
                IdentifierNameSyntax identifier => ScopeGateMethodNames.Contains(identifier.Identifier.Text),
                _ => false,
            });

    private static bool IsHandlerHandleAsyncMethod(
        MethodDeclarationSyntax method, SemanticModel semanticModel, System.Threading.CancellationToken cancellationToken)
    {
        ClassDeclarationSyntax? classDeclaration = method.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault();
        if (classDeclaration is null)
        {
            return false;
        }

        if (semanticModel.GetDeclaredSymbol(classDeclaration, cancellationToken) is not INamedTypeSymbol type)
        {
            return false;
        }

        return type.AllInterfaces.Any(i =>
            i.ContainingNamespace?.ToDisplayString() == "BuildingBlocks.Messaging" &&
            i.Name is "ICommandHandler" or "IQueryHandler");
    }
}
