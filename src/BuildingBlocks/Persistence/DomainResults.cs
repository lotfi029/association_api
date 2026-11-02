using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace BuildingBlocks.Persistence;

/// <summary>FC-FIX-2 / DR: no module's domain throws - a factory returns <see cref="Result{TValue}"/>, a mutator that can fail
/// returns <see cref="Result"/>. A CQRS handler checks the result and returns its <see cref="Error"/>; these helpers cover the
/// two other shapes.</summary>
public static class DomainResults
{
    /// <summary>Stages a row the domain accepted, so a caller writes one statement and one failure check.</summary>
    public static Result<T> AddTo<T>(this Result<T> created, DbSet<T> set)
        where T : class
    {
        if (created.IsSuccess)
        {
            set.Add(created.Value!);
        }

        return created;
    }

    /// <summary>For a system caller with no request to answer (a seeder, an inbox handler, a job): a domain refusal there is an
    /// invariant the caller broke, so it stays an exception - a seeder fails fast, an inbox handler goes to the outbox retry,
    /// exactly as when the domain threw. Never call this from a CQRS handler.</summary>
    public static T ValueOrThrow<T>(this Result<T> result) =>
        result.IsSuccess ? result.Value! : throw new InvalidOperationException($"{result.Error.Code}: {result.Error.Description}");

    /// <inheritdoc cref="ValueOrThrow{T}"/>
    public static void ThrowIfFailed(this Result result)
    {
        if (result.IsFailure)
        {
            throw new InvalidOperationException($"{result.Error.Code}: {result.Error.Description}");
        }
    }

    /// <summary>Collects several domain results: the first failure, or every value in order.</summary>
    public static Result<List<T>> Collect<T>(this IEnumerable<Result<T>> results)
    {
        List<T> values = [];
        foreach (Result<T> result in results)
        {
            if (result.IsFailure)
            {
                return result.Error;
            }

            values.Add(result.Value!);
        }

        return values;
    }
}
