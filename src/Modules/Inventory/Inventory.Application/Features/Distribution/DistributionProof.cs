using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Files;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Domain.Distribution;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Distribution;

internal sealed class UploadDistributionProofValidator : AbstractValidator<UploadDistributionProofCommand>
{
    private static readonly string[] AllowedExtensions = [".jpg", ".jpeg", ".png", ".pdf"];

    public UploadDistributionProofValidator()
    {
        RuleFor(c => c.DistributionId).NotEmpty();
        RuleFor(c => c.OriginalFileName).NotEmpty();
        RuleFor(c => c.OriginalFileName)
            .Must(name => AllowedExtensions.Contains(Path.GetExtension(name).ToLowerInvariant()))
            .WithMessage("Only .jpg, .jpeg, .png or .pdf files are accepted for proof of receipt.");
    }
}

/// <summary>Inventory.Distributions.AttachProof. FR-DST-005: stored through <see cref="IFileStorage"/>
/// at <c>inventory/distribution/&lt;id&gt;/&lt;guid&gt;.&lt;ext&gt;</c>; the database holds
/// metadata only (<see cref="DistributionProofFile"/>). Writes to a temp path first and only
/// commits once <c>SaveChangesAsync</c> has returned without throwing - matching Hr's own
/// established shape (FIX-1/FIX-3/FIX-4's own corrections apply identically here: the residual
/// window is the ambient transaction's own post-handler commit, not this handler's save).</summary>
internal sealed class UploadDistributionProofHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, IFileStorage fileStorage)
    : ICommandHandler<UploadDistributionProofCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(UploadDistributionProofCommand command, CancellationToken ct = default)
    {
        Domain.Distribution.Distribution? distribution = await db.Distributions.FirstOrDefaultAsync(d => d.Id == command.DistributionId, ct);
        if (distribution is null)
        {
            return Result.Failure<Guid>(DistributionErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        string extension = Path.GetExtension(command.OriginalFileName).ToLowerInvariant();
        string contentType = extension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".pdf" => "application/pdf",
            _ => "application/octet-stream",
        };

        PendingFileWrite pending = await fileStorage.WriteTempAsync("Inventory", "Distribution", distribution.Id, extension, command.Content, ct);

        var file = DistributionProofFile.Create(
            distribution.Id, command.OriginalFileName, pending.RelativePath, contentType, command.Content.LongLength, pending.Sha256, Guid.Parse(currentUser.UserId!));

        db.DistributionProofFiles.Add(file);
        distribution.AttachProof(file.Id);

        bool committed = false;
        try
        {
            await db.SaveChangesAsync(ct);
            committed = true;
        }
        finally
        {
            if (committed)
            {
                fileStorage.Commit(pending);
            }
            else
            {
                await fileStorage.DeleteAsync(pending, ct);
            }
        }

        return Result.Success(file.Id);
    }
}

internal sealed class RemoveDistributionProofValidator : AbstractValidator<RemoveDistributionProofCommand>
{
    public RemoveDistributionProofValidator() => RuleFor(c => c.DistributionId).NotEmpty();
}

/// <summary>Inventory.Distributions.AttachProof. BR-007: metadata-only removal - the file itself
/// is never deleted from disk.</summary>
internal sealed class RemoveDistributionProofHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : ICommandHandler<RemoveDistributionProofCommand>
{
    public async Task<Result> HandleAsync(RemoveDistributionProofCommand command, CancellationToken ct = default)
    {
        Domain.Distribution.Distribution? distribution = await db.Distributions.FirstOrDefaultAsync(d => d.Id == command.DistributionId, ct);
        if (distribution is null)
        {
            return Result.Failure(DistributionErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (distribution.ProofFileId is not { } proofFileId)
        {
            return Result.Failure(DistributionErrors.NoProof);
        }

        DistributionProofFile? file = await db.DistributionProofFiles.FirstOrDefaultAsync(f => f.Id == proofFileId, ct);
        file?.MarkRemoved();
        distribution.RemoveProof();

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
