namespace TravelAgency.Identity.Infrastructure.Persistence;

/// <summary>
/// Идемпотентная заливка прав действующих менеджеров.
/// Повторный запуск уже созданные строки не переписывает.
/// </summary>
public static class ManagerRightsMigrationSql
{
    public const string BackfillExistingManagers =
        """
        INSERT INTO "ManagerRights" ("UserId", "CodesJson", "ShowcaseGrant")
        SELECT "Id", '["others-clients","take-queue","manage-foreign-bookings"]', TRUE
        FROM "Users"
        WHERE "Role" = 'Manager'
          AND NOT EXISTS (
              SELECT 1 FROM "ManagerRights" AS rights WHERE rights."UserId" = "Users"."Id"
          );
        """;
}
