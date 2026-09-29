namespace Finance.Domain.Enums;

/// <summary>O4: per sponsor (global default in <c>fin.Settings</c>). <see cref="Credit"/> keeps the excess as a credit
/// allocation on the sponsorship; <see cref="Reject"/> refuses it (409 <c>Sponsorship.Overpaid</c>).</summary>
internal enum OverpaymentPolicy : byte
{
    Reject = 1,
    Credit = 2,
}
