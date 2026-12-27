using System.Globalization;
using System.Numerics;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>
/// A <c>double</c> or a <c>float</c> beside a <c>numeric</c> column (#697). The column holds a decimal number, and which
/// one it holds for 0.1 depends on what saved the row: <c>HasData</c>, a default and Npgsql before .NET 11 write the
/// short digits, <c>0.1</c>, and Npgsql on .NET 11 the number the <c>double</c> exactly is, to the 28 digits behind the point a
/// <c>decimal</c> has. C# reads both as 0.1, and such a value is refused, since no literal is equal to both. Fifteen digits of
/// 1.0 / 3 are another <c>double</c> to C# as well: there the second number is the literal, and right for every row.
/// </summary>
/// <remarks>
/// Both forms are worked out here, in whole numbers: <c>decimal.CreateChecked</c> is what changed, and asked by it
/// the answer would be the runtime's the migration is scaffolded on.
/// </remarks>
internal static class PgNumericLiterals
{
    // What a decimal has behind the point at most, and its largest number, which is its largest without a point too.
    private const int MostDigits = 28;
    private static readonly Number Largest = new(new BigInteger(decimal.MaxValue), 0);

    /// <summary>The literal in place of <paramref name="literal" />, or null where that is right.</summary>
    /// <param name="value">A <c>double</c> or a <c>float</c>.</param>
    /// <param name="storeType">A <c>numeric</c>, with or without its facets.</param>
    /// <param name="scale">The digits the column keeps behind the point, or null where it keeps what it is given.</param>
    /// <param name="literal">The plain number written for the value so far.</param>
    /// <param name="isElement">Whether the value is an element of an array, for the words of a refusal.</param>
    /// <exception cref="NotSupportedException">No row holds the value, or two rows hold two numbers for it.</exception>
    public static string? Of(object value, string storeType, int? scale, string literal, bool isElement)
    {
        var wide = value is float single ? single : (double)value;
        if (!double.IsFinite(wide)) throw new NotSupportedException(PgStrings.NoNumeric(value, storeType, isElement));

        var exact = Number.Exactly(wide);
        if (exact.Abs() > Largest) throw new NotSupportedException(PgStrings.NoNumeric(value, storeType, isElement));

        var saved = exact.AsADecimal();
        if (!IsReadAs(saved, value)) throw new NotSupportedException(PgStrings.CutByNumeric(value, storeType, saved.ToString(), isElement));

        // The digits .NET takes for precise, 15 of a double and 7 of a float, which HasData and a default write too.
        var brief = Number.Read(value is float ? wide.ToString("E6", CultureInfo.InvariantCulture) : wide.ToString("E14", CultureInfo.InvariantCulture)).AsADecimal();
        if (scale is { } digits)
        {
            // No number of the column is read as the value, 2.675 under numeric(10,2): a literal between the same two of
            // them is right for every row. The shortest digits that are the value are, and fifteen may not be.
            var (below, above) = (exact.Floor(digits), exact.Ceiling(digits));
            if (!IsReadAs(below, value) && !IsReadAs(above, value))
                return Number.Read(literal) is var written && written > below && above > written ? null : Number.Read(((IFormattable)value).ToString("R", CultureInfo.InvariantCulture)).ToString();

            (saved, brief) = (saved.Round(digits), brief.Round(digits));
        }

        // A row with a brief number that is another value to C# is on the side of the saved one the lambda has it on.
        if (saved != brief && IsReadAs(brief, value)) throw new NotSupportedException(PgStrings.TwoNumbers(value, storeType, brief.ToString(), saved.ToString(), isElement));

        return Number.Read(literal) == saved ? null : saved.ToString();
    }

    private static bool IsReadAs(Number number, object value)
        => value is float single
            ? float.Parse(number.ToString(), CultureInfo.InvariantCulture) == single
            : double.Parse(number.ToString(), CultureInfo.InvariantCulture) == (double)value;

