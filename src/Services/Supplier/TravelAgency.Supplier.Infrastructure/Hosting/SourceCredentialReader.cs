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
        var secrets = configuration.GetSection($"Sources:{sourceCode}").GetChildren()
            .Where(child => IsSecretKey(child.Key) && !string.IsNullOrEmpty(child.Value))
            .Select(child => child.Value!)
            .OrderByDescending(value => value.Length);
        foreach (var secret in secrets)
            redacted = redacted.Replace(secret, "***", StringComparison.Ordinal);

        return redacted;
    }

    public static bool IsSecretKey(string key)
        => key.Contains("key", StringComparison.OrdinalIgnoreCase)
           || key.Contains("password", StringComparison.OrdinalIgnoreCase)
           || key.Contains("secret", StringComparison.OrdinalIgnoreCase)
           || key.Contains("token", StringComparison.OrdinalIgnoreCase)
           || key.Contains("login", StringComparison.OrdinalIgnoreCase);
}
