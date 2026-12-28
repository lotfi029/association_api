using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using BuildingBlocks;
using BuildingBlocks.Persistence;
using Kitchen.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Infrastructure.Access;

/// <summary>The stored names of the steps that <see cref="KitchenRequestOnce"/> guards. A name is stored with each request, so it
/// never changes.</summary>
internal static class KitchenSteps
{
    public const string LinePurchaseOrder = "line-purchase-order";
    public const string PurchaseReceipt = "purchase-receipt";
    public const string KitchenReturn = "kitchen-return";
    public const string MealWaste = "meal-waste";
    public const string ProductionExtra = "production-extra";
    public const string LineOtherCost = "line-other-cost";
    public const string MealsToWarehouse = "meals-to-warehouse";
    public const string MealsFromWarehouse = "meals-from-warehouse";
    public const string LineLeftoverReturn = "line-leftover-return";
}

/// <summary>
/// Does a step once per <c>Idempotency-Key</c>, inside the command's transaction. A repeat of the same request by the same employee
/// gets the first answer and does nothing; any other use of the key is 409 <c>Kitchen.RequestAlreadySaved</c>. The key's record
/// commits with the step, and a refused step leaves none, so the corrected request may use the same key.
/// <para>Lock order: the key's advisory lock, then the readiness lock, then every row lock (<c>check-readiness-lock.mjs</c>).</para>
/// </summary>
internal static class KitchenRequestOnce
{
    private const long NamespaceTag = 0x4B51; // "KQ"

    private static readonly JsonSerializerOptions AnswerJson = new(JsonSerializerDefaults.Web);

    private static readonly JsonSerializerOptions RequestJson = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new PlainDecimalConverter(), new ContentHashConverter() },
    };

    /// <param name="db">The kitchen context of the command's transaction.</param>
    /// <param name="currentUser">The employee who sends the request.</param>
    /// <param name="time">The clock of the record's time.</param>
    /// <param name="step">One of <see cref="KitchenSteps"/>.</param>
    /// <param name="key">The request's key; null does the step with no record.</param>
    /// <param name="request">What the request asks for: the command without its key.</param>
    /// <param name="act">The step. It saves its own changes and answers with the money shown.</param>
    /// <param name="redact">Hides from the answer what the caller may not see now, on the first answer and on a repeat.</param>
    /// <param name="ct">The request's token.</param>
    public static async Task<Result<TAnswer>> RunAsync<TRequest, TAnswer>(
        KitchenDbContext db, ICurrentUser currentUser, TimeProvider time, string step, Guid? key, TRequest request,
        Func<Task<Result<TAnswer>>> act, Func<TAnswer, TAnswer>? redact, CancellationToken ct)
    {
        if (key is not { } id)
        {
            return Shown(await act(), redact);
        }

        if (!Guid.TryParse(currentUser.UserId, out Guid employeeId))
        {
            return DomainErrors.IdRequired;
        }

        string fingerprint = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, RequestJson)));
        await AdvisoryLock.AcquireXactAsync(db, [AdvisoryLockKey.For(NamespaceTag, id)], ct);
        HandledRequest? before = await db.HandledRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Key == id, ct);
        if (before is not null)
        {
            return before.EmployeeId == employeeId && before.Step == step && before.Fingerprint == fingerprint
                ? Shown(Result.Success(JsonSerializer.Deserialize<TAnswer>(before.Answer, AnswerJson)!), redact)
                : RequestKeyErrors.AlreadySaved;
        }

        Result<TAnswer> done = await act();
        if (done.IsFailure)
        {
            return done;
        }

        db.HandledRequests.Add(new HandledRequest
        {
            Key = id,
            EmployeeId = employeeId,
            Step = step,
            Fingerprint = fingerprint,
            Answer = JsonSerializer.Serialize(done.Value, AnswerJson),
            AtUtc = time.GetUtcNow().UtcDateTime,
        });
        await db.SaveChangesAsync(ct);
        return Shown(done, redact);
    }

    private static Result<TAnswer> Shown<TAnswer>(Result<TAnswer> answer, Func<TAnswer, TAnswer>? redact) =>
        answer.IsFailure || redact is null ? answer : Result.Success(redact(answer.Value!));

    /// <summary>5 and 5.0 are the same quantity.</summary>
    private sealed class PlainDecimalConverter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDecimal();

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString("G29", CultureInfo.InvariantCulture));
    }

    /// <summary>A file counts by the hash of its content.</summary>
    private sealed class ContentHashConverter : JsonConverter<byte[]>
    {
        public override byte[]? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetBytesFromBase64();

        public override void Write(Utf8JsonWriter writer, byte[] value, JsonSerializerOptions options) =>
            writer.WriteStringValue(Convert.ToHexStringLower(SHA256.HashData(value)));
    }
}
