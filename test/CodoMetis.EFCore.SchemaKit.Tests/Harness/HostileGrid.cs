using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Design.Internal;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Design;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

// The grid of #546: every text SQL written by hand can be, in every slot a package writes such SQL
// into, on every way a migration is applied. One copy, linked into the tests of each provider's
// package, which bring the slots, the server and what its catalog says (HostileTextTests).

/// <summary>
/// The SQL a slot takes, whole and valid, in the slot's own shape: a condition, a text, a range.
/// </summary>
/// <param name="value">What its one string literal holds.</param>
/// <param name="gap">What stands between two of its words.</param>
/// <param name="byHand">Whether the column is named by hand, delimited, and not by its path in braces. Its name holds an apostrophe.</param>
/// <param name="dollar">Whether the literal is written with a dollar quote.</param>
internal delegate string Written(string value = "a", string gap = " ", bool byHand = false, bool dollar = false);

/// <summary>SQL written by hand that a scan, a line's end or a script can misread.</summary>
/// <param name="Name">What it is.</param>
/// <param name="Sql">The text, made of the slot's own SQL.</param>
/// <param name="Control">The same SQL said plainly, which has to leave the same object.</param>
internal sealed record HostileText(string Name, Func<Written, string> Sql, Func<Written, string> Control)
{
    public HostileText(string name, Func<Written, string> sql)
        : this(name, sql, static w => w())
    {
    }

    public override string ToString() => Name;

    public const string BreakInALiteral = "a line break in a literal";
    public const string OpenBlockComment = "an open block comment";
    public const string OddQuote = "an odd quote";
    public const string DollarQuote = "a dollar quote";
    public const string NameAheadOfBraces = "a name with an apostrophe, ahead of a literal with braces";
    public const string ScriptsTag = "the tag of an idempotent script's block, in a literal";

    /// <summary>What EF Core writes into a migration as it is, though a line of C# ends there: every one of them, asked of its generator for each code unit (<c>MigrationCodeTests</c>).</summary>
    public const string EndsALineOfCSharp = "a character that ends a line of C#";

    /// <summary>The texts with an odd apostrophe that opens no literal, in a comment or in a name, ahead of a path or of a literal with braces (#547, #558).</summary>
    public bool TurnsAScanRoundThatReadsNoComment { get; init; }

    /// <summary>
    /// Every text as a row of the grid: a pull request runs the plain ones, a comment, a terminator, a
    /// name and a line break, and the rest is the nightly run's (#814).
    /// </summary>
    public static IEnumerable<TestDataRow<string>> Rows
        => All.Select(text => new TestDataRow<string>(text.Name) { TestCategories = text.IsPlain ? [] : ["Nightly"] });

    private bool IsPlain => Name is "the control" or "a line comment" or "a terminator" or "a name with an apostrophe" or BreakInALiteral;

