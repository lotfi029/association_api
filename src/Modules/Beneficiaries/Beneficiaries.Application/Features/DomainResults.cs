using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>FC-FIX-2 (Part A): the domain returns <see cref="Result{TValue}"/> instead of throwing; this stages a row the
/// domain accepted, so a caller writes one statement and one failure check.</summary>
internal static class DomainResults
{
    public static Result<T> AddTo<T>(this Result<T> created, DbSet<T> set)
        where T : class
    {
        if (created.IsSuccess)
        {
            set.Add(created.Value!);
        }

        return created;
    }
}
