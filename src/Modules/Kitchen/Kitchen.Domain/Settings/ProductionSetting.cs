using SharedKernel;

namespace Kitchen.Domain.Settings;

/// <summary>
/// PNK D4 (owner, 2026-12-04): the production settings - one row (fixed id). The default fund and warehouse a new
/// production line starts with; the line's create window offers them only when they are set.
/// </summary>
internal sealed class ProductionSetting : Entity, IAuditable
{
    public static readonly Guid SingletonId = new("6b5f0e1a-2c3d-4e5f-8a9b-0c1d2e3f4a5b");

    private ProductionSetting()
    {
    }

    private ProductionSetting(Guid id)
        : base(id)
    {
    }

    public Guid? DefaultFundId { get; private set; }
    public Guid? DefaultWarehouseId { get; private set; }

    public static ProductionSetting New() => new(SingletonId);

    public void Set(Guid? defaultFundId, Guid? defaultWarehouseId)
    {
        DefaultFundId = defaultFundId;
        DefaultWarehouseId = defaultWarehouseId;
    }
}