    public static readonly IReadOnlyList<HostileText> All =
    [
        new("the control", w => w()),
        new("a line comment", w => w() + " -- c"),
        new("a line comment and a line break", w => w() + " -- c\n"),
        new("a line comment that names a path", w => w() + " -- c {Id}"),
        new("a line comment that ends with a backslash", w => w() + " -- in c:\\"),
        new("a line comment with an apostrophe", w => w() + " -- it's"),
        new("a line comment with two dollar signs", w => w() + " -- costs $$"),
        new("a line comment with an apostrophe, ahead of a path", w => "-- don't count\n" + w()) { TurnsAScanRoundThatReadsNoComment = true },
        new("a line comment with an apostrophe, ahead of a literal with braces", w => "-- don't count\n" + w("{Id}"), w => w("{Id}")) { TurnsAScanRoundThatReadsNoComment = true },
        new("a block comment with an apostrophe", w => w() + " /* it's */"),
        new("a block comment in another, with an apostrophe behind it, ahead of a path", w => "/* one /* in */ it's */ " + w()) { TurnsAScanRoundThatReadsNoComment = true },
        new("a block comment in another, with an apostrophe behind it, and a line comment", w => w() + " /* one /* in */ it's */ -- c"),
        new(OpenBlockComment, w => w() + " /* c"),
        new(OddQuote, w => w() + " 'x"),
        new(DollarQuote, w => w(byHand: true, dollar: true)),
        new("a terminator", w => w() + ";"),
        new("two terminators, blanks and a line break", w => w() + "; ;\n "),
        new("a line comment, and a terminator on the next line", w => w() + " -- c\n;"),
        new("a terminator, then a line comment", w => w() + "; -- c"),
        new("a terminator, then a block comment, another and a comment that names a path", w => w() + "; /* c */ ;\n-- c {Id}\n"),
        new("a line comment that ends with a terminator", w => w() + " -- c;"),
        new("a last line that is a comment and a terminator", w => w() + "\n-- done;"),
        new("a name with an apostrophe", w => w(byHand: true)),
        new(NameAheadOfBraces, w => w("{Id}", byHand: true), w => w("{Id}")) { TurnsAScanRoundThatReadsNoComment = true },
        new("a name with an apostrophe, ahead of a literal with a terminator and two hyphens", w => w("a; -- b", byHand: true), w => w("a; -- b")),
        new("a literal with two hyphens and a backslash at its end", w => w("c:\\old--x\\", byHand: true), w => w("c:\\old--x\\", byHand: true)),
        new("a literal with a backslash ahead of a letter", w => w("c:\\temp"), w => w("c:\\temp")),
        new("a literal with a backslash ahead of digits, and a line comment", w => w("c:\\101", byHand: true) + " -- c:\\101", w => w("c:\\101")),
        new(DollarQuote + " with a backslash in it", w => w("c:\\temp", byHand: true, dollar: true), w => w("c:\\temp")),
        new("a literal with two dollar signs and no ASCII between them", w => w("5$–6$"), w => w("5$–6$")),
        new("a name in double quotes, ahead of a literal with two dollar signs", w => w("$a$", byHand: true), w => w("$a$")),
        new("a comment in another with an odd apostrophe, ahead of a literal with a terminator", w => "/* one /* in */ it's */ " + w("a; -- b", byHand: true), w => w("a; -- b")),
        new(DollarQuote + " with a terminator and two hyphens in it", w => w("a; -- b", byHand: true, dollar: true), w => w("a; -- b")),
        new(DollarQuote + ", a terminator and a line comment", w => w(byHand: true, dollar: true) + "; -- c"),
        new("a literal with a backslash at its end, a terminator and a line comment with an apostrophe", w => w("c:\\", byHand: true) + "; -- it's", w => w("c:\\", byHand: true)),
        new("a literal with a backslash at its end, a terminator and a block comment with an apostrophe", w => w("c:\\", byHand: true) + "; /* it's */", w => w("c:\\", byHand: true)),
        new("a literal with a backslash at its end, and two terminators with a comment in another between them", w => w("c:\\", byHand: true) + "; /* one /* in '' */ '' */ ; -- it's", w => w("c:\\", byHand: true)),
        new("a name with an apostrophe, a terminator and a line comment with an apostrophe", w => w(byHand: true) + "; -- it's"),
        new(DollarQuote + " with two hyphens in it, a terminator and a line comment", w => w("a -- b", byHand: true, dollar: true) + "; -- c", w => w("a -- b")),
        new(DollarQuote + " with a terminator and two hyphens in it, and a line comment", w => w("a; -- b", byHand: true, dollar: true) + " -- c", w => w("a; -- b")),
        new(BreakInALiteral, w => w("a\nb"), w => w("a\nb")),
        new(EndsALineOfCSharp + ", U+0085", w => w("a\u0085b"), w => w("a\u0085b")),
        new(EndsALineOfCSharp + ", U+2028", w => w("a\u2028b"), w => w("a\u2028b")),
        new(EndsALineOfCSharp + ", U+2029", w => w("a\u2029b"), w => w("a\u2029b")),
        new(EndsALineOfCSharp + ", in a comment", w => w() + " -- c\u2028d"),
        new(ScriptsTag, w => w("$EF$"), w => w("$EF$")),
        new("a line break between two words", w => w(gap: "\n")),
    ];
}

/// <summary>What one slot makes of one text.</summary>
internal enum HostileOutcome
{
    /// <summary>Every way leaves the control's catalog, the way back too, and the verifier is clean.</summary>
    Applied,

    /// <summary>The model is refused, where the lambda is written, when the model is built or at the diff, and a snapshot that holds it is left and gone back to.</summary>
    Refused,

    /// <summary>
    /// The server refuses the statement on every way, each time with a code that is expected, so
    /// no object is there that is another than was declared.
    /// </summary>
    RefusedByTheServer,

