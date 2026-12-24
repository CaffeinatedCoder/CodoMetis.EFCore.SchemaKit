namespace CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;

/// <summary>
/// The differential sweep of the lambda translator against EF Core's query translation of the
/// same lambda, ported from 5.x. PostgreSQL uses an expression index only for a query whose
/// expression matches it, and a predicate with other null semantics covers other rows, so each
/// lambda must be written as <c>ToQueryString()</c> writes it: <c>Where(…)</c> for predicates,
/// <c>Select(…)</c> for expressions. In 5.x each divergence before this sweep was found by hand,
/// one lambda at a time.
/// </summary>
/// <remarks>
/// The catalogue (<see cref="ParityCatalogue"/>) is read from the translator's own tables, crossed
/// with every operand shape <see cref="ParityRow"/> has, so a construct added to the translator is
/// swept with no edit here. A disagreement is fixed or listed in <c>waivers.txt</c> with its reason.
/// <c>TranslatorParityLiveTests</c> runs the same rows against PostgreSQL 18, which catches a pair
/// that renders alike and answers differently.
/// </remarks>
[TestClass]
public class TranslatorParitySweepTests
{
    private static readonly Lazy<ParityAssessment> Assessment = new(() => ParityAssessment.Of(ParitySweep.Results, ParityWaivers.Load()));

    [TestMethod(DisplayName = "Every typed filter and expression renders as EF Core's query, or is refused at the declaration, or is waived")]
    public void Every_disagreement_is_fixed_or_waived()
    {
        var unwaived = Assessment.Value.Unwaived;

        Assert.IsEmpty(unwaived,
            $"{unwaived.Count} rows of the parity sweep disagree with EF Core and are not in waivers.txt. Fix the " +
            "translator, or list each row under a block that gives the reason:\n\n" +
            string.Join("\n", unwaived.GroupBy(r => r.Outcome).Select(g => $"# {g.Key}\n" + string.Join("\n", g.Select(r => r.ToString())))));
    }

    [TestMethod(DisplayName = "No waiver outlives the disagreement it waives")]
    public void No_waiver_is_stale()
    {
        var stale = Assessment.Value.Stale;

        Assert.IsEmpty(stale, "waivers.txt lists what the sweep no longer finds; remove it:\n" + string.Join("\n", stale));
    }

    [TestMethod(DisplayName = "Every construct the translator accepts is compared with EF Core at least once")]
    public void Every_accepted_construct_is_swept()
    {
        var compared = ParitySweep.Results.Where(r => r.Outcome is ParityOutcome.Agree or ParityOutcome.Differ)
                                          .SelectMany(r => r.Case.Constructs)
                                          .ToHashSet();

        var missing = ParityCatalogue.AcceptedConstructs().Where(c => !compared.Contains(c)).ToList();

        Assert.IsEmpty(missing, "The translator accepts constructs no row compared with EF Core:\n" + string.Join("\n", missing));
    }

    /// <summary>
    /// A value operator that is an operand of the same operator is a row of its own: nothing
    /// crossed a construct with itself, and <c>x.NStr ?? x.NStr2 ?? "x"</c> was written
    /// <c>coalesce(a, coalesce(b, 'x'))</c> where the query is <c>COALESCE(a, b, 'x')</c>, and
    /// <c>x.Str + (x.Str2 + x.NStr2)</c> as <c>a || (b || c)</c> where the query joins from the
    /// left: two expressions to PostgreSQL, so the index served no query (#519).
    /// </summary>
    [TestMethod(DisplayName = "Every value operator is compared with EF Core as an operand of itself, and agrees")]
    public void Every_value_operator_is_swept_inside_itself()
    {
        foreach (var op in CodoMetis.EFCore.SchemaKit.Translation.Internal.LambdaTranslator.ValueOperators)
        {
            var rows   = ParitySweep.Results.Where(r => r.Case.Constructs.Contains(ParityCatalogue.InsideItself(op))).ToList();
            var keys   = rows.Count(r => r.Case.Kind == ParityKind.Expression && r.Outcome == ParityOutcome.Agree);
            var filters = rows.Count(r => r.Case.Kind == ParityKind.Filter && r.Outcome == ParityOutcome.Agree);

            Console.WriteLine($"{op} inside {op}: {rows.Count} rows, {keys} keys and {filters} conditions agree");

            // Both an index's key and a condition, which is where the null compensation reads
            // the operands. Measured on 2026-12-22: 10 keys and 20 conditions agree for a
            // concatenation, 20 keys and 54 conditions for a ??. The rest of the rows are a
            // negation the planner's own rewrite makes the same, and a ?? of booleans alone
            // as a condition, which is refused where it is written.
            Assert.IsTrue(keys >= 10, $"Keys with {op} inside {op} that agree with EF Core: {keys}");
            Assert.IsTrue(filters >= 20, $"Conditions with {op} inside {op} that agree with EF Core: {filters}");
        }
    }

