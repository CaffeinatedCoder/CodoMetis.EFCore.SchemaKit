namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>The package's messages, in one place.</summary>
internal static class PgStrings
{
    public const string ExclusionOfEqualityOnly =
        "An exclusion constraint needs an element that compares with something other than '='. One of equality elements only "
        + "is a unique constraint: declare that instead.";

    public const string ElementNeedsOneTarget =
        "A stored exclusion element has to hold exactly one of 'column' and 'sql'.";

    public const string OperatorNeedsCharacters = "An exclusion operator needs its characters, such as '&&'.";

    public const string UncheckedEquality =
        "WithUncheckedOperator takes any operator but '='. For an element compared by '=', call Equal.";

    public const string KeyNeedsOneTarget =
        "A stored index key has to hold exactly one of 'column' and 'sql'.";

    public const string IndexNeedsAKey = "An index needs at least one key, and no key of it is null.";

    public const string IncludeNeedsAPath = "An included column is a property's path, such as 'Name' or 'Address.City'.";

    public static string IncludeTakesAProperty(string lambda)
        => $"include: takes properties, and '{lambda}' is more than one: an index carries columns, not expressions. "
           + "An expression can be a key.";

    public static string ReadThroughAnotherMember(string member, string entityType, string declaration)
        => $"{declaration} reads {member}, which {entityType} implements otherwise than as its own public property of that name: "
           + $"the declaration would read another property of {entityType}, or none. Declare it on {entityType} itself, "
           + "with PgSchema<" + entityType + "> or inside its DeclarePostgres.";

    public static string MadeOverAnInterfaceByAnotherPackage(string declaration, string @interface, string entityType)
        => $"{declaration} was made over the interface {@interface}, and it is a declaration of another package: DeclarePostgres does not know "
           + $"which members it reads. Where {entityType} implements one of them otherwise than as its own public property of that name, "
           + $"the declaration would read another property of {entityType}, or none. Make it for {entityType} itself, "
           + "with PgSchema<" + entityType + "> or inside its DeclarePostgres.";

    public const string CollationNeedsAName = "A collation needs its name, such as 'C' or 'en-US-x-icu'.";

    public const string OperatorClassNeedsAName = "An operator class needs its name, such as 'jsonb_path_ops'.";

    public const string SchemaNeedsAName = "A schema is named, such as 'extensions', or left out for the one the search path finds.";

    public const string CollationSchemaWithoutACollation =
        "An index key states the schema of a collation and no collation. Name the collation beside its schema, or leave both out for the column's own.";

    public const string StoredSchemaWithoutAName =
        "A stored index key holds 'collationSchema' without 'collation' or 'opsSchema' without 'ops': a schema is stored only beside the name of what is in it.";

    public static string OutOfRange(string parameter, int low, int high)
        => high == int.MaxValue
            ? $"PostgreSQL takes {parameter} from {low} on."
            : $"PostgreSQL takes {parameter} from {low} to {high}.";

    public static string NoTimeOfDay(TimeSpan value, string storeType)
        => $"a column of the type '{storeType}' holds a time from 00:00 to 24:00, and {ValueText.Of(value)} is none. "
           + "Compare it with a value within the day.";

    public static string ReadInTheSessionsTimeZone(string withTimeZone, string without)
        => $"{withTimeZone} is a timestamp with time zone and {without} a timestamp without time zone, which PostgreSQL reads in the time zone of the session there: the declaration would "
           + "hold for other rows in another session, and EF Core has no query that compares the two unless Npgsql's legacy switch for timestamps is set. ";

    public static string MidnightInTheSessionsTimeZone(string withTimeZone, string date)
        => $"{withTimeZone} is a timestamp with time zone and {date} a date, which PostgreSQL reads as the midnight in the time zone of the session there: the declaration would hold for "
           + "other rows in another session. ";

    public static string MidnightInUtc(string sql) => $"{sql}::timestamp AT TIME ZONE 'UTC'";

