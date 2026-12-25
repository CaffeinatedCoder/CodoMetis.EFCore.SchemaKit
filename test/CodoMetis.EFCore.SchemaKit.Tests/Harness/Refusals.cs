using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>
/// One shape the context's own model is refused for, and how a project whose snapshot holds it
/// gets off it (#545). EF Core scaffolds Down with Up and Down creates the snapshot's object, so a
/// refusal that is right for the model a consumer writes keeps them from the migration it asks
/// for, when the snapshot meets it as well.
/// </summary>
/// <param name="Message">What refuses it: a member of a strings class, <c>SchemaKitStrings.IdentifierTooLong</c>, or a finding's id, <c>SK1005</c>.</param>
/// <param name="Shape">The shape, in words.</param>
internal sealed record Refusal(string Message, string Shape)
{
    /// <summary>The whole model that is refused; its snapshot is the state to leave.</summary>
    public required Action<ModelBuilder> Refused { get; init; }

    /// <summary>The same model without the object; null where there is none to take out, and <see cref="Corrected" /> is the one way.</summary>
    public Action<ModelBuilder>? Without { get; init; }

    /// <summary>The model the message says to write; null where it says to take the object out and no more.</summary>
    public Action<ModelBuilder>? Corrected { get; init; }

    /// <summary>
    /// The words of the message that <see cref="Corrected" /> follows. A row that has none does not
    /// stand for its message's advice, and <see cref="WaysOut" /> asks for one that does.
    /// </summary>
    public string? Says { get; init; }

    /// <summary>
    /// The snapshot, where another package wrote it. The context's own model is not asked then:
    /// what it is refused for is the old format, whatever it holds.
    /// </summary>
    public Func<IModel>? Snapshot { get; init; }

    /// <summary>
    /// Where the shape cannot be left today: which of the questions are refused, as
    /// <see cref="RefusalTable.Ways" /> writes them, and the issue that tracks it or the decision
    /// that keeps it. Compared word for word, so a row goes when its shape can be left, and
    /// changes when a part of it can.
    /// </summary>
    public (string Ways, string Tracked)? Kept { get; init; }

    /// <summary>
    /// The names the objects have in the database, where another package built it: Up drops each
    /// under that name. A snapshot that is read with other names can be left on paper, and the
    /// drop fails when it is applied.
    /// </summary>
    public string[] Drops { get; init; } = [];

    /// <summary>What else says no on the way, where the own model and the snapshot meet two refusals.</summary>
    public string[] Also { get; init; } = [];

    /// <summary>The provider's options, where they are not the table's.</summary>
    public Action<DbContextOptionsBuilder<ModelOf>>? Provider { get; init; }

    public override string ToString() => $"{Message}: {Shape}";
}

/// <summary>Asks a table of refusals what each row says, and holds a strings class to the table.</summary>
internal sealed class RefusalTable(Action<DbContextOptionsBuilder<ModelOf>> provider, IReadOnlyList<Refusal> rows)
{
    public IEnumerable<object[]> Shapes => rows.Select(row => new object[] { row.ToString() });

    /// <summary>The models the rows are refused for, for <see cref="FindingWords" />; not another package's snapshots.</summary>
    public IEnumerable<RefusedModel> RefusedModels => rows.Where(row => row.Snapshot is null).Select(row => new RefusedModel(row.ToString(), row.Refused, Provider(row)));

    private Refusal Row(string shape) => rows.Single(row => row.ToString() == shape);

    private Action<DbContextOptionsBuilder<ModelOf>> Provider(Refusal row) => row.Provider ?? provider;

    /// <summary>The premise of a row: a migration to the context's own model is refused, in the words the row names.</summary>
    public void The_own_model_is_refused(string shape)
    {
        var row = Row(shape);
        if (row.Snapshot is not null) return;

        using var bare = Leaving.Context(Provider(row), Targets(row).First().Model);
        using var own = Leaving.Context(Provider(row), row.Refused);
        try
        {
            own.GetServiceOf<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>().GetDifferences(Leaving.Own(bare), Leaving.Own(own));
        }
        catch (Exception refused) when (refused is not AssertFailedException)
        {
            Assert.IsTrue(Says(row.Message, refused), $"{row} is refused in other words: {refused.Message}");
            if (row.Says is { } way) StringAssert.Contains(refused.ToString(), way, $"{row}: the message names another way.");

            // A row is one mistake, and no finding is a consequence of another.
            if (refused is SchemaValidationException { Diagnostics: var findings })
                Assert.HasCount(1, findings, $"{row}:\n{string.Join("\n", findings.Select(finding => finding.Message))}");
            return;
        }

        Assert.Fail($"{row} is no longer refused of the context's own model: the row describes nothing.");
    }

