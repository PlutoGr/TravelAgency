namespace TravelAgency.Media.Application.Settings;

public sealed class HotelImageUploadSettings
{
    /// <summary>Сколько байт ещё можно прочитать из уже отклонённого потока hotel-image.</summary>
    public long RejectedDrainMaxBytes { get; init; } = 32L * 1024 * 1024;

    /// <summary>Сколько ждать дочитывания уже отклонённого потока hotel-image.</summary>
    public TimeSpan RejectedDrainTimeout { get; init; } = TimeSpan.FromSeconds(15);
}
