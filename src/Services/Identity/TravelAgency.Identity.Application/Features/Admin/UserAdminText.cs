namespace TravelAgency.Identity.Application.Features.Admin;

public static class UserAdminText
{
    public const string LastAdmin = "Нельзя: в системе должен остаться хотя бы один администратор";
    public const string SelfBlock = "Нельзя заблокировать собственный аккаунт";
    public const string SelfDowngrade = "Нельзя понизить собственную роль";
    public const string AlreadyBlocked = "Пользователь уже заблокирован";
    public const string NotBlocked = "Пользователь не заблокирован";
    public const string UnknownRole = "Неизвестная роль";
    public const string UnknownStatus = "Неизвестный статус";
    public const string QueryTooLong = "Запрос не длиннее 100 символов";
    public const string InvalidPage = "Неверный номер страницы";
    public const string RoleChanged = "Роль изменена";
    public const string RoleUnchanged = "Роль не изменилась";
    public const string UserBlocked = "Пользователь заблокирован";
    public const string UserUnblocked = "Пользователь разблокирован";
    public const string ActorNotAdmin = "Недостаточно прав";
    public const string RightsChanged = "Права изменены";
    public const string RightsUnchanged = "Права не изменились";
    public const string RightsRequired = "Нужен полный список прав";
    public const string UnknownRight = "Неизвестное право";
    public const string RightsOnlyForManager = "Права задаются только менеджеру";
    public const string AdminRightsFixed = "Права администратора не настраиваются";
    public const string SelfRights = "Нельзя менять собственные права";
    public const string UserNotFound = "Пользователь не найден";
    public const string ReasonRequired = "Укажите причину блокировки";
    public const string ReasonTooLong = "Причина не длиннее 500 символов";
    public const string BookingUnavailable = "Сервис заявок недоступен. Роль и блокировка не изменены.";
    public const string ReturnDidNotFinish = "Не удалось вернуть заявки в очередь. Роль и блокировка не изменены.";
    public const string BookingCountUnavailable = "Сервис заявок недоступен. Число заявок получить нельзя.";
    public const string UnfinishedOnlyForManager = "Число незавершённых заявок есть только у менеджера";
    public const string ActiveStatus = "Active";
    public const string BlockedStatus = "Blocked";

    public const int PageSize = 20;
    public const int MaxQueryLength = 100;
    public const int AuditTake = 50;
}