    /// <summary>
    /// A project whose snapshot holds the shape goes to the model without the object, and to the
    /// one the message says to write: Up, Down, and what <c>migrations remove</c> asks.
    /// </summary>
    public void Its_snapshot_can_be_left(string shape)
    {
        var row = Row(shape);
        var snapshot = row.Snapshot?.Invoke() ?? Leaving.Written(Provider(row), row.Refused);

        List<string> kept = [];
        List<string> said = [];
        foreach (var (target, model) in Targets(row))
        {
            using var now = Leaving.Context(Provider(row), model);
            var answers = Leaving.Ask(now, snapshot);

            var ways = answers.Where(answer => answer.Refusal is not null).ToList();
            if (ways.Count > 0) kept.Add($"{target}: {string.Join(", ", ways.Select(answer => answer.Way))}");
            foreach (var answer in ways)
            {
                said.Add($"{target}, {answer.Way}: {answer.Refusal!.GetType().Name}: {answer.Refusal.Message}");
                Assert.IsTrue(
                    Says(row.Message, answer.Refusal) || row.Also.Any(message => Says(message, answer.Refusal)),
                    $"{row}, {target}, {answer.Way}, is refused in other words:\n{target}, {answer.Way}: {answer.Refusal!.GetType().Name}: {answer.Refusal.Message}");
            }

            if (target == "without" && answers[0].Refusal is null)
                foreach (var name in row.Drops)
                    Assert.IsTrue(answers[0].Shape.Any(sql => sql.Contains("DROP ", StringComparison.Ordinal) && sql.Contains(name, StringComparison.Ordinal)),
                        $"{row}: Up does not drop '{name}', which is what the database has:\n{string.Join("\n", answers[0].Shape)}");

            // Read as nothing, the snapshot could be left too, and the object would stay behind.
            if (target == "without" && ways.Count == 0)
            {
                Assert.IsTrue(answers[0].Operations.OfType<SqlOperation>().Any(operation => operation.Sql.Contains("DROP ", StringComparison.Ordinal)), $"{row}: Up drops nothing:\n{string.Join("\n", answers[0].Shape)}");
                Assert.IsTrue(answers[1].Operations.OfType<SqlOperation>().Any(), $"{row}: Down creates nothing:\n{string.Join("\n", answers[1].Shape)}");
            }
        }

        var found = string.Join("; ", kept);
        if (row.Kept is not { } stays)
        {
            Assert.AreEqual("", found, $"{row} cannot be left:\n{string.Join("\n", said)}");
            return;
        }

        Assert.AreEqual(stays.Ways, found,
            found.Length == 0
                ? $"{row} can be left now: take Kept off the row, and say so on {stays.Tracked}."
                : $"{row} is refused on other ways than the row says ({stays.Tracked}):\n{string.Join("\n", said)}");
    }

    /// <summary>
    /// What the message says to write is a migration for a project that has not got the shape in its
    /// snapshot: a row whose snapshot is not read says nothing of the advice otherwise.
    /// </summary>
    public void The_model_it_asks_for_is_a_migration(string shape)
    {
        var row = Row(shape);
        if (row is not { Corrected: { } corrected, Without: { } without }) return;

        using var now = Leaving.Context(Provider(row), corrected);
        var answers = Leaving.Ask(now, Leaving.Written(Provider(row), without));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{row}: the advice cannot be followed, {answer.Way}: {answer.Refusal?.Message}");
        Assert.IsNotEmpty(answers[0].Operations.OfType<SqlOperation>().ToList(), $"{row}: the advice creates nothing.");
    }

    /// <summary>The same through EF Core's own scaffolder, as <c>dotnet ef migrations add</c> runs it: a migration is written, or nothing is.</summary>
    public void Migrations_add_says_the_same(string shape)
    {
        var row = Row(shape);
        foreach (var (target, model) in Targets(row))
        {
            // The scaffolder asks for Down only when there is something to do.
            var refused = (row.Kept?.Ways ?? "").Split("; ").SingleOrDefault(ways => ways.StartsWith(target + ":", StringComparison.Ordinal)) is { } ways
                          && (ways.Contains("Up", StringComparison.Ordinal) || ways.Contains("Down", StringComparison.Ordinal));
            var snapshot = row.Snapshot?.Invoke() ?? Leaving.Written(Provider(row), row.Refused);
            try
            {
                var migration = Leaving.MigrationsAdd(Provider(row), snapshot, model);
                Assert.IsFalse(refused, $"{row}, {target}: the row says it cannot be left, and migrations add wrote\n{migration}");
            }
            catch (Exception failure) when (failure is not AssertFailedException)
            {
                Assert.IsTrue(refused, $"{row}, {target}: {failure}");
            }
        }
    }