    /// <summary>
    /// A char compared with a number, both read from the entity, is refused in every shape (#619). The
    /// sweep by itself cannot see one that is taken: EF Core's query has the same text, which
    /// PostgreSQL takes for none and SQLite answers for other rows.
    /// </summary>
    [TestMethod(DisplayName = "No char is compared with a number")]
    public void No_char_is_compared_with_a_number()
    {
        var rows = ParitySweep.Results.Where(r => r.Case.Constructs.Contains(ParityCatalogue.CharBesideANumber)).ToList();

        Assert.IsGreaterThan(300, rows.Count);
        Assert.IsEmpty(rows.Where(r => r.Outcome != ParityOutcome.RefusedAtDeclaration).Select(r => r.ToString()).ToList());
    }

    [TestMethod(DisplayName = "Every operand shape reaches a comparison with EF Core")]
    public void Every_operand_shape_is_swept()
    {
        var compared = ParitySweep.Results.Where(r => r.Outcome is ParityOutcome.Agree or ParityOutcome.Differ)
                                          .SelectMany(r => r.Case.Constructs)
                                          .Where(c => c.StartsWith("shape:", StringComparison.Ordinal))
                                          .ToHashSet();

        string[] shapes = ParityCatalogue.JsonMembers
            ? ["shape:column", "shape:nullable", "shape:json", "shape:json nullable"]
            : ["shape:column", "shape:nullable"];

        CollectionAssert.IsSubsetOf(shapes, compared.ToList());
    }

    /// <summary>
    /// A sweep that compares nothing agrees with everything. The floors are below what the port
    /// measured on 2026-11-12 (1199 rows agree, 349 differ and are waived, of 2575), so they hold
    /// while rows are added and fail when a change empties the catalogue or one side stops rendering.
    /// </summary>
    [TestMethod(DisplayName = "The sweep compares what it did when it was ported")]
    public void The_sweep_is_not_hollow()
    {
        var outcomes = ParitySweep.Results.GroupBy(r => r.Outcome).ToDictionary(g => g.Key, g => g.Count());

        // In the test's output, so that a change of the translator can be read against the run before it.
        Console.WriteLine(string.Join(", ", outcomes.OrderBy(o => o.Key.ToString(), StringComparer.Ordinal).Select(o => $"{o.Key}: {o.Value}")));

        Assert.IsTrue(outcomes.GetValueOrDefault(ParityOutcome.Agree) >= 1100, $"Rows that agree: {outcomes.GetValueOrDefault(ParityOutcome.Agree)}");
        Assert.IsTrue(ParitySweep.Results.Count >= 2500, $"Rows: {ParitySweep.Results.Count}");
        Assert.IsFalse(outcomes.ContainsKey(ParityOutcome.CrashedAtDeclaration), "A declaration threw something other than NotSupportedException.");
        Assert.IsFalse(outcomes.ContainsKey(ParityOutcome.FailedAtMigrationsAdd), "A template was accepted at the declaration and refused by the resolver.");
    }

    /// <summary>
    /// A project that sets <c>CheckForOverflowUnderflow</c> compiles the same lambda into another
    /// tree: every numeric conversion is <c>ConvertChecked</c>. The translator knew <c>Convert</c>,
    /// so such a project could not compare a <c>short</c> column with a number (#126).
    /// </summary>
    [TestMethod(DisplayName = "A row compiled in a checked context is translated as it is unchecked")]
    public void A_checked_context_changes_no_row()
    {
        var rows = ParitySweep.InACheckedContext();
        var differing = rows.Where(row => row.Unchecked != row.Checked).ToList();

        Assert.IsEmpty(differing,
            $"{differing.Count} rows are translated differently when the project is compiled with overflow checks:\n\n" +
            string.Join("\n\n", differing.Take(20).Select(row => $"{row.Id}\n    unchecked: {row.Unchecked}\n    checked:   {row.Checked}")));

        // Not hollow: the second compilation is a checked one, and its conversions reach templates.
        var converted = rows.Where(row => row.HasCheckedConversion).ToList();
        Assert.IsTrue(converted.Count >= 1200, $"Rows whose checked tree holds a ConvertChecked: {converted.Count}");
        Assert.IsTrue(converted.Count(row => !row.Checked.StartsWith("refused: ", StringComparison.Ordinal)) >= 1100,
            "Rows with a ConvertChecked that are translated: " + converted.Count(row => !row.Checked.StartsWith("refused: ", StringComparison.Ordinal)));
    }