    /// <summary>Anything else: an error of the server's, a catalog that differs, a snapshot that cannot be left.</summary>
    Broken,
}

/// <summary>A place SQL written by hand gets into a statement by.</summary>
/// <param name="Name">What it is.</param>
/// <param name="Shape">The SQL the slot takes.</param>
/// <param name="Declared">
/// The declaration, <c>(schema, sql) => …</c>, as a tree: the parameters the text goes
/// through are read from it, so that a slot covers what it says it covers. Null for a slot that is
/// no declaration of this package's: an earlier package's annotation or operation.
/// </param>
internal sealed record HostileSlot(string Name, Written Shape, LambdaExpression? Declared)
{
    /// <summary>Writes the text into a snapshot as an earlier package's annotation.</summary>
    public Action<ModelBuilder, string>? Stored { get; init; }

    /// <summary>
    /// Whether the text is a value the lambda compares with, and no SQL: the package writes the
    /// literal, whatever the value holds, and the object is the one of that value on every way.
    /// </summary>
    public bool IsValue { get; init; }

    /// <summary>The operation an earlier package's migration holds for the text.</summary>
    public Func<string, MigrationOperation>? Replayed { get; init; }

    public override string ToString() => Name;
}

/// <summary>The context of one cell: its model, and its migrations when it is applied. Public, since a snapshot names it.</summary>
public sealed class HostileDb(DbContextOptions<HostileDb> options, Action<ModelBuilder> build, IReadOnlyList<HostileMigration> migrations) : DbContext(options)
{
    public Action<ModelBuilder> Build => build;

    public IReadOnlyList<HostileMigration> Migrations => migrations;

    protected override void OnModelCreating(ModelBuilder modelBuilder) => build(modelBuilder);
}

/// <summary>One model for each delegate that builds one.</summary>
internal sealed class HostileModelKey : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) => (typeof(HostileDb), ((HostileDb)context).Build, designTime);
}

/// <summary>A migration of operations at hand. EF Core reads a migration's id from its type, so there is a type for each.</summary>
public abstract class HostileMigration(IReadOnlyList<MigrationOperation> up, IReadOnlyList<MigrationOperation> down, IModel? target) : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Operations.AddRange(up);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Operations.AddRange(down);

    public override IModel TargetModel => target ?? base.TargetModel;
}

/// <summary>Creates the tables and the objects.</summary>
[Migration(Id)]
public sealed class Probed(IReadOnlyList<MigrationOperation> up, IModel? target = null) : HostileMigration(up, [], target)
{
    public const string Id = "20260101000001_Probed";
}

/// <summary>Takes the objects out, and brings them back.</summary>
[Migration(Id)]
public sealed class Unprobed(IReadOnlyList<MigrationOperation> up, IReadOnlyList<MigrationOperation> down) : HostileMigration(up, down, null)
{
    public const string Id = "20260101000002_Unprobed";
}

/// <summary>The migrations of the context at hand, so that EF Core's own migrator applies them and writes its scripts of them.</summary>
internal sealed class HostileMigrations(ICurrentDbContext current) : IMigrationsAssembly
{
    private readonly IReadOnlyList<HostileMigration> _migrations = ((HostileDb)current.Context).Migrations;

    public IReadOnlyDictionary<string, TypeInfo> Migrations
        => _migrations.ToDictionary(migration => migration is Probed ? Probed.Id : Unprobed.Id, migration => migration.GetType().GetTypeInfo());

    public ModelSnapshot? ModelSnapshot => null;

    public Assembly Assembly => typeof(HostileMigrations).Assembly;

    public void AddMigrations(Assembly additionalMigrationsAssembly) => throw new NotSupportedException();

    public string? FindMigrationId(string nameOrId) => Migrations.Keys.FirstOrDefault(id => id == nameOrId);

    public Migration CreateMigration(TypeInfo migrationClass, string activeProvider)
    {
        var migration = _migrations.Single(migration => migration.GetType() == migrationClass);
        migration.ActiveProvider = activeProvider;
        return migration;
    }
}

/// <summary>A database of the grid's, emptied before each way.</summary>
internal interface IHostileDatabase : IDisposable
{
    string ConnectionString { get; }

    /// <summary>Takes everything out.</summary>
    void Empty();

    /// <summary>Runs a script as its tool does.</summary>
    void Run(string script);