    /// <summary>The two ways out of a comparison by the session's time zone, for every column that stands there: with one left out it still goes by it.</summary>
    /// <param name="inUtc">Each column that has no time zone, with its zone said.</param>
    /// <param name="unknown">What nobody can judge: a column in a domain, SQL written by hand.</param>
    public static string WayOutOfTheSessionsTimeZone(IReadOnlyList<string> inUtc, IReadOnlyList<string> unknown)
        => $"State one column type for {(inUtc.Count + unknown.Count > 1 ? "every property there" : "both properties")}, HasColumnType(\"timestamp with time zone\"), or say the zone in SQL "
           + $"with the properties' paths, Sql.Raw<T>(\"… {string.Join(" … ", inUtc)} …\")."
           + (unknown.Count == 0
                ? ""
                : $" Your model does not say what type {string.Join(" and ", unknown)} {(unknown.Count == 1 ? "has" : "have")} in the database. What is no timestamp with time zone there needs the "
                  + $"same, or the comparison still goes by the session's time zone: state that column type for its property too, or write {string.Join(" and ", unknown.Select(MidnightInUtc))} in the SQL.");

    public static string NoNumeric(object value, string storeType, bool isElement)
        => $"Npgsql saves no {ValueText.Of(value)} into a column of the type '{storeType}', so no row holds it. Compare it with a number the column holds, "
           + $"or store the property as a floating-point number, with HasColumnType(\"double precision{(isElement ? "[]" : "")}\").";

    public static string CutByNumeric(object value, string storeType, string held, bool isElement)
        => $"Npgsql saves {ValueText.Of(value)} into a column of the type '{storeType}' as {held}, which is another number. Compare it with {held}, "
           + $"or store the property as a floating-point number, with HasColumnType(\"double precision{(isElement ? "[]" : "")}\").";

    public static string JoinsAnArray(string array, string? storeType)
        => $"{array} is an array{(storeType is null ? "" : $", {storeType}")}, and PostgreSQL makes no text of one there: what you join to it becomes one more element, or the migration fails. "
           + "Make each property a key of its own, pg.BTree([pg.Key(x => x.Title), pg.Key(x => x.Tags)]).";

    /// <summary>The order PostgreSQL has for an enum is its labels', and only the database says which that is.</summary>
    public static string OrderOfTheLabels(string storeType)
        => $"PostgreSQL orders the enum '{storeType}' by its labels in the order they were created, which need not be the order of the values in C#: MapEnum creates them in alphabetical "
           + $"order. SELECT enum_range(NULL::{storeType}) shows the order your database has. Compare the property with each value you mean by ==.";

    /// <summary>What to write by hand is a comparison with the one value, and of an array there is none.</summary>
    public static string TwoNumbers(object value, string storeType, string brief, string exact, bool isElement)
        => $"A row of a column of the type '{storeType}' holds {brief} or {exact} for {ValueText.Of(value)}, and no one literal is equal to both. HasData, a default and Npgsql before .NET 11 "
           + "save the first, Npgsql on .NET 11 the second, and C# reads both as the same value. Make the property "
           + (isElement ? "an array of decimal in C#: a conversion to decimal is not enough."
               : "a decimal in C#: a conversion to decimal is not enough. Or read the column as a floating-point number in SQL written by hand, the column by its property's path: "
                 + $"Sql.Raw<bool>(\"{{Property}}::{FloatingPoint(value).Type} = {FloatingPoint(value).Number}\") for a comparison, and "
                 + $"Sql.Raw<{FloatingPoint(value).Clr}>(\"coalesce({{Property}}::{FloatingPoint(value).Type}, {FloatingPoint(value).Number})\") for a key with a fallback.");

    private static (string Type, string Number, string Clr) FloatingPoint(object value)
        => value is float ? ("real", ValueText.Of(value) + "::real", "float") : ("double precision", ValueText.Of(value), "double");

    /// <param name="value">The value, as <see cref="ValueText" /> writes it.</param>
    /// <param name="storeType">The column's type.</param>
    /// <param name="left">What the column holds of the value, or its literal where the column keeps fewer digits than that.</param>
    /// <param name="isBelow">Whether that is less than the value, where the two have an order: which operators keep the rows.</param>
    /// <param name="keepsFewer">Whether the column's precision keeps fewer digits than its literal has.</param>
    public static string ColumnCuts(string value, string storeType, string left, bool? isBelow, bool keepsFewer)
        => $"a column of the type '{storeType}' does not hold {value}"
           + (keepsFewer ? $", and its literal has no more than microseconds: {left} is left of it in the literal." : $": {left} is left of it there.")
           + $" Write {left} instead"
           + isBelow switch
           {
               null  => ".",
               true  => $", which is below {value}: with <= in place of <, and with > in place of >=.",
               false => $", which is above {value}: with >= in place of >, and with < in place of <=.",
           };

