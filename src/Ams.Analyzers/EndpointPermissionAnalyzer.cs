using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ams.Analyzers;

/// <summary>
/// AMS0001: errors on a route-mapping call (<c>MapGet</c>/<c>MapPost</c>/<c>MapPut</c>/
/// <c>MapDelete</c>/<c>MapPatch</c>/<c>MapMethods</c>, resolved to a symbol in a
/// <c>Microsoft.AspNetCore.*</c> namespace) inside a class implementing
/// <c>BuildingBlocks.Web.IEndpoint</c> whose fluent chain carries none of
/// <c>.RequirePermission(...)</c>, ASP.NET Core's own bare <c>.RequireAuthorization()</c> (added
/// H3 - the self-service case: authenticated, no specific permission checked), or
/// <c>.AllowAnonymous()</c>.
/// <para>
/// This project's authorization boundary is the ENDPOINT, not the handler (CLAUDE.md rule:
/// "Authorization order: route claims (403) -&gt; scope decorator (404) -&gt; aggregate state
/// (409)"; <c>adding-a-module.md</c>'s wiring checklist step 8: "gated with
/// <c>.RequirePermission(&lt;Module&gt;Permissions.X)</c>"). That is a deliberate divergence from
/// Association's own <c>AMS0001</c> (<c>HandlerPermissionAnalyzer</c>), which checks
/// <c>[RequiresPermission]</c>/<c>[AllowAnonymousOperation]</c> on the HANDLER, because this
/// architecture has no handler-level permission attribute or decorator at all — the CQRS pipeline
/// here is Validation -&gt; Logging -&gt; DomainEventDispatch, nothing else. Keeping the same
/// diagnostic id under a different check would be confusing; this reuses the id anyway because it
/// is the SAME rule ("every publicly reachable operation must declare who may call it") applied at
/// the boundary that actually enforces it in this codebase.
/// </para>
/// <para>
/// <b>Detection is syntactic, not a full data-flow analysis</b>: it looks for
/// <c>.RequirePermission(...)</c>/<c>.AllowAnonymous()</c> chained directly off the same
/// <c>Map*(...)</c> invocation, which is the only shape every endpoint in this codebase uses (see
/// any file under <c>Hr.Infrastructure/Endpoints/</c>). A route-mapping call whose builder is
/// stored in a local and gated in a later, separate statement will not be recognised - don't do
/// that; chain the gate directly onto the <c>Map*</c> call, as every endpoint in this repository
/// does.
/// </para>
/// <para>
/// <b>RV6 (X-L4) widened it three ways.</b> (a) <c>.AllowAnonymous()</c> on a route GROUP
/// (<c>RouteGroupBuilder</c>, whether chained off <c>MapGroup(...)</c> or called on a stored group) is an error: ASP.NET
/// Core's <c>IAllowAnonymous</c> wins over every child's <c>RequirePermission</c> regardless of order, so one group-level
/// call would silently open every route in it. Anonymous stays a per-route decision. (b) <c>Map</c>, <c>MapFallback</c>
/// and <c>MapHealthChecks</c> are route-mapping calls too. (c) The <c>IEndpoint</c> containment requirement is gone: a
/// route mapped from a module's <c>MapEndpoints</c>, or from <c>Api/Program.cs</c> (<c>Api.csproj</c> now carries this
/// analyzer), is checked the same way.
/// </para>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EndpointPermissionAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AMS0001";

    private static readonly ImmutableHashSet<string> MapMethodNames = ImmutableHashSet.Create(
        "MapGet", "MapPost", "MapPut", "MapDelete", "MapPatch", "MapMethods", "Map", "MapFallback", "MapHealthChecks");

    // RequireAuthorization (bare, no policy name) added in H3: a real third category exists
    // beyond "gated by a specific permission" and "anonymous on purpose" -
    // self-service endpoints that need an authenticated caller but check no permission at all
    // (H3's ChangePassword, RevokeToken - FR-ACT-006 requires only that you are logged in as
    // yourself). Discovered when H3's own endpoints had no honest way to satisfy this analyzer;
    // not a loosening of the rule, a missing case in its original design.
    // RequireAnyPermission added in KS-A1 (S8): a route the kitchen module must reach without
    // holding the inventory permission - "the inventory permission OR the kitchen-store one", the
    // warehouse scope guard doing the real restriction. Still a named-permission gate, not a loosening.
    private static readonly ImmutableHashSet<string> GateMethodNames = ImmutableHashSet.Create(
        "RequirePermission", "RequireAnyPermission", "AllowAnonymous", "RequireAuthorization");

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "Endpoint must declare RequirePermission, RequireAuthorization, or AllowAnonymous",
        messageFormat: "'{0}' maps a route but its chain carries none of .RequirePermission(...), " +
                       ".RequireAnyPermission(...), .RequireAuthorization(), or .AllowAnonymous()",
        category: "Design",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Every route mapped from an IEndpoint must explicitly declare who may call " +
                      "it - CLAUDE.md's authorization-order rule, adding-a-module.md's wiring " +
                      "checklist step 8. A bare .RequireAuthorization() is for the self-service " +
                      "case - authenticated, no specific permission checked - never a substitute " +
                      "for .RequirePermission(...) on an endpoint that acts on another employee's " +
                      "data.");

    private static readonly DiagnosticDescriptor GroupRule = new(
        DiagnosticId,
        title: "A route group must not be AllowAnonymous",
        messageFormat: ".AllowAnonymous() on a route group opens every route in it - declare anonymous access per route instead",
        category: "Design",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "RV6 (X-L4): IAllowAnonymous on a group overrides every child's RequirePermission, whatever the order.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rule, GroupRule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;

        if (invocation.Expression is not MemberAccessExpressionSyntax memberAccess)
        {
            return;
        }

        string methodName = memberAccess.Name.Identifier.Text;
        if (methodName == "AllowAnonymous")
        {
            AnalyzeGroupAllowAnonymous(context, invocation, memberAccess);
            return;
        }

        if (!MapMethodNames.Contains(methodName))
        {
            return;
        }

        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol method)
        {
            return;
        }

        if (method.ContainingNamespace is null ||
            !method.ContainingNamespace.ToDisplayString().StartsWith("Microsoft.AspNetCore", System.StringComparison.Ordinal))
        {
            return;
        }

        if (ChainCarriesGate(invocation))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Rule, invocation.GetLocation(), methodName));
    }

    /// <summary>Walks up the enclosing <c>.MemberAccess(...)</c> chain collecting every method name
    /// invoked on the result of this <c>Map*</c> call, looking for <see cref="GateMethodNames"/>.</summary>
    private static bool ChainCarriesGate(InvocationExpressionSyntax mapInvocation)
    {
        SyntaxNode current = mapInvocation;

        while (current.Parent is MemberAccessExpressionSyntax parentAccess && parentAccess.Expression == current)
        {
            if (GateMethodNames.Contains(parentAccess.Name.Identifier.Text))
            {
                return true;
            }

            if (parentAccess.Parent is not InvocationExpressionSyntax parentInvocation)
            {
                return false;
            }

            current = parentInvocation;
        }

        return false;
    }

    /// <summary>RV6 (X-L4 a): <c>.AllowAnonymous()</c> whose receiver is a <c>RouteGroupBuilder</c>.</summary>
    private static void AnalyzeGroupAllowAnonymous(
        SyntaxNodeAnalysisContext context, InvocationExpressionSyntax invocation, MemberAccessExpressionSyntax memberAccess)
    {
        ITypeSymbol? receiver = context.SemanticModel.GetTypeInfo(memberAccess.Expression, context.CancellationToken).Type;
        if (receiver is { Name: "RouteGroupBuilder" } &&
            receiver.ContainingNamespace?.ToDisplayString().StartsWith("Microsoft.AspNetCore", System.StringComparison.Ordinal) == true)
        {
            context.ReportDiagnostic(Diagnostic.Create(GroupRule, invocation.GetLocation()));
        }
    }
}
