namespace Hr.Application.Features.Leaves;

/// <summary>
/// RV1 (HR-M1): the advisory-lock key that serialises leave approvals for one employee. Two
/// approvals of two different requests for the same employee each re-checked caps that sum only
/// Approved rows, so both passed and the annual entitlement or the monthly hours cap could be
/// overshot (write skew). Taken with <c>AdvisoryLock.AcquireXactAsync</c> after the request is read
/// and before the policy re-check; held until the command's transaction ends, so the second
/// approval's re-check sees the first one committed. Built like <c>BeneficiaryNeedLock</c>: a
/// 16-bit tag (<c>0x4C56</c>, "LV") in the high bits, the employee id's random tail below.
/// </summary>
internal static class LeaveEmployeeLock
{
    private const long NamespaceTag = 0x4C56;

    public static long KeyFor(Guid employeeId)
    {
        Span<byte> bytes = stackalloc byte[16];
        employeeId.TryWriteBytes(bytes);

        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return (NamespaceTag << 48) | tail;
    }
}
