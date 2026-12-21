using Finance.Contracts.Funds;
using Inventory.Contracts;

namespace Beneficiaries.Infrastructure.Needs;

/// <summary>NWF: the other modules' reads a need's create and edit check against (item, warehouse, free stock for the
/// default warehouse, account in the caller's funds, expense category) - one injectable bundle.</summary>
internal sealed record NeedSources(
    IProductDirectory Products, IWarehouseDirectory Warehouses, IStockAvailabilityReader Stock, IAccountDirectory Accounts,
    IExpenseCategoryDirectory ExpenseCategories);