    // ── The canonical form the comparison rests on ──

    [TestMethod(DisplayName = "The canonical form keeps what PostgreSQL's parser keeps")]
    public void Canonical_form_keeps_the_tree()
    {
        // Aliases, parentheses, cast spellings and literal spellings are not in the tree.
        Assert.AreEqual(PostgresCanonicalForm.Of("lower(p.\"Name\") = 'a'"), PostgresCanonicalForm.Of("(lower(\"Name\")) = E'a'"));
        Assert.AreEqual(PostgresCanonicalForm.Of("CAST(\"Doc\" ->> 'Rank' AS int4) > 5"), PostgresCanonicalForm.Of("(\"Doc\" ->> 'Rank')::integer > 5"));
        Assert.AreEqual(PostgresCanonicalForm.Of("\"A\" || 'x'::text"), PostgresCanonicalForm.Of("\"A\" || 'x'"));

        // Precedence is: the same tokens grouped differently are different trees.
        Assert.AreNotEqual(PostgresCanonicalForm.Of("(\"A\" OR \"B\") AND \"C\""), PostgresCanonicalForm.Of("\"A\" OR \"B\" AND \"C\""));
        Assert.AreNotEqual(PostgresCanonicalForm.Of("(\"A\" || \"B\") || \"C\""), PostgresCanonicalForm.Of("\"A\" || (\"B\" || \"C\")"));
        Assert.AreEqual(PostgresCanonicalForm.Of("\"A\" ->> 'x' = 'y'"), PostgresCanonicalForm.Of("(\"A\" ->> 'x') = 'y'"));

        // A cast of a value is a node; 5 and 5::text are different constants.
        Assert.AreNotEqual(PostgresCanonicalForm.Of("\"A\" || 5"), PostgresCanonicalForm.Of("\"A\" || 5::text"));
    }

    [TestMethod(DisplayName = "The planner's rewrites apply only when switched on")]
    public void Rules_apply_only_when_switched_on()
    {
        HashSet<string> rules = ["negator", "boolean-equality", "integer-length"];

        Assert.AreNotEqual(PostgresCanonicalForm.Of("NOT (\"A\" < 5)"), PostgresCanonicalForm.Of("\"A\" >= 5"));
        Assert.AreEqual(PostgresCanonicalForm.Of("NOT (\"A\" < 5)", rules), PostgresCanonicalForm.Of("\"A\" >= 5", rules));
        Assert.AreEqual(PostgresCanonicalForm.Of("NOT (\"A\" = 1 OR \"B\" IS NULL)", rules), PostgresCanonicalForm.Of("\"A\" <> 1 AND \"B\" IS NOT NULL", rules));
        Assert.AreEqual(PostgresCanonicalForm.Of("\"F\" <> TRUE", rules), PostgresCanonicalForm.Of("NOT (\"F\")", rules));
        Assert.AreEqual(PostgresCanonicalForm.Of("length(\"A\")", rules), PostgresCanonicalForm.Of("length(\"A\")::int", rules));
        Assert.AreEqual(PostgresCanonicalForm.Of("CASE WHEN length(\"A\") < 5 THEN FALSE ELSE TRUE END", rules),
                        PostgresCanonicalForm.Of("CASE WHEN length(\"A\")::int < 5 THEN FALSE ELSE TRUE END", rules));

        // NULL compensation is not a rewrite PostgreSQL makes.
        Assert.AreNotEqual(PostgresCanonicalForm.Of("\"A\" <> 1 OR \"A\" IS NULL", rules), PostgresCanonicalForm.Of("\"A\" <> 1", rules));
    }
}
