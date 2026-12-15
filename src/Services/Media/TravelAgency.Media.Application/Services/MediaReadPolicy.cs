using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Media.Application.Services;

/// <summary>Кто может видеть метаданные файла. Содержимое вложения чата проверяется отдельно.</summary>
public static class MediaReadPolicy
{
    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".bat", ".cmd", ".ps1", ".psm1", ".sh", ".bash", ".js", ".mjs",
        ".html", ".htm", ".svg", ".apk", ".jar", ".com", ".scr", ".vbs", ".wsf", ".dll",
        ".php", ".asp", ".aspx", ".jsp", ".cgi", ".command"
    };

    public static bool CanRead(MediaFile file, Guid userId, IReadOnlyList<string> roles)
    {
        if (file.IsPublic && MediaPurposes.IsTourImage(file.Purpose))
            return true;

        if (IsOwner(file, userId))
            return true;

        if (HasManagerOrAdmin(roles))
            return true;

        return MediaPurposes.IsChatAttachment(file.Purpose)
            && file.ChatClientId is Guid chatClient
            && chatClient == userId;
    }

    public static bool IsOwner(MediaFile file, Guid userId) =>
        string.Equals(file.OwnerId, userId.ToString(), StringComparison.OrdinalIgnoreCase);

    public static bool HasManagerOrAdmin(IReadOnlyList<string> roles)
    {
        foreach (var role in roles)
        {
            if (string.Equals(role, AppRoles.Manager, StringComparison.Ordinal)
                || string.Equals(role, AppRoles.Admin, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    public static bool IsSafeImage(string? contentType) =>
        contentType is "image/jpeg" or "image/png" or "image/webp" or "image/gif";

    public static bool HasDangerousExtension(string? fileName)
    {
        var safe = AttachmentContentDisposition.SafeName(fileName);
        var extension = Path.GetExtension(safe);
        return extension.Length > 0 && DangerousExtensions.Contains(extension);
    }

    /// <summary>Тип ответа на скачивание. Картинка — только проверенное изображение с пересобранной миниатюрой.</summary>
    public static string DownloadContentType(MediaFile file)
    {
        if (!IsSafeImage(file.ContentType) || HasDangerousExtension(file.OriginalFileName))
            return AttachmentContentDisposition.OctetStream;

        if (MediaPurposes.IsChatAttachment(file.Purpose)
            && !file.Thumbnails.Any(thumbnail => thumbnail.SizeCode == MediaPurposes.ChatPreviewSize))
            return AttachmentContentDisposition.OctetStream;

        return file.ContentType;
    }
}
