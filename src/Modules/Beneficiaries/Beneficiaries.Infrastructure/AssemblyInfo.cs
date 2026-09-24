using System.Runtime.CompilerServices;

// Beneficiaries.Application uses BeneficiariesDbContext directly (no repository pattern) and
// needs Infrastructure-internal types the same way Hr.Application/Inventory.Application/
// Suppliers.Application do. Same reasoning as Beneficiaries.Domain's own AssemblyInfo.cs - grants
// to this module's own sibling project only.
[assembly: InternalsVisibleTo("Beneficiaries.Application")]
