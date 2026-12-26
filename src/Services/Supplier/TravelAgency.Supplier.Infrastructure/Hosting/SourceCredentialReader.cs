using Microsoft.Extensions.Configuration;
using TravelAgency.Supplier.Application.Hosting;

namespace TravelAgency.Supplier.Infrastructure.Hosting;

/// <summary>
/// Учётные данные источника читаются только из конфигурации Sources:&lt;code&gt;:*.
/// </summary>
public sealed class SourceCredentialReader(IConfiguration configuration) : ISourceCredentialReader
{
    public string? Get(string sourceCode, string key)
        => configuration[$"Sources:{sourceCode}:{key}"];

    public bool ContainsSecret(string sourceCode, string? text)
        => Redact(sourceCode, text) != text;

    public string? Redact(string sourceCode, string? text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        var redacted = text;
        foreach (var child in configuration.GetSection($"Sources:{sourceCode}").GetChildren())
        {
            if (IsSecretKey(child.Key) && !string.IsNullOrEmpty(child.Value))
                redacted = redacted.Replace(child.Value, "***", StringComparison.Ordinal);
        }

        return redacted;
    }

    public static bool IsSecretKey(string key)
        => key.Contains("key", StringComparison.OrdinalIgnoreCase)
           || key.Contains("password", StringComparison.OrdinalIgnoreCase)
           || key.Contains("secret", StringComparison.OrdinalIgnoreCase)
           || key.Contains("token", StringComparison.OrdinalIgnoreCase)
           || key.Contains("login", StringComparison.OrdinalIgnoreCase);
}
