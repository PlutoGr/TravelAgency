using TravelAgency.Contracts.Grpc.Supplier;

namespace TravelAgency.Supplier.Infrastructure.GrpcServices;

/// <summary>
/// Каркас gRPC-сервиса. Методы снимка и сводок отелей заполняет следующая фича эпика.
/// Вызов без сервисного токена отклоняет общий перехватчик.
/// </summary>
public sealed class SupplierGrpcService : SupplierService.SupplierServiceBase
{
}
