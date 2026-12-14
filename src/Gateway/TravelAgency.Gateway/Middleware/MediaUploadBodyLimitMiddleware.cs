using Microsoft.AspNetCore.Http.Features;

namespace TravelAgency.Gateway.Middleware;

/// <summary>
/// Предел тела Kestrel для POST /api/v1/media/upload.
/// Число берётся из MaxRequestBodySize маршрута media-upload-route (то же, что применяет YARP).
/// Остальные пути остаются на пределе Kestrel по умолчанию.
/// </summary>
internal sealed class MediaUploadBodyLimitMiddleware
{
    internal const string LimitConfigKey =
        "ReverseProxy:Routes:media-upload-route:MaxRequestBodySize";

    private readonly RequestDelegate _next;
    private readonly long? _maxBodyBytes;

    public MediaUploadBodyLimitMiddleware(RequestDelegate next, IConfiguration configuration)
    {
        _next = next;
        var configured = configuration.GetValue<long?>(LimitConfigKey);
        _maxBodyBytes = configured is > 0 ? configured : null;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (_maxBodyBytes is long limit
            && HttpMethods.IsPost(context.Request.Method)
            && string.Equals(
                context.Request.Path.Value,
                "/api/v1/media/upload",
                StringComparison.OrdinalIgnoreCase))
        {
            var feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (feature is { IsReadOnly: false })
                feature.MaxRequestBodySize = limit;
        }

        await _next(context);
    }
}
