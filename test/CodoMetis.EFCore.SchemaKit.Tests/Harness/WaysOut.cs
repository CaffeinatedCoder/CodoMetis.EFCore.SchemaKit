using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>
/// One way out that a refusal names, and the model it leads to (#554, #553, #572: three messages
/// whose advice, followed, met the same refusal again or another one). A message with two ways
/// has two rows, and each way of a message has one (<see cref="WaysOut.Accounts_for" />).
/// </summary>
/// <param name="Message">The message: a member of a strings class.</param>
/// <param name="Says">The words that name this way, as they stand in the message.</param>
internal sealed record WayOut(string Message, string Says)
{
    /// <summary>The model that is refused, where it is written, when it is built, or at the diff.</summary>
    public required Action<ModelBuilder> Refused { get; init; }

    /// <summary>The model the project has before, which its snapshot holds.</summary>
    public required Action<ModelBuilder> Before { get; init; }

    /// <summary>The model a consumer has who did what the message says.</summary>
    public required Action<ModelBuilder> Followed { get; init; }

    /// <summary>What the migration writes then; null where the way is to leave the object out, and nothing is written.</summary>
    public string? Writes { get; init; }

    /// <summary>The provider's options, where they are not the table's.</summary>
    public Action<DbContextOptionsBuilder<ModelOf>>? Provider { get; init; }

    public override string ToString() => $"{Message}: {Says}";
}

/// <summary>Follows each way out, and holds the messages of a strings class to the rows.</summary>
internal sealed partial class WaysOut(Action<DbContextOptionsBuilder<ModelOf>> provider, IReadOnlyList<WayOut> rows)
{
    /// <summary>The models the rows are refused for, for <see cref="FindingWords" />.</summary>
    public IEnumerable<RefusedModel> RefusedModels => rows.Select(row => new RefusedModel(row.ToString(), row.Refused, row.Provider ?? provider));

    /// <summary>Whether a text tells its reader what to do, as a way out does and a reason does not.</summary>
    public static bool NamesOne(string text) => Imperative().IsMatch(text);

    public IEnumerable<object[]> Ways => rows.Select(row => new object[] { row.ToString() });

    /// <summary>
    /// The premise, and the way: the model is refused by the message, which names the way; and the
    /// model written that way is a migration, Up, Down and as <c>migrations remove</c> asks, whose
    /// own snapshot is no second one.
    /// </summary>
    public void Follow(string way)
    {
        var row = rows.Single(row => row.ToString() == way);
        var options = row.Provider ?? provider;

        var refused = Refusal(options, row);
        Assert.IsNotNull(refused, $"{row}: the model is taken, and the row describes nothing.");
        var said = Chain(refused).FirstOrDefault(message => Messages.Says(row.Message, message));
        Assert.IsNotNull(said, $"{row} is refused in other words: {refused}");
        StringAssert.Contains(said, row.Says, $"{row}: the message names another way.");

        using var now = Leaving.Context(options, row.Followed);
        var answers = Leaving.Ask(now, Leaving.Written(options, row.Before));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{row}: the way cannot be followed, {answer.Way}: {answer.Refusal?.Message}");

        var up = string.Join("\n", answers[0].Shape);
        if (row.Writes is { } writes) StringAssert.Contains(up, writes, $"{row}");
        else Assert.IsEmpty(answers[0].Operations.OfType<SqlOperation>().ToList(), $"{row}: the message says to leave it out, and the migration writes\n{up}");

        var again = Leaving.Ask(now, Leaving.Written(options, row.Followed))[0];
        Assert.IsEmpty(again.Operations, $"{row}: the model differs from its own snapshot:\n{string.Join("\n", again.Shape)}");
    }

    /// <summary>
    /// The same on a server: the migration goes over a database that has the model from before and
    /// leaves what <c>EnsureCreated()</c> builds for the one the message leads to, and its way back
    /// leaves what there was.
    /// </summary>
    /// <param name="way">The row.</param>
    /// <param name="on">The provider's options for a connection string.</param>
    /// <param name="database">A new database: its connection string.</param>
    /// <param name="catalog">What a database holds, in the server's words.</param>
    public void Apply(string way, Action<DbContextOptionsBuilder<ModelOf>, string> on, Func<string> database, Func<string, IReadOnlyList<string>> catalog)
    {
        var row = rows.Single(row => row.ToString() == way);
        var (migrated, created) = (database(), database());

        using (var fresh = Leaving.Context(options => on(options, created), row.Followed)) fresh.Database.EnsureCreated();
        using (var before = Leaving.Context(options => on(options, migrated), row.Before)) before.Database.EnsureCreated();
        var was = catalog(migrated);

        using var now = Leaving.Context(options => on(options, migrated), row.Followed);
        var answers = Leaving.Ask(now, Leaving.Written(options => on(options, migrated), row.Before));
        Run(answers[0]);
        CollectionAssert.AreEqual(catalog(created).ToList(), catalog(migrated).ToList(), $"{row}, Up.");
        if (row.Writes is not null) CollectionAssert.AreNotEqual(was.ToList(), catalog(migrated).ToList(), $"{row}: Up left the database as it was.");
        Run(answers[1]);
        CollectionAssert.AreEqual(was.ToList(), catalog(migrated).ToList(), $"{row}, Down.");

        void Run(Leaving.Answer answer)
        {
            var commands = now.GetServiceOf<IMigrationsSqlGenerator>().Generate(answer.Operations, now.GetServiceOf<IDesignTimeModel>().Model);
            now.GetServiceOf<IMigrationCommandExecutor>().ExecuteNonQuery(commands, now.GetServiceOf<IRelationalConnection>());
        }
    }