    private static IEnumerable<(string Target, Action<ModelBuilder> Model)> Targets(Refusal row)
    {
        if (row.Without is { } without) yield return ("without", without);
        if (row.Corrected is { } corrected) yield return ("corrected", corrected);
    }

    // ── What says no ──

    private static bool Says(string message, Exception refused)
    {
        if (message.StartsWith("SK", StringComparison.Ordinal))
            return refused is SchemaValidationException { Diagnostics: var found } && found.Any(finding => finding.Id == message);

        for (var at = refused; at is not null; at = at.InnerException!)
            if (Messages.Says(message, at.Message)) return true;

        return false;
    }

    /// <summary>
    /// Every message of a strings class, and every kind of finding of its assembly, has a row here
    /// or stands on a list that says why it needs none. A refusal that is added has neither, and
    /// whoever adds it says which model meets it.
    /// </summary>
    public void Accounts_for(Type strings, IReadOnlyList<(string Why, string[] Messages)> without)
    {
        var all = Messages.Of(strings);
        var rowed = rows.Select(row => row.Message).Concat(rows.SelectMany(row => row.Also)).ToHashSet(StringComparer.Ordinal);
        var listed = without.SelectMany(entry => entry.Messages).Select(name => Messages.IsId(name) ? name : $"{strings.Name}.{name}").ToList();

        List<string> wrong =
        [
            .. all.Where(message => !rowed.Contains(message) && !listed.Contains(message, StringComparer.Ordinal))
                .Select(message => $"{message} has no row that leaves its shape, and no reason why it needs none."),
            .. listed.Where(message => !all.Contains(message, StringComparer.Ordinal)).Select(message => $"{message} is on the list and is no message."),
            .. listed.Where(rowed.Contains).Select(message => $"{message} is on the list of what needs no row, and has one."),
            .. listed.GroupBy(message => message, StringComparer.Ordinal).Where(twice => twice.Count() > 1).Select(twice => $"{twice.Key} is on the list twice."),
            .. rows.Select(row => row.Message).Where(message => message.StartsWith(strings.Name + ".", StringComparison.Ordinal) && !all.Contains(message, StringComparer.Ordinal))
                .Select(message => $"{message} has a row and is no message."),
        ];
        Assert.IsEmpty(wrong, string.Join("\n", wrong));
    }
}