    /// <summary>A decimal number of any length: <c>Digits</c> times ten to the <c>Exponent</c>, without a zero at the end.</summary>
    private readonly record struct Number
    {
        private BigInteger Digits { get; }
        private int Exponent { get; }

        public Number(BigInteger digits, int exponent)
        {
            while (!digits.IsZero && BigInteger.Remainder(digits, 10).IsZero) (digits, exponent) = (digits / 10, exponent + 1);
            (Digits, Exponent) = (digits, digits.IsZero ? 0 : exponent);
        }

        /// <summary>The number a finite double is: a whole number times a power of two, and a half is five tenths.</summary>
        public static Number Exactly(double value)
        {
            var bits     = BitConverter.DoubleToInt64Bits(value);
            var exponent = (int)(bits >> 52 & 0x7FF);
            var fraction = bits & 0xFFFFFFFFFFFFF;
            var digits   = new BigInteger(exponent == 0 ? fraction : fraction | 1L << 52) * (bits < 0 ? -1 : 1);
            var power    = Math.Max(exponent, 1) - 1075;
            return power >= 0 ? new(digits << power, 0) : new(digits * BigInteger.Pow(5, -power), power);
        }

        /// <summary>A plain number as C# and Npgsql write one: <c>-5.5</c>, <c>1.5E-20</c>.</summary>
        public static Number Read(string number)
        {
            var parts = number.Split('E');
            var point = parts[0].IndexOf('.');
            return new(BigInteger.Parse(parts[0].Replace(".", ""), CultureInfo.InvariantCulture),
                (parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 0) - (point < 0 ? 0 : parts[0].Length - point - 1));
        }

        public Number Abs() => new(BigInteger.Abs(Digits), Exponent);

        /// <summary>To so many digits behind the point, a half away from zero, as PostgreSQL rounds a <c>numeric</c>.</summary>
        public Number Round(int scale) => At(scale, (whole, rest, unit) => BigInteger.Abs(rest) * 2 >= unit ? whole + rest.Sign : whole);

        /// <summary>As much of it as a <c>decimal</c> has room for, 28 digits behind the point and fewer behind a large number, a half to the even digit as .NET rounds it.</summary>
        public Number AsADecimal()
        {
            for (var scale = MostDigits;; scale--)
                if (At(scale, (whole, rest, unit) => (BigInteger.Abs(rest) * 2).CompareTo(unit) is var half && (half > 0 || half == 0 && !whole.IsEven) ? whole + rest.Sign : whole) is var held && (held.Exponent >= 0 || BigInteger.Abs(held.Digits) <= Largest.Digits)) return held;
        }

        public Number Floor(int scale) => At(scale, (whole, rest, _) => rest.Sign < 0 ? whole - 1 : whole);

        public Number Ceiling(int scale) => At(scale, (whole, rest, _) => rest.Sign > 0 ? whole + 1 : whole);

        private Number At(int scale, Func<BigInteger, BigInteger, BigInteger, BigInteger> round)
        {
            if (-Exponent <= scale) return this;
            var unit  = BigInteger.Pow(10, -Exponent - scale);
            var whole = BigInteger.DivRem(Digits, unit, out var rest);
            return new(round(whole, rest, unit), -scale);
        }

        public static bool operator >(Number left, Number right) => Compare(left, right) > 0;
        public static bool operator <(Number left, Number right) => Compare(left, right) < 0;

        private static int Compare(Number left, Number right)
        {
            var exponent = Math.Min(left.Exponent, right.Exponent);
            return (left.Digits * BigInteger.Pow(10, left.Exponent - exponent)).CompareTo(right.Digits * BigInteger.Pow(10, right.Exponent - exponent));
        }

        /// <summary>Without an exponent, <c>0.0001</c>.</summary>
        public override string ToString()
        {
            var digits = BigInteger.Abs(Digits).ToString(CultureInfo.InvariantCulture);
            var text   = Exponent >= 0 ? digits + new string('0', Exponent)
                       : digits.PadLeft(1 - Exponent, '0') is var padded ? $"{padded[..^-Exponent]}.{padded[^-Exponent..]}" : digits;
            return Digits.Sign < 0 ? "-" + text : text;
        }
    }
}