    public static string TimeOfAnotherDay(string value, string storeType, string left)
        => $"a column of the type '{storeType}' holds a time and no day, and is read as a time of 0001-01-02, so no row holds {value}. Write {left} instead.";

    public static string NoAmountOfMoney(string value, string storeType)
        => $"a column of the type '{storeType}' holds an amount from -92233720368547758.08 to 92233720368547758.07, and {value} is none. Compare it with an amount between the two.";

    public static string EqualByTheirArea(string shapes, string? literal)
        => $"PostgreSQL's = compares the area of two {shapes} and not the {shapes}, so it holds for every one of the same size. "
           + (literal is null
               ? "Write the condition by hand, with Sql.Raw<bool>(…)."
               : $"Write the operator that compares them by hand, with the property's path in the braces: Sql.Raw<bool>(\"{{Property}} ~= {literal}\").");

    public const string EqualByTheNumberOfPoints =
        "PostgreSQL's = compares how many points two paths have and not the points, so it holds for every path of as many, and no operator of PostgreSQL's compares the points. "
        + "Write by hand what the condition asks of the path, with Sql.Raw<bool>(…).";

    public static string UnknownBuffering(string token)
        => $"'{token}' is no buffering of a GiST index. The declaration was written by a newer version of CodoMetis.EFCore.SchemaKit.PostgreSQL.";

    public static string JsonMemberCastNotImmutable(string what, string table, string path, string storeType)
        => $"{what} on the table '{table}' reads '{path}', a member of a JSON document that is a '{storeType}'. A query reads it as a cast of the " +
           "document's text to that type. PostgreSQL does not count that cast as immutable, so it takes it neither " +
           "as a key nor in a condition (42P17).";

    public static string WayOutOfAMemberThatIsCast(string storeType)
        => "Keep the value in a column of its own, or read the member's " +
           "text with SQL written by hand, the document by its property's path: Sql.Raw<string>(\"{Document} ->> 'Member'\"). Such an index " +
           "serves a query that reads the same text, and none that EF Core writes for the member." +
           (PgJsonMembers.IsRefused(storeType) ? "" :
               " Or store the enum in the document as its name, with HasConversion<string>() on the member: a query reads the name as text, " +
               "which an index takes and serves. Npgsql writes the name into the document either way, so no document changes.");

    public static string JsonPathNameReadAsNull(string what, string table, string column, string member, string name)
        => $"{what} on the table '{table}' reads '{member}', a member of the JSON document in the column '{column}', with the JSON name '{name}' in its path. Npgsql's queries write its path as an " +
           "array literal, where PostgreSQL reads such a name as a NULL element (or, empty, as an error), so the member " +
           "reads as NULL: an index on it would hold nothing and a unique one would enforce nothing.";

    public const string WayOutOfANameReadAsNull =
        "Give the member another name with HasJsonPropertyName, or write the expression as SQL by hand.";

    public static string CatalogNotReadable(string refusal)
        => $"The role may not read the catalog ({refusal}), so nothing could say whether the object is there.";

    public static string TableGoneWhileVerifying(string table)
        => $"The table '{table}' was there when its objects were read and is gone now: it was dropped while the database was verified.";

    public static string ShadowMadeNothing(string name)
        => $"the statements for '{name}' ran and left no object of that name";

    public static string ShadowForbidden(string parts)
        => $"Everything the catalog states in columns of its own agrees, and {parts} was not compared: the catalog holds it " +
           "as text in the server's own form, and to compare it the declared object is created on a temporary table and " +
           "rolled back, which the options forbid (ReadOnly).";

    public static string ShadowRefused(string parts, PgShadowStep step, string sqlState, string refusal)
        => $"Everything the catalog states in columns of its own agrees, and {parts} was not compared: the catalog holds it " +
           "as text in the server's own form, and to compare it the declared object is created on a temporary table and " +
           $"rolled back, which the server refused ({sqlState}: {refusal}). " + (step, sqlState) switch
           {
               (_, "25006")                    => "The server takes no writes here, as a standby does not: verify on the primary.",
               (PgShadowStep.Columns, _)       => "That was the read of the table's columns, which the temporary table is written from: the role needs to read the catalog and to call its functions.",
               (PgShadowStep.Table, "42501")   => "The role needs TEMP on the database, and USAGE on the schema of each column's type.",
               (PgShadowStep.Object, "42P01")  => "SQL written by hand that names its table with its schema finds no such table there: name the table without the schema.",
               _                               => "The statement is the one a migration would run for the object, on a table with the same columns.",
           };

