using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>What a dialect writes for what the provider's generator leaves out of an operation (#544).</summary>
internal static class Completions
{
    public static List<string> Of(ISchemaDialect dialect, MigrationOperation operation)
    {
        const BindingFlags inside = BindingFlags.Instance | BindingFlags.NonPublic;

        // Only the kernel makes one and reads one, and it grants these tests no internals.
        var sql = (SchemaSql)Activator.CreateInstance(typeof(SchemaSql), inside, null, [dialect], null)!;
        dialect.Complete(operation, sql);
        return [.. ((IReadOnlyList<SqlOperation>)typeof(SchemaSql).GetProperty("Operations", inside)!.GetValue(sql)!).Select(statement => statement.Sql)];
    }
}
