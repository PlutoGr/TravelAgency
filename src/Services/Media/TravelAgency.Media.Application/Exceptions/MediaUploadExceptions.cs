namespace TravelAgency.Media.Application.Exceptions;

/// <summary>Холст больше настройки. Декодировать его нельзя: миниатюра не строится.</summary>
public sealed class CanvasTooLargeException(long pixels, long limit)
    : Exception($"Image canvas of {pixels} pixels exceeds {limit}.");

public sealed class UserDirectoryUnavailableException(string message) : Exception(message);

public sealed class UploadRateLimitException(string message) : Exception(message);

/// <summary>Транзакция резерва загрузки не прошла после повторов. Это не лимит, а временный отказ.</summary>
public sealed class UploadReservationUnavailableException(string message) : Exception(message);
