using System.Text.Json;
using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts;

/// <summary>FC A1 (F2): one audit row of a family's history, under the canonical entity name.</summary>
public sealed record FamilyHistoryItem(
    DateTime AtUtc, string Action, string Entity, string? EntityId, string? EntityNumber, IReadOnlyList<string> ChangedColumns,
    JsonElement? OldValues, JsonElement? NewValues, Guid? UserId, string? UserNameAr);

/// <summary>FC A1 (F2): <c>GET /api/families/{id}/history</c> - the family's audit trail: the family row, its people, its
/// case-type links and its attachments, under the canonical names (pre-release rows mapped by <see cref="AuditEntityNames"/>),
/// newest first, at most 500. A person's health fields are removed without <c>Members.Health</c>.</summary>
public sealed record GetFamilyHistoryQuery(Guid FamilyId, Guid? BeneficiaryId = null) : IQuery<IReadOnlyList<FamilyHistoryItem>>;

