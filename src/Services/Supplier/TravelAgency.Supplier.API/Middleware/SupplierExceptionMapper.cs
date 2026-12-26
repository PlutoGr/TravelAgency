using Microsoft.AspNetCore.Mvc;
using TravelAgency.Shared.Infrastructure.Middleware;

namespace TravelAgency.Supplier.API.Middleware;

internal sealed class SupplierExceptionMapper : IExceptionMapper
{
    public bool TryMap(Exception exception, HttpContext context, out (int StatusCode, ProblemDetails Details) result)
    {
        result = default;
        return false;
    }
}
