using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.OverARow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// The lambdas a database would answer otherwise than C# over a row (issues 549, 550 and 518), and
/// the ones it does not: what is refused, when, and what the message says to write.
/// <c>LambdaOverARowLiveTests</c> runs the same table on the server.
/// </summary>
[TestClass]
public sealed class OverARowTests
{
    private static string Bound(Expression<Func<Line, bool>> condition)
    {
        using var context = new LedgerContext(condition);
        return context.Stored();
    }

    private static string RefusedWhereWritten(Expression<Func<Line, bool>> condition)
        => Assert.ThrowsExactly<NotSupportedException>(() => PgSchema.Where(condition), condition.ToString()).Message;

    private static string RefusedWhenBuilt(Expression<Func<Line, bool>> condition)
    {
        _ = PgSchema.Where(condition);
        return Assert.ThrowsExactly<NotSupportedException>(() => Bound(condition), condition.ToString()).Message;
    }

    [TestMethod]
    public void Each_condition_that_answers_as_CSharp_does_is_taken()
    {
        foreach (var taken in LedgerLines.Alike)
            Assert.IsFalse(string.IsNullOrEmpty(Bound(taken.Condition)), taken.ToString());

        // The ones that stand beside a refused one, as they are stored.
        Assert.AreEqual("coalesce({Part}, {Paid}) = {Owed}", Bound(x => (x.Part ?? x.Paid) == x.Owed));
        Assert.AreEqual("replace({Code}, '-', coalesce({Nick}, '')) = {Name}", Bound(x => x.Code.Replace("-", x.Nick ?? "") == x.Name));
        Assert.AreEqual("({Nick} IS NOT NULL AND replace({Code}, '-', {Nick}) = {Name})", Bound(x => x.Nick != null && x.Code.Replace("-", x.Nick) == x.Name));
    }

    /// <summary>
    /// What reads a converted property and not what its converter stores: whether it is null, as a
    /// value, and beside SQL written by hand, which is not judged anywhere.
    /// </summary>
    [TestMethod]
    public void A_null_test_as_a_value_and_SQL_by_hand_beside_a_converted_property_are_taken()
    {
        Assert.AreEqual("({Part} IS NOT NULL) = {Plain}", Bound(x => x.Part.HasValue == x.Plain));
        Assert.AreEqual("{Paid} = ({Amount} * 100)", Bound(x => x.Paid == Sql.Raw<decimal>("{Amount} * 100")));
        Assert.AreEqual("coalesce({Part}, {Paid}) = ({Amount} * 100)", Bound(x => (x.Part ?? x.Paid) == Sql.Raw<decimal>("{Amount} * 100")));

        StringAssert.Contains(RefusedWhenBuilt(x => x.Paid > Sql.Raw<decimal>("{Amount} * 100")), "orders by 'Paid'", "An order is refused for what it is, as before (#315).");

        using var isThere = new LedgerContext(pg => pg.BTree(x => x.Part.HasValue, name: LedgerContext.Index));
        Assert.AreEqual("({Part} IS NOT NULL)", ((KeyTarget.Template)isThere.StoredKey()).Sql.ToString());
        using var byHand = new LedgerContext(pg => pg.BTree(x => x.Part ?? Sql.Raw<decimal>("{Amount} * 100"), name: LedgerContext.Index));
        Assert.AreEqual("coalesce({Part}, ({Amount} * 100))", ((KeyTarget.Template)byHand.StoredKey()).Sql.ToString());

        // Beside another column, or a value, the SQL makes nothing right.
        RefusedWhenBuilt(x => (x.Part ?? x.Amount) == Sql.Raw<decimal>("{Amount} * 100"));
        RefusedWhenBuilt(x => (x.Part ?? 5m) == Sql.Raw<decimal>("{Amount} * 100"));
    }

    /// <summary>Only the model knows a converter, so the lambda is taken where it is written and refused when the model is built, with the property named.</summary>
    [TestMethod]
    public void A_property_stored_through_a_converter_inside_an_expression_is_refused_when_the_model_is_built()
    {
        foreach (var (property, refused) in LedgerLines.ConvertedInside)
            StringAssert.Contains(RefusedWhenBuilt(refused.Condition), $"reads '{property}' inside an expression, and '{property}' is stored through a value converter", refused.ToString());
    }

