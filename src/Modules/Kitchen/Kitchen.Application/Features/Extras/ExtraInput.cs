using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Hr.Contracts;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

/// <summary>KX: the shared input rules of an extra (FR-017.2b, X-D6/X-D7). The reason and its text are checked by the
/// handler, not FluentValidation, so the 400 carries the stable codes <c>Extra.ReasonRequired</c> /
/// <c>Extra.ReasonTextRequired</c> (a validator's code is the property name - the KFIX-1/F5 lesson).</summary>
internal static class ExtraInput
{
    public static Result<(ExtraReason Reason, string Text, ExtraCharge Charge)> Read(string? reason, string? text, string? charge)
    {
        if (!EnumInput.TryParseDefined(reason, out ExtraReason category))
        {
            return Result.Failure<(ExtraReason, string, ExtraCharge)>(ExtraErrors.ReasonRequired);
        }

        string trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length is < ProductionExtra.ReasonTextMin or > ProductionExtra.ReasonTextMax)
        {
            return Result.Failure<(ExtraReason, string, ExtraCharge)>(ExtraErrors.ReasonTextRequired);
        }

        return Result.Success((category, trimmed, ChargeOrDefault(charge, category)));
    }

    /// <summary>X-D6: Packaging defaults to kitchen overhead, every other reason to the production.</summary>
    public static ExtraCharge ChargeOrDefault(string? charge, ExtraReason? reason) =>
        EnumInput.TryParseDefined(charge, out ExtraCharge parsed)
            ? parsed
            : reason == ExtraReason.Packaging ? ExtraCharge.KitchenOverhead : ExtraCharge.Production;

    public static bool ChargeValid(string? charge) => charge is null || EnumInput.TryParseDefined<ExtraCharge>(charge, out _);
}
