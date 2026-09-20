; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AMS0001 | Design   | Error    | EndpointPermissionAnalyzer - a route mapped from an IEndpoint must carry .RequirePermission(...) or .AllowAnonymous()
AMS0002 | Design   | Error    | ScopeAnalyzer - a handler reading DbSet<Employee>/DbSet<LeaveRequest>/DbSet<EmployeeLeaveEntitlement>, or whose command/query carries an EmployeeId, must call ApplyScope or EnsureInScopeAsync (SEC-2/B2 widened this from DbSet-only)
