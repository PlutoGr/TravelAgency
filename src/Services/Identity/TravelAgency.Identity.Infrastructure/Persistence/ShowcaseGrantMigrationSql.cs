namespace TravelAgency.Identity.Infrastructure.Persistence;

/// <summary>
/// Разовая выдача права «Витрина» строкам с признаком ShowcaseGrant.
/// Повторный запуск миграции EF не выполняется; SQL сам не дублирует код.
/// </summary>
public static class ShowcaseGrantMigrationSql
{
    public const string GrantShowcase =
        """
        UPDATE "ManagerRights"
        SET "CodesJson" = (("CodesJson"::jsonb) || '["showcase"]'::jsonb)::text
        WHERE "ShowcaseGrant" = TRUE
          AND NOT (("CodesJson"::jsonb) @> '["showcase"]'::jsonb);
        """;

    public const string RevokeShowcase =
        """
        UPDATE "ManagerRights"
        SET "CodesJson" = (
            SELECT COALESCE(jsonb_agg(value), '[]'::jsonb)::text
            FROM jsonb_array_elements_text("CodesJson"::jsonb) AS t(value)
            WHERE value <> 'showcase'
        )
        WHERE "ShowcaseGrant" = TRUE;
        """;
}