    /// <summary>The rows whose statements a server knows: a sample contributor's are nobody's.</summary>
    public IEnumerable<object[]> OnAServer => rows.Where(row => row.Writes?.StartsWith("CREATE R", StringComparison.Ordinal) != true).Select(row => new object[] { row.ToString() });

    private static Exception? Refusal(Action<DbContextOptionsBuilder<ModelOf>> options, WayOut row)
    {
        try
        {
            using var before = Leaving.Context(options, row.Before);
            using var own = Leaving.Context(options, row.Refused);
            own.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(Leaving.Own(before), Leaving.Own(own));
            return null;
        }
        catch (Exception refused) when (refused is not AssertFailedException)
        {
            return refused;
        }
    }

    private static IEnumerable<string> Chain(Exception refused)
    {
        for (var at = refused; at is not null; at = at.InnerException!) yield return at.Message;
    }

    /// <summary>
    /// Every message that names a way out is followed: by a row here, by a row of the table of
    /// refusals that has the model it leads to, or by a test that is named, of the ways that are no
    /// model's. A message that begins to name one, or stops, fails here.
    /// </summary>
    /// <param name="strings">The strings class.</param>
    /// <param name="table">The rows of the package's table of refusals.</param>
    /// <param name="elsewhere">What follows the others, messages or, as <c>Message: the words</c>, one way of a message: a test's name, or for a package's author the reason why nothing here does.</param>
    public void Accounts_for(Type strings, IReadOnlyList<Refusal> table, IReadOnlyList<(string By, string[] Messages)> elsewhere)
    {
        var naming = Messages.Of(strings).Where(message => !Messages.IsId(message) && Messages.Text(message).Any(piece => Imperative().IsMatch(piece))).ToHashSet(StringComparer.Ordinal);
        var followed = rows.Select(row => (row.Message, row.Says)).Concat(table.Where(row => row.Says is not null).Select(row => (row.Message, Says: row.Says!)))
            .Concat(elsewhere.SelectMany(entry => entry.Messages).Select(name => name.Split(": ", 2)).Where(parts => parts.Length == 2).Select(parts => (Message: $"{strings.Name}.{parts[0]}", Says: parts[1])))
            .ToLookup(row => row.Message, row => row.Says, StringComparer.Ordinal);
        var here = followed.Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
        // "Message", or "Message: the words" of one way beside others that have a row.
        var listed = elsewhere.SelectMany(entry => entry.Messages).Where(name => !name.Contains(": ", StringComparison.Ordinal)).Select(name => $"{strings.Name}.{name}").ToList();
        var known = RepositoryLayout.Files().Where(file => file.EndsWith("Tests.cs", StringComparison.Ordinal))
            .SelectMany(file => TestMethod().Matches(File.ReadAllText(file))).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

        List<string> wrong =
        [
            .. naming.Where(message => !here.Contains(message) && !listed.Contains(message, StringComparer.Ordinal))
                .Select(message => $"{message} names a way out that nothing follows: {string.Join("…", Messages.Text(message).Where(piece => Imperative().IsMatch(piece)))}"),
            .. from message in naming.Where(here.Contains)
               from piece in Messages.Text(message)
               from Match found in Imperative().Matches(piece)
               let begins = Beginning(piece, found)
               where !followed[message].Any(says => says.Contains(begins, StringComparison.OrdinalIgnoreCase) || begins.Contains(says, StringComparison.OrdinalIgnoreCase))
               select $"{message} names a way out without a row of its own: {piece[found.Index..]}",
            .. table.Where(row => row is { Says: not null, Corrected: null }).Select(row => $"{row} says what to do and has no model that does it."),
            .. listed.Where(message => !naming.Contains(message)).Select(message => $"{message} is listed as followed elsewhere, and names no way out."),
            .. listed.Where(here.Contains).Select(message => $"{message} is listed as followed elsewhere, and has a row."),
            .. elsewhere.Where(entry => !entry.By.Contains(' ', StringComparison.Ordinal) && !known.Contains(entry.By)).Select(entry => $"{entry.By} is no test."),
        ];
        Assert.IsEmpty(wrong, string.Join("\n", wrong));
    }

    // The verb and what follows it, up to a filled-in value or a few words: enough to tell one way from another.
    private static string Beginning(string piece, Match found)
    {
        var verb = found.Groups["verb"].Index;
        return piece[verb..Math.Min(piece.Length, verb + 18)].Trim().TrimEnd('.');
    }

    [GeneratedRegex(@"\[TestMethod[^\]]*\][^{=]*?public (?:async )?(?:void|Task) ([A-Za-z0-9_]+)\(")]
    private static partial Regex TestMethod();

    // A sentence, or a part of one, that tells the reader to do something. A literal of the source
    // begins anywhere in a sentence, so three of them begin with such a word and tell a fact.
    [GeneratedRegex(@"(?:^|[.:;,] |\) |\bor |\band |\bthen |\binstead, )(?:Then |then |please )?(?<verb>Add|Answer|Apply|Call|Carry|Change|Close|Compare|Confirm|Create(?! it| the object again)|Declare|Delete|Derive|Drop|Give|Implement|Include|Index|Keep|Leave|Make|Map|Move|Name(?! and )|Pick|Put|Read|Reference|Register|Remove|Replace|Report|Return|Say|Scaffold|Set|State|Take|Test|Update|Use|Verify|Write)(?= |$)", RegexOptions.IgnoreCase)]
    private static partial Regex Imperative();
}
