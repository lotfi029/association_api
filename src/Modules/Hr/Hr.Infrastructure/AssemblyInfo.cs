using System.Runtime.CompilerServices;

// Hr.Application uses HrDbContext directly (no repository pattern) and needs IJwtProvider,
// JwtOptions, and other Infrastructure-internal types. Same reasoning as Hr.Domain's own
// AssemblyInfo.cs - grants to this module's own sibling project only.
[assembly: InternalsVisibleTo("Hr.Application")]
