using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Application.Settings;

namespace TravelAgency.Media.Infrastructure.Scanning;

/// <summary>
/// Клиент clamd INSTREAM. Ответ <c>stream: OK</c> — чисто, <c>FOUND</c> — вредоносное.
/// Ошибка соединения и любой другой ответ оставляют файл в проверке.
/// </summary>
public sealed class ClamAvScanner(IOptions<ClamAvSettings> options, ILogger<ClamAvScanner> logger) : IAntivirusScanner
{
    public async Task<AntivirusScanResult> ScanAsync(Stream content, CancellationToken ct)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.Host) || settings.Port <= 0)
            return new AntivirusScanResult(AntivirusVerdict.Unavailable, null);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (settings.ScanTimeout > TimeSpan.Zero)
            timeout.CancelAfter(settings.ScanTimeout);

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(settings.Host, settings.Port, timeout.Token);
            await using var stream = client.GetStream();
            await stream.WriteAsync("nINSTREAM\n"u8.ToArray(), timeout.Token);

            var buffer = new byte[8192];
            var length = new byte[4];
            int read;
            while ((read = await content.ReadAsync(buffer.AsMemory(0, buffer.Length), timeout.Token)) > 0)
            {
                BinaryPrimitives.WriteUInt32BigEndian(length, (uint)read);
                await stream.WriteAsync(length, timeout.Token);
                await stream.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
            }

            Array.Clear(length);
            await stream.WriteAsync(length, timeout.Token);

            using var reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            var line = await reader.ReadLineAsync(timeout.Token);
            return Parse(line);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "ClamAV недоступен");
            return new AntivirusScanResult(AntivirusVerdict.Unavailable, null);
        }
    }

    internal static AntivirusScanResult Parse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return new AntivirusScanResult(AntivirusVerdict.Unavailable, null);

        var text = line.Trim();
        const string found = " FOUND";
        if (text.EndsWith(found, StringComparison.Ordinal))
        {
            var signature = text[..^found.Length];
            var colon = signature.IndexOf(':');
            if (colon >= 0)
                signature = signature[(colon + 1)..];

            return new AntivirusScanResult(AntivirusVerdict.Infected, signature.Trim());
        }

        if (text.EndsWith(": OK", StringComparison.Ordinal))
            return new AntivirusScanResult(AntivirusVerdict.Clean, null);

        return new AntivirusScanResult(AntivirusVerdict.Unavailable, null);
    }
}
