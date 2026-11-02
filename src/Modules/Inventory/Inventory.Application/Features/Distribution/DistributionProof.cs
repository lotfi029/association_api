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

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        // INV-FIX-1/H8: previously unchecked, so a proof could be attached to (or, below,
        // removed from) an already-Confirmed distribution - after which RequireDistributionProof
        // has already been checked once and can never be re-checked, so attaching/detaching here
        // has no further effect on confirmation but silently misrepresents what was actually on
        // file at the moment of confirmation.
        if (distribution.Status != Domain.Enums.DistributionStatus.Draft)
        {
            return Result.Failure<Guid>(DistributionErrors.NotDraft);
        }

        // INV-FIX-1/H8: a replaced proof's old metadata row is now marked removed, not left
        // active - previously it stayed IsActive:true after the pointer moved to the new file,
        // so both the old and new row looked like live proofs even though only one is ever
        // actually attached.
        if (distribution.ProofFileId is { } previousProofFileId)
        {
            DistributionProofFile? previousFile = await db.DistributionProofFiles.FirstOrDefaultAsync(f => f.Id == previousProofFileId, ct);
            previousFile?.MarkRemoved();
        }

        string extension = Path.GetExtension(command.OriginalFileName).ToLowerInvariant();

        // RV2 (X-L1): the one shared magic-byte test (R12) - an .exe renamed .pdf was stored as
        // application/pdf, since only the client's extension was checked.
        if (!FileSignatures.Matches(extension, command.Content))
        {
            return Result.Failure<Guid>(DistributionErrors.ProofContentMismatch);
        }

        string contentType = FileSignatures.ContentTypeFor(extension);

        PendingFileWrite pending = await fileStorage.WriteTempAsync("Inventory", "Distribution", distribution.Id, extension, command.Content, ct);

        Result<DistributionProofFile> fileResult = DistributionProofFile.Create(
            distribution.Id, command.OriginalFileName, pending.RelativePath, contentType, command.Content.LongLength, pending.Sha256, Guid.Parse(currentUser.UserId!));
        if (fileResult.IsFailure)
        {
            return fileResult.Error;
        }

        DistributionProofFile file = fileResult.Value!;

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

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        // INV-FIX-1/H8: matches the upload handler's own Draft check above - a
        // RequireDistributionProof=true confirmation must not be bypassable after the fact by
        // removing the proof from an already-Confirmed distribution.
        if (distribution.Status != Domain.Enums.DistributionStatus.Draft)
        {
            return Result.Failure(DistributionErrors.NotDraft);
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
