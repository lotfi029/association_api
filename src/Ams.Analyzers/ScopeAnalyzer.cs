using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ams.Analyzers;

/// <summary>
/// AMS0002. Two independent conditions, either of which reports when the containing code's
/// reachable code calls neither <c>ApplyScope</c> nor <c>EnsureInScopeAsync</c> (H8's
/// <c>ScopeGuard</c> helper for by-id write paths - see below):
/// <list type="bullet">
/// <item>(a) - a member access resolving to <c>DbSet&lt;Employee&gt;</c>,
/// <c>DbSet&lt;LeaveRequest&gt;</c> or <c>DbSet&lt;EmployeeLeaveEntitlement&gt;</c> (i.e.
/// <c>dbContext.Employees</c> / <c>dbContext.LeaveRequests</c> / <c>...</c>) inside ANY method
/// with a body, in ANY class - checked PER METHOD. <b>FIX-5: widened past the handler-class
/// boundary.</b> The original design gated this on the containing class implementing a CQRS
/// handler interface, which made every non-handler class in the module - a plain static helper
/// like <c>LeavePolicyValidation</c> or <c>AccessRails</c> - invisible to the rule regardless of
/// what it read. Proved before widening: a positive control that moved a handler's own
/// <c>DbSet&lt;LeaveRequest&gt;</c> read into a new non-handler static helper, leaving
/// <c>ApplyScope</c> behind in the handler, built clean at HEAD. Deliberately NOT narrowed to "a
/// type declared in <c>Hr.Application</c> or <c>Hr.Infrastructure</c>" - since N0, <c>Inventory.
/// Application</c> and <c>Inventory.Infrastructure</c> also carry this analyzer as a
/// <c>ProjectReference</c> (<c>OutputItemType="Analyzer"</c>), so an assembly check here would be
/// a no-op that reads as protection it does not add. A residual blind spot remains, unchanged by
/// this widening: the
/// rule only ever looks at a <c>MethodDeclarationSyntax</c> ancestor, so a watched read inside a
/// property getter, a constructor body, or a field/property initializer stays invisible - none
/// exist in this codebase today, but a future one would not be caught.</item>
/// <item>(b) - SEC-2/B2: a class implementing a CQRS handler interface whose command/query
/// type (the interface's own type argument) declares a member named <c>EmployeeId</c> - checked
/// PER CLASS, deliberately broader than (a)'s per-method scope, and left gated on
/// <c>IsHandlerType</c> by FIX-5: it is keyed on the HANDLER's message type, which has no meaning
/// for a class that isn't one. <b>Why this half exists</b>: (a) only ever sees code that reaches
/// Employee data through a literal <c>DbSet&lt;Employee&gt;</c> property access. A handler
/// reaching the same data through <c>UserManager&lt;Employee&gt;.FindByIdAsync(...)</c>, or
/// through <c>db.UserRoles</c>/<c>db.UserPermissionOverrides</c>, never touches that property and
/// so was invisible to (a) - the exact blind spot the implementation review found: a prior
/// session's own refactor moved two handlers onto <c>UserManager.FindByIdAsync</c> "to avoid an
/// unnecessary AMS0002 suppression", which silenced the analyzer by removing the handlers from
/// its field of view while leaving them genuinely unscoped. (b) closes that gap by keying off the
/// COMMAND's shape instead of the query expression's type, so the mechanism a handler happens to
/// use to reach the row can no longer matter. <b>FIX-5 note:</b> (a)'s own property-type check
/// (<c>property.Type is INamedTypeSymbol { Name: "DbSet" }</c>) is why <c>AdminSeeder</c>'s
/// <c>userManager.Users.AnyAsync(...)</c> stays invisible to (a) even after widening -
/// <c>UserManager&lt;Employee&gt;.Users</c> is <c>IQueryable&lt;Employee&gt;</c>, not a literal
/// <c>DbSet&lt;Employee&gt;</c> property. One keystroke (switching that read to <c>db.Users</c>)
/// would turn it into a diagnostic whose correct answer is a suppression - seeding is org-wide by
/// definition - not a scope call. Matches by simple type name (see below), so this is the same
/// class of fragility as the <c>Leave</c> to <c>LeaveRequest</c> rename noted there; recorded
/// here so it is not rediscovered as a surprise.</item>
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
/// <c>PROGRESS.md</c></b> so a bare suppression does not read as an unexplained escape hatch.
/// <b>FIX-5: the tripwire is now split, not one running total.</b> A suppression on a CQRS
/// HANDLER keeps the original ceiling, but the ceiling is PER MODULE, not solution-wide - an
/// owner decision made explicitly on 2026-09-23, when the merge of FIX-5 into Inventory's own
/// branch would otherwise have put a single repository-wide count (Hr 5 + Inventory 6 = 11) over
/// the original eight. Each module keeps its own count against its own ceiling of eight; if
/// either one ever passes eight, that module's rule is matching the wrong thing and needs
/// narrowing, not more suppressions (CLAUDE.md's own tripwire, added at SEC-2/W4). A suppression
/// on a non-handler HELPER class (only possible after this widening) is instead a closed,
/// enumerated list in CLAUDE.md, also kept per module - adding to it means naming the class and
/// its reason there, not just incrementing a count.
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
    // Kitchen K2: kitchen-scoped types (department/warehouse-shaped, mirroring N2's own
    // precedent) plus KitchenIssue/KitchenReturnReceipt added to the WAREHOUSE-scoped set below
    // (both removed again at INV2-S5), gated by
    // ApplyWarehouseScope/EnsureWarehouseInScopeAsync, not the kitchen gates. Checked against every existing name here for a collision before
    // adding (K0/K2's own precedent, SEC-2's own "ScopedSetTypeNames matched by simple name"
    // warning) - none found.
    private static readonly ImmutableHashSet<string> ScopedSetTypeNames = ImmutableHashSet.Create(
        // HR-REDESIGN: LeaveRequest / EmployeeLeaveEntitlement left with the leave feature.
        "Employee",
        // INV3-P3: the V3 engine and documents (StockBalance, StockLedgerEntry, StockDocument) replace the INV2 engine and documents.
        "StockBalance", "StockLedgerEntry", "StockDocument",
        // KV2-K2: KitchenStock / KitchenStockTransaction / KitchenDelivery / ProductionPlan / ProductionOrder /
        // KitchenMaterialReturn are dropped; the KV2 headers join (checked for a simple-name collision over src/: none).
        "MaterialRequest", "MaterialWriteOff", "MealBatch", "MealTransaction", "MealDistribution", "MealWaste", "Season",
        "ProductionRequest", "ProductionLine", "ProductionRun", "SeasonMealPlan", "OperationalPlan", "KitchenReturn", "DeletionLog",
        // KS-A2: purchase orders are warehouse-scoped like every other inventory document.
        "PurchaseOrder",
        // Finance F2 (D-FIN-19): the fund-scoped sets. Checked for a simple-name collision before adding - none of the
        // five names exists anywhere else in src/.
        "FinancialAccount", "FinancialTransaction", "MoneyLedgerEntry", "Sponsorship", "Reconciliation",
        // Finance rev. 2: the loan, entry, asset and payroll sets - fund-scoped through their own FundId or their loan /
        // asset / posting. Checked for a simple-name collision before adding (grep over src/): none.
        "Loan", "LoanInstallment", "LoanAllocation", "ContactLog", "SimpleEntry", "FixedAsset", "AssetDepreciation",
        "PayrollPosting", "PayrollPostingLine",
        // SE-1 (sponsor engine): programs and their sponsors and enrollments are fund-scoped (by the program's FundId).
        // Checked for a simple-name collision before adding (grep over src/): none.
        "SupportProgram", "ProgramSponsor", "ProgramEnrollment", "ProgramOrder",
        // KX (FR-017, exec review R5): extra materials are kitchen-scoped (by KitchenId), with the approver's org-wide
        // read through KitchenApprovalScope. Checked for a simple-name collision before adding (grep over src/): none.
        "ProductionExtra",
        // LR (D-L8): the lending documents and units are warehouse-scoped (a unit on loan by its open lending's warehouse).
        // Checked for a simple-name collision before adding (grep over src/): none.
        "LendableUnit", "Lending", "LendingReturn", "RetirementRequest");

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
        "ApplyScope", "EnsureInScopeAsync", "ApplyWarehouseScope", "EnsureWarehouseInScopeAsync",
        // INV-FIX-1/H2/D2: the write-side gate, added alongside the read-side one above - a
        // write handler that calls this instead of EnsureWarehouseInScopeAsync is still calling a
        // real scope gate, not bypassing one.
        "EnsureWarehouseWritableAsync",
        // Kitchen K2: the kitchen-scope gate trio, matching N2's own read/write split
        // (ApplyKitchenScope/EnsureKitchenInScopeAsync are read-side; EnsureKitchenWritableAsync
        // is the write-side gate, mirroring EnsureWarehouseWritableAsync).
        "ApplyKitchenScope", "EnsureKitchenInScopeAsync", "EnsureKitchenWritableAsync",
        // Finance F2: the fund-scope pair (read-side list narrowing, by-id membership check).
        "ApplyFundScope", "EnsureFundInScopeAsync",
        // KX (C1/R5): KitchenApprovalScope - an Extras.Approve holder acts on extras org-wide (no staff row); everyone else
        // falls through to ApplyKitchenScope / EnsureKitchenWritableAsync inside these two.
        "ApplyKitchenApprovalScope", "EnsureKitchenApprovalScopeAsync");

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "Scoped code must call its module's scope gate",
        messageFormat: "{0} {1}, but no reachable call to a scope gate " +
                       "(ApplyScope/EnsureInScopeAsync for Hr, ApplyWarehouseScope/EnsureWarehouseInScopeAsync " +
                       "for Inventory, ApplyKitchenScope/EnsureKitchenInScopeAsync/EnsureKitchenWritableAsync " +
                       "for Kitchen, ApplyFundScope/EnsureFundInScopeAsync for Finance) exists - a caller must " +
                       "not read or act outside their scope, even with " +
                       "an explicit id",
        category: "Design",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Every method that queries a watched entity (Employee/LeaveRequest/ " +
                      "EmployeeLeaveEntitlement for Hr, one of Inventory's warehouse-scoped entities, or " +
                      "one of Kitchen's kitchen-scoped entities), in ANY class - not only a CQRS handler, " +
                      "since FIX-5 - and every Hr handler whose command/query carries an EmployeeId, must " +
                      "narrow the result or check membership with its module's scope gate " +
                      "(ApplyScope/EnsureInScopeAsync for Hr, ApplyWarehouseScope/EnsureWarehouseInScopeAsync " +
                      "for Inventory, ApplyKitchenScope/EnsureKitchenInScopeAsync/EnsureKitchenWritableAsync " +
                      "for Kitchen, ApplyFundScope/EnsureFundInScopeAsync for Finance), or an out-of-scope " +
                      "caller sees or acts on the whole workforce, every warehouse, every kitchen or every " +
                      "fund - CLAUDE.md's manager-scope rule, H8 in " +
                      "HR-IDENTITY-MODULE-PLAN.md, widened at SEC-2/B2 (per-class, command-shape, " +
                      "Hr-specific condition (b)) after a review found the original rule invisible to a " +
                      "handler reaching Employee data through UserManager rather than DbSet<Employee>; at " +
                      "N2 (INVENTORY-MODULE-PLAN.md Â§3.1), which extended condition (a) to Inventory's " +
                      "warehouse-scoped entities and ApplyWarehouseScope/EnsureWarehouseInScopeAsync; at " +
                      "FIX-5 (per-method, past the handler-class boundary on condition (a) in every " +
                      "module) after a further review found the original rule invisible to any " +
                      "non-handler helper class regardless of what it read; and at Kitchen K2, which " +
                      "extended condition (a) to Kitchen's own kitchen-scoped entities and " +
                      "ApplyKitchenScope/EnsureKitchenInScopeAsync/EnsureKitchenWritableAsync; and at " +
                      "Finance F2, which extended it to the fund-scoped sets and ApplyFundScope/" +
                      "EnsureFundInScopeAsync.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSyntaxNodeAction(AnalyzeMemberAccess, SyntaxKind.SimpleMemberAccessExpression);
        context.RegisterSyntaxNodeAction(AnalyzeClassDeclaration, SyntaxKind.ClassDeclaration);
    }

    /// <summary>Condition (a) - FIX-5: widened past the handler-class boundary. No longer checks
    /// whether the containing class is a CQRS handler; any method with a body, in any class,
    /// reading a watched <c>DbSet&lt;T&gt;</c> with no reachable scope-gate call in that SAME
    /// method is reported. Still per-method, unchanged in that respect.
    /// RV6 (X-L5): <c>DbContext.Set&lt;T&gt;()</c> on a watched type is the same read as the <c>DbSet&lt;T&gt;</c>
    /// property and is matched the same way. Still invisible (documented, not closed): navigation reads from an unscoped
    /// root (<c>SelectMany</c>/<c>Include</c>) and raw SQL naming a watched table.</summary>
    private static void AnalyzeMemberAccess(SyntaxNodeAnalysisContext context)
    {
        var memberAccess = (MemberAccessExpressionSyntax)context.Node;

        ITypeSymbol? setType = context.SemanticModel.GetSymbolInfo(memberAccess, context.CancellationToken).Symbol switch
        {
            IPropertySymbol property => property.Type,
            IMethodSymbol { Name: "Set" } method => method.ReturnType,
            _ => null,
        };

        if (setType is not INamedTypeSymbol { Name: "DbSet" } dbSetType || dbSetType.TypeArguments.Length != 1)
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

    /// <summary>Condition (b) - SEC-2/B2, per-class: fires when the handler's command/query
    /// type carries an <c>EmployeeId</c> member and NO method anywhere in the class body calls a
    /// scope gate - deliberately broader than (a)'s per-method check, since the point is to catch
    /// a handler that never reaches a watched <c>DbSet&lt;T&gt;</c> at all. Left gated on
    /// <c>IsHandlerType</c> by FIX-5 - unlike (a), this condition is keyed on the HANDLER's
    /// message type (the CQRS command/query the interface names), which has no meaning for a
    /// class that isn't a handler in the first place.</summary>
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
    /// <paramref name="classDeclaration"/> itself is null/not a handler). Only used by condition
    /// (b) since FIX-5 - condition (a) no longer calls this.</summary>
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