    public static string StorageParameterNotRead(string parameters)
        => $"Everything else the catalog states agrees, and what PostgreSQL made of the storage parameter {parameters} was not compared: " +
           "the catalog keeps a parameter's text as it was written, the server reads it by rules of its own (it rounds a fraction, " +
           "for one), and this text is none that is read here as the server reads it. Written as a plain number, or as on or off, " +
           "it is compared.";

    public static string IncludeNeedsAColumn(string index, string table, string path)
        => $"{index} on the table '{table}' includes '{path}', which is a member of a JSON document and no column: PostgreSQL carries " +
           "columns in an index and no expression.";

    public const string WayOutOfAnIncludedMember =
        "Include the document, or make the member a key.";

    public const string MoveTo56First =
        "Move the project to EFCore.ComplexIndexes 5.6.0 first and apply the migration it scaffolds, which brings the database " +
        "to what a declaration here describes.";

    public static string LegacyIndexUnreadable(string entity, string why)
        => $"The model snapshot holds indexes of {entity} as EFCore.ComplexIndexes 5.x stored them ('CustomIndex:CompositeIndexes' " +
           $"or 'CustomIndex:IsIndexed'), and what it holds is not what 5.x wrote: {why}. The indexes are in the database, so they " +
           "are not passed over.";

    public static string LegacyIndexCannotSay(string entity, string index, string what, string wayOff)
        => $"The model snapshot holds the index '{index}' of {entity} as EFCore.ComplexIndexes 5.x stored it, and the index {what}. " +
           "It is in the database, so it is not passed over: read as something else, the next migration would rebuild it, or " +
           $"never would. {(wayOff.Length > 0 ? wayOff : "Remove it from the model and add a migration while the project is on 5.x; declare what replaces it here afterwards.")}";

    /// <summary>
    /// The way off a refused operator class of a 5.x index (#512). It starts on 5.x, since the
    /// refusal comes ahead of every declaration here, and <paramref name="then" /> says what
    /// follows after the move, which is another thing for each shape.
    /// </summary>
    public static string LegacyClassWayOff(string then)
        => $"Remove the index from the model and add a migration while the project is on 5.x, which drops it. {then} If PostgreSQL " +
           "rejected the statement 5.x wrote, no database has the index: remove the migration that creates it instead, also on 5.x.";

    public const string LegacyClassByItsName =
        "Then declare the index here, and the next migration creates it. Name the operator class as the database holds it, without " +
        "quotes and with its schema in Schema. An order or a collation beside it goes on the key, as Desc() or Collate(…).";

    public const string LegacyClassWithParameters =
        "No declaration here states the parameters of an operator class, so after the move create the index with a statement of your " +
        "own in a migration, migrationBuilder.Sql(\"CREATE INDEX …\"). The model does not know of that index: changing or dropping it " +
        "is a statement of your own too.";

    public static string LegacyClassIsAnOrder(string word)
        => $"Then declare the index here without an operator class, and the next migration creates it. Behind a key PostgreSQL reads '{word}' as " +
           $"the key's order, {(word == "desc" ? "which is Desc() on a key of a B-tree index here" : "which a key of a B-tree index has anyway")}.";

    public static string LegacyClassShortened(string kept)
        => $"Then declare the index here, and the next migration creates it. Name the operator class as the database holds it: PostgreSQL kept '{kept}'.";

    public static string NameTooLong(string name, int length, int limit)
        => $"The name '{name}' is {length} bytes long and PostgreSQL keeps {limit}. It shortens a longer name without an error, " +
           "and a collation or an operator class of the shortened name would be taken in its place.";

    public const string NotInAnIdempotentScript =
        "An idempotent script holds every statement in a DO block, where PostgreSQL runs nothing that cannot run in a transaction " +
        "(25001): psql would go on after the error and record the migration without the object. Write the script without " +
        "--idempotent, or apply the migration with a bundle or with 'dotnet ef database update'.";

    public static string OperatorClassNotForType(string index, string table, string opClass, string method, string path, string storeType)
        => $"{index} on the table '{table}' gives its key '{path}' the operator class '{opClass}' of {method}, which PostgreSQL has for other types than "
           + $"the column's, '{storeType}': the server would refuse the index when the migration is applied.";