    /// <summary>What the message says to write is taken, and is the condition that was meant.</summary>
    [TestMethod]
    public void The_way_out_of_a_converted_property_is_SQL_over_what_is_stored()
    {
        StringAssert.Contains(RefusedWhenBuilt(x => x.Paid == (x.Price ?? x.Amount)), "Sql.Raw<bool>(\"… {Paid} …\")");
        Assert.AreEqual("{Paid} = coalesce({Price}, {Amount}) * 100", Bound(x => Sql.Raw<bool>("{Paid} = coalesce({Price}, {Amount}) * 100")));

        // "Compare the property by itself, with a value or with a property stored through the same converter."
        Assert.AreEqual("{Paid} = 500", Bound(x => x.Paid == 5m));
        Assert.AreEqual("{Paid} = {Owed}", Bound(x => x.Paid == x.Owed));
        StringAssert.Contains(RefusedWhenBuilt(x => x.Paid == x.Exact), "Exact", "Through another converter it is refused, as before (#335).");
    }

    /// <summary>
    /// A key is held to the same (decided with #549): over a property stored through a converter an
    /// expression has another value than the lambda, and a unique index compares those. What the
    /// server did with such a key is <c>LambdaOverARowLiveTests</c>' to show.
    /// </summary>
    [TestMethod]
    public void A_key_over_a_converted_property_is_refused_when_the_model_is_built_unless_it_is_one_kind_of_value()
    {
        static KeyTarget Key(Func<PgSchema<Line>, IPgDeclaration<Line>> index)
        {
            using var context = new LedgerContext(index);
            return context.StoredKey();
        }

        (string Property, Func<PgSchema<Line>, IPgDeclaration<Line>> Index)[] refused =
        [
            (nameof(Line.Part),   pg => pg.BTree(x => x.Part ?? x.Amount, name: LedgerContext.Index)),
            (nameof(Line.Part),   pg => pg.BTree(x => x.Part ?? x.Exact, name: LedgerContext.Index)),
            (nameof(Line.Part),   pg => pg.BTree(x => x.Part ?? 5m, name: LedgerContext.Index)),
            (nameof(Line.Secret), pg => pg.BTree(x => x.Secret.ToLower(), name: LedgerContext.Index)),
            (nameof(Line.Secret), pg => pg.BTree(x => x.Secret.Length, name: LedgerContext.Index)),
            (nameof(Line.Flag),   pg => pg.BTree(x => x.Code + x.Flag, name: LedgerContext.Index)),
        ];

        foreach (var (property, index) in refused)
        {
            // Taken where it is written, since only the model knows the converter.
            _ = index(PgSchema.For<Line>());
            var message = Assert.ThrowsExactly<NotSupportedException>(() => Key(index)).Message;
            StringAssert.Contains(message, $"reads '{property}' inside an expression, and '{property}' is stored through a value converter");
            StringAssert.Contains(message, $"Sql.Raw<T>(\"… {{{property}}} …\")");
        }

        // Each way out the message names.
        Assert.AreEqual(new KeyTarget.Column("Part"), Key(pg => pg.BTree(x => x.Part, name: LedgerContext.Index)));
        Assert.AreEqual("coalesce({Part}, {Paid})", ((KeyTarget.Template)Key(pg => pg.BTree(x => x.Part ?? x.Paid, name: LedgerContext.Index))).Sql.ToString());
        Assert.AreEqual("coalesce({Fee}, {Cost})", ((KeyTarget.Template)Key(pg => pg.BTree(x => x.Fee ?? x.Cost, name: LedgerContext.Index))).Sql.ToString(), "One converter over a decimal? and over a decimal.");
        Assert.AreEqual("coalesce({Part}, {Amount} * 100)",
            ((KeyTarget.Template)Key(pg => pg.BTree(x => Sql.Raw<decimal>("coalesce({Part}, {Amount} * 100)"), name: LedgerContext.Index))).Sql.ToString());
    }

