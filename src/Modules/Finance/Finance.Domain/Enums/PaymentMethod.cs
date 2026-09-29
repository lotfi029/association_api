namespace Finance.Domain.Enums;

/// <summary>D-FIN-22: <see cref="Cash"/> needs a cash account; <see cref="BankTransfer"/>, <see cref="Cheque"/> and
/// <see cref="Card"/> need a bank account; <see cref="MobileWallet"/> (InstaPay / wallets) either.</summary>
internal enum PaymentMethod : byte
{
    Cash = 1,
    BankTransfer = 2,
    Cheque = 3,
    Card = 4,
    MobileWallet = 5,
}
