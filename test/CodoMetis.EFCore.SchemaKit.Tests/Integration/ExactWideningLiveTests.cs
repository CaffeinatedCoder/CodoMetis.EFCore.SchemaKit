using System.Globalization;
using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.Tests.Integration;

/// <summary>A row with a number of each type that can be null, and two of each type one is widened to.</summary>
public sealed class Gauge
{
    public int Id { get; set; }
    public sbyte? NSByte { get; set; }
    public byte? NByte { get; set; }
    public short? NInt16 { get; set; }
    public ushort? NUInt16 { get; set; }
    public int? NInt32 { get; set; }
    public uint? NUInt32 { get; set; }
    public long? NInt64 { get; set; }
    public float? NSingle { get; set; }
    public char? NChar { get; set; }
    public float Single { get; set; }
    public float OtherSingle { get; set; }
    public double Double { get; set; }
    public double OtherDouble { get; set; }
    public uint UInt32 { get; set; }
}

/// <summary>
/// <see cref="Conversions.ExactWidenings" /> over real rows (#603): a <c>??</c> that widens its left
/// side is true of the rows C# says, for each pair of the table, beside a constant and beside a
/// column, compared with a constant and with a column. A pair added to the table is asked here with
/// no edit but a property of its type. Beside them, as records, what the pairs that are not in
/// it would have done.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class ExactWideningLiveTests
{
    private static readonly double[] Doubles = [0.1, 0.5, 1, 16777216, 16777217, 9007199254740992, 0.1f, int.MaxValue, uint.MaxValue];
    private static readonly float[] Floats = [0.1f, 0.5f, 1f, 16777216f, 2147483648f];

    // The least and the greatest of each type, one in between, and where a float and a double begin to round.
    private static readonly Dictionary<string, object[]> Numbers = new()
    {
        [nameof(Gauge.NSByte)] = [(sbyte)1, sbyte.MinValue, sbyte.MaxValue],
        [nameof(Gauge.NByte)] = [(byte)1, byte.MinValue, byte.MaxValue],
        [nameof(Gauge.NInt16)] = [(short)1, short.MinValue, short.MaxValue],
        [nameof(Gauge.NUInt16)] = [(ushort)1, ushort.MinValue, ushort.MaxValue],
        [nameof(Gauge.NInt32)] = [1, 16777217, 16777216, int.MinValue, int.MaxValue],
        [nameof(Gauge.NUInt32)] = [1u, 16777217u, uint.MinValue, uint.MaxValue],
        [nameof(Gauge.NInt64)] = [1L, 9007199254740993, 9007199254740992],
        [nameof(Gauge.NSingle)] = [0.1f, 0.5f, 1f],
    };

    private static readonly ParameterExpression X = Expression.Parameter(typeof(Gauge), "x");

    private static List<Gauge> Rows()
    {
        List<Gauge> rows = [];
        foreach (var (name, values) in Numbers)
        foreach (var value in values.Append(null))
            for (var i = 0; i < Doubles.Length; i++)
            {
                var row = new Gauge { Id = rows.Count + 1, Double = Doubles[i], OtherDouble = Doubles[(i * 4 + 1) % Doubles.Length], Single = Floats[i % Floats.Length], OtherSingle = Floats[(i * 2 + 1) % Floats.Length] };
                typeof(Gauge).GetProperty(name)!.SetValue(row, value);
                rows.Add(row);
            }

        return rows;
    }

    // left ?? fallback, compared with a value, by the type the whole has.
    private static IEnumerable<Expression<Func<Gauge, bool>>> Conditions(Type from, Type to)
    {
        var (column, other) = (Expression.Property(X, to.Name), Expression.Property(X, "Other" + to.Name));
        object[] constants = to == typeof(double) ? [0.1, 1.0] : [0.1f, 1f];
        object[] compared = to == typeof(double) ? [0.1, 1.0, 16777217.0, 9007199254740992.0] : [0.1f, 1f, 16777216f];

        foreach (var fallback in constants.Select(Expression (value) => Expression.Constant(value)).Append(column))
        foreach (var with in compared.Select(Expression (value) => Expression.Constant(value)).Append(other))
        foreach (var op in new[] { ExpressionType.Equal, ExpressionType.LessThan })
            yield return Expression.Lambda<Func<Gauge, bool>>(Expression.MakeBinary(op, Expression.Coalesce(Expression.Property(X, "N" + from.Name), fallback), with), X);
    }

    [TestMethod]
    public void A_widening_of_the_table_is_true_of_the_rows_CSharp_says_in_every_shape()
    {
        var rows = Rows();
        var conditions = Conversions.ExactWidenings.SelectMany(pair => Conditions(pair.From, pair.To)).ToList();
        Assert.IsGreaterThan(200, conditions.Count);

        using var gauges = new Gauges(rows);
        var differ = conditions.Zip(gauges.Written(conditions))
            .Select(pair => (Lambda: pair.First, Sql: pair.Second, InCSharp: string.Join(",", rows.Where(pair.First.Compile()).Select(row => row.Id)), Found: gauges.TrueOf(pair.Second)))
            .Where(asked => asked.InCSharp != asked.Found)
            .Select(asked => $"{asked.Lambda} as {asked.Sql}: true of {asked.InCSharp} in C#, and of {asked.Found} on the server").ToList();

        Assert.IsEmpty(differ, $"{differ.Count} of {conditions.Count}:\n" + string.Join("\n", differ.Take(10)));
    }

    /// <summary>
    /// Records: the SQL a pair outside the table was written as until #603, beside the lambda. A
    /// record that fails says that the server answers as C# does, and the pair may go into the table.
    /// </summary>
    [TestMethod]
    public void A_widening_outside_the_table_would_be_true_of_other_rows()
    {
        (Expression<Func<Gauge, bool>> Lambda, string Sql)[] records =
        [
            (x => (x.NInt64 ?? 0.1) == 9007199254740992.0, "coalesce(\"NInt64\", 0.1) = 9007199254740992"),
            (x => (x.NInt32 ?? 0.1f) == 16777216f, "coalesce(\"NInt32\", 0.10000000149011612) = 16777216"),
            (x => (x.NUInt32 ?? 0.1f) == 16777216f, "coalesce(\"NUInt32\", 0.10000000149011612) = 16777216"),
            (x => (x.NSingle ?? 0.1) == 0.1, "coalesce(\"NSingle\", 0.1) = 0.1"),
        ];

        var rows = Rows();
        using var gauges = new Gauges(rows);
        foreach (var (lambda, sql) in records)
        {
            Assert.AreNotEqual(string.Join(",", rows.Where(lambda.Compile()).Select(row => row.Id)), gauges.TrueOf(sql), sql);
            Assert.ThrowsExactly<NotSupportedException>(() => Predicate.Of(lambda, PgSchema.Spelling), sql);
        }

    }

    /// <summary>
    /// Records: a char beside a number, on either side of the <c>??</c> and under a cast, and a number
    /// that is none beside an integer were written as SQL the server refuses. The way beside each
    /// is what is still taken: a char beside a char, and a NaN beside a floating-point column.
    /// </summary>
    [TestMethod]
    public void What_the_server_puts_beside_no_number_is_refused_where_the_lambda_is_written()
    {
        (Expression<Func<Gauge, bool>> Lambda, string Sql, string State)[] refused =
        [
            (x => (x.NChar ?? 0) == 65, "coalesce(\"NChar\", 0) = 65", "42804"),
            (x => ((int?)x.NChar ?? 0) == 65, "coalesce(\"NChar\", 0) = 65", "42804"),
            (x => (x.NInt32 ?? x.NChar) == 65, "coalesce(\"NInt32\", \"NChar\") = 65", "42804"),
            (x => (x.NChar ?? x.UInt32) == 65u, "coalesce(\"NChar\", \"UInt32\") = 65", "42804"),
            (x => (x.NInt32 ?? double.NaN) > 1, "coalesce(\"NInt32\", 'NaN') > 1", "22P02"),
            (x => (x.NInt16 ?? float.NaN) > 1, "coalesce(\"NInt16\", 'NaN') > 1", "22P02"),
            (x => (x.NInt16 ?? float.PositiveInfinity) > 1, "coalesce(\"NInt16\", 'Infinity') > 1", "22P02"),
            (x => (x.NInt32 ?? x.NInt16 ?? double.NegativeInfinity) > 1, "coalesce(\"NInt32\", \"NInt16\", '-Infinity') > 1", "22P02"),
        ];

        using var gauges = new Gauges(Rows());
        foreach (var (lambda, sql, state) in refused)
        {
            Assert.AreEqual(state, Assert.ThrowsExactly<PostgresException>(() => gauges.TrueOf(sql), sql).SqlState, sql);
            Assert.ThrowsExactly<NotSupportedException>(() => Predicate.Of(lambda, PgSchema.Spelling), sql);
        }

        List<Expression<Func<Gauge, bool>>> taken =
        [
            x => (x.NChar ?? 'a') == 'a',
            x => (x.NSingle ?? float.NaN) > 1f,
            x => (x.NInt16 ?? x.NSingle ?? float.PositiveInfinity) > 1f,
            x => (x.NInt32 ?? 0.5) < double.PositiveInfinity,
        ];
        foreach (var sql in gauges.Written(taken))
            _ = gauges.TrueOf(sql);
    }

    private sealed class Gauges : IDisposable
    {
        private readonly NpgsqlConnection _server = PostgresServer.Open();
        private readonly string _name = $"sk_{Guid.NewGuid():N}";
        private readonly string _connectionString;
        private readonly NpgsqlConnection _database;

        public Gauges(List<Gauge> rows)
        {
            _server.Execute($"CREATE DATABASE \"{_name}\"");
            _connectionString = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = _name, Pooling = false }.ToString();
            using (var context = new GaugeContext(_connectionString, []))
            {
                context.Database.EnsureCreated();
                context.AddRange(rows);
                context.SaveChanges();
            }

            _database = new NpgsqlConnection(_connectionString);
            _database.Open();
        }

        /// <summary>Each condition as the package writes it for an index.</summary>
        public IReadOnlyList<string> Written(IReadOnlyList<Expression<Func<Gauge, bool>>> conditions)
        {
            using var context = new GaugeContext(_connectionString, conditions);
            var statements = context.Database.GenerateCreateScript().Split('\n').Where(line => line.StartsWith("CREATE INDEX ix_", StringComparison.Ordinal))
                .ToDictionary(line => int.Parse(line.Split(' ')[2][3..], CultureInfo.InvariantCulture), line => line[(line.IndexOf(" WHERE ", StringComparison.Ordinal) + 7)..].TrimEnd('\r', ';'));
            return [.. conditions.Select((_, i) => statements[i])];
        }

        public string TrueOf(string condition) => string.Join(",", _database.Column($"SELECT \"Id\"::text FROM gauges WHERE {condition} ORDER BY gauges.\"Id\""));

        public void Dispose()
        {
            _database.Dispose();
            _server.Execute($"DROP DATABASE \"{_name}\" WITH (FORCE)");
            _server.Dispose();
        }
    }

    private sealed class GaugeContext(string connectionString, IReadOnlyList<Expression<Func<Gauge, bool>>> conditions) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseNpgsql(connectionString, npgsql => npgsql.UseSchemaKit()).EnableServiceProviderCaching(false);

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            var gauge = modelBuilder.Entity<Gauge>();
            gauge.ToTable("gauges").Property(x => x.Id).ValueGeneratedNever();
            if (conditions.Count > 0)
                gauge.DeclarePostgres(pg => [.. conditions.Select((where, i) => pg.BTree(x => x.Id, name: $"ix_{i}", where: where))]);
        }
    }
}
