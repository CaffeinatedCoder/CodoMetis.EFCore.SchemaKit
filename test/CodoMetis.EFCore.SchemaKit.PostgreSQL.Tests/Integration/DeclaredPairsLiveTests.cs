using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// The verifier over every pair of <see cref="DeclaredPairs" /> (#595, from the sweep of #566): a
/// database built from the one declaration, asked for the other. The verifier, the server and the
/// planner have to say the same of a pair.
/// </summary>
/// <remarks>
/// One transaction for each declaration, rolled back: it is built once under the name of every
/// other, and one verification of a model that has them all answers for its whole row of pairs. A
/// few workers share the rows, each on a database of its own.
/// </remarks>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed partial class DeclaredPairsLiveTests
{
    private const int Workers = 8;

    [GeneratedRegex(@"\bo_(\d+)(?:_ccnew)?\b")]
    private static partial Regex Named();

    [TestMethod]
    public void Of_every_two_indexes_the_verifier_the_server_and_the_planner_say_one_thing() => Agree(DeclaredPairs.Indexes);

    [TestMethod]
    public void Of_every_two_constraints_the_verifier_the_server_and_the_planner_say_one_thing() => Agree(DeclaredPairs.Constraints);

    [TestMethod]
    public void Of_every_two_guards_the_verifier_the_server_and_the_planner_say_one_thing() => Agree(DeclaredPairs.Guards);

    /// <summary>
    /// Clean is exactly what the server writes one text for, and nothing is unverifiable. Where the
    /// planner's diff is empty the server has one object, or a migration nobody gets was needed.
    /// Where it has one and the planner writes a rebuild all the same, the pair is on the family's
    /// list, and the list has no other.
    /// </summary>
    private static void Agree(DeclaredPairs.Family family)
    {
        var count = family.All.Length;
        string Of(int at) => family.All[at].Of;

        var texts = new string[count];
        var clean = new bool[count, count];
        var rebuilt = new bool[count, count];
        ConcurrentBag<string> unsaid = [];
        var next = -1;

        Parallel.For(0, Math.Min(Workers, count), new ParallelOptions { MaxDegreeOfParallelism = Workers }, _ =>
        {
            using var asked = TakenGrid.Context.With(family.Model(family.All.Select((one, at) => DeclaredPairs.Named(one.Declared, $"o_{at}"))));
            using var database = new LiveDatabase();
            asked.Database.SetConnectionString(database.ConnectionString);
            asked.Database.OpenConnection();
            var connection = (NpgsqlConnection)asked.Database.GetDbConnection();
            var differ = asked.GetService<IMigrationsModelDiffer>();

            while (Interlocked.Increment(ref next) is var built && built < count)
            {
                var declared = family.All[built].Declared;
                using var from = TakenGrid.Context.With(family.Model(Enumerable.Range(0, count).Select(at => DeclaredPairs.Named(declared, $"o_{at}", built: true))));

                foreach (var name in differ.GetDifferences(from.Relational(), asked.Relational()).Sql().SelectMany(sql => Named().Matches(sql)))
                    rebuilt[built, At(name)] = true;

                using var transaction = asked.Database.BeginTransaction();
                connection.Execute(TakenGrid.Statements(asked, null, from));

                var answered = 0;
                foreach (var verified in asked.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().Objects.Where(o => Named().IsMatch(o.Name)))
                {
                    var at = At(Named().Match(verified.Name));
                    answered++;
                    clean[built, at] = verified.Finding is CatalogFinding.Present;
                    if (verified.Finding is not (CatalogFinding.Present or CatalogFinding.Different)) unsaid.Add($"built as {Of(built)}, asked for {Of(at)}: {verified.Finding}");
                }

                if (answered != count) unsaid.Add($"built as {Of(built)}: {answered} answers for {count} declarations");

                using var definitions = new NpgsqlCommand(family.Definition, connection).ExecuteReader();
                while (definitions.Read())
                    if (definitions.GetString(0) == "o_0") texts[built] = definitions.GetString(1);
            }
        });

        List<string> wrong = [.. unsaid];
        HashSet<(int, int)> known = [.. family.OneToTheServer.SelectMany(line =>
            from one in line
            from other in line
            where one != other
            from a in one
            from b in other
            select (Where(a), Where(b)))];

        for (var built = 0; built < count; built++)
        for (var at = 0; at < count; at++)
        {
            var pair = $"built as {Of(built)}, asked for {Of(at)}";
            var one = texts[built] == texts[at];
            if (clean[built, at] != one) wrong.Add($"{pair}: the verifier says {(clean[built, at] ? "present" : "different")}, and the server writes {texts[built]} and {texts[at]}");
            if (!rebuilt[built, at] && !one) wrong.Add($"{pair}: no migration, and the server writes {texts[built]} and {texts[at]}");
            if ((rebuilt[built, at] && one) != known.Contains((built, at))) wrong.Add($"{pair}: {(one ? "one object to the server" : "two objects to the server")}, and {(rebuilt[built, at] ? "a rebuild" : "no migration")}, which the list {(known.Contains((built, at)) ? "has" : "lacks")} as a rebuild that was not needed");
        }

        Assert.AreEqual("", string.Join("\n", wrong));

        static int At(Match name) => int.Parse(name.Groups[1].Value, CultureInfo.InvariantCulture);

        int Where(string of) => Array.FindIndex(family.All, one => one.Of == of) is >= 0 and var at ? at : throw new AssertFailedException($"No declaration of the family is '{of}'.");
    }
}
