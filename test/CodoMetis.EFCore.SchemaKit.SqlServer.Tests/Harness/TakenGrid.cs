using System.Globalization;
using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>
/// What an index can be declared over, as data (#559): every store type, every option of a column,
/// every way an index stands to the column, and every option of the index. Each combination is a
/// cell, and nobody chooses one. A new type, a new option and a new way to read a column are one
/// line each.
/// </summary>
/// <remarks>
/// The server's word for every cell is in <c>TakenGrid.txt</c>, which <c>TakenGridLiveTests</c>
/// holds to SQL Server 2022, and <c>TakenGridTests</c> holds the package to it: what the server
/// refuses is a finding at the diff, or on a list with the reason it is left to the server, and
/// what it takes is none.
/// </remarks>
internal static class TakenGrid
{
    public sealed class Row<T>
    {
        public int Id { get; set; }
        public int Other { get; set; }
        public T C { get; set; } = default!;

        /// <summary>What a computed column is computed from.</summary>
        public T From { get; set; } = default!;
    }

    public static readonly Mapped[] Types =
    [
        new Mapped<long?>("bigint", 5), new Mapped<int?>("int", 5), new Mapped<short?>("smallint", 5), new Mapped<byte?>("tinyint", 5), new Mapped<bool?>("bit", true),
        new Mapped<decimal?>("decimal(18,2)", 5), new Mapped<decimal?>("money", 5), new Mapped<decimal?>("smallmoney", 5), new Mapped<double?>("float", 5), new Mapped<float?>("real", 5),
        new Mapped<DateOnly?>("date", new DateOnly(2026, 1, 1)), new Mapped<DateTime?>("datetime", new DateTime(2026, 1, 1)), new Mapped<DateTime?>("datetime2", new DateTime(2026, 1, 1)),
        new Mapped<DateTimeOffset?>("datetimeoffset", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)), new Mapped<DateTime?>("smalldatetime", new DateTime(2026, 1, 1)),
        new Mapped<TimeOnly?>("time", new TimeOnly(10, 0)),
        new Mapped<string?>("char(10)", "x"), new Mapped<string?>("varchar(10)", "x"), new Mapped<string?>("varchar(max)", "x"),
        new Mapped<string?>("nchar(10)", "x"), new Mapped<string?>("nvarchar(50)", "x"), new Mapped<string?>("nvarchar(max)", "x"),
        new Mapped<string?>("text", "x"), new Mapped<string?>("ntext", "x"), new Mapped<string?>("xml", "x"),
        new Mapped<byte[]?>("binary(10)", [1]), new Mapped<byte[]?>("varbinary(900)", [1]), new Mapped<byte[]?>("varbinary(max)", [1]), new Mapped<byte[]?>("image", [1]),
        new Mapped<byte[]?>("rowversion", [1]), new Mapped<byte[]?>("hierarchyid", [1]), new Mapped<byte[]?>("geography", [1]), new Mapped<byte[]?>("geometry", [1]),
        new Mapped<Guid?>("uniqueidentifier", Guid.Empty), new Mapped<object?>("sql_variant", 5),
    ];

    public static readonly string[] Options = ["nullable", "required", "sparse", "computed", "persisted"];

    /// <summary>How an index stands to the column: as its key, as what it carries or filters by, or on another column of the same table.</summary>
    public static readonly string[] Kinds =
        ["clustered", "unique clustered", "clustered beside it", "key", "unique key", "carried", "beside it", "where not null", "where ="];

    /// <summary>The index's own options, each by itself; the first is none.</summary>
    public static readonly string[] With = ["", "row", "page", "online", "sort in tempdb"];

    /// <summary>A store type, and the property that is mapped to it.</summary>
    public abstract record Mapped(string Type)
    {
        /// <summary>The C# type of the property, without the <see cref="Nullable{T}" />.</summary>
        public abstract Type Clr { get; }

        /// <summary>The table with the column as the option has it, and an index of the kind on it where there is one.</summary>
        public abstract Context Of(string option, string? kind = null, string with = "");
    }

    private sealed record Mapped<T>(string Type, T Value) : Mapped(Type)
    {
        public override Type Clr => Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);

        private static readonly SqlServerSchema<Row<T>> Ss = SqlServerSchema.For<Row<T>>();

        public override Context Of(string option, string? kind = null, string with = "") => Context.With(modelBuilder =>
        {
            var row = modelBuilder.Entity<Row<T>>().ToTable("rows");
            row.HasKey(x => x.Id).IsClustered(false);
            row.Property(x => x.Id).ValueGeneratedNever();

            var column = row.Property(x => x.C).HasColumnType(Type).IsRequired(option is "required");
            if (option is "sparse") column.IsSparse();
            if (option is "computed" or "persisted")
            {
                row.Property(x => x.From).HasColumnType(Type).IsRequired(false);
                column.HasComputedColumnSql("[From]", stored: option is "persisted");
            }
            else
            {
                row.Ignore(x => x.From);
            }

            if (kind is not null) row.DeclareSqlServer(_ => [Declared(kind, with)]);
        });

        private ISqlServerDeclaration<Row<T>> Declared(string kind, string with)
        {
            var compression = with switch { "row" => Compression.Row, "page" => Compression.Page, _ => null };
            var (online, sorted) = (with is "online", with is "sort in tempdb");

            return kind switch
            {
                "clustered"           => Ss.Clustered(x => x.C, compression: compression, online: online, sortInTempDb: sorted, name: "o"),
                "unique clustered"    => Ss.Clustered(x => x.C, unique: true, compression: compression, online: online, sortInTempDb: sorted, name: "o"),
                "clustered beside it" => Ss.Clustered(x => x.Other, compression: compression, online: online, sortInTempDb: sorted, name: "o"),
                "key"                 => Ss.Nonclustered(x => x.C, compression: compression, online: online, sortInTempDb: sorted, name: "o"),
                "unique key"          => Ss.Nonclustered(x => x.C, unique: true, compression: compression, online: online, sortInTempDb: sorted, name: "o"),
                "carried"             => Ss.Nonclustered(x => x.Other, include: [x => x.C], compression: compression, online: online, sortInTempDb: sorted, name: "o"),
                "beside it"           => Ss.Nonclustered(x => x.Other, compression: compression, online: online, sortInTempDb: sorted, name: "o"),
                "where not null"      => Ss.Nonclustered(x => x.Other, where: Is(Expression.NotEqual, null), compression: compression, online: online, sortInTempDb: sorted, name: "o"),
                "where ="             => Ss.Nonclustered(x => x.Other, where: Is(Expression.Equal, Value), compression: compression, online: online, sortInTempDb: sorted, name: "o"),
                _                     => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
            };
        }

        // In the marker: what the server takes is asked of a rowversion too, whose values nobody measured.
        private static Expression<Func<Row<T>, bool>> Is(Func<Expression, Expression, Expression> comparison, object? value)
        {
            var row = Expression.Parameter(typeof(Row<T>), "x");
            return Expression.Lambda<Func<Row<T>, bool>>(comparison(Expression.Property(row, nameof(Row<T>.C)), Expression.Constant(value, typeof(T))), row).InMarker();
        }
    }

    public sealed class Context(DbContextOptions<Context> options, Action<ModelBuilder> build) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => build(modelBuilder);

        public static Context With(Action<ModelBuilder> build)
            => new(new DbContextOptionsBuilder<Context>()
                .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
                .UseSqlServer("Server=nowhere", o => o.UseSchemaKit())
                .ReplaceService<IModelCacheKeyFactory, PerContext>()
                .Options, build);
    }

    /// <summary>Each context has a model of its own.</summary>
    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }

    /// <summary>
    /// The statements that lead from one model to the other, asked of a third context, for which
    /// neither is its own: only a context's own model is checked, so what the package refuses is
    /// written as well, and the server is asked about the very statement.
    /// </summary>
    public static string Statements(Context asked, Context? from, Context to)
    {
        var operations = asked.GetService<IMigrationsModelDiffer>().GetDifferences(from?.Relational(), to.Relational());
        return string.Join("\n", asked.GetService<IMigrationsSqlGenerator>().Generate(operations, to.DesignTimeModel()).Select(command => command.CommandText));
    }

    /// <summary>What the package says of the model at the diff: the ids of its findings, or nothing.</summary>
    public static string Said(Context context)
    {
        try
        {
            context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational());
            return "";
        }
        catch (SchemaValidationException refused)
        {
            return string.Join(" ", refused.Diagnostics.Select(finding => finding.Id).Distinct());
        }
    }

    // ── The server's word ──

    /// <summary>
    /// The server's answers: for each column, a type with an option, the message each index over it
    /// is refused with. An index with an option of its own is written only where its answer is
    /// another than the same index's without one, and a column without a line for an index is one
    /// the server takes it over.
    /// </summary>
    public sealed class Answers
    {
        private readonly SortedDictionary<(int Type, int Option), Dictionary<(string Kind, string With), int?>> _columns = [];
        private readonly Dictionary<(int Type, int Option), int> _without = [];

        public void NoTable(int type, int option, int message) => _without[(type, option)] = message;

        public bool HasTable(int type, int option) => !_without.ContainsKey((type, option));

        public void Add(int type, int option, string kind, string with, int? message)
        {
            if (!_columns.TryGetValue((type, option), out var answers)) _columns[(type, option)] = answers = [];
            answers[(kind, with)] = message;
        }

        public int? Of(int type, int option, string kind, string with)
        {
            var answers = _columns.GetValueOrDefault((type, option));
            return answers is null ? null
                : answers.TryGetValue((kind, with), out var message) ? message
                : answers.GetValueOrDefault((kind, ""));
        }

        public string Written()
        {
            List<string> lines = [];
            for (var type = 0; type < Types.Length; type++)
            for (var option = 0; option < Options.Length; option++)
            {
                var column = $"{Types[type].Type} {Options[option]}: ";
                if (_without.TryGetValue((type, option), out var none))
                {
                    lines.Add($"{column}no table {none}");
                    continue;
                }

                var refused = from kind in Kinds
                              from with in With
                              let message = Of(type, option, kind, with)
                              where with is "" ? message is not null : message != Of(type, option, kind, "")
                              select $"{kind}{(with is "" ? "" : $" [{with}]")} {message?.ToString() ?? "taken"}";
                lines.Add(column + string.Join("; ", refused));
            }

            return string.Join("\n", lines.Select(line => line.TrimEnd())) + "\n";
        }

        public static Answers Read(string text)
        {
            Answers answers = new();
            foreach (var line in text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = line.IndexOf(':', StringComparison.Ordinal);
                var blank = line.LastIndexOf(' ', colon);
                var type = Array.FindIndex(Types, mapped => mapped.Type == line[..blank]);
                var option = Array.IndexOf(Options, line[(blank + 1)..colon]);
                Assert.IsTrue(type >= 0 && option >= 0, line);

                foreach (var part in line[(colon + 1)..].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    var last = part.LastIndexOf(' ');
                    var (what, message) = (part[..last], part[(last + 1)..]);
                    if (what is "no table")
                    {
                        answers.NoTable(type, option, int.Parse(message, CultureInfo.InvariantCulture));
                        continue;
                    }

                    var bracket = what.IndexOf(" [", StringComparison.Ordinal);
                    var (kind, with) = bracket < 0 ? (what, "") : (what[..bracket], what[(bracket + 2)..^1]);
                    Assert.IsTrue(Kinds.Contains(kind) && With.Contains(with), part);
                    answers.Add(type, option, kind, with, message is "taken" ? null : int.Parse(message, CultureInfo.InvariantCulture));
                }
            }

            return answers;
        }
    }

    public static string Path => System.IO.Path.Combine(RepositoryLayout.Root, "test", "CodoMetis.EFCore.SchemaKit.SqlServer.Tests", "Harness", "TakenGrid.txt");
}
