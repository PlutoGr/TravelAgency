namespace TravelAgency.Media.Application.Interfaces;

/// <summary>Сигнал попытки захвата файла на проверку. В бою пустой, тестам нужен без ожидания по часам.</summary>
public interface IScanClaimObserver
{
    /// <summary>До обновления строки. В бою сразу продолжается, тесту даёт дождаться второй попытки.</summary>
    Task BeforeClaimAsync();

    void OnClaimAttempted();
}
