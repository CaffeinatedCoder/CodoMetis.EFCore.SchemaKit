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
        "The lambda converts {0} to {1}. A declaration leaves a conversion out, so the database would read the value as it is stored; only the conversions that keep every value are left out: to and from Nullable<T>, to object or an interface, and from an integer type to a wider one." + Sql,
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
        "A value of type {0} cannot be written as a SQL literal in a declaration: only strings, booleans and numbers have a spelling that does not depend on the database's settings. Compared with a property, the property's mapping writes it." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor Condition = new(
        "SK2011",
        "A ?? that stands as a condition",
        "A declaration's condition is a comparison, a boolean property, &&, || or !, and this ?? stands where a condition does. Compare its result with a value instead." + Sql,
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);
}