    [TestMethod]
    public void A_property_that_can_be_null_is_refused_where_a_null_is_no_NULL_to_CSharp()
    {
        foreach (var refused in LedgerLines.NullableInput)
        {
            var message = RefusedWhereWritten(refused.Condition);
            StringAssert.Contains(message, "hands 'x.Nick', which can be null, to String.Replace as its argument 'newValue'", refused.ToString());

            // Each way out it names is taken: see Each_condition_that_answers_as_CSharp_does_is_taken.
            StringAssert.Contains(message, "x.Nick ?? \"\"");
            StringAssert.Contains(message, "x.Nick != null && …");
        }

        // A key as well, whose value would be NULL for such a row, and which a unique index does not compare.
        Assert.ThrowsExactly<NotSupportedException>(() => PgSchema.For<Line>().BTree(x => x.Code.Replace("-", x.Nick)));
    }

    public sealed class Said
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
#nullable disable
        public string Unsaid { get; set; }
#nullable restore
        public NpgsqlTypes.NpgsqlRange<DateOnly> During { get; set; }
    }

    private sealed class UnsaidMayBeNull : ITestModel
    {
        public static void Build(Microsoft.EntityFrameworkCore.ModelBuilder modelBuilder)
            => modelBuilder.Entity<Said>().DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Code.Replace("-", x.Unsaid) == "ab", name: "ix")]);
    }

    private sealed class UnsaidIsRequired : ITestModel
    {
        public static void Build(Microsoft.EntityFrameworkCore.ModelBuilder modelBuilder)
        {
            UnsaidMayBeNull.Build(modelBuilder);
            modelBuilder.Entity<Said>().Property(x => x.Unsaid).IsRequired();
        }
    }

    /// <summary>Code without annotations does not say whether a property can be null, and the model does.</summary>
    [TestMethod]
    public void What_the_types_do_not_say_the_model_decides()
    {
        using var refused = Contexts.Of<UnsaidMayBeNull>();
        StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => refused.GetService<IDesignTimeModel>().Model).Message, "hands 'x.Unsaid', which can be null");

        using var taken = Contexts.Of<UnsaidIsRequired>();
        Assert.AreEqual("replace({Code}, '-', {Unsaid}) = 'ab'",
            taken.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Said))!.FindDeclaration<PgIndex>("ix")!.Where!.Template.ToString());
    }

    [TestMethod]
    public void A_char_compared_with_a_number_is_refused_unless_one_of_the_two_is_a_value()
    {
        foreach (var refused in LedgerLines.CharBesideNumber)
            StringAssert.Contains(RefusedWhereWritten(refused.Condition), "compares a char with a number, and both are read from the entity", refused.ToString());

        // A value beside a char is written as the character, and SQL written by hand is the consumer's own word.
        Assert.AreEqual("{Grade} = 'A'", Bound(x => x.Grade == 'A'));
        Assert.AreEqual("{Grade} > 'A'", Bound(x => x.Grade > 65));
        Assert.AreEqual("{Total} = 65", Bound(x => x.Total == 'A'));
        Assert.AreEqual("(ascii({Grade})) = {Total}", Bound(x => Sql.Raw<int>("ascii({Grade})") == x.Total));
        Assert.AreEqual("{Grade} = (chr({Total}))", Bound(x => x.Grade == Sql.Raw<int>("chr({Total})")));
    }

    /// <summary>
    /// A snapshot of a preview holds the two columns as text, and is read like any other: the
    /// migration that takes the index out or writes the code instead scaffolds with its way back, and
    /// <c>migrations remove</c> finds the snapshot as it is, which is what a project needs whose
    /// migration the server refused.
    /// </summary>
    /// <param name="template">What a preview stored, with its columns in braces.</param>
    /// <param name="json">The same as the snapshot holds it.</param>
    /// <param name="sql">The condition of the statement it was written as.</param>
    /// <param name="byHand">The condition over the code, written by hand.</param>
    /// <param name="created">The condition of the statement that one is written as.</param>
    [TestMethod]
    [DataRow("{Grade} = {Total}", "{\"col\":\"Grade\"},\" = \",{\"col\":\"Total\"}", "\"Grade\" = \"Total\"", "ascii({Grade}) = {Total}", "ascii(\"Grade\") = \"Total\"", DisplayName = "x.Grade == x.Total")]
    [DataRow("({Code} || {Grade}) = 'a65'", "\"(\",{\"col\":\"Code\"},\" || \",{\"col\":\"Grade\"},\") = 'a65'\"", "(\"Code\" || \"Grade\") = 'a65'", "{Code} || ascii({Grade}) = 'a65'", "\"Code\" || ascii(\"Grade\") = 'a65'", DisplayName = "x.Code + (int)x.Grade == \"a65\"")]
    public void A_snapshot_that_compares_a_char_with_a_number_is_read_and_left(string template, string json, string sql, string byHand, string created)
    {
        static void Lines(ModelBuilder modelBuilder, Predicate? where)
            => modelBuilder.Entity<Line>(lines =>
            {
                lines.ToTable("lines");
                LedgerLines.Configure(lines);
                if (where is not null) lines.DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Id"))]) { Name = "ix_code", Where = where }]);
            });

        static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

        const string create = "CREATE INDEX ix_code ON lines (\"Id\") WHERE ", drop = "DROP INDEX ix_code;";
        var held = create + sql + ";";
        IModel Snapshot() => Leaving.Written(Npgsql, m => Lines(m, new Predicate(SqlTemplate.FromPlaceholders(template))));
        StringAssert.Contains((string)Snapshot().FindEntityType(typeof(Line).FullName!)!.GetAnnotations().Single(a => a.Name.StartsWith("CodoMetis:Pg.Index:", StringComparison.Ordinal)).Value!,
            $"\"where\":[{json}]", "The text preview.7 stored.");

        foreach (var now in new[] { null, PgSchema.Where<Line>(x => Sql.Raw<bool>(byHand)).Predicate })
        {
            using var context = Leaving.Context(Npgsql, m => Lines(m, now));
            var answers = Leaving.Ask(context, Snapshot());
            foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");

            CollectionAssert.AreEqual(now is null ? [drop] : new[] { drop, create + created + ";" }, answers[0].Shape.ToList());
            CollectionAssert.AreEqual(now is null ? [held] : new[] { drop, held }, answers[1].Shape.ToList());
            StringAssert.Contains(Leaving.MigrationsAdd(Npgsql, Snapshot(), m => Lines(m, now)), "DROP INDEX ix_code");
        }
    }

    [TestMethod]
    public void A_value_whose_text_is_another_in_the_database_is_refused_in_a_condition()
    {
        foreach (var (type, refused) in LedgerLines.OtherText)
        {
            // The premise: C# says the lambda is true of the row, but for the text of a date and a decimal, which is the culture's.
            var message = RefusedWhereWritten(refused.Condition);
            StringAssert.Contains(message, $"is a {type.Name} in a concatenation", refused.ToString());
            StringAssert.Contains(message, "Sql.Raw<string>(\"… {Name} …\")");
        }

        // An integer whose column writes it with a scale, which only the model knows.
        StringAssert.Contains(RefusedWhenBuilt(x => x.Code + x.Scaled == "a5"), "is stored as numeric(18,2), and its text in a concatenation is that column's");
        Assert.IsNotNull(Bound(x => x.Code + x.Big == "a5"), "A numeric(20,0) has none.");

        // The way out, and a key, which serves EF Core's query over the same SQL and is not asked.
        Assert.AreEqual("({Code} || coalesce((CASE WHEN {Plain} THEN 'True' ELSE 'False' END), '')) = 'aTrue'", Bound(x => x.Code + Sql.Raw<string>("CASE WHEN {Plain} THEN 'True' ELSE 'False' END") == "aTrue"));
        Assert.IsNotNull(PgSchema.For<Line>().BTree(x => x.Code + x.Plain));

        Assert.AreEqual("5,5", 5.5m.ToString(System.Globalization.CultureInfo.GetCultureInfo("de-DE")), "C# writes a decimal by the current culture, and no database knows it.");
    }
}
