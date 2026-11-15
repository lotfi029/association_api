using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Files;
using Kitchen.Contracts;
using Kitchen.Contracts.MealsOut;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.MealsOut;

/// <summary>KW2/AF-K2 (MD-8). Stored through <see cref="IFileStorage"/> at <c>Kitchen/MealDistribution/{id}/{fileId}.{ext}</c>;
/// <c>ProofFileId</c> is that file's guid and <c>ProofFileName</c> the client's name (its extension rebuilds the path).</summary>
internal static class DistributionProofRules
{
    public const long MaxBytes = 10L * 1024 * 1024;
    private static readonly string[] Allowed = [".jpg", ".jpeg", ".png", ".pdf"];

    public static bool Valid(string extension, byte[] content) =>
        content.Length > 0 && content.LongLength <= MaxBytes && Allowed.Contains(extension) && FileSignatures.Matches(extension, content);

    public static string PathOf(Guid distributionId, Guid fileId, string fileName) =>
        Path.Combine("Kitchen", "MealDistribution", distributionId.ToString(), $"{fileId}{Path.GetExtension(fileName).ToLowerInvariant()}");
}

internal sealed class UploadMealDistributionProofHandler(KitchenDbContext db, IKitchenContext kitchenContext, IFileStorage fileStorage)
    : ICommandHandler<UploadMealDistributionProofCommand>
{
    public async Task<Result> HandleAsync(UploadMealDistributionProofCommand command, CancellationToken ct = default)
    {
        Result<MealDistribution> loaded = await DistributionLoad.ForWriteAsync(db, kitchenContext, command.Id, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        MealDistribution d = loaded.Value!;
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, d.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (d.Status is not (MealDistributionStatus.Dispatched or MealDistributionStatus.Delivered))
        {
            return MealDistributionErrors.ProofNotAllowed;
        }

        string fileName = Path.GetFileName(command.FileName ?? string.Empty);
        string extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (!DistributionProofRules.Valid(extension, command.Content))
        {
            return MealDistributionErrors.ProofInvalid;
        }

        PendingFileWrite pending = await fileStorage.WriteTempAsync("Kitchen", "MealDistribution", d.Id, extension, command.Content, ct);
        d.SetProof(Guid.Parse(Path.GetFileNameWithoutExtension(pending.RelativePath)), fileName.Length > 255 ? fileName[^255..] : fileName);
        bool saved = false;
        try
        {
            await db.SaveChangesAsync(ct);
            saved = true;
        }
        finally
        {
            if (saved)
            {
                fileStorage.Commit(pending);
            }
            else
            {
                await fileStorage.DeleteAsync(pending, ct);
            }
        }

        return Result.Success();
    }
}

internal sealed class GetMealDistributionProofHandler(KitchenDbContext db, IKitchenContext kitchenContext, IFileStorage fileStorage)
    : IQueryHandler<GetMealDistributionProofQuery, MealDistributionProofFile>
{
    public async Task<Result<MealDistributionProofFile>> HandleAsync(GetMealDistributionProofQuery query, CancellationToken ct = default)
    {
        var d = await db.MealDistributions.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(x => x.Id == query.Id)
            .Select(x => new { x.Id, x.ProofFileId, x.ProofFileName }).FirstOrDefaultAsync(ct);
        if (d is null)
        {
            return MealDistributionErrors.NotFound;
        }

        if (d.ProofFileId is not { } fileId || d.ProofFileName is null)
        {
            return MealDistributionErrors.ProofNotFound;
        }

        string extension = Path.GetExtension(d.ProofFileName).ToLowerInvariant();
        return new MealDistributionProofFile(d.ProofFileName, FileSignatures.ContentTypeFor(extension),
            fileStorage.ResolveFullPath(DistributionProofRules.PathOf(d.Id, fileId, d.ProofFileName)));
    }
}