/// <summary>
/// The messages of the three strings classes, by name and by text. The names are the compiled
/// class's; the text is read from the source, since a test of one package cannot call another's.
/// </summary>
internal static class Messages
{
    private static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["SchemaKitStrings"] = "src/CodoMetis.EFCore.SchemaKit/Infrastructure/Internal/SchemaKitStrings.cs",
        ["PgStrings"] = "src/CodoMetis.EFCore.SchemaKit.PostgreSQL/Internal/PgStrings.cs",
        ["SqlServerStrings"] = "src/CodoMetis.EFCore.SchemaKit.SqlServer/Internal/SqlServerStrings.cs",
    };

    private static readonly Lazy<Dictionary<string, List<string>>> Texts = new(() =>
        Files.SelectMany(file => Read(file.Key, file.Value)).ToDictionary(message => message.Name, message => message.Pieces, StringComparer.Ordinal));

    /// <summary>What the text of a member says that no other member of its class says: enough to tell it by.</summary>
    private static List<string> OwnPieces(string message)
    {
        if (!Texts.Value.TryGetValue(message, out var pieces)) throw new AssertFailedException($"{message} is no message of {string.Join(", ", Files.Keys)}.");

        var strings = message[..(message.IndexOf('.') + 1)];
        var others = Texts.Value.Where(other => other.Key != message && other.Key.StartsWith(strings, StringComparison.Ordinal)).SelectMany(other => other.Value).ToList();
        List<string> own = [.. pieces.Where(piece => piece.Trim().Length >= 10 && !others.Any(other => other.Contains(piece, StringComparison.Ordinal)))];
        if (own.Count > 0) return own;

        // Two messages that say one thing of two subjects share every piece: the longest tells the pair.
        return pieces.MaxBy(piece => piece.Trim().Length) is { } longest && longest.Trim().Length >= 10
            ? [longest]
            : throw new AssertFailedException($"{message} has no text to tell it by.");
    }

    /// <summary>Whether a text was made by the member, told by a piece of the member's own.</summary>
    public static bool Says(string message, string text) => OwnPieces(message).Any(piece => text.Contains(piece, StringComparison.Ordinal));

    private static readonly Lazy<Dictionary<string, List<string>>> Shared = new(() => Files.SelectMany(file => ReadShared(file.Key, file.Value))
        .GroupBy(piece => piece.Message, StringComparer.Ordinal).ToDictionary(of => of.Key, of => of.SelectMany(piece => piece.Pieces).ToList(), StringComparer.Ordinal));

    /// <summary>The literal text of a member, piece by piece, with that of the private constants it is made of.</summary>
    public static IReadOnlyList<string> Text(string message) => [.. Texts.Value[message], .. Shared.Value.GetValueOrDefault(message) ?? []];

    public static bool IsId(string name) => name.Length == 6 && name.StartsWith("SK", StringComparison.Ordinal) && name[2..].All(char.IsAsciiDigit);

    /// <summary>
    /// Every message of a strings class, as <c>Class.Member</c>, one of several overloads as
    /// <c>Class.Member(parameters)</c>, and the id of every kind of finding of its assembly.
    /// </summary>
    public static IReadOnlyList<string> Of(Type strings)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
        List<(string Name, string Parameters)> members =
        [
            .. strings.GetMethods(all).Where(method => !method.IsSpecialName).Select(method => (method.Name, string.Join(", ", method.GetParameters().Select(p => p.Name)))),
            .. strings.GetFields(all).Select(field => (field.Name, "")),
            .. strings.GetProperties(all).Select(property => (property.Name, "")),
        ];
        var ids = strings.Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(SchemaDiagnostic).IsAssignableFrom(type))
            .Select(type => (string)type.GetField("DiagnosticId", all)!.GetRawConstantValue()!);

        List<string> names = [.. members.Select(member => Named(strings.Name, member.Name, member.Parameters, members.Count(other => other.Name == member.Name) > 1)), .. ids];
        Assert.IsGreaterThan(40, names.Count, $"{strings.Name} was read with {names.Count} messages.");
        return names;
    }

    private static string Named(string strings, string name, string parameters, bool overloaded) => $"{strings}.{name}" + (overloaded ? $"({parameters})" : "");

    private static IEnumerable<(string Message, List<string> Pieces)> ReadShared(string strings, string file)
    {
        var members = Members(strings, file);
        var constants = members.OfType<FieldDeclarationSyntax>().Where(field => !field.Modifiers.Any(SyntaxKind.PublicKeyword))
            .ToDictionary(field => field.Declaration.Variables.Single().Identifier.Text, field => Pieces(field), StringComparer.Ordinal);
        return
            from member in Public(members)
            from used in member.Node.DescendantNodes().OfType<IdentifierNameSyntax>().Select(name => name.Identifier.Text).Distinct(StringComparer.Ordinal)
            where constants.ContainsKey(used)
            select (member.Name, constants[used]);
    }

    private static List<string> Pieces(SyntaxNode node) =>
    [
        .. node.DescendantTokens()
            .Where(token => token.RawKind is (int)SyntaxKind.StringLiteralToken or (int)SyntaxKind.InterpolatedStringTextToken)
            .Select(token => token.ValueText),
    ];

    private static IEnumerable<(string Name, List<string> Pieces)> Read(string strings, string file)
        => Public(Members(strings, file)).Select(member => (member.Name, Pieces(member.Node)));

    private static List<MemberDeclarationSyntax> Members(string strings, string file)
        => [.. CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(RepositoryLayout.Root, file)), new CSharpParseOptions(LanguageVersion.Preview)).GetRoot()
            .DescendantNodes().OfType<ClassDeclarationSyntax>().Single(type => type.Identifier.Text == strings).Members];

    private static List<(string Name, SyntaxNode Node)> Public(List<MemberDeclarationSyntax> all)
    {
        var strings = ((ClassDeclarationSyntax)all[0].Parent!).Identifier.Text;
        var members = all
            .Where(member => member.Modifiers.Any(SyntaxKind.PublicKeyword))
            .Select(member => member switch
            {
                MethodDeclarationSyntax method => (Name: method.Identifier.Text, Parameters: string.Join(", ", method.ParameterList.Parameters.Select(p => p.Identifier.Text)), Node: (SyntaxNode)method),
                FieldDeclarationSyntax field   => (field.Declaration.Variables.Single().Identifier.Text, "", field),
                PropertyDeclarationSyntax property => (property.Identifier.Text, "", property),
                _ => throw new AssertFailedException($"{strings} has a member of the kind {member.Kind()}, which is no message."),
            })
            .ToList();

        return [.. members.Select(member => (Named(strings, member.Name, member.Parameters, members.Count(other => other.Name == member.Name) > 1), member.Node))];
    }
}