    public const string WayOutOfAnOperatorClass =
        "Leave the class out for the default one of the column's type, or name one that takes the type.";

    public static string UnknownNullOrder(string token)
        => $"'{token}' is no place for the nulls of a key. The declaration was written by a newer version of CodoMetis.EFCore.SchemaKit.PostgreSQL.";

    public static string UnknownKind(string owner, string kind)
        => $"{owner} has no kind '{kind}'. The declaration was written by a newer version of CodoMetis.EFCore.SchemaKit.PostgreSQL.";

    public static string EmptySchema(string function)
        => $"The schema of {function} is a name, or null for the model's default schema; an empty one is neither.";

    public const string GuardNeedsAName =
        "A row guard needs its name: the error it raises carries it, and an application reads it there to tell which rule refused its row.";

    public const string StoredGuardWithoutAName =
        "A stored row guard has to hold its name, and this one holds none. The declaration was not written by this package, or by "
        + "a newer version of CodoMetis.EFCore.SchemaKit.PostgreSQL.";

    public static string GuardCannotReadTheMember(string guard, string path, string sql)
        => $"The row guard '{guard}' reads '{path}', a member of a JSON document, which is written '{sql}'. A trigger's condition reads "
           + "a column as OLD's, and nothing here knows where the document's column stands in that. Write the condition as SQL by "
           + "hand, with the document by its property's path, and please report the member's type.";

    /// <param name="schema">The function's schema, or null for the one it is in when nothing says a schema.</param>
    public static string DeclaresTheRowConstraintFunction(string? schema)
        => "modelBuilder.DeclarePostgres(pg => [" + (schema is null
               ? "pg.RowConstraintFunction()"
               : $"pg.RowConstraintFunction(\"{schema.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\")")
           + "]);";

    public static string RowConstraintFunctionNamed(string? name)
        => $"Pg.RowConstraintFunction is the function '{PgRowConstraintFunction.FunctionName}', and the stored declaration names "
           + $"'{name ?? "(none)"}'. The declaration was not written by this package, or by a newer version of "
           + "CodoMetis.EFCore.SchemaKit.PostgreSQL.";

    public static string RowConstraintFunctionSignature(ValueList<string>? signature)
        => $"Pg.RowConstraintFunction is the function '{PgRowConstraintFunction.FunctionName}()', without arguments, and the stored "
           + $"declaration says {(signature is null ? "no signature" : $"the arguments ({string.Join(", ", signature)})")}. The "
           + "declaration was not written by this package, or by a newer version of CodoMetis.EFCore.SchemaKit.PostgreSQL.";

    public static string NoSchemaForTheFunction(string function)
        => $"The dialect says no schema for {function}, which names none. The function is PostgreSQL's, and a schema is where it is.";

    public static string UnknownDeferral(string token)
        => $"'{token}' is no deferral of an exclusion constraint. The declaration was written by a newer version of CodoMetis.EFCore.SchemaKit.PostgreSQL.";


    public const string LineBreakInAQuote =
        "Write that SQL on one line, with the text as an escape string, E'…', where \\n is a line break and \\\\ a backslash.";

    public const string CharacterInAQuote =
        "Write that text as an escape string, E'…', where \\u0085, \\u2028 and \\u2029 are the characters and \\\\ a backslash.";

    // ── A key PostgreSQL does not take for its column's type, and a virtual column (#560) ──

    public const string WayOutOfAKeyWithoutAClass =
        "The type has no default operator class for that access method (42704): map the property to a type that has one, or declare the index with another access method " +
        "or over an expression. Where your database has an operator class for the type, name it with Ops(…).";

    public const string WayOutOfAnElement =
        "PostgreSQL compares a column of that type by = in no exclusion constraint, with btree_gist either: compare an expression over the column of a type it does compare, " +
        "as pg.Equal(x => x.Name.ToLower()) does for a citext, or map the property to such a type.";

    public const string WayOutOfACollation = "The type has no collation (42804): take Collate(…) off the key.";

    public const string WayOutOfAVirtualColumn =
        "Store the column, HasComputedColumnSql(…, stored: true), or declare the expression it is generated from in its place.";

    private const string Legacy = "EFCore.ComplexIndexes 5.x";

