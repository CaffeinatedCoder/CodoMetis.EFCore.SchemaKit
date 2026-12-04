namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>The package's messages, in one place.</summary>
internal static class SqlServerStrings
{
    public static string NameTooLong(string name, int length, int limit)
        => $"The name '{name}' is {length} long and SQL Server keeps {limit}: the server refuses a longer name (Msg 103).";

    public static string KeyTakesAProperty(string lambda)
        => $"A key of a SQL Server index is one property, and '{lambda}' is more than that: SQL Server has no index on an expression. " +
           "Give the expression a computed column that is persisted, HasComputedColumnSql(…, stored: true), and name that column's property as the key.";

    public static string IncludeTakesAProperty(string lambda)
        => $"An included column is one property, and '{lambda}' is more than that: an index carries columns, not expressions.";

    public static string NoIndexOnAMember(string container, string member)
        => $"'{member}' is a member of the JSON document in the column '{container}', and an index of SQL Server is made of columns. " +
           "Give the member a computed column that is persisted, and name that column's property in the index.";

    public const string ColumnsOnly = "An index of SQL Server is made of columns: nothing but a property is written for one.";

    public const string IndexNeedsAKey = "An index needs at least one key, and none of them may be null.";

    public const string IncludeNeedsAPath = "An included column is the path of a property, and none of them may be empty.";

    public static string KeyTwice(string path)
        => $"'{path}' is a key of the index twice. SQL Server takes a column once in an index (Msg 1909).";

    public static string IncludedTwice(string path)
        => $"'{path}' is carried by the index twice. SQL Server takes a column once in an index (Msg 1909).";

    public static string KeyAlsoIncluded(string path)
        => $"'{path}' is a key of the index and is also a column it carries. SQL Server takes a column once in an index (Msg 1909), " +
           "and an index holds its keys already: take the property out of the included columns. " +
           "In a `with` that changes both lists each is checked as it is set, so set first the list that gives the property up.";

    public static string OutOfRange(string name, int low, int high)
        => $"{name} is from {low} to {high} on SQL Server.";

    public static string UnknownKind(string owner, string kind)
        => $"A declaration of '{owner}' has the kind '{kind}', which this version does not know. It was written by a newer version of the package.";

    public static string UnknownCompression(string token)
        => $"A declaration has the compression '{token}', which this version does not know: it is none, row or page.";

    public static string ReadThroughAnotherMember(string member, string entityType, string declaration)
        => $"The {declaration} was made over an interface and reads '{member}', which '{entityType}' implements explicitly. " +
           "A declaration names a property of the entity type, so it would read another property of that name or none. " +
           $"Make the declaration over '{entityType}' itself, or implement the member as a public property.";
}
