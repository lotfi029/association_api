namespace Beneficiaries.Application.Features;

/// <summary>
/// RV3 (INV-F9): the advisory-lock key for one (beneficiary, product) pair, taken by
/// <c>CreateNeedHandler.HasOverlapAsync</c> so the FR-NED-006 overlap check and the insert that follows it
/// are serialised. Built like <c>BeneficiaryNeedLock</c>: a 16-bit tag (<c>0x4250</c>, "BP") in the high
/// bits, the XOR of the two ids' random tails below. A collision between two different pairs only
/// serialises them - never a wrong answer.
/// </summary>
internal static class NeedPairLock
{
    private const long NamespaceTag = 0x4250;

    public static long KeyFor(Guid beneficiaryId, Guid productId) => (NamespaceTag << 48) | (Tail(beneficiaryId) ^ Tail(productId));

    private static long Tail(Guid id)
    {
        Span<byte> bytes = stackalloc byte[16];
        id.TryWriteBytes(bytes);

        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return tail;
    }
}
