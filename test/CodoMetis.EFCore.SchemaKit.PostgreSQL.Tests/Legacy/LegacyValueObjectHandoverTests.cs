using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NpgsqlTypes;

// The consumer's own namespace, as in LegacyFixture.cs.
namespace Legacy5x.ValueObjects
{
    public sealed record Email(string Value)
    {
        /// <summary>A second string of the value object, which no converter here stores.</summary>
        public string Domain => Value[(Value.IndexOf('@') + 1)..];
    }

    public sealed class Address
    {
        public string City { get; set; } = "";
    }

    public sealed class Member
    {
        public int Id { get; set; }
        public Email Email { get; set; } = new("");
        public string Kind { get; set; } = "";
        public NpgsqlRange<DateOnly> During { get; set; }
        public Address Address { get; set; } = new();
    }

    /// <summary>What a library generates for its value objects: the conversion is a call, and no member is named in it.</summary>
    public static class GeneratedConverter
    {
        public static string Unwrap(Email email) => email.Value;
    }
}

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy
{
    using Legacy5x.ValueObjects;

    /// <summary>
    /// A project that comes from 5.x with an index, a condition or an exclusion constraint on
    /// <c>x.Email.Value</c>, where <c>Email</c> is a value object behind a converter a library
    /// wrote as a method call (#248). 5.x took the member for the column by its type. Here the
    /// lambda through the member is refused, since such a converter names no member (#222), and
    /// the refusal and the guide say what to write instead: this holds that each of those is the
    /// object 5.x stored, no operations both ways.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The snapshot is written here as 5.x wrote one, a converted property as a property of the
    /// stored type on an entity type without a CLR type: no fixture was scaffolded with a value
    /// object. Both sides go through one resolver, so the statements a database gets are held
    /// beside the empty diff, by <see cref="What_is_declared_instead_creates_what_5x_declared" />.
    /// </para>
    /// <para>
    /// The member in an index's included columns, <c>IncludeProperties("Email.Value")</c>, is
    /// here too (#263): 5.x took an included entry by the walk it had for a key.
    /// </para>
    /// </remarks>
    [TestClass]
    [DoNotParallelize]
    public sealed class LegacyValueObjectHandoverTests
    {
        private const string Refused = "The path 'Email.Value' on Member goes past the property 'Email' to 'Value'.";

        // What 5.6.0 stored for each, as its serializer wrote it.
        private const string Expression = """[{"paths":[],"parts":[{"tmpl":"lower({Email.Value})"}],"unique":true,"name":"ux_member_email"}]""";
        private const string ExpressionWithoutAName = """[{"paths":[],"parts":[{"tmpl":"lower({Email.Value})"}],"unique":false}]""";
        private const string ByItself = """[{"paths":["Email.Value"],"unique":true}]""";
        private const string Condition = """[{"paths":["Kind"],"unique":false,"filter":"{Email.Value} <> 'nobody@example.org'","name":"ix_member_kind"}]""";
        private const string Element = """[{"parts":[{"path":"Email.Value","op":"="},{"path":"During","op":"&&"}],"filter":"{Email.Value} <> 'nobody@example.org'"}]""";
        internal const string Included = """[{"paths":["Kind"],"unique":false,"props":{"Npgsql:IndexInclude":["Email.Value"]}}]""";

        /// <summary>
        /// What 5.6.0 stored for <c>HasComplexIndex(ix => ix.IncludeProperties("Email.Value"))</c> on
        /// a property of a complex type: the marker, and the list under Npgsql's own name.
        /// </summary>
        internal static void IncludedOnTheProperty(ComplexTypePropertyBuilder city)
            => city.HasAnnotation("CustomIndex:IsIndexed", true).HasAnnotation("Npgsql:IndexInclude", new[] { "Email.Value" });

        private static EntityTypeBuilder<Member> Members(ModelBuilder modelBuilder, bool writtenAsTheMember = false)
        {
            var member = modelBuilder.Entity<Member>().ToTable("members");
            member.ComplexProperty(x => x.Address);
            member.Property(x => x.Email).HasConversion(writtenAsTheMember
                ? new ValueConverter<Email, string>(email => email.Value, value => new Email(value))
                : new ValueConverter<Email, string>(email => GeneratedConverter.Unwrap(email), value => new Email(value)));
            return member;
        }

        /// <summary>The table as a snapshot holds it: no CLR type, and the value object as the string its converter stored.</summary>
        private static void Snapshot(ModelBuilder source, string? indexes, string? exclusions, Action<ComplexTypePropertyBuilder>? city)
        {
            source.HasAnnotation("CustomIndex:RenderingVersion", 3);
            source.Entity("Legacy5x.ValueObjects.Member", member =>
            {
                member.Property<int>("Id").ValueGeneratedOnAdd();
                member.Property<string>("Email").IsRequired();
                member.Property<string>("Kind").IsRequired();
                member.Property<NpgsqlRange<DateOnly>>("During");
                member.ComplexProperty(typeof(Dictionary<string, object>), "Address", "Legacy5x.ValueObjects.Member.Address#Address", address =>
                {
                    address.IsRequired();
                    var stored = address.Property<string>("City").IsRequired();
                    city?.Invoke(stored);
                });
                member.HasKey("Id");
                member.ToTable("members");
                if (indexes is not null) member.HasAnnotation("CustomIndex:CompositeIndexes", indexes);
                if (exclusions is not null) member.HasAnnotation("CustomExclusion:Constraints", exclusions);
            });
        }

        /// <summary>The first migration after the move and the way back, as <c>migrations add</c> scaffolds Up and Down.</summary>
        /// <param name="indexes">5.x's annotation of the entity type's indexes, or null for none.</param>
        /// <param name="exclusions">5.x's annotation of its exclusion constraints, or null for none.</param>
        /// <param name="city">What 5.x stored on the property <c>Address.City</c>, or null for nothing.</param>
        internal static (List<string> Up, List<string> Down) Moved<TModel>(
            string? indexes = null, string? exclusions = null, Action<ComplexTypePropertyBuilder>? city = null)
            where TModel : ITestModel
        {
            using var plain = LegacyFixture.Context<TModel>();
            var builder = new ModelBuilder(plain.GetService<IConventionSetBuilder>().CreateConventionSet());
            Snapshot(builder, indexes, exclusions, city);
            var stored = builder.FinalizeModel();
            using var context = LegacyFixture.Confirmed<TModel>(now => LegacyFixture.Prepare(now, stored));
            var differ = context.GetService<IMigrationsModelDiffer>();
            var (snapshot, model) = (LegacyFixture.Prepare(context, stored), context.Relational());

            var moved = (differ.GetDifferences(snapshot, model).Shape(), differ.GetDifferences(model, snapshot).Shape());
            Assert.AreEqual(moved.Item1.Count > 0, differ.HasDifferences(snapshot, model));
            return moved;
        }

        private static void NoOperations<TModel>(string? indexes = null, string? exclusions = null, Action<ComplexTypePropertyBuilder>? city = null)
            where TModel : ITestModel
        {
            var (up, down) = Moved<TModel>(indexes, exclusions, city);

            CollectionAssert.AreEqual(Array.Empty<string>(), up, typeof(TModel).Name);
            CollectionAssert.AreEqual(Array.Empty<string>(), down, typeof(TModel).Name);
        }

        internal sealed class NothingDeclared : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder) => Members(modelBuilder);
        }

        // ── As 5.x had it: the lambda through the member ──

        private sealed class ExpressionThroughTheMember : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => Members(modelBuilder).DeclarePostgres(pg => [pg.Unique(x => x.Email.Value.ToLower(), name: "ux_member_email")]);
        }

        private sealed class TheMemberByItself : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder) => Members(modelBuilder).DeclarePostgres(pg => [pg.Unique(x => x.Email.Value)]);
        }

        private sealed class ConditionThroughTheMember : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => Members(modelBuilder).DeclarePostgres(pg => [pg.BTree(x => x.Kind, where: x => x.Email.Value != "nobody@example.org", name: "ix_member_kind")]);
        }

        private sealed class ElementThroughTheMember : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => Members(modelBuilder).DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.Email.Value).Overlaps(x => x.During))]);
        }

        private sealed class IncludingTheMember : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => Members(modelBuilder).DeclarePostgres(pg => [pg.BTree(x => x.Kind, include: [x => x.Email.Value])]);
        }

        /// <summary>
        /// What a consumer of a generated converter gets, for a key, a condition, an element and
        /// an included column alike: the refusal, and in it what they can write, since the converter is not theirs
        /// to rewrite. A condition and a key that is an expression are refused when the model is
        /// built, where its facts are asked (#549); the member by itself, which is a path, as a
        /// key, an element and an included column at the first diff.
        /// </summary>
        [TestMethod]
        public void The_lambda_through_the_member_is_refused_and_the_refusal_says_what_to_write()
        {
            string[] refusals =
            [
                Assert.ThrowsExactly<InvalidOperationException>(() => Moved<ExpressionThroughTheMember>(Expression)).Message,
                Assert.ThrowsExactly<InvalidOperationException>(() => Moved<TheMemberByItself>(ByItself)).Message,
                Assert.ThrowsExactly<InvalidOperationException>(() => Moved<ConditionThroughTheMember>(Condition)).Message,
                Assert.ThrowsExactly<InvalidOperationException>(() => Moved<ElementThroughTheMember>(exclusions: Element)).Message,
                Assert.ThrowsExactly<InvalidOperationException>(() => Moved<IncludingTheMember>(Included)).Message,
            ];

            foreach (var refusal in refusals)
            {
                StringAssert.StartsWith(refusal, Refused);
                StringAssert.Contains(refusal, "x.Email where the member stands by itself");
                StringAssert.Contains(refusal, "x.Email compared by == or != with a value of the property's own type");
                StringAssert.Contains(refusal, """Sql.Raw<T>("… {Email} …")""");
            }

            using var condition = LegacyFixture.Context<ConditionThroughTheMember>();
            StringAssert.StartsWith(Assert.ThrowsExactly<InvalidOperationException>(() => condition.Model).Message, Refused);

            using var key = LegacyFixture.Context<ExpressionThroughTheMember>();
            using var element = LegacyFixture.Context<ElementThroughTheMember>();
            StringAssert.StartsWith(Assert.ThrowsExactly<InvalidOperationException>(() => key.Model).Message, Refused);
            Assert.IsNotNull(element.Model.FindEntityType(typeof(Member)));
            using var byItself = LegacyFixture.Context<TheMemberByItself>();
            using var included = LegacyFixture.Context<IncludingTheMember>();
            Assert.IsNotNull(byItself.Model.FindEntityType(typeof(Member)));
            Assert.IsNotNull(included.Model.FindEntityType(typeof(Member)));
        }

        // ── What the refusal names ──

        private sealed class ExpressionAsSql : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => Members(modelBuilder).DeclarePostgres(pg => [pg.Unique(x => Sql.Raw<string>("lower({Email})"), name: "ux_member_email")]);
        }

        private sealed class ExpressionAsSqlWithoutAName : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => Members(modelBuilder).DeclarePostgres(pg => [pg.BTree(x => Sql.Raw<string>("lower({Email})"))]);
        }

        private sealed class TheProperty : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder) => Members(modelBuilder).DeclarePostgres(pg => [pg.Unique(x => x.Email)]);
        }

        private sealed class ConditionOnTheProperty : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => Members(modelBuilder).DeclarePostgres(pg => [pg.BTree(x => x.Kind, where: x => x.Email != new Email("nobody@example.org"), name: "ix_member_kind")]);
        }

        private sealed class ConditionAsSql : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => Members(modelBuilder).DeclarePostgres(pg => [pg.BTree(x => x.Kind, where: x => Sql.Raw<bool>("{Email} <> 'nobody@example.org'"), name: "ix_member_kind")]);
        }

        private sealed class ElementOnTheProperty : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => Members(modelBuilder).DeclarePostgres(pg =>
                    [pg.Exclusion(pg.Equal(x => x.Email).Overlaps(x => x.During), where: x => x.Email != new Email("nobody@example.org"))]);
        }

        private sealed class IncludingTheProperty : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder) => Members(modelBuilder).DeclarePostgres(pg => [pg.BTree(x => x.Kind, include: [x => x.Email])]);
        }

        private sealed class IncludingThePropertyBesideTheCity : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => Members(modelBuilder).DeclarePostgres(pg => [pg.BTree(x => x.Address.City, include: [x => x.Email])]);
        }

        /// <summary>
        /// An expression over the member, <c>x.Email.Value.ToLower()</c> in 5.x, kept as SQL that
        /// names the property by its own path: the index 5.x stored, under a name of its own and
        /// under the default name, which is built from the column and so stays what it was.
        /// </summary>
        [TestMethod]
        public void An_expression_over_the_member_as_SQL_with_the_propertys_path_is_no_operations()
        {
            NoOperations<ExpressionAsSql>(Expression);
            NoOperations<ExpressionAsSqlWithoutAName>(ExpressionWithoutAName);
        }

        /// <summary>The member by itself is the property: a key of an index and an element of an exclusion constraint.</summary>
        [TestMethod]
        public void The_member_by_itself_declared_as_the_property_is_no_operations()
        {
            NoOperations<TheProperty>(ByItself);
            NoOperations<ElementOnTheProperty>(exclusions: Element);
        }

        /// <summary>
        /// A condition that compared the member with a text compares the property with a value of
        /// its own type, which the converter writes as that text: still a lambda, and the
        /// condition 5.x stored. As SQL with the property's path it is the same condition.
        /// </summary>
        [TestMethod]
        public void A_condition_on_the_member_declared_on_the_property_is_no_operations()
        {
            NoOperations<ConditionOnTheProperty>(Condition);
            NoOperations<ConditionAsSql>(Condition);
        }

        /// <summary>
        /// The member among an index's included columns, <c>IncludeProperties("Email.Value")</c> in
        /// 5.x, is the property (#263): 5.x resolved an included entry by the walk it had for a
        /// key, one step past the converted property, so the index carries the column of
        /// <c>Email</c>.
        /// </summary>
        [TestMethod]
        public void An_included_member_declared_as_the_property_is_no_operations()
            => NoOperations<IncludingTheProperty>(Included);

        /// <summary>
        /// The same on an index of a property, which 5.x stored as a marker on the property with
        /// the list beside it and another reader reads. With its control, as below: the index is
        /// read and dropped by its name, and what is declared creates the statement that creates
        /// 5.x's.
        /// </summary>
        [TestMethod]
        public void An_included_member_on_an_index_of_a_property_is_the_property_too()
        {
            NoOperations<IncludingThePropertyBesideTheCity>(city: IncludedOnTheProperty);

            var (up, down) = Moved<NothingDeclared>(city: IncludedOnTheProperty);
            CollectionAssert.AreEqual(new[] { """DROP INDEX "IX_members_Address_City";""" }, up);
            CollectionAssert.AreEqual(new[] { """CREATE INDEX "IX_members_Address_City" ON members ("Address_City") INCLUDE ("Email");""" }, down);
            CollectionAssert.AreEqual(down, Contexts.Diff<NothingDeclared, IncludingThePropertyBesideTheCity>().Shape());
        }

        /// <summary>
        /// The control for the tests above, and what "no operations" is worth: each object
        /// of the snapshot is read, and a model that declares nothing drops it by its name. And
        /// the statement each declaration creates is the one that creates 5.x's, from a model with
        /// nothing: an empty diff alone would also hold for two sides that are wrong alike.
        /// </summary>
        [TestMethod]
        public void What_is_declared_instead_creates_what_5x_declared()
        {
            (string Indexes, string Drop, string Create)[] indexes =
            [
                (Expression, "DROP INDEX ux_member_email;", """CREATE UNIQUE INDEX ux_member_email ON members ((lower("Email")));"""),
                (ExpressionWithoutAName, """DROP INDEX "IX_members_lowerEmail";""", """CREATE INDEX "IX_members_lowerEmail" ON members ((lower("Email")));"""),
                (ByItself, """DROP INDEX "IX_members_Email";""", """CREATE UNIQUE INDEX "IX_members_Email" ON members ("Email");"""),
                (Condition, "DROP INDEX ix_member_kind;", """CREATE INDEX ix_member_kind ON members ("Kind") WHERE "Email" <> 'nobody@example.org';"""),
                (Included, """DROP INDEX "IX_members_Kind";""", """CREATE INDEX "IX_members_Kind" ON members ("Kind") INCLUDE ("Email");"""),
            ];

            foreach (var (stored, drop, create) in indexes)
            {
                var (up, down) = Moved<NothingDeclared>(stored);

                CollectionAssert.AreEqual(new[] { drop }, up);
                CollectionAssert.AreEqual(new[] { create }, down);
            }

            var constraint = Moved<NothingDeclared>(exclusions: Element);
            CollectionAssert.AreEqual(new[] { """ALTER TABLE members DROP CONSTRAINT "EX_members_Email_During";""" }, constraint.Up);
            CollectionAssert.AreEqual(
                new[]
                {
                    "CREATE EXTENSION IF NOT EXISTS btree_gist;",
                    """ALTER TABLE members ADD CONSTRAINT "EX_members_Email_During" EXCLUDE USING gist ("Email" WITH =, "During" WITH &&) WHERE ("Email" <> 'nobody@example.org');""",
                },
                constraint.Down);

            CollectionAssert.AreEqual(new[] { indexes[0].Create }, Contexts.Diff<NothingDeclared, ExpressionAsSql>().Shape());
            CollectionAssert.AreEqual(new[] { indexes[1].Create }, Contexts.Diff<NothingDeclared, ExpressionAsSqlWithoutAName>().Shape());
            CollectionAssert.AreEqual(new[] { indexes[2].Create }, Contexts.Diff<NothingDeclared, TheProperty>().Shape());
            CollectionAssert.AreEqual(new[] { indexes[3].Create }, Contexts.Diff<NothingDeclared, ConditionOnTheProperty>().Shape());
            CollectionAssert.AreEqual(new[] { indexes[3].Create }, Contexts.Diff<NothingDeclared, ConditionAsSql>().Shape());
            CollectionAssert.AreEqual(new[] { indexes[4].Create }, Contexts.Diff<NothingDeclared, IncludingTheProperty>().Shape());
            CollectionAssert.AreEqual(constraint.Down, Contexts.Diff<NothingDeclared, ElementOnTheProperty>().Shape());
        }

        private sealed class ExpressionThroughTheMemberOfAConverterWrittenAsIt : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => Members(modelBuilder, writtenAsTheMember: true).DeclarePostgres(pg => [pg.Unique(x => x.Email.Value.ToLower(), name: "ux_member_email")]);
        }

        private sealed class AnotherMemberOfAConverterWrittenAsTheMember : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => Members(modelBuilder, writtenAsTheMember: true).DeclarePostgres(pg => [pg.Unique(x => x.Email.Domain.ToLower(), name: "ux_member_email")]);
        }

        /// <summary>
        /// The premise of the refusal: it is how the converter is written that decides, and
        /// nothing else in these models. Written as the member, the same lambda is the index 5.x
        /// stored; and there another member is refused without a word about naming the property,
        /// which would be the whole address for a declaration that names the domain (#222).
        /// </summary>
        [TestMethod]
        public void A_converter_written_as_the_member_takes_the_lambda_and_no_other_member()
        {
            NoOperations<ExpressionThroughTheMemberOfAConverterWrittenAsIt>(Expression);

            var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => Moved<AnotherMemberOfAConverterWrittenAsTheMember>(Expression)).Message;
            StringAssert.StartsWith(refusal, "The path 'Email.Domain' on Member goes past the property 'Email' to 'Domain'.");
            Assert.IsFalse(refusal.Contains("Sql.Raw", StringComparison.Ordinal), refusal);
        }
    }
}
