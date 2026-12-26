FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["src/Services/Supplier/TravelAgency.Supplier.API/TravelAgency.Supplier.API.csproj", "src/Services/Supplier/TravelAgency.Supplier.API/"]
COPY ["src/Services/Supplier/TravelAgency.Supplier.Application/TravelAgency.Supplier.Application.csproj", "src/Services/Supplier/TravelAgency.Supplier.Application/"]
COPY ["src/Services/Supplier/TravelAgency.Supplier.Domain/TravelAgency.Supplier.Domain.csproj", "src/Services/Supplier/TravelAgency.Supplier.Domain/"]
COPY ["src/Services/Supplier/TravelAgency.Supplier.Infrastructure/TravelAgency.Supplier.Infrastructure.csproj", "src/Services/Supplier/TravelAgency.Supplier.Infrastructure/"]
COPY ["src/Shared/TravelAgency.Shared.Contracts/TravelAgency.Shared.Contracts.csproj", "src/Shared/TravelAgency.Shared.Contracts/"]
COPY ["src/Shared/TravelAgency.Shared.Infrastructure/TravelAgency.Shared.Infrastructure.csproj", "src/Shared/TravelAgency.Shared.Infrastructure/"]
COPY ["src/Shared/TravelAgency.Contracts.Grpc/TravelAgency.Contracts.Grpc.csproj", "src/Shared/TravelAgency.Contracts.Grpc/"]
COPY ["src/Shared/TravelAgency.Contracts.Grpc/Protos/", "src/Shared/TravelAgency.Contracts.Grpc/Protos/"]
RUN dotnet restore "src/Services/Supplier/TravelAgency.Supplier.API/TravelAgency.Supplier.API.csproj"
COPY . .
WORKDIR "/src/src/Services/Supplier/TravelAgency.Supplier.API"
RUN dotnet build -c Release -o /app/build

FROM build AS publish
RUN dotnet publish -c Release -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "TravelAgency.Supplier.API.dll"]
