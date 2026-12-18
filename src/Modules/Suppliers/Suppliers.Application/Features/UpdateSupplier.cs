using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Domain.Errors;
using Suppliers.Domain.Types;
using Suppliers.Infrastructure;

namespace Suppliers.Application.Features;

internal sealed class UpdateSupplierValidator : AbstractValidator<UpdateSupplierCommand>
{
    public UpdateSupplierValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c).Must(c => c.SupplierTypeId is { } id && id != Guid.Empty || !string.IsNullOrWhiteSpace(c.SupplierType))
            .WithName("SupplierType").WithMessage("اختر نوع المورد.");
        RuleFor(c => c.SupplierType).MaximumLength(40);
        RuleFor(c => c.Phone).MaximumLength(30);
        RuleFor(c => c.Email).MaximumLength(200);
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.ContactPerson).MaximumLength(150);
        RuleFor(c => c.TaxNumber).MaximumLength(50);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

internal sealed class UpdateSupplierHandler(SuppliersDbContext db, IEnumerable<ISupplierUsageProbe> probes) : ICommandHandler<UpdateSupplierCommand>
{
    public async Task<Result> HandleAsync(UpdateSupplierCommand command, CancellationToken ct = default)
    {
        Supplier? supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (supplier is null)
        {
            return Result.Failure(SupplierErrors.NotFound);
        }

        Result<SupplierType> type = await SupplierTypeInput.ResolveAsync(db, command.SupplierTypeId, command.SupplierType, supplier.SupplierTypeId, ct);
        if (type.IsFailure)
        {
            return type.Error;
        }

        // RVF / PNK D13: a supplier named by live documents keeps a type every one of those documents' rules allows.
        if (type.Value!.Id != supplier.SupplierTypeId)
        {
            // The type key, as the rule handlers take it: a rule edit and a supplier moving into one of its types never
            // pass their usage checks at the same time.
            await SupplierTypeLocks.LockAsync(db, ct);
            HashSet<string> allowed = [.. await db.SupplierTypeRules.AsNoTracking()
                .Where(r => r.SupplierTypeId == type.Value.Id).Select(r => r.Feature).ToListAsync(ct)];
            List<string> blocking = [];
            foreach (ISupplierUsageProbe probe in probes)
            {
                blocking.AddRange((await probe.LiveUsageAsync(supplier.Id, ct))
                    .Where(u => !allowed.Contains(u.Feature)).Select(u => u.Number));
            }

            if (blocking.Count > 0)
            {
                return Result.Failure(SupplierErrors.HasSponsorships(blocking.Distinct()));
            }
        }

        Result updateResult = supplier.Update(
            command.NameAr, type.Value.Id, command.Phone, command.Email,
            command.Address, command.ContactPerson, command.TaxNumber, command.Notes);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }


        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