    /// <summary>What the database holds of the declared objects, in the server's words.</summary>
    string Catalog();

    /// <summary>
    /// The same database in a session that is set otherwise, each under what it is set to: what a
    /// session reads a statement by. The catalog is read as ever.
    /// </summary>
    IReadOnlyList<(string Setting, IHostileDatabase Database)> Otherwise => [];
}

/// <summary>Runs the grid. A provider's tests derive from it and bring what is theirs.</summary>
internal abstract class HostileGrid : IDisposable
{
    private readonly ConcurrentBag<IHostileDatabase> _idle = [];
    private readonly ConcurrentBag<IHostileDatabase> _all = [];

    /// <summary>How many databases are used at once.</summary>
    protected virtual int Width => 8;

    protected abstract void Use(DbContextOptionsBuilder<HostileDb> builder, string? connection);

    /// <summary>The tables, and what stands in every model beside the probes: an object behind them, whose statement a comment could take in.</summary>
    protected abstract void Bare(ModelBuilder modelBuilder);

    /// <summary>The tables and what stands beside the probes, with each slot's declaration for its text, under a name of its own.</summary>
    protected abstract void Declare(ModelBuilder modelBuilder, IReadOnlyList<(HostileSlot Slot, string Sql, string Name)> probes);

    protected abstract IHostileDatabase New();

    /// <summary>What the verifier finds, where the package has one to ask: null when it is clean.</summary>
    protected virtual string? Verified(DbContext context) => null;

    /// <summary>The declared objects the exception's provider refuses a statement with, as text; null for any other exception.</summary>
    protected abstract string? Refusal(Exception exception);

