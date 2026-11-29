using System.Globalization;
using Aspire.Hosting.ApplicationModel;
using Npgsql;

namespace WowsKarma.AppHost.Commands;

internal static class RoleMaintenanceCommands
{
    public static IResourceBuilder<PostgresDatabaseResource> WithRoleMaintenanceCommands(
        this IResourceBuilder<PostgresDatabaseResource> database) =>
        database.WithCommand(
            "add-user-roles",
            "Add user roles",
            context => AddUserRolesAsync(database.Resource, context),
            commandOptions: new CommandOptions
            {
                Description = "Grant existing API roles to a registered user in this database.",
                Arguments =
                [
                    new InteractionInput { Name = "wgid", Label = "WGID", InputType = InputType.Text, Required = true },
                    new InteractionInput
                    {
                        Name = "roles",
                        Label = "Role names",
                        InputType = InputType.Text,
                        Description = "Enter comma-separated internal names, such as admin, mod.",
                        Placeholder = "admin, mod",
                        Required = true
                    }
                ]
            });

    private static async Task<ExecuteCommandResult> AddUserRolesAsync(
        PostgresDatabaseResource database, ExecuteCommandContext context)
    {
        if (!uint.TryParse(context.Arguments.GetString("wgid")?.Trim(), NumberStyles.None,
                CultureInfo.InvariantCulture, out var wgid) || wgid == 0)
            return CommandResults.Failure("Enter a positive Wargaming account ID.");

        var roles = (context.Arguments.GetString("roles") ?? "")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (roles.Length == 0)
            return CommandResults.Failure("Enter at least one internal role name.");

        var cancellationToken = context.CancellationToken;
        var connectionString = await database.ConnectionStringExpression.GetValueAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(connectionString))
            return CommandResults.Failure($"The connection string for {database.Name} is unavailable.");

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        // Resolve every role in the same statement as the insert so an invalid name prevents all grants.
        await using var command = new NpgsqlCommand("""
            WITH target_user AS (
                SELECT "Id" FROM auth."Users" WHERE "Id" = $1
            ), resolved_roles AS (
                SELECT requested.name, min(role."Id") AS id, count(role."Id") AS matches
                FROM unnest($2::text[]) AS requested(name)
                LEFT JOIN auth."Roles" AS role ON role."InternalName" = requested.name
                GROUP BY requested.name
            ), invalid_roles AS (
                SELECT name FROM resolved_roles WHERE matches <> 1
            ), added_roles AS (
                INSERT INTO auth."RoleUser" ("RolesId", "UsersId")
                SELECT role.id, target_user."Id"
                FROM resolved_roles AS role CROSS JOIN target_user
                WHERE NOT EXISTS (SELECT 1 FROM invalid_roles)
                ORDER BY role.id
                ON CONFLICT ("RolesId", "UsersId") DO NOTHING
                RETURNING "RolesId"
            )
            SELECT EXISTS (SELECT 1 FROM target_user),
                   ARRAY(SELECT name FROM invalid_roles ORDER BY name),
                   (SELECT count(*) FROM added_roles)
            """, connection);
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = wgid });
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = roles });

        try
        {
            await using var result = await command.ExecuteReaderAsync(cancellationToken);
            await result.ReadAsync(cancellationToken);

            if (!result.GetBoolean(0))
                return CommandResults.Failure($"No registered user has WGID {wgid}. The user must sign in first.");

            var invalidRoles = result.GetFieldValue<string[]>(1);
            if (invalidRoles.Length != 0)
                return CommandResults.Failure($"Unknown or ambiguous role names: {string.Join(", ", invalidRoles)}.");

            var added = result.GetInt64(2);
            return CommandResults.Success($"WGID {wgid}: {added} added, {roles.Length - added} already assigned.");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return CommandResults.Failure("Start the API and wait for its database migrations to finish before retrying.");
        }
    }
}
