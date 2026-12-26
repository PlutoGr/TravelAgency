using System.Text.RegularExpressions;
using Npgsql;

namespace TravelAgency.Supplier.Infrastructure.Persistence;

/// <summary>
/// На уже поднятом сервере том PostgreSQL не выполняет init-db.sql повторно,
/// поэтому база travel_supplier создаётся при старте, если её ещё нет.
/// </summary>
internal static partial class SupplierDatabase
{
    public static void EnsureCreated(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var database = builder.Database;
        if (string.IsNullOrWhiteSpace(database) || !SafeIdentifier().IsMatch(database))
            throw new InvalidOperationException("Имя базы SupplierDb задано неверно.");

        builder.Database = "postgres";
        using var connection = new NpgsqlConnection(builder.ConnectionString);
        connection.Open();

        using (var exists = connection.CreateCommand())
        {
            exists.CommandText = "SELECT 1 FROM pg_database WHERE datname = @name";
            exists.Parameters.AddWithValue("name", database);
            if (exists.ExecuteScalar() is not null)
                return;
        }

        using var create = connection.CreateCommand();
        create.CommandText = $"CREATE DATABASE \"{database}\"";
        create.ExecuteNonQuery();
    }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex SafeIdentifier();
}