    private HostileDb Context(Action<ModelBuilder> build, string? connection = null, IReadOnlyList<HostileMigration>? migrations = null)
    {
        var builder = new DbContextOptionsBuilder<HostileDb>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning, RelationalEventId.PendingModelChangesWarning, RelationalEventId.MigrationsNotFound))
            .ReplaceService<IModelCacheKeyFactory, HostileModelKey>()
            .ReplaceService<IMigrationsAssembly, HostileMigrations>();
        Use(builder, connection);
        return new HostileDb(builder.Options, build, migrations ?? []);
    }

    // ── One text ──

    /// <summary>
    /// Every slot with one text. What is expected to be applied is applied together first, one
    /// model with an object for each slot, which is the whole answer where the catalog is the
    /// control's on every way; otherwise, and for every other expectation, each slot by itself.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="slots">The slots.</param>
    /// <param name="expected">
    /// What a slot makes of the text, with the reason where it is not carried: for what the server
    /// refuses its codes, separated by a blank, one of which each way has to be refused with.
    /// </param>
    /// <returns>A line for each cell that is not what is expected of it.</returns>
    public IReadOnlyList<string> Run(HostileText text, IReadOnlyList<HostileSlot> slots, Func<HostileSlot, (HostileOutcome Outcome, string? Reason)> expected)
    {
        List<string> wrong = [];
        var together = slots.Where(slot => slot.Declared is not null && expected(slot).Outcome == HostileOutcome.Applied).ToList();
        var alone = slots.Except(together).ToList();
        if (together.Count > 0 && Cell(text, together).Outcome != HostileOutcome.Applied) alone = [.. slots];

        Parallel.ForEach(alone, new ParallelOptions { MaxDegreeOfParallelism = Width }, slot =>
        {
            var (outcome, said) = Cell(text, [slot]);
            var (wanted, reason) = expected(slot);
            if (outcome == HostileOutcome.RefusedByTheServer && wanted == outcome && WithoutACode(said, reason!) is { } other)
            {
                lock (wrong) wrong.Add($"[{slot}] × [{text}] is refused by the server, and not with one of {reason}:\n{other}");
                return;
            }

            if (outcome == wanted) return;

            var line = wanted is HostileOutcome.Broken or HostileOutcome.RefusedByTheServer
                ? $"[{slot}] × [{text}] is {outcome} and is on the list as the server's to refuse ({reason}): take it off."
                : $"[{slot}] × [{text}] is {outcome}, not {wanted}:\n{said}";
            lock (wrong) wrong.Add(line);
        });

        // Every slot is what is expected by itself, and together they are not: a grid that says nothing would hide it.
        if (together.Count > 0 && alone.Count == slots.Count && wrong.Count == 0)
            wrong.Add($"[every slot at once] × [{text}] is {Cell(text, together)}");

        wrong.Sort(StringComparer.Ordinal);
        return wrong;
    }

    // The ways the server refused with another code than one of those expected; null for none.
    private static string? WithoutACode(string said, string codes)
        => string.Join("\n", said.Split('\n').Skip(1).Where(line => line.Length > 0 && !codes.Split(' ').Any(code => line.Contains($" {code} ", StringComparison.Ordinal)))) is { Length: > 0 } other ? other : null;

    private (HostileOutcome Outcome, string Said) Cell(HostileText text, IReadOnlyList<HostileSlot> slots)
    {
        if (slots is [{ Stored: { } stored } slot]) return Legacy(slot, text, stored);
        if (slots is [{ Replayed: { } replayed } operation]) return Replay(operation, text, replayed);

        Action<ModelBuilder> Declaring(Func<Written, string> sql)
            => modelBuilder => Declare(modelBuilder, [.. slots.Select((slot, at) => (slot, (slot.IsValue ? text.Sql : sql)(slot.Shape), $"probe_{at:00}"))]);

        var model = Declaring(text.Sql);
        IReadOnlyList<MigrationOperation> up, back, away;
        IModel snapshot;
        using (var context = Context(model))
        using (var bare = Context(Bare))
        {
            try
            {
                _ = context.Model;
            }
            catch (Exception refused) when (refused is InvalidOperationException or NotSupportedException or ArgumentException)
            {
                // Nothing was stored: no model holds such a declaration.
                return (HostileOutcome.Refused, "where it is written: " + refused.Message);
            }

            string? atTheDiff = null;
            var differ = context.GetService<IMigrationsModelDiffer>();
            up = [];
            try
            {
                up = differ.GetDifferences(null, Relational(context));
            }
            catch (InvalidOperationException refused)
            {
                atTheDiff = refused.Message;
            }

            // As the next migration reads the model, which takes the objects out, and back.
            snapshot = Snapshots.Written(context).Model;
            try
            {
                (away, back) = Leaving(bare, snapshot);
            }
            catch (InvalidOperationException refused)
            {
                return (HostileOutcome.Broken, $"    a snapshot that holds it cannot be left: {refused.Message}");
            }

            if (atTheDiff is not null) return (HostileOutcome.Refused, "at the diff: " + atTheDiff);
        }

        return Applied(
            model,
            [new Probed(up, snapshot), new Unprobed(away, back)],
            Declaring(text.Control),
            verified: true);
    }

    private static IRelationalModel Relational(DbContext context) => context.GetService<IDesignTimeModel>().Model.GetRelationalModel();

    private static (IReadOnlyList<MigrationOperation> Away, IReadOnlyList<MigrationOperation> Back) Leaving(DbContext bare, IModel snapshot)
    {
        var stored = bare.GetService<IModelRuntimeInitializer>().Initialize(snapshot, designTime: true, validationLogger: null).GetRelationalModel();
        var differ = bare.GetService<IMigrationsModelDiffer>();
        return (differ.GetDifferences(stored, Relational(bare)), differ.GetDifferences(Relational(bare), stored));
    }

    // An earlier package's snapshot: what the way back of the first migration after the move creates.
    private (HostileOutcome, string) Legacy(HostileSlot slot, HostileText text, Action<ModelBuilder, string> stored)
    {
        IReadOnlyList<HostileMigration> Migrations(string sql)
        {
            using var tables = Context(Tables);
            var builder = new ModelBuilder(tables.GetService<IConventionSetBuilder>().CreateConventionSet());
            Tables(builder);
            stored(builder, sql);
            var snapshot = builder.FinalizeModel();
            using var letGo = LettingGo(tables, snapshot);
            var (_, back) = Leaving(letGo, snapshot);
            var create = tables.GetService<IMigrationsModelDiffer>().GetDifferences(null, Relational(tables));
            return [new Probed([.. create, .. back])];
        }

        IReadOnlyList<HostileMigration> migrations, control;
        try
        {
            migrations = Migrations(text.Sql(slot.Shape));
            control = Migrations(text.Control(slot.Shape));
        }
        catch (InvalidOperationException refused)
        {
            return (HostileOutcome.Broken, "    the snapshot cannot be left: " + refused.Message);
        }

        return Applied(Tables, migrations, control);
    }

    // The tables with the drop confirmed of what the snapshot holds, by the lines the refusal prints (#479).
    private DbContext LettingGo(DbContext tables, IModel snapshot)
    {
        try
        {
            Leaving(tables, snapshot);
        }
        catch (InvalidOperationException refused) when (ConfirmedDrops.Is(refused))
        {
            return Context(ConfirmedDrops.With(Tables, ConfirmedDrops.Lines(refused.Message)));
        }

        throw new AssertFailedException("The first migration drops what the snapshot holds, and nobody confirmed it.");
    }

    private (HostileOutcome, string) Replay(HostileSlot slot, HostileText text, Func<string, MigrationOperation> replayed)
    {
        IReadOnlyList<HostileMigration> Migrations(string sql)
        {
            using var tables = Context(Tables);
            var create = tables.GetService<IMigrationsModelDiffer>().GetDifferences(null, Relational(tables));
            return [new Probed([.. create, replayed(sql)])];
        }

        return Applied(Tables, Migrations(text.Sql(slot.Shape)), Migrations(text.Control(slot.Shape)));
    }

    /// <summary>The tables alone.</summary>
    protected abstract void Tables(ModelBuilder modelBuilder);

    // ── Every way ──

    private (HostileOutcome, string) Applied(Action<ModelBuilder> model, IReadOnlyList<HostileMigration> migrations, IReadOnlyList<HostileMigration> control)
        => Ways(model, migrations, database => Way(database, model, control, context => context.Database.Migrate()), created: false, verified: false);

    private (HostileOutcome, string) Applied(Action<ModelBuilder> model, IReadOnlyList<HostileMigration> migrations, Action<ModelBuilder> control, bool verified)
        => Ways(model, migrations, database => Way(database, control, [], context => context.Database.EnsureCreated()), created: true, verified);

    private (HostileOutcome, string) Ways(
        Action<ModelBuilder> model, IReadOnlyList<HostileMigration> migrations, Func<IHostileDatabase, string> control, bool created, bool verified)
    {
        if (!_idle.TryTake(out var database)) _all.Add(database = New());
        try
        {
            var expected = control(database);

            var ways = Migrated(database);
            if (created)
            {
                ways.Add(("create script", context => database.Run(context.Database.GenerateCreateScript())));
                ways.Add(("EnsureCreated", context => context.Database.EnsureCreated()));
                ways.Add(("the migration's code", context =>
                {
                    using var compiled = Context(model, database.ConnectionString, [new Probed(Compiled(context, migrations[0].UpOperations), migrations[0].TargetModel)]);
                    compiled.Database.Migrate();
                }));
                ways.Add(("away and back", context =>
                {
                    var migrator = context.GetService<IMigrator>();
                    migrator.Migrate();
                    if (database.Catalog().Contains("probe", StringComparison.Ordinal)) throw new InvalidOperationException("The migration that takes the objects out left one.");
                    migrator.Migrate(Probed.Id);
                }));
            }

            var said = ways.Select(way => (way.Way, Result: Way(database, model, migrations, way.Apply, verified)))
                .Concat(from session in database.Otherwise
                        from way in Migrated(session.Database)
                        select (Way: $"{way.Way} ({session.Setting})", Result: Way(session.Database, model, migrations, way.Apply, verified)))
                .ToList();
            if (said.TrueForAll(way => way.Result == expected)) return (HostileOutcome.Applied, expected);

            StringBuilder report = new($"    control: {OneLine(expected)}\n");
            foreach (var same in said.GroupBy(way => way.Result))
                report.Append("    ").AppendJoin(", ", same.Select(way => way.Way)).Append(": ").Append(same.Key == expected ? "the control's" : OneLine(same.Key)).Append('\n');
            return (said.TrueForAll(way => way.Result.StartsWith(ByTheServer, StringComparison.Ordinal)) ? HostileOutcome.RefusedByTheServer : HostileOutcome.Broken, report.ToString());
        }
        finally
        {
            _idle.Add(database);
        }
    }

    private static List<(string Way, Action<HostileDb> Apply)> Migrated(IHostileDatabase database) =>
    [
        ("commands", context => context.GetService<IMigrator>().Migrate(Probed.Id)),
        ("script", context => database.Run(context.GetService<IMigrator>().GenerateScript(null, Probed.Id))),
        ("idempotent script, twice", context =>
        {
            var script = context.GetService<IMigrator>().GenerateScript(null, Probed.Id, MigrationsSqlGenerationOptions.Idempotent);
            database.Run(script);
            database.Run(script);
        }),
    ];

    // What a consumer has of a migration is its code: EF Core's generator writes it, and it is compiled.
    internal static IReadOnlyList<MigrationOperation> Compiled(DbContext context, IReadOnlyList<MigrationOperation> operations)
    {
        var code = new DesignTimeServicesBuilder(typeof(HostileGrid).Assembly, typeof(HostileGrid).Assembly, new OperationReporter(handler: null), [])
            .Build(context)
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select(language: null)
            .GenerateMigration("Scaffolded", "Probed", operations, []);
        return Snapshots.Compiled(code, out var errors) is { } assembly
            ? ((Migration)Activator.CreateInstance(assembly.GetTypes().Single(type => typeof(Migration).IsAssignableFrom(type)))!).UpOperations
            : throw new InvalidOperationException("the migration does not compile: " + errors);
    }

    private static string OneLine(string text) => text.Replace("\n", "\\n", StringComparison.Ordinal) is { Length: > 600 } whole ? whole[..600] + "…" : text.Replace("\n", "\\n", StringComparison.Ordinal);

    private const string ByTheServer = "refused by the server: ";

    private string Way(IHostileDatabase database, Action<ModelBuilder> model, IReadOnlyList<HostileMigration> migrations, Action<HostileDb> apply, bool verified = false)
    {
        database.Empty();
        using var context = Context(model, database.ConnectionString, migrations);
        try
        {
            apply(context);
        }
        catch (Exception exception) when (Refusal(exception) is not null || exception is InvalidOperationException)
        {
            return Refusal(exception) is { } refusal ? ByTheServer + refusal : "refused: " + exception.Message;
        }

        var catalog = database.Catalog();
        return verified && Verified(context) is { } found ? $"{catalog}\nThe verifier: {found}" : catalog;
    }

    public void Dispose()
    {
        foreach (var database in _all) database.Dispose();
    }

    // ── What the slots cover ──

    private static bool IsMarked(ParameterInfo parameter)
        => parameter.GetCustomAttributesData().Any(attribute => attribute.AttributeType.Name == "DeclarationLambdaAttribute");

    private static (Module, int, int) KeyOf(ParameterInfo parameter) => (parameter.Member.Module, parameter.Member.MetadataToken, parameter.Position);

    /// <summary>
    /// Every parameter of the package's public methods that takes a declaration's lambda, which
    /// carries the marker the analyzer reads, and that no slot hands a text to.
    /// </summary>
    public static IReadOnlyList<string> WithoutASlot(Assembly package, IEnumerable<HostileSlot> slots)
    {
        HashSet<(Module, int, int)> covered = [];
        foreach (var slot in slots)
            if (slot.Declared is { } declared) new Covered(declared.Parameters[1], covered).Visit(declared.Body);

        var marked = package.GetExportedTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .SelectMany(method => method.GetParameters())
            .Where(IsMarked)
            .ToList();
        Assert.IsNotEmpty(marked, "No parameter carries the marker: the test reads nothing.");

        return [.. marked.Where(parameter => !covered.Contains(KeyOf(parameter))).Select(parameter => $"{parameter.Member.DeclaringType!.Name}.{parameter.Member}: {parameter.Name}")];
    }

    // The marked parameters whose argument holds Sql.Raw of the slot's text.
    private sealed class Covered(ParameterExpression text, HashSet<(Module, int, int)> covered) : ExpressionVisitor
    {
        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            foreach (var (argument, parameter) in node.Arguments.Zip(node.Method.GetParameters()))
                if (IsMarked(parameter) && HandsOver.TheText(argument, text)) covered.Add(KeyOf(parameter));

            return base.VisitMethodCall(node);
        }
    }

    private sealed class HandsOver(ParameterExpression text) : ExpressionVisitor
    {
        private bool _found;

        public static bool TheText(Expression argument, ParameterExpression text)
        {
            var visitor = new HandsOver(text);
            visitor.Visit(argument);
            return visitor._found;
        }

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            _found |= node.Method.DeclaringType == typeof(CodoMetis.EFCore.SchemaKit.Sql) && node.Arguments[0] == text;
            return base.VisitMethodCall(node);
        }
    }
}
