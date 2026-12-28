using Microsoft.CodeAnalysis;

namespace CodoMetis.EFCore.SchemaKit.Analyzers;

/// <summary>
/// The analyzer's diagnostics. An id is permanent once it ships, as <c>SK1001</c> is; each says
/// what the translator says when the lambda is run, and the run still says it.
/// </summary>
internal static class Descriptors
{
    private const string Category = "SchemaKit.Declaration";
    private const string Sql = " Where the value is meant as it is stored, write the SQL with Sql.Raw<T>(\"…\") and the property's path in braces.";

    public static readonly DiagnosticDescriptor Conversion = new(
        "SK2001",
        "A declaration has no spelling for this conversion",
        "The lambda converts {0} to {1}. A declaration leaves a conversion out, so the database would read the value as it is stored; only the conversions that keep every value are left out: to and from Nullable<T>, to object, and from an integer type to a wider one. In front of a ?? an integer may also become a floating-point number that holds every value of its type, as int beside double." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    // Two more conversions that have no spelling, each with the way out that is its own: the messages of
    // the translator's CodeOfAChar and CharacterComparedWithANumber, and of its TwoKindsUnderObject.
    public static readonly DiagnosticDescriptor CodeOfAChar = new(
        "SK2001",
        "A declaration has no spelling for the code of a char",
        "The lambda reads a char as a number, its code. The conversion would be left out, and the database reads what the column stores, the character unless a converter says otherwise. Use the char itself (x.Code + x.Grade), or compare it with, or give the ??, a char ('A')." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor TwoKinds = new(
        "SK2001",
        "A declaration has no spelling for two kinds of value under object",
        "The lambda puts a {0} beside a {1}, which C# takes under object and a database does not. Compare the property with, or give the ??, a value of its own type (x.Code == \"5\")." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    // The translator's TextBesideAnotherType (#636).
    public static readonly DiagnosticDescriptor TextBesideAnotherType = new(
        "SK2001",
        "A declaration has no spelling for a text beside a value of another type under object",
        "The lambda puts a text beside a {0}, which C# takes under object. The database reads the text as a value of the column's type, so the declaration would be about rows that C# finds unequal. Compare the property with a value of its own type." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    // The translator's CastCheck (#763): the messages of its CastToAnInterface and CastToObjectInAConcatenation.
    private const string OrUnchecked = " Take the cast off. Or put Sql.Unchecked(…) around that part of the lambda, the cast included: it is then taken with the meaning EF Core's query gives it on the database, where EF Core has one.";

    public static readonly DiagnosticDescriptor CastToAnInterface = new(
        "SK2001",
        "A declaration takes no cast to an interface",
        "The lambda converts {0} to {1}. Two values under such a cast are two references to C#, and the database compares what the columns hold." + OrUnchecked,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor CastToObjectInAConcatenation = new(
        "SK2001",
        "A declaration takes no cast to object in a concatenation",
        "The lambda converts what a + joins to object, {0}. C# makes the same text with the cast and without it, and a database that joins the column as something else than a text does not." + OrUnchecked,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor EnumConversion = new(
        "SK2002",
        "A cast around a compared enum that can change its value",
        "The lambda converts the enum's {0} to {1} before comparing it. Only a conversion that keeps the enum's value is taken: to its own number, from there to a wider integer, and to and from Nullable<T>. Compare the property with a value of the enum.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor EnumValue = new(
        "SK2003",
        "An enum compared with a number its type cannot hold",
        "The comparison compares the enum {0} with {1}, which no {0} is: its type is {2}. C# compares the enum as a wider number, so the comparison has one answer for every row. Compare the property with a value of the enum.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor EnumCompared = new(
        "SK2004",
        "An enum compared with anything but a value",
        "The comparison compares an enum with something that is not a value. How an enum is stored depends on the property's value conversion, which is not known where the lambda is written." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);
    public static readonly DiagnosticDescriptor Method = new(
        "SK2005",
        "A declaration has no translation for this method",
        "The lambda calls {0} on what it reads from the entity, which a declaration for {1} has no translation for. Translated are {2}." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor Operator = new(
        "SK2006",
        "A declaration has no translation for this operator",
        "The lambda applies {0} to what it reads from the entity. A declaration translates comparisons, &&, ||, !, string concatenation (+) and ??, and computes nothing else." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    // An operator that is translated between two objects of the type and not beside another type: the
    // translator's OwnOperatorBesideAnotherType (#649).
    public static readonly DiagnosticDescriptor OwnOperator = new(
        "SK2006",
        "A declaration has no translation for a type's own operator beside another type",
        "The lambda compares a {0} with a {1} by an operator of {2}'s own. What that operator calls equal only its code says, and the column would be compared with the one value: an == that passes over case is true of more rows than the declaration would cover. Compare the property with a value of its own type." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ScalarMember = new(
        "SK2007",
        "A member of a value that is no property the model maps",
        "The lambda reads {0} of a {1}, which is not a property the model maps, and a declaration for {2} has no translation for it." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor RawText = new(
        "SK2008",
        "SQL written by hand that a declaration cannot read",
        "{0}",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor CharCode = new(
        "SK2009",
        "A char compared with a number no char has",
        "The comparison compares a char with {0}, which no char has. C# compares the char as a number, so the comparison has one answer for every row, while the column is compared with a character. Compare the property with a char ('A')." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor Literal = new(
        "SK2010",
        "A value a declaration cannot write as a literal",
        "A value of type {0} cannot be written as a SQL literal in a declaration{1}: only strings, booleans and numbers have a spelling that does not depend on the database's settings. Compared with a property, the property's mapping writes it." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor Condition = new(
        "SK2011",
        "A ?? that stands as a condition",
        "A declaration's condition is a comparison, a boolean property, &&, || or !, and this ?? stands where a condition does. Compare its result with a value instead." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    // A null handed to a function of the spelling, by a value for every row (#228) or by a column
    // that can be null for some (#550): the function is NULL when an input is, and C# answers
    // otherwise. The translator's own refusal, which needs no role.
    public static readonly DiagnosticDescriptor NullInput = new(
        "SK2017",
        "A null handed to a method a declaration translates",
        "The lambda hands {2} to {0} as {1}. The function a declaration writes for the method is NULL when any of its inputs is, and C# answers otherwise. {3} In C#, string.Replace takes a null newValue for an empty string, and throws for a null oldValue.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    /// <summary>What to write for a null, which is one for every row, and for a property that can be null.</summary>
    public const string WriteTheValue = "Write the value that is meant: an empty string (\"\") where a text is to be taken out.";

    /// <inheritdoc cref="WriteTheValue" />
    public const string SayWhatANullIs = "Say what a null stands for, x.Nick ?? \"\", or leave those rows out with a null test in front, x.Nick != null && ….";

    // What a database makes of a value in a concatenation (#518), in a condition alone.
    public static readonly DiagnosticDescriptor Text = new(
        "SK2018",
        "A value whose text is another in the database, in a condition",
        "A value of type {0} is concatenated in a declaration's condition, and the text a database makes of one is not C#'s: 'true' where C# has \"True\", an enum's number where C# has its name, a date, a decimal and a floating-point number in a format of its own. The condition would hold for other rows than the lambda. An integer, a Guid and a char are written as C# writes them. Compare the property by itself." + Sql +
        " A database may reject the text of a date, a TimeSpan or an enum in an index or a constraint: compare the property by itself there.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    // What the translator's dispatch has no case for (#604), wherever it stands.
    public static readonly DiagnosticDescriptor NotTranslated = new(
        "SK2019",
        "An expression a declaration has no translation for",
        "'{0}' has no translation in a declaration {1}." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    // The translator's KeyReadsNothing (#662), where the code decides it: it names the entity, and is no translation of it.
    public static readonly DiagnosticDescriptor KeyReadsNothing = new(
        "SK2019",
        "A key whose ?? ends before it reads a property",
        "'{0}' has one value for every row: a ?? ends at its first operand that is not null, and the property behind it is never read. "
        + "Drop the value in front of the property, or write it behind the property (x.Nick ?? \"none\"). If one value for every row is meant, write a value alone (x => 1).",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    /// <summary>What is translated where a condition stands, and where a value does.</summary>
    public const string WhereAConditionStands = "where a condition stands. Translated there are comparisons, null tests, boolean properties, &&, || and !";

    /// <inheritdoc cref="WhereAConditionStands" />
    public const string WhereAValueStands = "where a value stands. Translated there are a property, a method or an operator (+, ??) of the lists that SK2005 and SK2006 name, and a value; a key of several properties is a list of keys";

    // The rules of a role the marker states (#409): what the package refuses where the lambda is
    // written beyond the translator. A role says what the parameter takes; the rules read the
    // role, never the provider.
    public static readonly DiagnosticDescriptor PathAlone = new(
        "SK2012",
        "A lambda that names one property names more",
        "'{0}' is more than one property, and this parameter takes one property and nothing else: the declaration names that property's column. "
        + "Where an expression is meant, give it a computed column that is stored, HasComputedColumnSql(…, stored: true), and name that column's property.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    private const string WhatAFilterTakes =
        " The filter of a SQL Server index is a property compared with a value, a test for null, and those joined by &&; SQL written by hand, Sql.Raw<bool>(\"…\"), is the server's to judge.";

    public static readonly DiagnosticDescriptor FilterOr = new(
        "SK2013",
        "An OR in the filter of a SQL Server index",
        "'{0}' is an OR, and SQL Server takes none in the filter of an index (Msg 156). Rows of two kinds are two indexes: declare each with its own condition and a name of its own." + WhatAFilterTakes,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor FilterComputed = new(
        "SK2014",
        "Something computed from a property, compared in the filter of a SQL Server index",
        "'{0}' compares something computed from a property, and the filter of an index compares the column as it is (Msg 10735). "
        + "A computed column is no way round it: SQL Server takes none in a filter (Msg 10609)." + WhatAFilterTakes,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor FilterTwoProperties = new(
        "SK2015",
        "Two properties compared in the filter of a SQL Server index",
        "'{0}' compares two properties, and the filter of an index compares a column with a value (Msg 10735)." + WhatAFilterTakes,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor FilterValueFirst = new(
        "SK2016",
        "A value before the property in the filter of a SQL Server index",
        "'{0}' has the value first, and SQL Server takes the column first in the filter of an index (Msg 10735). Write the comparison the other way round.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);
}
