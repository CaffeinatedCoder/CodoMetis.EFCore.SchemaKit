namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>The package's messages, in one place.</summary>
internal static class SqlServerStrings
{
    public static string NameTooLong(string name, int length, int limit)
        => $"The name '{name}' is {length} long and SQL Server keeps {limit}: the server refuses a longer name (Msg 103).";
}
