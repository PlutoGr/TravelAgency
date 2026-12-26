using TravelAgency.Supplier.API.Extensions;
using TravelAgency.Supplier.API.Middleware;
using TravelAgency.Supplier.Infrastructure.GrpcServices;
using TravelAgency.Shared.Infrastructure.GrpcServices;
using TravelAgency.Shared.Infrastructure.Hosting;
using TravelAgency.Shared.Infrastructure.Logging;
using TravelAgency.Shared.Infrastructure.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Host.AddSupplierSerilog();
builder.UseServiceListenPorts();
Program.ConfigureServices(builder);

var app = builder.Build();

Program.ConfigurePipeline(app);

app.Run();

public partial class Program
{
    public static void ConfigureServices(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<IExceptionMapper, SupplierExceptionMapper>();
        builder.Services.AddControllers();
        builder.Services.AddSupplierAuthentication(builder.Configuration);
        builder.Services.AddSupplierAuthorization();
        builder.Services.AddSupplierInfrastructure(builder.Configuration);
        builder.Services.AddSupplierCors(builder.Configuration);
        builder.Services.AddSupplierHealthChecks();
        builder.Services.AddSupplierSwagger();
        builder.Services.AddSupplierTracing();
        builder.Services.AddSingleton<GrpcAuthInterceptor>();
        builder.Services.AddGrpc(options => options.Interceptors.Add<GrpcAuthInterceptor>());
    }

    public static void ConfigurePipeline(WebApplication app)
    {
        app.UseGrpcListenPortGuard();
        app.UseSupplierMigrations();
        app.UseSupplierCors();

        app.UseTravelAgencyRequestLogging();
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseMiddleware<GlobalExceptionHandlerMiddleware>();

        if (app.Environment.IsDevelopment())
        {
            app.UseSupplierSwagger();
        }

        app.UseAuthentication();
        app.UseAuthorization();

        app.MapControllers();
        app.MapGrpcServiceOnGrpcPort<SupplierGrpcService>();
        app.MapSupplierHealthChecks();
    }
}
