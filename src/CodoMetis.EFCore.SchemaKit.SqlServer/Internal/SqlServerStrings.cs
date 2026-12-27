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

    public static string NoIndexOnAMember(string index, string table, string column, string member)
        => $"{index} on the table '{table}' reads '{member}', a member of the JSON document in the column '{column}', and an index of SQL Server is made of columns.";

    public const string WayOutOfAMember =
        "Give the member a computed column that is persisted, and name that column's property as a key or as a column the index carries. " +
        "The condition of an index reads no member either: SQL Server compares a column there, and takes no computed one (Msg 10609).";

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

    public static string MadeOverAnInterfaceByAnotherPackage(string declaration, string @interface, string entityType)
        => $"The {declaration} was made over the interface '{@interface}' and is a declaration of another package, so DeclareSqlServer " +
           $"does not know which members it reads. Where '{entityType}' implements one of them explicitly, the declaration would read " +
           $"another property of that name or none. Make the declaration over '{entityType}' itself.";

    // ── The filter of an index ──

    public const string WhatAFilterTakes =
        "SQL Server takes in the filter of an index a property compared with a value, with the property first, and a test for null, joined by &&.";

    public const string ByHand =
        "What SQL Server takes otherwise, such as IN with a list of values, is written by hand: where: x => Sql.Raw<bool>(\"…\"), with a column as {Property}.";

    public static string FilterTakesNoOr(string lambda, string part)
        => $"'{part}' in '{lambda}' is an OR, and SQL Server takes none in the filter of an index (Msg 156). {WhatAFilterTakes} " +
           "Rows of two kinds are two indexes: declare each with its own condition and a name of its own.";

    public static string FilterComparesAColumn(string lambda, string part)
        => $"'{part}' in '{lambda}' compares something computed from a property, and the filter of an index compares the column as it is (Msg 10735). " +
           $"{WhatAFilterTakes} A computed column is no way round it: SQL Server takes none in a filter (Msg 10609).";

    public static string FilterComparesWithAValue(string lambda, string part)
        => $"'{part}' in '{lambda}' compares two properties, and the filter of an index compares a column with a value (Msg 10735). {WhatAFilterTakes}";

    public static string FilterHasTheColumnFirst(string lambda, string part)
        => $"'{part}' in '{lambda}' has the value first, and SQL Server takes the column first in the filter of an index (Msg 10735). Write the comparison the other way round.";

    public static string FilterReadsAComputedColumn(string column)
        => $"it reads the column '{column}', which is computed, and SQL Server takes no computed column in the filter of an index, persisted or not (Msg 10609).";

    public static string FilterReadsAClrType(string column, string storeType)
        => $"it reads the column '{column}' of the type '{storeType}', and SQL Server takes no column of a CLR type in the filter of an index, a test for null and SQL written by hand included (Msg 10619).";

    public static string FilterComparesAType(string column, string storeType)
        => $"it compares the column '{column}' of the type '{storeType}' with a value, and SQL Server compares no such column, in SQL written by hand either (Msg 402). A test for null is taken.";

    /// <summary>
    /// The way out where the reason is the column, that it is computed or its type: no other form of
    /// the condition is taken, so it names none.
    /// </summary>
    public const string FilterByAnotherColumn =
        "Filter by another column, such as a flag your application sets, or declare the index without a condition.";

    public static string SecondClusteredBesideTheKey(string key)
        => $"the primary key '{key}'";

    public static string SecondClusteredBesideAConstraint(string constraint)
        => $"the unique constraint '{constraint}', which the model says is clustered,";

    public static string SecondClusteredBesideAnIndex(string index)
        => $"EF Core's index '{index}', which the model says is clustered,";

    public const string WayOutOfAKeyThatSaysNothing =
        "A primary key is the table's clustered index unless the model says otherwise: say HasKey(…).IsClustered(false) on the entity type, " +
        "or declare the index with ss.Nonclustered(…).";

    public const string WayOutOfAClusteredKey =
        "The model says the primary key is clustered: say HasKey(…).IsClustered(false) instead, or declare the index with ss.Nonclustered(…).";

    public const string WayOutOfAClusteredConstraint =
        "Take IsClustered() off the alternate key, or declare the index with ss.Nonclustered(…).";

    public const string WayOutOfAClusteredIndex =
        "Take IsClustered() off EF Core's index, or declare the declared one with ss.Nonclustered(…). Where a migration has created EF Core's index " +
        "already, remove the index in one migration and add it again without IsClustered() in the next: EF Core writes the change as one step, " +
        "which SQL Server refuses (Msg 1925).";

    public const string WayOutOfTwoDeclared =
        "Declare all but one of them with ss.Nonclustered(…).";

    // ── A character EF Core's code does not carry ──

    public const string WayOutOfACharacterInTheCondition =
        "Compare with another value, or take the character out of the SQL of your own.";

    public const string WayOutOfACharacterInAName =
        "Take the character out of the name of the index, of its table or of the column that has it.";

    // ── A key of a type SQL Server takes for none ──

    public const string WayOutOfAKeyWithoutALength =
        "The type has no length (Msg 1919). Give the property one with HasMaxLength(…), up to 4000 characters, or 8000 for varchar and varbinary; " +
        "where the model states the column's type, state one that has a length, HasColumnType(\"nvarchar(450)\"). " +
        "Or take the property out of the keys and carry its column in the include: of ss.Nonclustered(…).";

    public const string WayOutOfAKeyNoIndexCarries =
        "SQL Server takes the type neither as a key (Msg 1919) nor as a column an index carries (Msg 1999): " +
        "map the property to a type with a length, HasColumnType(\"nvarchar(450)\") or HasColumnType(\"varbinary(900)\").";

    public const string WayOutOfAnXmlKey =
        "An index carries such a column and has none as a key (Msg 1977): take the property out of the keys, and carry its column in the include: of ss.Nonclustered(…).";

    public const string WayOutOfASpatialKey =
        "An index carries such a column and has none as a key (Msg 1978): take the property out of the keys, and carry its column in the include: of ss.Nonclustered(…).";

    public const string WayOutOfASparseKey =
        "The column is sparse, and SQL Server keeps no clustered index on one (Msg 1919): take IsSparse() off the property, or declare the index with ss.Nonclustered(…), which takes it.";

    // Behind the way out of a type that is no key, so that one message says both.
    public const string AndTheKeyIsSparse =
        "The column is sparse besides, and SQL Server keeps no clustered index on one whatever its type: take IsSparse() off the property as well, " +
        "or declare the index with ss.Nonclustered(…).";

    // ── A carried column, and an option beside a column ──

    public const string WayOutOfACarriedLargeObject =
        "Map the property to the type that holds the same and that an index carries, HasColumnType(\"nvarchar(max)\"), HasColumnType(\"varchar(max)\") or " +
        "HasColumnType(\"varbinary(max)\"), or take it out of include:.";

    public const string WayOutOfACompressionBesideASparseColumn =
        "The column is sparse, and SQL Server compresses no index of a table that has one (Msg 10622): take compression: out of the declaration, " +
        "or IsSparse() off the property.";

    // Beside every type but the first three the server builds the index online where the transaction
    // has written nothing before, which no migration that creates the table or changes the index can
    // say of itself (issues 578 and 585). So another of these types is no way out.
    public const string WayOutOfAnOnlineBuildBesideALargeObject =
        "SQL Server builds no clustered index online on a table with a text, an ntext or an image column (Msg 2725), and beside a column of a max type, " +
        "an xml, a geography or a geometry only where the migration has written nothing before it (Msg 10635), so never in one that creates the table or " +
        "rebuilds the index. A string property without a length is an nvarchar(max). Take online: out of the declaration, which writes no migration. " +
        "A migration that was never applied and has ONLINE = ON still fails: scaffold it again, or take ONLINE = ON out of it.";

    public const string FilterEndsEarly = "it ends where a comparison is not finished.";

    public const string FilterHasAnOr =
        "it has an OR (Msg 156). A comparison with a property that can be null keeps the rows where it is null, as C# does, and that is written with an OR: " +
        "x.Tag != \"a\" is [Tag] <> N'a' OR [Tag] IS NULL.";

    public const string WayOutOfAnOr =
        "To leave those rows out, test the property for null first: x.Tag != null && x.Tag != \"a\" has no OR. " +
        "Of several values, each stands behind the test with no other condition between them: x.Tag != null && x.Tag != \"a\" && x.Tag != \"b\".";

    public const string FilterHasANot =
        "it has a NOT (Msg 156). A negation of SQL written by hand is written as one, since nothing knows what holds where that SQL does not.";

    public const string WayOutOfANot =
        "Write the condition that holds instead into the SQL, Sql.Raw<bool>(\"{Rank} <= 1\") for !Sql.Raw<bool>(\"{Rank} > 1\").";

    public const string FilterHasACase =
        "it has a CASE (Msg 10735), which is how the negation of a comparison keeps the rows where the property is null.";

    public const string WayOutOfACase =
        "To leave those rows out, test the property for null first, with HasValue: x.Score.HasValue && !(x.Score > 5) has no CASE.";

    public const string FilterCastsAColumn =
        "it casts where a column has to stand as it is (Msg 10735). A property compared with a value of a wider type is cast to that type.";

    public const string WayOutOfACastColumn =
        "Compare the property with a value of its own type, x.Count == 5 and not x.Count == 5L.";

    public static string FilterHasAColumnThere(string path)
        => $"'{path}' stands where a value has to (Msg 10735): a column is compared with a value, not with another column.";

    public const string FilterHasSqlByHandThere = "SQL written by hand stands where a value has to.";

    public static string FilterHasAValueFirst(string literal)
        => $"the value {literal} stands first, and the column has to (Msg 10735).";

    public static string FilterHasSomethingElse(string token)
        => $"'{token}' is nothing a filter has there.";

    public const string FilterHasAValueOfMax =
        "it compares with a value of a type with max, which SQL Server compares no column with in a filter (Msg 10612).";

    // ── A statement as a string constant ──
    //
    // Each reason says what a test shows and no more:
    // A_backslash_at_the_end_of_a_line_is_taken_out_of_a_constant,
    // A_line_that_is_GO_inside_a_constant_is_not_cut_by_EF_Cores_commands (and on a server
    // What_5x_built_is_dropped_and_built_again), and for a line break in a quote
    // A_line_break_is_written_anew_by_EF_Cores_commands and
    // A_line_break_in_a_name_is_another_name_on_another_way.

    public const string ConstantContinuesALine =
        "The statement has a backslash at the end of a line. SQL Server reads a backslash before a line break in a constant as a line that goes on, " +
        "and takes both out, so it would run another text than the one the model has.";

    public const string WayOutOfAContinuedLine =
        "Put something after the backslash on its line, or end the line elsewhere.";

    public const string ConstantSeparatesABatch =
        "The statement has a line that begins with GO. EF Core runs the statement whole when it applies the migration itself, " +
        "but a tool that cuts a script into batches at such a line may cut inside the statement too, and it is not known of every tool whether it does.";

    public const string WayOutOfABatchSeparator =
        "Put something in front of GO on its line.";

    public const string ConstantBreaksALineInAQuote =
        "The statement has a line break inside a string or a delimited name. EF Core writes the line breaks of a migration anew when it runs it by commands, " +
        "as the machine's own, and an idempotent script indents every line, so the value or the name would not be the same on every way.";

    public const string WayOutOfALineBreakInAQuote =
        "Keep the string or the name on one line. Where you wrote no line break, a string or a name in the statement is not closed, " +
        "and what follows it on the next line is read as part of it: close it.";

    // ── The indexes of EFCore.ComplexIndexes 5.x ──

    public static string LegacyIndexUnreadable(string entity, string why)
        => $"The model snapshot holds indexes of {entity} as EFCore.ComplexIndexes 5.x stored them ('CustomIndex:CompositeIndexes' " +
           $"or 'CustomIndex:IsIndexed'), and what it holds is not what 5.x wrote: {why}. The indexes are in the database, so they " +
           "are not passed over.";

    public static string LegacyIndexCannotSay(string entity, string index, string what, string wayOff)
        => $"The model snapshot holds the index '{index}' of {entity} as EFCore.ComplexIndexes 5.x stored it, and the index {what}. " +
           "It is in the database, so it is not passed over: read as something else, the next migration would rebuild it, or " +
           $"never would. {(wayOff.Length > 0 ? wayOff : RemoveOn5x)}";

    public const string RemoveOn5x =
        "Remove it from the model and add a migration while the project is on 5.x; declare what replaces it here afterwards.";

    public const string MoveTo56First =
        "Move the project to EFCore.ComplexIndexes 5.6.0 first and apply the migration it scaffolds, which brings the database " +
        "to what a declaration here describes.";

    public const string ComputedColumnInstead =
        "SQL Server indexes no expression: remove the index from the model and add a migration while the project is on 5.x, " +
        "then give the expression a computed column that is persisted, HasComputedColumnSql(…, stored: true), and declare an index on its property here.";

    /// <param name="value">The value, as <see cref="ValueText" /> writes it.</param>
    /// <param name="storeType">The column's type.</param>
    /// <param name="left">What the column holds of the value.</param>
    /// <param name="isBelow">Whether that is less than the value: which operators keep the rows an order is about.</param>
    public static string ColumnCuts(string value, string storeType, string left, bool isBelow)
        => $"a column of the type '{storeType}' does not hold {value}: {left} is left of it there. Write {left} instead"
           + (isBelow
               ? $", which is below {value}: with <= in place of <, and with > in place of >=."
               : $", which is above {value}: with >= in place of >, and with < in place of <=.");

    public static string MomentNotReached(string value, string storeType, string reach)
        => $"a column of the type '{storeType}' holds a moment from {reach}, and {value} is none, so SQL Server takes no filter with it (Msg 10612). "
           + "Compare it with a moment between the two, or give the property the type 'datetime2'.";

    public static string NoTimeOfDay(string value, string storeType)
        => $"a column of the type '{storeType}' holds a time from 00:00 to the last moment before 24:00, and {value} is none. Compare it with a value within the day.";

    public static string ReadAsZero(string value)
        => $"SQL Server reads the literal of {value} as 0, and has none for a number that near to 0. Compare it with 0, or with a number from 2.2250738585072014E-308 on.";

    public static string NotFinite(object value)
        => $"SQL Server has no number for {value}: its float is finite.";
}
