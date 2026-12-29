namespace TravelAgency.Supplier.Domain.Entities;

/// <summary>
/// Строка единого справочника питания. Коды шкалы: RO, BB, HB, FB, AI, UAI. Неизвестное питание показывается как OTHER «другое».
/// </summary>
public sealed class MealType
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}