    public static string LegacyExclusionUnreadable(string entity, string why)
        => $"The model snapshot holds the exclusion constraints of {entity} as {Legacy} stored them, and they cannot be read: {why}. "
           + "They are in the database, so they are not left out. If the snapshot was not edited by hand, this is a defect of "
           + "CodoMetis.EFCore.SchemaKit.PostgreSQL: please report it with the annotation 'CustomExclusion:Constraints'.";

    public static string LegacyExclusionOfEqualityOnly(string entity, string constraint)
        => $"The model snapshot holds an exclusion constraint of {entity} ({constraint}) from {Legacy} whose elements are all "
           + "compared with '='. That is a unique constraint, and PgExclusion does not declare one. Before moving to SchemaKit, "
           + "replace it with a unique index in the 5.x project and apply that migration.";

    public static string LegacyExclusionMethod(string entity, string constraint, string method)
        => $"The model snapshot holds an exclusion constraint of {entity} ({constraint}) from {Legacy} that uses the access method "
           + $"'{method}'. PgExclusion declares GiST constraints, and SP-GiST constraints of one element. Before moving to "
           + "SchemaKit, remove the constraint in the 5.x project and apply that migration; afterwards keep it by hand-written SQL.";

    public static string LegacyExclusionOperator(string entity, string constraint, string op)
        => $"The model snapshot holds an exclusion constraint of {entity} ({constraint}) from {Legacy} that compares an element by "
           + $"'{op}'. PgExclusion declares an operator by its characters, such as '&&', and has no place for a schema or anything "
           + "else beside them. Before moving to SchemaKit, remove the constraint in the 5.x project and apply that migration; "
           + "declare it afterwards by the operator's characters if the search path finds it, or keep it by hand-written SQL.";

    public static string LegacyExclusionFilterMemberAsText(string entity, string constraint, string path, string what)
        => $"The model snapshot holds an exclusion constraint of {entity} ({constraint}) from {Legacy} whose filter reads '{path}', "
           + $"{what} in a JSON document. 5.x compared the member's text in a filter, and a declaration here reads the member as "
           + "the provider's queries do, which is another condition: read as it stands, the migration would be empty while the "
           + "constraint in the database says something else. Before moving to SchemaKit, remove the constraint in the 5.x "
           + "project and apply that migration; declare it afterwards, with the condition written as SQL if the text is what is meant.";

    public static string LegacyExclusionMemberBeforeQueries(string entity, string constraint, string path)
        => $"The model snapshot holds an exclusion constraint of {entity} ({constraint}) from {Legacy} that reads '{path}', a "
           + "member of a JSON document, and was scaffolded before 5.4.0, when 5.x wrote a member as its text. A declaration "
           + $"here reads it as the provider's queries do, which is another expression. {MoveTo56First}";

    public static string LegacyExclusionOnTpcRootBeforeCopies(string entity)
        => $"The model snapshot holds exclusion constraints from {Legacy} on {entity}, a type of a TPC hierarchy with derived types, "
           + "and was scaffolded before 5.5.0: the constraints are in the table of that type alone. SchemaKit creates such a "
           + "constraint in every table of the hierarchy, as 5.x does from 5.5.0 on, and cannot say from this snapshot which tables "
           + "have it. Before moving to SchemaKit, update the project to EFCore.ComplexIndexes 5.6, add a migration, which creates "
           + "the constraints in the derived types' tables, and apply it.";
    public static string LegacyTemporalUnreadable(string entity, string why)
        => $"The model snapshot holds the temporal constraints of {entity} as {Legacy} stored them, and they cannot be read: {why}. "
           + "They are in the database, so they are not left out. If the snapshot was not edited by hand, this is a defect of "
           + "CodoMetis.EFCore.SchemaKit.PostgreSQL: please report it with the annotation 'CustomTemporal:Constraints'.";

    public static string LegacyTemporalOnTpcRootBeforeCopies(string entity)
        => $"The model snapshot holds temporal constraints from {Legacy} on {entity}, a type of a TPC hierarchy with derived types, "
           + "and was scaffolded before 5.5.0: the constraints are in the table of that type alone, and from 5.5.0 on they are in every "
           + "table of the hierarchy. SchemaKit cannot say from this snapshot which tables have them. Before moving to SchemaKit, update "
           + "the project to EFCore.ComplexIndexes 5.6, add a migration, which creates the constraints in the derived types' tables, and "
           + "apply it, or take the constraints out with it.";
}
