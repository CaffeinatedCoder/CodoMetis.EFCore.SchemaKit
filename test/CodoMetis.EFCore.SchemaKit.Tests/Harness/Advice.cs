using System.Linq.Expressions;
using System.Text.RegularExpressions;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>What the message about a value a column cuts (#696) says to write for each of the four orders.</summary>
internal static partial class Advice
{
    private static readonly Dictionary<string, ExpressionType> Orders = new()
    {
        ["<"] = ExpressionType.LessThan, ["<="] = ExpressionType.LessThanOrEqual, [">"] = ExpressionType.GreaterThan, [">="] = ExpressionType.GreaterThanOrEqual,
    };

    /// <summary>Each order and the one to follow it by: another where the message names it, and otherwise the same.</summary>
    public static IEnumerable<(ExpressionType Asked, ExpressionType Followed)> Of(string message)
    {
        var named = Replacement().Matches(message).ToDictionary(match => match.Groups["asked"].Value, match => match.Groups["written"].Value);
        Assert.HasCount(2, named, message);
        return Orders.Select(order => (order.Value, Orders[named.GetValueOrDefault(order.Key, order.Key)]));
    }

    /// <summary>What C# answers of one order over a value and another.</summary>
    public static bool Holds<T>(ExpressionType order, T left, T right) where T : IComparable<T> => order switch
    {
        ExpressionType.LessThan           => left.CompareTo(right) < 0,
        ExpressionType.LessThanOrEqual    => left.CompareTo(right) <= 0,
        ExpressionType.GreaterThan        => left.CompareTo(right) > 0,
        ExpressionType.GreaterThanOrEqual => left.CompareTo(right) >= 0,
        _                                 => throw new ArgumentOutOfRangeException(nameof(order)),
    };

    [GeneratedRegex("with (?<written>[<>]=?) in place of (?<asked>[<>]=?)")]
    private static partial Regex Replacement();
}