/// <summary>
/// One refusal of a reader of 5.x's annotations, and its advice followed to a migration (#524). The
/// way off starts on 5.x, since the snapshot is read before anything is compared with a model.
/// </summary>
/// <param name="Shape">The shape, in words.</param>
/// <param name="Held">The snapshot as 5.x left it.</param>
/// <param name="Advice">What the message says to do, which the rest of the row does.</param>
/// <param name="After">The snapshot once the 5.x half is done.</param>
/// <param name="Then">The model the message leads to here.</param>
/// <param name="Up">What the next migration does: nothing where the message says the database already has it.</param>
internal sealed record LegacyAdvice(string Shape, Action<ModelBuilder> Held, string Advice, Action<ModelBuilder> After, Action<ModelBuilder> Then, params string[] Up)
{
    /// <summary>What the message says that the shape is, for a test to tell which refusal it was.</summary>
    public string Refusal(Action<DbContextOptionsBuilder<ModelOf>> provider)
    {
        using var now = Leaving.Context(provider, After);
        var up = Leaving.Ask(now, Leaving.Written(provider, Held))[0];
        Assert.IsNotNull(up.Refusal, $"{Shape} is read:\n{string.Join("\n", up.Shape)}");
        return up.Refusal.Message;
    }

    /// <summary>Still refused while the snapshot holds it, whatever the model declares; and with the 5.x half done, the migration the message leads to, there and back.</summary>
    public void Follow(Action<DbContextOptionsBuilder<ModelOf>> provider)
    {
        var refusal = Refusal(provider);
        StringAssert.Contains(refusal, Advice);

        using var now = Leaving.Context(provider, Then);
        var held = Leaving.Ask(now, Leaving.Written(provider, Held))[0];
        Assert.AreEqual(refusal, held.Refusal?.Message, $"{Shape}: declared here while the snapshot holds it.");

        var answers = Leaving.Ask(now, Leaving.Written(provider, After));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{Shape}: the advice cannot be followed, {answer.Way}: {answer.Refusal?.Message}");
        CollectionAssert.AreEqual(Up, answers[0].Shape.ToList(), $"{Shape}:\n{string.Join("\n", answers[0].Shape)}");

        // An extension the way back needs is ensured with it, and is no object of the row's.
        var down = answers[1].Shape.Where(statement => !statement.StartsWith("CREATE EXTENSION IF NOT EXISTS ", StringComparison.Ordinal)).ToList();
        Assert.HasCount(Up.Length, down, $"{Shape}, Down:\n{string.Join("\n", down)}");
    }
}

/// <summary>The places where the source refuses something, each by the text it writes there.</summary>
internal static class RefusalSites
{
    /// <summary>
    /// Every call of one of the methods in a file of the source, with the literal text of the
    /// argument that says what is refused. A place that hands on another's text has none and is
    /// left out: whoever wrote the text is a place of its own.
    /// </summary>
    public static IReadOnlyList<(int Line, IReadOnlyList<string> Text)> Of(string file, params (string Method, int Argument)[] calls)
    {
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(RepositoryLayout.Root, file)), new CSharpParseOptions(LanguageVersion.Preview));
        List<(int, IReadOnlyList<string>)> sites =
        [
            .. from call in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
               from wanted in calls
               where call.Expression.ToString() == wanted.Method
               let text = call.ArgumentList.Arguments[wanted.Argument].DescendantTokens()
                   .Where(token => token.RawKind is (int)SyntaxKind.StringLiteralToken or (int)SyntaxKind.InterpolatedStringTextToken)
                   .Select(token => token.ValueText).Where(text => text.Trim(' ', '\'', ',').Length > 2).ToList()
               where text.Count > 0
               select (tree.GetLineSpan(call.Span).StartLinePosition.Line + 1, (IReadOnlyList<string>)text),
        ];
        Assert.IsNotEmpty(sites, $"{file} calls none of {string.Join(", ", calls.Select(call => call.Method))}.");
        return sites;
    }
}

internal static class LeavingExtensions
{
    public static T GetServiceOf<T>(this DbContext context) where T : class
        => Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<T>(context);
}
