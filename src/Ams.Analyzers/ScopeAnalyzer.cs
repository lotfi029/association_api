using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ams.Analyzers;

/// <summary>
/// AMS0002. Two independent conditions, either of which reports when the containing handler's
/// reachable code calls neither <c>ApplyScope</c> nor <c>EnsureInScopeAsync</c> (H8's
/// <c>ScopeGuard</c> helper for by-id write paths - see below):
/// <list type="bullet">
/// <item>(a) - the original rule: a member access resolving to <c>DbSet&lt;Employee&gt;</c>,
/// <c>DbSet&lt;LeaveRequest&gt;</c> or <c>DbSet&lt;EmployeeLeaveEntitlement&gt;</c> (i.e.
/// <c>dbContext.Employees</c> / <c>dbContext.LeaveRequests</c> / <c>...</c>) inside a method whose
/// containing type implements a CQRS handler interface - checked PER METHOD, unchanged from the
/// original design.</item>
/// <item>(b) - SEC-2/B2, new: a class implementing a CQRS handler interface whose command/query
/// type (the interface's own type argument) declares a member named <c>EmployeeId</c> - checked
/// PER CLASS, deliberately broader than (a)'s per-method scope. <b>Why this half exists</b>: (a)
/// only ever sees a handler that reaches Employee data through a literal <c>DbSet&lt;Employee&gt;</c>
/// property access. A handler reaching the same data through <c>UserManager&lt;Employee&gt;
/// .FindByIdAsync(...)</c>, or through <c>db.UserRoles</c>/<c>db.UserPermissionOverrides</c>, never
/// touches that property and so was invisible to (a) - the exact blind spot the implementation
/// review found: a prior session's own refactor moved two handlers onto
/// <c>UserManager.FindByIdAsync</c> "to avoid an unnecessary AMS0002 suppression", which silenced
/// the analyzer by removing the handlers from its field of view while leaving them genuinely
/// unscoped. (b) closes that gap by keying off the COMMAND's shape instead of the query
/// expression's type, so the mechanism a handler happens to use to reach the row can no longer
/// matter.</item>
/// </list>
/// <para>
/// <b>Why this exists, and why it is new here rather than ported.</b> Association's own
/// <c>ScopeExtensions.ApplyScope</c> is call-by-convention there too - nothing in its own
/// no-tests build stops a handler from forgetting it. In the WPF app a missed call leaks to one
/// desktop user. Behind this project's HTTP endpoint it leaks the whole workforce (CLAUDE.md's
/// "Business rules" section; see H8 in <c>HR-IDENTITY-MODULE-PLAN.md</c>). That asymmetry is what
/// justifies a build-breaking check that Association itself does not have.
/// </para>
/// <para>
/// <b>Matches by simple type name, not by a reference to <c>Hr.Domain</c> types.</b> This analyzer
/// project cannot reference <c>Hr.Domain</c> (an analyzer is loaded into the compiler of whatever
/// project references it as an <c>Analyzer</c> item, never the reverse), so (a) pattern-matches
/// <c>DbSet&lt;T&gt;</c> where <c>T.Name</c> is one of the watched names, and (b) matches a member
/// literally named <c>EmployeeId</c> on the handler interface's type argument. Both are a real, if
/// narrow, risk of a false positive should an unrelated type or member of either name ever appear
/// in this solution - acceptable for a single-module codebase where the names are unique.
/// </para>
/// <para>
/// <b>A deliberate carve-out (e.g. <c>Leave.Cancel</c>, which must not call <c>ApplyScope</c> on
/// its own-leave branch - see H16) is suppressed with a standard Roslyn
/// <c>#pragma warning disable AMS0002</c> or <c>[SuppressMessage]</c>, with the reason recorded in
/// <c>PROGRESS.md</c></b> so a bare suppression does not read as an unexplained escape hatch. If
/// the number of suppressions in this repository ever passes eight, that is a signal the rule
/// itself is matching the wrong thing and needs narrowing, not a cue to keep suppressing
/// (CLAUDE.md's own tripwire, added at SEC-2/W4).
/// </para>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ScopeAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AMS0002";

    // N2: Inventory's own seven warehouse-scoped entities, added alongside Hr's three - this set
    // is matched by simple type name (see this class's own doc comment on why), so "Stock" here
    // means Inventory.Domain.Stock.Stock specifically; a future unrelated type also named "Stock"
    // in any project this analyzer is wired into would collide, same class of risk as the
    // existing three names.
    private static readonly ImmutableHashSet<string> ScopedSetTypeNames = ImmutableHashSet.Create(
        "Employee", "LeaveRequest", "EmployeeLeaveEntitlement",
        "Stock", "StockTransaction", "StockReceipt", "Distribution", "StockTransfer", "StockAdjustment", "StockReturn");

    // EnsureInScopeAsync added at H8: a write-path handler that needs a second, separately-
    // tracked fetch calls ScopeGuard.EnsureInScopeAsync (which itself calls ApplyScope, just in a
    // different method) rather than chaining ApplyScope inline - without this, that handler's own
    // unscoped second fetch would be a false positive, since scoping did happen, just one call
    // frame away. Matches AMS0001's H3 precedent (RequireAuthorization added as a second, real
    // gate the original design missed) rather than a loosening of the rule.
    // N2: ApplyWarehouseScope/EnsureWarehouseInScopeAsync added alongside Hr's own two - matched
    // by name only (this analyzer cannot reference Inventory.Infrastructure any more than it can
    // reference Hr.Domain), so a method of either name anywhere in the solution satisfies the
    // gate check, regardless of which module it actually belongs to. Acceptable for the same
    // reason the existing two names are: this is a single-solution codebase where the names are
    // unique in practice.
    private static readonly ImmutableHashSet<string> ScopeGateMethodNames = ImmutableHashSet.Create(
        "ApplyScope", "EnsureInScopeAsync", "ApplyWarehouseScope", "EnsureWarehouseInScopeAsync");

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "Scoped handler must call its module's scope gate",
        messageFormat: "{0} {1}, but no reachable call to a scope gate " +
                       "(ApplyScope/EnsureInScopeAsync for Hr, ApplyWarehouseScope/EnsureWarehouseInScopeAsync " +
                       "for Inventory) exists - a caller must not read or act outside their scope, even with " +
                       "an explicit id",
        category: "Design",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Every handler that queries Employee/LeaveRequest rows, or whose command/query " +
                      "carries an EmployeeId, must narrow the result or check membership with " +
                      "ApplyScope/EnsureInScopeAsync, or an out-of-scope caller sees or acts on the " +
                      "whole workforce - CLAUDE.md's manager-scope rule, H8 in HR-IDENTITY-MODULE-PLAN.md, " +
                      "widened at SEC-2/B2 after a review found the original rule invisible to a " +
                      "handler reaching Employee data through UserManager rather than DbSet<Employee>. " +
                      "N2 (INVENTORY-MODULE-PLAN.md §3.1) extended condition (a) only - not the " +
                      "EmployeeId-carrying-command condition (b), which stays Hr-specific - to the same " +
                      "shape for Inventory's seven warehouse-scoped entities and ApplyWarehouseScope/ " +
                      "EnsureWarehouseInScopeAsync.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSyntaxNodeAction(AnalyzeMemberAccess, SyntaxKind.SimpleMemberAccessExpression);
        context.RegisterSyntaxNodeAction(AnalyzeClassDeclaration, SyntaxKind.ClassDeclaration);
    }

    /// <summary>Condition (a) - unchanged in mechanism from the original design, per-method.</summary>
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

        if (!IsHandlerType(containingMethod.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault(), context.SemanticModel, context.CancellationToken, out _))
        {
            return;
        }

        SyntaxNode methodContent = (SyntaxNode?)containingMethod.Body ?? containingMethod.ExpressionBody!;
        if (CallsScopeGate(methodContent))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            memberAccess.GetLocation(),
            $"Method '{containingMethod.Identifier.Text}'",
            $"reads DbSet<{elementTypeName}>"));
    }

    /// <summary>Condition (b) - SEC-2/B2, new, per-class: fires when the handler's command/query
    /// type carries an <c>EmployeeId</c> member and NO method anywhere in the class body calls a
    /// scope gate - deliberately broader than (a)'s per-method check, since the point is to catch
    /// a handler that never reaches a watched <c>DbSet&lt;T&gt;</c> at all.</summary>
    private static void AnalyzeClassDeclaration(SyntaxNodeAnalysisContext context)
    {
        var classDeclaration = (ClassDeclarationSyntax)context.Node;

        if (!IsHandlerType(classDeclaration, context.SemanticModel, context.CancellationToken, out INamedTypeSymbol? messageType)
            || messageType is null)
        {
            return;
        }

        if (!messageType.GetMembers("EmployeeId").Any(m => m is IPropertySymbol))
        {
            return;
        }

        if (CallsScopeGate(classDeclaration))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            classDeclaration.Identifier.GetLocation(),
            $"Handler '{classDeclaration.Identifier.Text}'",
            $"handles a command/query carrying {messageType.Name}.EmployeeId"));
    }

    private static bool CallsScopeGate(SyntaxNode content) =>
        content.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Any(invocation => invocation.Expression switch
            {
                MemberAccessExpressionSyntax memberAccess => ScopeGateMethodNames.Contains(memberAccess.Name.Identifier.Text),
                IdentifierNameSyntax identifier => ScopeGateMethodNames.Contains(identifier.Identifier.Text),
                _ => false,
            });

    /// <summary>True when <paramref name="classDeclaration"/> implements
    /// <c>BuildingBlocks.Messaging.ICommandHandler</c>/<c>IQueryHandler</c> (either arity) - out
    /// <paramref name="messageType"/> is that interface's first type argument (the command/query
    /// type), or <see langword="null"/> if the interface has none (a handler with no result type
    /// still has a message type as its first argument in both arities, so this is only null when
    /// <paramref name="classDeclaration"/> itself is null/not a handler).</summary>
    private static bool IsHandlerType(
        ClassDeclarationSyntax? classDeclaration, SemanticModel semanticModel, System.Threading.CancellationToken cancellationToken,
        out INamedTypeSymbol? messageType)
    {
        messageType = null;
        if (classDeclaration is null)
        {
            return false;
        }

        if (semanticModel.GetDeclaredSymbol(classDeclaration, cancellationToken) is not INamedTypeSymbol type)
        {
            return false;
        }

        INamedTypeSymbol? handlerInterface = type.AllInterfaces.FirstOrDefault(i =>
            i.ContainingNamespace?.ToDisplayString() == "BuildingBlocks.Messaging" &&
            i.Name is "ICommandHandler" or "IQueryHandler");
        if (handlerInterface is null)
        {
            return false;
        }

        messageType = handlerInterface.TypeArguments.Length > 0 ? handlerInterface.TypeArguments[0] as INamedTypeSymbol : null;
        return true;
    }
}
