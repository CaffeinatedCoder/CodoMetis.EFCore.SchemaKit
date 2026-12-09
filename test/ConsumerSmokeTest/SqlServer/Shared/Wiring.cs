using CodoMetis.EFCore.SchemaKit;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Smoke;

/// <summary>
/// How every SQL Server consumer of the smoke test registers its database, and the three ways the
/// script takes a registration away. The PostgreSQL consumers' <c>Shared/Wiring.cs</c> is the same
/// on Npgsql's builder.
/// </summary>
/// <remarks>
/// <c>SMOKE_WIRING</c> is set by one row of the script: <c>package</c> (the default) is
/// <c>UseSqlServer(cs, o => o.UseSchemaKit())</c>; <c>none</c> leaves SchemaKit out; <c>kernel</c> is
/// the kernel's <c>UseSchemaKit()</c> on the outer builder. <c>SMOKE_BREAK</c> applies the same
/// removal to the whole run (<c>no-schemakit</c>, <c>kernel-only</c>, <c>user-differ</c>).
/// </remarks>
public static class Wiring
{
    // A row that sets SMOKE_WIRING asks for a refusal and keeps it under SMOKE_BREAK: the break is
    // for the paths that expect SchemaKit to be there.
    private static string? Explicit => Environment.GetEnvironmentVariable("SMOKE_WIRING");

    private static string? Break => Explicit is null ? Environment.GetEnvironmentVariable("SMOKE_BREAK") : null;

    public static string Kind => Explicit ?? Break switch
    {
        "no-schemakit" => "none",
        "kernel-only" => "kernel",
        _ => "package",
    };

    public static bool UserDiffer
        => Break == "user-differ" || Environment.GetEnvironmentVariable("SMOKE_USER_DIFFER") == "1";

    public static string Connection => Environment.GetEnvironmentVariable("SMOKE_DB")
        ?? throw new InvalidOperationException("SMOKE_DB is not set.");

    public static TBuilder UseServer<TBuilder>(this TBuilder builder, Action<SqlServerDbContextOptionsBuilder>? sqlServer = null)
        where TBuilder : DbContextOptionsBuilder
    {
        switch (Kind)
        {
            case "package":
                builder.UseSqlServer(Connection, o =>
                {
                    o.UseSchemaKit();
                    sqlServer?.Invoke(o);
                });
                break;
            case "none":
                builder.UseSqlServer(Connection, o => sqlServer?.Invoke(o));
                break;
            case "kernel":
                builder.UseSqlServer(Connection, o => sqlServer?.Invoke(o)).UseSchemaKit();
                break;
            default:
                throw new InvalidOperationException($"Unknown wiring '{Kind}'.");
        }

        return builder;
    }
}

#pragma warning disable EF1001
/// <summary>
/// A consumer's own design-time services that register a differ (SMOKE_USER_DIFFER=1). EF Core adds
/// them last, so this differ, not the context's, scaffolds the migration. SchemaKit cannot guard
/// that (design/schemakit-core-plan.md, section 3.2): it is the control that shows the checks of the
/// script look at the database, since they must see the indexes missing here.
/// </summary>
public sealed class UserDesignTimeServices : IDesignTimeServices
{
    public void ConfigureDesignTimeServices(IServiceCollection services)
    {
        if (Wiring.UserDiffer)
            services.AddScoped<IMigrationsModelDiffer, Microsoft.EntityFrameworkCore.Migrations.Internal.MigrationsModelDiffer>();
    }
}
#pragma warning restore EF1001
