using SharedKernel;
namespace Finance.Domain.Loans;

/// <summary>
/// R2-FIX-1 (I-2): the re-pack of a loan's live allocations, as one pure rule shared by the collection reversal
/// (<c>LoanLedger</c>) and the one-time repair of a pre-fix hole (<c>LoanRepackSeeder</c>). The live allocations are
/// re-laid oldest first (DueDate, SeqNo), source by source - the opening allocations first, then each collection in the
/// order of its approval (<c>ApprovedAtUtc</c>, then <c>Number</c>) - so the installments are always a filled prefix. When
/// the layout changes, every live row is reversed with <c>causeId</c> (the collection reversal that caused it) and the new
/// rows carry the same <c>TransactionId</c>/<c>IsOpening</c>; <c>PaidAmount</c> is re-set. Each source's total, and so the
/// loan's <c>CollectedAmount</c>, is unchanged. An unchanged layout changes nothing (returns null).
/// </summary>
internal static class LoanRepack
{
    public static Result<IReadOnlyList<LoanAllocation>?> Apply(
        IReadOnlyList<LoanInstallment> installments, IReadOnlyList<LoanAllocation> live,
        IReadOnlyDictionary<Guid, (DateTime? ApprovedAtUtc, string Number)> documents, Guid causeId, DateTime nowUtc)
    {
        if (live.Count == 0)
        {
            return Result.Success<IReadOnlyList<LoanAllocation>?>(null);
        }

        var sources = live.GroupBy(a => a.TransactionId)
            .Select(g => new { TransactionId = g.Key, g.First().LoanId, Total = g.Sum(a => a.Amount) })
            .OrderBy(x => x.TransactionId is null ? 0 : 1)
            .ThenBy(x => x.TransactionId is Guid id ? documents[id].ApprovedAtUtc : null)
            .ThenBy(x => x.TransactionId is Guid id ? documents[id].Number : string.Empty, StringComparer.Ordinal)
            .ToList();

        List<LoanInstallment> ordered = [.. installments.OrderBy(i => i.DueDate).ThenBy(i => i.SeqNo)];
        var paid = ordered.ToDictionary(i => i.Id, _ => 0m);
        var layout = new List<(Guid? TransactionId, Guid LoanId, Guid InstallmentId, decimal Amount)>();
        foreach (var source in sources)
        {
            decimal left = source.Total;
            foreach (LoanInstallment installment in ordered)
            {
                if (left <= 0)
                {
                    break;
                }

                decimal applied = Math.Min(installment.Amount - paid[installment.Id], left);
                if (applied > 0)
                {
                    layout.Add((source.TransactionId, source.LoanId, installment.Id, applied));
                    paid[installment.Id] += applied;
                    left -= applied;
                }
            }
        }

        static string Key(Guid? transactionId, Guid installmentId, decimal amount) => $"{transactionId}|{installmentId}|{amount:0.00}";
        List<string> current = [.. live.Select(a => Key(a.TransactionId, a.InstallmentId, a.Amount)).Order(StringComparer.Ordinal)];
        List<string> target = [.. layout.Select(x => Key(x.TransactionId, x.InstallmentId, x.Amount)).Order(StringComparer.Ordinal)];
        if (current.SequenceEqual(target, StringComparer.Ordinal))
        {
            return Result.Success<IReadOnlyList<LoanAllocation>?>(null);
        }

        foreach (LoanAllocation allocation in live)
        {
            Result reverseResult = allocation.Reverse(causeId, nowUtc);
            if (reverseResult.IsFailure)
            {
                return reverseResult.Error;
            }
        }

        foreach (LoanInstallment installment in installments)
        {
            Result setPaidResult = installment.SetPaid(paid[installment.Id]);
            if (setPaidResult.IsFailure)
            {
                return setPaidResult.Error;
            }
        }

        List<LoanAllocation> relaid = [];
        foreach ((Guid? transactionId, Guid loanId, Guid installmentId, decimal amount) in layout)
        {
            Result<LoanAllocation> row = LoanAllocation.Relay(transactionId, loanId, installmentId, amount, nowUtc);
            if (row.IsFailure)
            {
                return row.Error;
            }

            relaid.Add(row.Value!);
        }

        return Result.Success<IReadOnlyList<LoanAllocation>?>(relaid);
    }
}
