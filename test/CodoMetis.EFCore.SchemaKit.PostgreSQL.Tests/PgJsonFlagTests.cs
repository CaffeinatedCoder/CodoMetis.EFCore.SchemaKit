using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A flag of a JSON document that is stored as something else than a boolean, a number or a letter
/// (#586). EF Core's query negates one as "not what true is stored as", <c>&lt;&gt; 1</c>, where it
/// compares a column with what false is stored as, <c>= 0</c>. PostgreSQL proves neither from the
/// other, so an index whose condition is <c>= 0</c> covered the right rows and served no query.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PgJsonFlagTests
{
    public sealed class Lamp
    {
        public int Id { get; set; }
        public bool Column { get; set; }
        public LampDoc Doc { get; set; } = new();
        public LampDoc? Spare { get; set; }
    }

    public sealed class LampDoc
    {
        public bool Number { get; set; }
        public bool? NumberOrNone { get; set; }
        public bool Letter { get; set; }
        public bool Plain { get; set; }
        public LampPart Part { get; set; } = new();
    }

    public sealed class LampPart
    {
        public bool Number { get; set; }
    }

    private static void Tables(ModelBuilder modelBuilder) => modelBuilder.Entity<Lamp>(lamps =>
    {
        lamps.ToTable("lamps").Property(x => x.Id).ValueGeneratedNever();
        lamps.Property(x => x.Column).HasConversion<int>();
        lamps.ComplexProperty(x => x.Doc, Stored);
        lamps.ComplexProperty(x => x.Spare, spare => Stored(spare!));

        static void Stored(ComplexPropertyBuilder<LampDoc> doc)
        {
            doc.ToJson();
            doc.Property(x => x.Number).HasConversion<int>();
            doc.Property(x => x.NumberOrNone).HasConversion<int?>();
            doc.Property(x => x.Letter).HasConversion(v => v ? "Y" : "N", v => v == "Y");
            doc.ComplexProperty(x => x.Part, part => part.Property(x => x.Number).HasConversion<int>());
        }
    });

    /// <summary>
    /// The condition, what is stored for it, and the rows it is true of: 1 holds true everywhere, 2
    /// false, and 3 false and nothing where nothing can be held. <c>Value</c> of nothing has no
    /// answer in C#, and EF Core's query and the index keep such a row (#340).
    /// </summary>
    private static readonly (Expression<Func<Lamp, bool>> Condition, string Stored, string Rows)[] Conditions =
    [
        // A column, as before.
        (x => !x.Column, "{Column} = 0", "2,3"),

        // Stored as something else, and negated by itself or in a condition around it.
        (x => x.Doc.Number, "{Doc.Number} = 1", "1"),
        (x => !x.Doc.Number, "{Doc.Number} <> 1", "2,3"),
        (x => !x.Doc.Letter, "{Doc.Letter} <> 'Y'", "2,3"),
        (x => !x.Doc.Part.Number, "{Doc.Part.Number} <> 1", "2,3"),
        (x => !!x.Doc.Number, "NOT ({Doc.Number} <> 1)", "1"),
        (x => !x.Doc.Number && x.Id > 2, "({Doc.Number} <> 1 AND {Id} > 2)", "3"),
        (x => !(x.Doc.Number && x.Id > 0), "NOT (({Doc.Number} = 1 AND {Id} > 0))", "2,3"),

        // What was written as a comparison stays one.
        (x => x.Doc.Number == false, "{Doc.Number} = 0", "2,3"),
        (x => x.Doc.Number != true, "{Doc.Number} <> 1", "2,3"),
        (x => x.Doc.Number != false, "{Doc.Number} <> 0", "1"),

        // One that can be null, by itself or with its document.
        (x => !x.Doc.NumberOrNone!.Value, "({Doc.NumberOrNone} <> 1 OR {Doc.NumberOrNone} IS NULL)", "2,3"),
        (x => x.Doc.NumberOrNone != true, "({Doc.NumberOrNone} <> 1 OR {Doc.NumberOrNone} IS NULL)", "2,3"),
        (x => x.Doc.NumberOrNone == false, "{Doc.NumberOrNone} = 0", "2"),
        (x => !x.Spare!.Number, "({Spare.Number} <> 1 OR {Spare.Number} IS NULL)", "2,3"),

        // A boolean in the document is negated as a boolean.
        (x => !x.Doc.Plain, "NOT ({Doc.Plain})", "2,3"),
    ];

    private static ModelOf Context(string connection, Expression<Func<Lamp, bool>> condition) => Leaving.Context(
        options => options.UseNpgsql(connection, o => o.UseSchemaKit()),
        m =>
        {
            Tables(m);
            m.Entity<Lamp>().DeclarePostgres(pg => [pg.BTree(x => x.Id, where: condition, name: "ix")]);
        });

    [TestMethod]
    public void A_negated_flag_of_a_document_is_stored_as_the_query_negates_it_on_the_model_and_on_its_snapshot()
    {
        foreach (var (condition, stored, _) in Conditions)
        {
            using var context = Context(Contexts.Offline, condition);
            Assert.AreEqual(stored, Leaving.Own(context).Model.FindEntityType(typeof(Lamp))!.FindDeclaration<PgIndex>("ix")!.Where!.Template.ToString(), condition.ToString());

            foreach (var answer in Leaving.Ask(context, Snapshots.Written(context).Model))
                Assert.IsTrue(answer.Refusal is null && answer.Operations.Count == 0, $"{condition}, {answer.Way}: {answer.Refusal?.Message ?? string.Join(" ", answer.Shape)}");
        }

        // The two forms a query has for a negation, where one is a comparison alone.
        foreach (var (condition, written) in new (Expression<Func<Lamp, bool>>, string)[]
                 {
                     (x => !x.Column, "\"Column\" = 0"), (x => !x.Doc.Number, "(CAST(l.\"Doc\" ->> 'Number' AS integer)) <> 1"),
                     (x => !x.Doc.Letter, "(l.\"Doc\" ->> 'Letter') <> 'Y'"), (x => !x.Doc.Part.Number, "(CAST(l.\"Doc\" #>> '{Part,Number}' AS integer)) <> 1"),
                 })
        {
            using var context = Context(Contexts.Offline, condition);
            StringAssert.EndsWith(context.Set<Lamp>().Where(condition).ToQueryString(), written);
        }
    }

    /// <summary>
    /// What the published <c>11.0.0-preview.7</c>, restored from nuget.org, wrote into a snapshot on
    /// 2026-12-23 for the model of <see cref="Previewed" />. No file under test/Fixtures/Previews has
    /// a flag of a document. The declarations are as it wrote them; the names of the context and of
    /// the namespace are this test's.
    /// </summary>
    private const string Preview7 = """"
        using System.Collections.Generic;
        using Microsoft.EntityFrameworkCore;
        using Microsoft.EntityFrameworkCore.Infrastructure;
        using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

        #nullable disable

        namespace Scaffolded;

        [DbContext(typeof(DbContext))]
        partial class Preview7Snapshot : ModelSnapshot
        {
            protected override void BuildModel(ModelBuilder modelBuilder)
            {
                modelBuilder
                    .HasAnnotation("CodoMetis:Pg.RowConstraintFunction:0ae29ffbf967ea4d", "{\"$kind\":\"function\",\"v\":3,\"r\":1,\"name\":\"codometis_row_constraint\",\"signature\":[]}")
                    .HasAnnotation("CodoMetis:SchemaKit", "1")
                    .HasAnnotation("ProductVersion", "11.0.0")
                    .HasAnnotation("Relational:MaxIdentifierLength", 63);

                NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

                modelBuilder.Entity("Lamp", b =>
                    {
                        b.Property<int>("Id")
                            .HasColumnType("integer");

                        b.Property<int>("Column")
                            .HasColumnType("integer");

                        b.ComplexProperty(typeof(Dictionary<string, object>), "Doc", "Lamp.Doc#LampDoc", b1 =>
                            {
                                b1.IsRequired();

                                b1.Property<string>("Letter")
                                    .IsRequired();

                                b1.Property<int>("Number");

                                b1
                                    .ToJson("Doc")
                                    .HasColumnType("jsonb");
                            });

                        b.HasKey("Id");

                        b.ToTable("lamps");

                        b
                            .HasAnnotation("CodoMetis:Pg.Index:16e9ccc43a66e69f", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_number\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Doc.Number\"},\" = 0\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:8b16c6be3e143d38", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Doc.Letter\"},\" = 'N'\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:df633e10fbfabf5a", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_column\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Column\"},\" = 0\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.RowConstraint:ede811c7660672ca", "{\"$kind\":\"delete\",\"v\":3,\"r\":1,\"name\":\"rc_number\",\"when\":[{\"col\":\"Doc.Number\"},\" = 0\"]}");
                    });
            }
        }
        """";

    private static void Previewed(ModelBuilder modelBuilder)
    {
        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        modelBuilder.Entity<Lamp>(lamps =>
        {
            lamps.ToTable("lamps").Property(x => x.Id).ValueGeneratedNever();
            lamps.Property(x => x.Column).HasConversion<int>();
            lamps.Ignore(x => x.Spare);
            lamps.ComplexProperty(x => x.Doc, doc =>
            {
                doc.ToJson();
                doc.Property(x => x.Number).HasConversion<int>();
                doc.Property(x => x.Letter).HasConversion(v => v ? "Y" : "N", v => v == "Y");
                doc.Ignore(x => x.NumberOrNone).Ignore(x => x.Plain).Ignore(x => x.Part);
            });
            lamps.DeclarePostgres(pg =>
            [
                pg.BTree(x => x.Id, where: x => !x.Doc.Number, name: "ix_number"),
                pg.BTree(x => x.Id, where: x => !x.Doc.Letter),
                pg.BTree(x => x.Id, where: x => !x.Column, name: "ix_column"),
                pg.DeleteGuard("rc_number", when: x => !x.Doc.Number),
            ]);
        });
    }

    /// <summary>
    /// A project that scaffolded with a preview: one drop and one create for each object whose
    /// condition negates such a flag, the way back too, and nothing for the one over a column.
    /// The next migration is empty. Both texts are true of the same rows, so nothing was wrong
    /// in the database.
    /// </summary>
    [TestMethod]
    public void The_objects_a_preview_stored_with_the_other_text_are_rebuilt_once()
    {
        using var context = Leaving.Context(options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit()), Previewed);
        var answers = Leaving.Ask(context, Snapshots.Compile(Preview7));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");

        CollectionAssert.AreEquivalent(Rebuilt("<> 1", "<> 'Y'"), answers[0].Shape.ToList(), string.Join("\n", answers[0].Shape));
        CollectionAssert.AreEquivalent(Rebuilt("= 0", "= 'N'"), answers[1].Shape.ToList(), string.Join("\n", answers[1].Shape));

        foreach (var answer in Leaving.Ask(context, Snapshots.Written(context).Model))
            Assert.IsTrue(answer.Refusal is null && answer.Operations.Count == 0, $"{answer.Way}: {string.Join(" ", answer.Shape)}");

        static List<string> Rebuilt(string number, string letter) =>
        [
            "DROP INDEX ix_number;", "DROP INDEX \"IX_lamps_Id\";", "DROP TRIGGER rc_number ON lamps;",
            $"CREATE INDEX ix_number ON lamps (\"Id\") WHERE (CAST(\"Doc\" ->> 'Number' AS integer)) {number};",
            $"CREATE INDEX \"IX_lamps_Id\" ON lamps (\"Id\") WHERE (\"Doc\" ->> 'Letter') {letter};",
            $"CREATE TRIGGER rc_number BEFORE DELETE ON lamps FOR EACH ROW WHEN ((CAST(OLD.\"Doc\" ->> 'Number' AS integer)) {number}) EXECUTE FUNCTION public.codometis_row_constraint();",
        ];
    }

    [TestMethod]
    [TestCategory("Integration")]
    public void The_index_serves_the_query_with_the_same_lambda_and_holds_the_rows_the_lambda_is_true_of()
    {
        using var database = new LiveDatabase();
        using (var tables = Leaving.Context(options => options.UseNpgsql(database.ConnectionString), Tables))
        {
            tables.Database.EnsureCreated();
            foreach (var (id, flag) in new (int, bool?)[] { (1, true), (2, false), (3, null) })
            {
                LampDoc Doc() => new() { Number = flag is true, NumberOrNone = flag, Letter = flag is true, Plain = flag is true, Part = new() { Number = flag is true } };
                tables.Add(new Lamp { Id = id, Column = flag is true, Doc = Doc(), Spare = flag is null ? null : Doc() });
            }

            tables.SaveChanges();
        }

        using var connection = database.Open();
        connection.Execute("SET enable_seqscan = off");
        foreach (var (condition, _, rows) in Conditions)
        {
            using var context = Context(database.ConnectionString, condition);
            var create = context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql().Single();
            connection.Execute(create);

            var query = context.Set<Lamp>().Where(condition);
            var plan = string.Join("\n", connection.Column("EXPLAIN " + query.ToQueryString()));
            StringAssert.Contains(plan, " ix ", $"{condition}: {create}\n{query.ToQueryString()}\n{plan}");

            Assert.AreEqual(rows, string.Join(",", connection.Column($"SELECT \"Id\"::text FROM lamps WHERE {create[(create.IndexOf(" WHERE ", StringComparison.Ordinal) + 7)..^1]} ORDER BY 1")), create);
            var compiled = condition.Compile();
            var inCSharp = string.Join(",", context.Set<Lamp>().AsNoTracking().OrderBy(x => x.Id).AsEnumerable().Where(lamp =>
            {
                try
                {
                    return compiled(lamp);
                }
                catch (Exception e) when (e is InvalidOperationException or NullReferenceException)
                {
                    return true;
                }
            }).Select(lamp => lamp.Id));
            Assert.AreEqual(rows, inCSharp, condition.ToString());

            connection.Execute("DROP INDEX ix");
        }
    }
}
