using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CodoMetis.EFCore.SchemaKit.Tests.Resolution;

public sealed record EmailAddress(string Value)
{
    /// <summary>A second member of the stored type, which the converter does not store.</summary>
    public string Domain => Value[(Value.IndexOf('@') + 1)..];

    /// <summary>A member the converter does not store: it has another type than the column.</summary>
    public int Length => Value.Length;
}

public sealed class Geo
{
    public double Lat { get; set; }
}

public sealed class Address
{
    public string City { get; set; } = "";
    public string Zip { get; set; } = "";
    public Geo Geo { get; set; } = new();
}

public sealed class Prefs
{
    public string Theme { get; set; } = "";
}

public sealed class Team
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
}

public sealed class Person
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public EmailAddress Email { get; set; } = new("");
    public DateTime CreatedAt { get; set; }
    public Address Address { get; set; } = new();
    public Prefs Prefs { get; set; } = new();
    public Team? Team { get; set; }
}

/// <summary>A value object behind a converter its owner did not write: a library's, which calls a method.</summary>
public sealed class Subscriber
{
    public int Id { get; set; }
    public EmailAddress Email { get; set; } = new("");
    public Channel Backup { get; set; } = new();
}

public sealed class Channel
{
    public EmailAddress Email { get; set; } = new("");
}

/// <summary>What a library generates for a value object: the conversion is a call, and no member is named in it.</summary>
public static class GeneratedConverter
{
    public static string Unwrap(EmailAddress email) => email.Value;

    public static readonly Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<EmailAddress, string> Instance
        = new(email => Unwrap(email), value => new EmailAddress(value));
}

public sealed class Report
{
    public string Title { get; set; } = "";
}

/// <summary>A value object that is a struct, so that a property of it can be a <c>Nullable&lt;T&gt;</c>.</summary>
public readonly record struct Handle(string Value)
{
    /// <summary>A second string of the value object, which no converter here stores.</summary>
    public string Initial => Value[..1];
}

public struct Depot
{
    public string City { get; set; }
}

public struct Slot
{
    public string Code { get; set; }
}

/// <summary>A struct with a member of its own that is named as <c>Nullable&lt;T&gt;</c> names its value.</summary>
public struct Crate
{
    public Slot Value { get; set; }
    public string Code { get; set; }
}

public readonly record struct Stamp(string Text);

/// <summary>
/// A value object with a member of its own that is named <c>Value</c>, and beside it a second
/// member of the name the first one has inside: <c>d.Value.Text</c> and <c>d.Text</c> are two strings.
/// </summary>
public readonly record struct Dial(Stamp Value, string Text);

/// <summary>Structs that can be null: a lambda reads each through <c>Nullable&lt;T&gt;.Value</c>, which no model has.</summary>
public sealed class Parcel
{
    public int Id { get; set; }

    /// <summary>Behind a converter over the struct, <c>h => h.Value</c>.</summary>
    public Handle? Nick { get; set; }

    /// <summary>Behind a converter written on the property, which takes the <c>Handle?</c>: <c>h => h.Value.Value</c>.</summary>
    public Handle? Alias { get; set; }

    public Depot? Depot { get; set; }
    public Crate? Crate { get; set; }

    /// <summary>Behind a converter that stores a member of its member <c>Value</c>, which is no <c>Nullable&lt;T&gt;</c>'s.</summary>
    public Dial Dial { get; set; }
}

public enum GaugeState { Off, On }

/// <summary>A value object over any member, so that one converter can be written for each conversion around it.</summary>
public readonly record struct Reading<T>(T Value);

/// <summary>A type of the consumer's own with a conversion operator.</summary>
public readonly record struct Marks(int Number)
{
    public static explicit operator int(Marks marks) => marks.Number;
}

/// <summary>Value objects whose converter converts the member it stores (issue 272).</summary>
public sealed class Gauge
{
    public int Id { get; set; }

    // The column holds another value than the member.
    public Reading<decimal> Cut { get; set; }
    public Reading<uint> Signed { get; set; }
    public Reading<float> Doubled { get; set; }
    public Reading<char> Coded { get; set; }
    public Reading<Marks> Marked { get; set; }
    public Reading<decimal>? Maybe { get; set; }

    // The column holds the member's value.
    public Reading<int> Wide { get; set; }
    public Reading<int> Exact { get; set; }
    public Reading<int>? Far { get; set; }
    public Reading<ulong> Big { get; set; }
    public Reading<sbyte> Small { get; set; }

    // An enum, narrowed by hand as EF Core narrows it for a column of a narrower number.
    public Reading<GaugeState> Tier { get; set; }
}

/// <summary>Strings with and without a collation of their own, in a column, a complex property and a JSON document.</summary>
public sealed class Memo
{
    public int Id { get; set; }
    public string Plain { get; set; } = "";
    public string Stated { get; set; } = "";
    public Label Label { get; set; } = new();
    public Label Doc { get; set; } = new();
}

public sealed class Label
{
    public string Text { get; set; } = "";
}

/// <summary>
/// The model of <see cref="ResolverContext" /> for <see cref="Memo" />, and a collation stated for
/// the whole database: a column that states none of its own does not take it.
/// </summary>
public sealed class CollatedResolverContext(DbContextOptions<CollatedResolverContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.UseCollation("the_databases");
        ResolverContext.Memos(modelBuilder);
    }
}

public sealed class ResolverContext(DbContextOptions<ResolverContext> options) : DbContext(options)
{
    public static void Memos(ModelBuilder modelBuilder) => modelBuilder.Entity<Memo>(memo =>
    {
        memo.Property(x => x.Stated).UseCollation("the_columns");
        memo.ComplexProperty(x => x.Label, label => label.Property(x => x.Text).UseCollation("the_labels"));
        memo.ComplexProperty(x => x.Doc, doc => doc.ToJson());
    });

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Person>(person =>
        {
            person.ToTable("people", "app");
            person.Property(p => p.Name).HasColumnName("full_name");
            person.Property(p => p.Email).HasConversion(e => e.Value, v => new EmailAddress(v));
            person.ComplexProperty(p => p.Address, address =>
            {
                address.Property(a => a.City).HasColumnName("town");
                address.ComplexProperty(a => a.Geo);
            });
            person.ComplexProperty(p => p.Prefs, prefs => prefs.ToJson());
        });
        modelBuilder.Entity<Subscriber>(subscriber =>
        {
            subscriber.Property(x => x.Email).HasConversion(GeneratedConverter.Instance);
            subscriber.ComplexProperty(x => x.Backup, backup => backup.Property(x => x.Email).HasConversion(GeneratedConverter.Instance));
        });
        modelBuilder.Entity<Report>().HasNoKey().ToView("reports");
        modelBuilder.Entity<Parcel>(parcel =>
        {
            parcel.Property(x => x.Nick).HasConversion(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<Handle, string>(h => h.Value, v => new Handle(v)));
            parcel.Property(x => x.Alias).HasConversion(h => h!.Value.Value, v => new Handle(v));
            parcel.ComplexProperty(x => x.Depot);
            parcel.ComplexProperty(x => x.Crate).ComplexProperty<Slot>(nameof(Crate.Value));
            parcel.Property(x => x.Dial).HasConversion(d => d.Value.Text, v => new Dial(new Stamp(v), ""));
        });
        Memos(modelBuilder);
        modelBuilder.Entity<Gauge>(gauge =>
        {
            gauge.Property(x => x.Cut).HasConversion(new ValueConverter<Reading<decimal>, int>(r => (int)r.Value, v => new Reading<decimal>(v)));
            gauge.Property(x => x.Signed).HasConversion(new ValueConverter<Reading<uint>, int>(r => (int)r.Value, v => new Reading<uint>((uint)v)));
            gauge.Property(x => x.Doubled).HasConversion(new ValueConverter<Reading<float>, double>(r => (double)r.Value, v => new Reading<float>((float)v)));
            gauge.Property(x => x.Coded).HasConversion(new ValueConverter<Reading<char>, int>(r => (int)r.Value, v => new Reading<char>((char)v)));
            gauge.Property(x => x.Marked).HasConversion(new ValueConverter<Reading<Marks>, int>(r => (int)r.Value, v => new Reading<Marks>(new Marks(v))));
            gauge.Property(x => x.Maybe).HasConversion(r => (int)r!.Value.Value, v => new Reading<decimal>(v));

            gauge.Property(x => x.Wide).HasConversion(new ValueConverter<Reading<int>, long>(r => (long)r.Value, v => new Reading<int>((int)v)));
            gauge.Property(x => x.Exact).HasConversion(new ValueConverter<Reading<int>, decimal>(r => (decimal)r.Value, v => new Reading<int>((int)v)));
            gauge.Property(x => x.Far).HasConversion(r => (long)r!.Value.Value, v => new Reading<int>((int)v));
            gauge.Property(x => x.Big).HasConversion(new ValueConverter<Reading<ulong>, ulong>(r => r.Value, v => new Reading<ulong>(v)));
            gauge.Property(x => x.Small).HasConversion(new ValueConverter<Reading<sbyte>, sbyte>(r => r.Value, v => new Reading<sbyte>(v)));

            gauge.Property(x => x.Tier).HasConversion(new ValueConverter<Reading<GaugeState>, short>(r => (short)r.Value, v => new Reading<GaugeState>((GaugeState)v)));
        });
    }
}

/// <summary>
/// The resolver: a declaration's paths and templates as the SQL of one table. Every rule is asked
/// of the configured model and of its compiled snapshot, because a diff resolves both and an answer
/// that differs between them is a migration nobody asked for, or one that is missing.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SchemaResolverTests
{
    private static readonly TestGuard Declaration = new TestGuard.Trigger("Name");

    private sealed record Sides(DbContext Context, TableResolver Model, TableResolver Snapshot, IReadOnlyEntityType SnapshotEntity) : IDisposable
    {
        public IEnumerable<(string Side, TableResolver Resolver)> Both => [("model", Model), ("snapshot", Snapshot)];

        public ISchemaDialect Dialect => Model.Dialect;

        /// <summary>The name as the provider writes it, asked of the provider and not of SchemaKit.</summary>
        public string D(string name) => Context.GetService<ISqlGenerationHelper>().DelimitIdentifier(name);

        /// <summary>A column read by itself, which is what <c>Column(path)</c> says.</summary>
        public Dependency Column(string name) => new Dependency.Column(Model.Table, Dialect.Identifier(name), ColumnRole.Key);

        /// <summary>A column read in a template.</summary>
        public Dependency InExpression(string name) => new Dependency.Column(Model.Table, Dialect.Identifier(name), ColumnRole.Expression);

        public void Dispose() => Context.Dispose();
    }

    private static Sides Resolve(Provider provider, Type? type = null)
        => Resolve(new ResolverContext(new DbContextOptionsBuilder<ResolverContext>().UseProvider(provider).UseSchemaKit().Options), type);

    private static Sides Resolve(DbContext context, Type? type = null)
    {
        type ??= typeof(Person);
        var factory = context.GetService<SchemaResolverFactory>();
        var model = context.GetService<IDesignTimeModel>().Model.FindEntityType(type)!;
        var snapshot = Snapshots.Of(context).Model.FindEntityType(type.FullName!)!;
        return new Sides(context, factory.Create(model, Declaration), factory.Create(snapshot, Declaration), snapshot);
    }

    private static string Refused(Action action) => Assert.ThrowsExactly<InvalidOperationException>(action).Message;

    // ---- paths -------------------------------------------------------------------------------------------

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_path_resolves_to_the_declared_propertys_column_on_the_model_and_on_its_snapshot(Provider provider)
    {
        using var sides = Resolve(provider);
        (string Path, string Column)[] paths =
        [
            ("Id", "Id"),
            ("Name", "full_name"),
            ("CreatedAt", "CreatedAt"),
            ("Email", "Email"),
            ("Email.Value", "Email"),
            ("Address.City", "town"),
            ("Address.Zip", "Address_Zip"),
            ("Address.Geo.Lat", "Address_Geo_Lat"),
        ];

        Assert.AreEqual("app.people", sides.Model.Table.ToString());
        Assert.AreEqual(sides.Model.Table, sides.Snapshot.Table);

        foreach (var (path, column) in paths)
        {
            foreach (var (side, resolver) in sides.Both)
            {
                var fragment = resolver.Column(path);

                Assert.AreEqual(sides.D(column), fragment.ToString(), $"{path} on the {side}");
                CollectionAssert.AreEqual(new[] { sides.Column(column) }, fragment.Dependencies.ToList(), $"{path} on the {side}");
            }
        }
    }

    /// <summary>
    /// A column's collation is what the property states, on the model and on its snapshot alike,
    /// and nothing where it states none (#285). Not the database's: a collation the model states
    /// for the database is not one a column without its own names. A member of a JSON document
    /// has no column to state one, and a path that names nothing is refused as for its type.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_paths_collation_is_the_one_its_column_states_on_the_model_and_on_its_snapshot(Provider provider)
    {
        using var plain = Resolve(provider, typeof(Memo));
        using var collated = Resolve(new CollatedResolverContext(new DbContextOptionsBuilder<CollatedResolverContext>().UseProvider(provider).UseSchemaKit().Options), typeof(Memo));
        Assert.AreEqual("the_databases", collated.Context.GetService<IDesignTimeModel>().Model.GetCollation());

        foreach (var sides in new[] { plain, collated })
        {
            foreach (var (side, resolver) in sides.Both)
            {
                Assert.IsNull(resolver.Collation("Plain"), side);
                Assert.AreEqual("the_columns", resolver.Collation("Stated"), side);
                Assert.AreEqual("the_labels", resolver.Collation("Label.Text"), side);
                Assert.IsNull(resolver.Collation("Doc"), side);
                Assert.IsNull(resolver.Collation("Doc.Text"), side);

                StringAssert.Contains(Refused(() => resolver.Collation("Nope")), "Nope", side);
                StringAssert.Contains(Refused(() => resolver.Collation("lower(Plain)")), "lower(Plain)", side);
            }
        }
    }

    /// <summary>A member of a JSON document that states a collation, which no column holds.</summary>
    public sealed class CollatedMemberContext(DbContextOptions<CollatedMemberContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Memo>(memo =>
        {
            memo.ComplexProperty(x => x.Label);
            memo.ComplexProperty(x => x.Doc, doc =>
            {
                doc.ToJson();
                doc.Property(x => x.Text).UseCollation("the_members");
            });
        });
    }

    /// <summary>
    /// A member of a JSON document has no column, so the database holds no collation for it.
    /// One the model states anyway is refused, on the model and on its snapshot, which both keep
    /// it: answered null, the model would say one collation and the answer none.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_member_of_a_document_that_states_a_collation_is_refused_on_the_model_and_on_its_snapshot(Provider provider)
    {
        using var sides = Resolve(new CollatedMemberContext(new DbContextOptionsBuilder<CollatedMemberContext>().UseProvider(provider).UseSchemaKit().Options), typeof(Memo));

        foreach (var (side, resolver) in sides.Both)
        {
            var refusal = Refused(() => resolver.Collation("Doc.Text"));
            StringAssert.Contains(refusal, "The path 'Doc.Text' on Memo names a member of a JSON document", side);
            StringAssert.Contains(refusal, "UseCollation('the_members')", side);
            Assert.IsNull(resolver.Collation("Doc"), side);
        }
    }

    /// <summary>
    /// Asked in a table the property has no column in, the path is refused as for its column and
    /// its type, with the refusal the planner tells apart on a split entity.
    /// </summary>
    [TestMethod]
    public void A_collation_of_a_property_with_no_column_in_the_table_is_refused_as_its_column_is()
    {
        using var sides = Resolve(Provider.Npgsql, typeof(Memo));
        var entity = sides.Context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Memo))!;
        var elsewhere = sides.Context.GetService<SchemaResolverFactory>().Create(entity, StoreObjectIdentifier.Table("archive", null), Declaration);

        foreach (var path in new[] { "Stated", "Plain", "Label.Text" })
        {
            var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => elsewhere.Collation(path));
            StringAssert.Contains(refusal.Message, $"'{path}' on Memo has no column in the table 'archive'");
            Assert.AreEqual(path, MissingColumn.PathOf(refusal));
        }
    }

    private sealed class MemoRenames(ISchemaDialect dialect) : ISchemaRenames
    {
        public TableRef Forward(TableRef table) => table.Name.Name == "Memo" ? new TableRef(null, dialect.Identifier("notes")) : table;

        public Identifier Forward(TableRef table, Identifier column)
            => table.Name.Name == "Memo" && column.Name == "Stated" ? dialect.Identifier("said") : column;
    }

    /// <summary>
    /// Under EF Core's renames the column takes its new name and keeps what the source states of
    /// it: the collation is the declared property's, which a rename does not change.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Under_renames_a_columns_collation_is_the_one_the_source_states(Provider provider)
    {
        using var sides = Resolve(provider, typeof(Memo));
        var renamed = sides.Context.GetService<SchemaResolverFactory>().Create(sides.SnapshotEntity, Declaration, new MemoRenames(sides.Dialect));

        Assert.AreEqual(sides.D("said"), renamed.Column("Stated").ToString(), "The premise: the rename is answered.");
        Assert.AreEqual("the_columns", renamed.Collation("Stated"));
        Assert.AreEqual("the_labels", renamed.Collation("Label.Text"));
        Assert.IsNull(renamed.Collation("Plain"));
    }

    /// <summary>
    /// The premise of the property-bag rule, so that the test above cannot pass for another reason:
    /// the snapshot has no CLR type and no converter to ask.
    /// </summary>
    /// <summary>
    /// What the database decides by a column's type is asked of the model, not of the CLR type: a
    /// converter and an explicit column type both change it, and the snapshot holds what they made.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_paths_store_type_is_the_columns_on_the_model_and_on_its_snapshot(Provider provider)
    {
        using var sides = Resolve(provider);
        var entity = sides.Context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Person))!;
        var text = entity.FindProperty(nameof(Person.Name))!.GetColumnType();
        var number = entity.FindProperty(nameof(Person.Id))!.GetColumnType();
        Assert.AreNotEqual(text, number);

        foreach (var (side, resolver) in sides.Both)
        {
            Assert.AreEqual(number, resolver.StoreType("Id"), side);
            Assert.AreEqual(text, resolver.StoreType("Name"), side);
            // The converter stores a string, so the column is one, whatever the property's type is.
            Assert.AreEqual(text, resolver.StoreType("Email"), side);
            Assert.AreEqual(text, resolver.StoreType("Email.Value"), side);
            Assert.AreEqual(text, resolver.StoreType("Address.City"), side);

            StringAssert.Contains(Refused(() => resolver.StoreType("Nope")), "Nope", side);
            StringAssert.Contains(Refused(() => resolver.StoreType("lower(Name)")), "lower(Name)", side);
        }

        if (provider == Provider.Npgsql) Assert.AreEqual("integer", sides.Snapshot.StoreType("Id"));
    }

    [TestMethod]
    public void A_snapshot_keeps_a_converted_property_as_an_indexer_property_of_the_stored_type()
    {
        using var sides = Resolve(Provider.Npgsql);
        var email = sides.SnapshotEntity.FindProperty("Email")!;

        Assert.IsTrue(sides.SnapshotEntity.IsPropertyBag);
        Assert.IsTrue(email.IsIndexerProperty());
        Assert.AreEqual(typeof(string), email.ClrType);
        Assert.IsNull(email.GetValueConverter());
    }

    /// <summary>
    /// One segment past a scalar property is the property's column only when a converter stores the
    /// member's type. <c>CreatedAt.Year</c> and <c>Name.Length</c> name a part of a column, and an
    /// object built on the whole column would not be what was declared.
    /// </summary>
    [TestMethod]
    [DataRow("CreatedAt.Year", "goes past the property 'CreatedAt' to 'Year'")]
    [DataRow("Name.Length", "goes past the property 'Name' to 'Length'")]
    [DataRow("Email.Missing", "goes past the property 'Email' to 'Missing'")]
    [DataRow("Email.Length", "goes past the property 'Email' to 'Length'")]
    // A string like Email.Value, and not what the converter stores: taken by its type alone it was the whole address (#222).
    [DataRow("Email.Domain", "goes past the property 'Email' to 'Domain'")]
    [DataRow("Email.Value.Length", "goes past the property 'Email' to 'Value'")]
    public void A_member_of_a_scalar_property_is_refused_unless_a_converter_stores_it(string path, string message)
    {
        using var sides = Resolve(Provider.Npgsql);

        StringAssert.Contains(Refused(() => sides.Model.Column(path)), message);
        StringAssert.Contains(Refused(() => sides.Model.Template($"{{{path}}} > 0")), message);

        // No converter, or one that names another member: the property's column is not what was
        // meant, and the refusal must not say to name it.
        Assert.IsFalse(Refused(() => sides.Model.Column(path)).Contains("Sql.Raw", StringComparison.Ordinal));
    }

    /// <summary>
    /// A converter that calls a method for what it stores names no member, so a path through it
    /// is refused like any other (issue 222). But that is how a library writes a converter it
    /// generates, and its consumer cannot write <c>HasConversion(x => x.Value, …)</c> instead:
    /// the refusal says what they can write, with the property's own path (issue 248), and what
    /// it names resolves. A snapshot has no converter to ask and takes the member, to the column
    /// the model has for the property.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, "Email.Value", "Email", "Email")]
    [DataRow(Provider.SqlServer, "Email.Value", "Email", "Email")]
    [DataRow(Provider.Sqlite, "Email.Value", "Email", "Email")]
    [DataRow(Provider.Npgsql, "Backup.Email.Value", "Backup.Email", "Backup_Email")]
    [DataRow(Provider.SqlServer, "Backup.Email.Value", "Backup.Email", "Backup_Email")]
    [DataRow(Provider.Sqlite, "Backup.Email.Value", "Backup.Email", "Backup_Email")]
    public void A_member_behind_a_converter_that_names_none_is_refused_with_what_to_write_instead(Provider provider, string path, string property, string column)
    {
        using var sides = Resolve(provider, typeof(Subscriber));

        foreach (var refusal in new[] { Refused(() => sides.Model.Column(path)), Refused(() => sides.Model.Template($"lower({{{path}}})")), Refused(() => sides.Model.StoreType(path)) })
        {
            StringAssert.Contains(refusal, $"The path '{path}' on Subscriber goes past the property 'Email' to 'Value'");
            StringAssert.Contains(refusal, "HasConversion(x => x.Value, …)");
            StringAssert.Contains(refusal, $"x.{property} where the member stands by itself");
            StringAssert.Contains(refusal, $"Sql.Raw<T>(\"… {{{property}}} …\")");
        }

        Assert.AreEqual(sides.D(column), sides.Model.Column(property).ToString());
        Assert.AreEqual($"lower({sides.D(column)})", sides.Model.Template($"lower({{{property}}})").ToString());

        Assert.AreEqual(sides.D(column), sides.Snapshot.Column(path).ToString());
        Assert.AreEqual(sides.Model.Column(property), sides.Snapshot.Column(path));
    }

    /// <summary>
    /// The refusal does not vouch for the member: behind a converter that names none, another
    /// member of the value object is refused in the same words, which say when the property's
    /// column is the member and leave that to the reader.
    /// </summary>
    [TestMethod]
    public void Behind_a_converter_that_names_no_member_every_member_is_refused()
    {
        using var sides = Resolve(Provider.Npgsql, typeof(Subscriber));

        foreach (var member in new[] { "Domain", "Length", "Missing" })
        {
            var refusal = Refused(() => sides.Model.Column($"Email.{member}"));
            StringAssert.Contains(refusal, $"goes past the property 'Email' to '{member}'");
            StringAssert.Contains(refusal, $"Where the column holds exactly '{member}'");
        }

        StringAssert.Contains(Refused(() => sides.Model.Column("Email.Value.Length")), "goes past the property 'Email' to 'Value'");
    }

    /// <summary>
    /// A struct that can be null. Its converter stores a member whether it is written over the
    /// struct, <c>h => h.Value</c>, or on the property, where it takes the <c>Nullable&lt;T&gt;</c>
    /// and reads the member through that: <c>h => h.Value.Value</c>. The second was refused as a
    /// converter that names no member, with the advice to write the first form, which a property
    /// that can be null has no lambda for (issue 261). A complex property that can be null is
    /// walked like any other. The snapshot has neither the struct nor the converter, and answers
    /// alike.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_path_below_a_struct_that_can_be_null_resolves_on_the_model_and_on_its_snapshot(Provider provider)
    {
        using var sides = Resolve(provider, typeof(Parcel));
        (string Path, string Column)[] paths =
        [
            ("Nick", "Nick"),
            ("Nick.Value", "Nick"),
            ("Alias", "Alias"),
            ("Alias.Value", "Alias"),
            ("Depot.City", "Depot_City"),
            ("Crate.Code", "Crate_Code"),
            ("Crate.Value.Code", "Crate_Value_Code"),
        ];

        foreach (var (path, column) in paths)
        {
            foreach (var (side, resolver) in sides.Both)
            {
                var fragment = resolver.Column(path);

                Assert.AreEqual(sides.D(column), fragment.ToString(), $"{path} on the {side}");
                CollectionAssert.AreEqual(new[] { sides.Column(column) }, fragment.Dependencies.ToList(), $"{path} on the {side}");
            }
        }

        // The rule of the member is the same for both converters: no other member is the column,
        // and nothing says to name the property for one (#222).
        foreach (var property in new[] { "Nick", "Alias" })
        {
            var refusal = Refused(() => sides.Model.Column($"{property}.Initial"));
            StringAssert.Contains(refusal, $"goes past the property '{property}' to 'Initial'");
            Assert.IsFalse(refusal.Contains("Sql.Raw", StringComparison.Ordinal), refusal);
        }

        // The value of a Nullable<T> is not a segment the resolver takes: a path holds none.
        StringAssert.Contains(Refused(() => sides.Model.Column("Nick.Value.Value")), "goes past the property 'Nick' to 'Value'");
        StringAssert.Contains(Refused(() => sides.Model.Column("Depot.Value.City")), "has no property 'Value'");
    }

    /// <summary>
    /// Only the value of a <c>Nullable&lt;T&gt;</c> is looked through in a converter. A struct's
    /// own member that is named <c>Value</c> is a member like any other: a converter
    /// <c>d => d.Value.Text</c> over it stores a member of a member, and names none of the
    /// value object's own. Looked through by its name alone, it is a converter that stores
    /// <c>Dial.Text</c>, which is another string, and a unique index declared on that one is
    /// built on the column that holds the first. A snapshot has no converter and takes the
    /// member, as it does behind any converter.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_structs_own_member_named_Value_is_not_looked_through_in_a_converter(Provider provider)
    {
        using var sides = Resolve(provider, typeof(Parcel));

        foreach (var member in new[] { "Value", "Text" })
        {
            foreach (var refusal in new[] { Refused(() => sides.Model.Column($"Dial.{member}")), Refused(() => sides.Model.Template($"lower({{Dial.{member}}})")) })
            {
                StringAssert.Contains(refusal, $"The path 'Dial.{member}' on Parcel goes past the property 'Dial' to '{member}'");
                StringAssert.Contains(refusal, "This converter is written otherwise");
            }

            Assert.AreEqual(sides.D("Dial"), sides.Snapshot.Column($"Dial.{member}").ToString());
        }

        Assert.AreEqual(sides.D("Dial"), sides.Model.Column("Dial").ToString());
        Assert.AreEqual(sides.Model.Column("Dial"), sides.Snapshot.Column("Dial"));
    }

    /// <summary>
    /// A converter that stores the member under a conversion which changes its value is no
    /// converter written as the member: the column holds another value. It counted as one,
    /// whatever the conversion, and a value compared with the member was written as it is:
    /// <c>x.Cut.Value == 2.5m</c> was <c>{Cut.Value} = 2.5</c> against a column that holds 2
    /// (issue 272). The refusal names the conversion and the comparison on the property, which
    /// the mapping writes as the column stores it, and what it names resolves. A snapshot has no
    /// converter to ask and takes the member: one written by a version that took it is read.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, "Cut", "Decimal to Int32")]
    [DataRow(Provider.SqlServer, "Cut", "Decimal to Int32")]
    [DataRow(Provider.Sqlite, "Cut", "Decimal to Int32")]
    [DataRow(Provider.Npgsql, "Signed", "UInt32 to Int32")]
    [DataRow(Provider.SqlServer, "Signed", "UInt32 to Int32")]
    [DataRow(Provider.Sqlite, "Signed", "UInt32 to Int32")]
    // A float is another number as a double: 0.1f is 0.10000000149011612.
    [DataRow(Provider.Npgsql, "Doubled", "Single to Double")]
    [DataRow(Provider.SqlServer, "Doubled", "Single to Double")]
    [DataRow(Provider.Sqlite, "Doubled", "Single to Double")]
    // A char is a number to a comparison alone: the value would be written as the character.
    [DataRow(Provider.Npgsql, "Coded", "Char to Int32")]
    [DataRow(Provider.SqlServer, "Coded", "Char to Int32")]
    [DataRow(Provider.Sqlite, "Coded", "Char to Int32")]
    // An operator of the consumer's own.
    [DataRow(Provider.Npgsql, "Marked", "Marks to Int32")]
    [DataRow(Provider.SqlServer, "Marked", "Marks to Int32")]
    [DataRow(Provider.Sqlite, "Marked", "Marks to Int32")]
    // Written on a property that can be null, through the nullable's value (#261).
    [DataRow(Provider.Npgsql, "Maybe", "Decimal to Int32")]
    [DataRow(Provider.SqlServer, "Maybe", "Decimal to Int32")]
    [DataRow(Provider.Sqlite, "Maybe", "Decimal to Int32")]
    public void A_member_its_converter_stores_under_a_conversion_that_changes_its_value_is_refused(Provider provider, string property, string conversion)
    {
        using var sides = Resolve(provider, typeof(Gauge));
        var path = $"{property}.Value";

        foreach (var refusal in new[] { Refused(() => sides.Model.Column(path)), Refused(() => sides.Model.Template($"{{{path}}} > 2")), Refused(() => sides.Model.StoreType(path)) })
        {
            StringAssert.StartsWith(refusal, $"The path '{path}' on Gauge goes past the property '{property}' to 'Value'.");
            StringAssert.Contains(refusal, $"stores it converted from {conversion}, which does not keep every value");
            StringAssert.Contains(refusal, $"x.{property} where the member stands by itself");
            StringAssert.Contains(refusal, $"x.{property} compared by == or != with a value of the property's own type");
            StringAssert.Contains(refusal, $"Sql.Raw<T>(\"… {{{property}}} …\")");
        }

        // Another member is refused as before, and nothing says to name the property for it (#222).
        Assert.IsFalse(Refused(() => sides.Model.Column($"{property}.Missing")).Contains("Sql.Raw", StringComparison.Ordinal));

        Assert.AreEqual(sides.D(property), sides.Model.Column(property).ToString());
        Assert.AreEqual(sides.D(property), sides.Snapshot.Column(path).ToString());
        Assert.AreEqual(sides.Model.Column(property), sides.Snapshot.Column(path));
    }

    /// <summary>
    /// What stays the column: a member under a conversion that keeps every value, where a value
    /// compared with it is written as it is and is the column's. To a wider integer, to a
    /// decimal from an integer, and of an enum to a number, which EF Core writes itself and
    /// which is done to the value too (issue 262). The model and its snapshot answer alike.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_member_its_converter_stores_under_a_conversion_that_keeps_it_is_the_column(Provider provider)
    {
        using var sides = Resolve(provider, typeof(Gauge));

        foreach (var property in new[] { "Wide", "Exact", "Far", "Big", "Small", "Tier" })
        {
            foreach (var (side, resolver) in sides.Both)
            {
                var fragment = resolver.Column($"{property}.Value");

                Assert.AreEqual(sides.D(property), fragment.ToString(), $"{property}.Value on the {side}");
                CollectionAssert.AreEqual(new[] { sides.Column(property) }, fragment.Dependencies.ToList(), $"{property}.Value on the {side}");
            }

            Assert.AreEqual(sides.Model.Column(property), sides.Model.Column($"{property}.Value"));
        }
    }

    /// <summary>
    /// Why an integer to a decimal is among the conversions that keep a member: no cast is
    /// written here, and the provider stores a <c>ulong</c> as a decimal by a conversion of its
    /// own around the member. A record of the providers: it fails when one stores the type
    /// another way, and the rule is to be asked again then.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, "Big", "r => Convert(r.Value, Decimal)")]
    [DataRow(Provider.SqlServer, "Big", "r => Convert(r.Value, Decimal)")]
    [DataRow(Provider.Sqlite, "Big", "r => r.Value")]
    [DataRow(Provider.Npgsql, "Small", "r => Convert(r.Value, Int16)")]
    [DataRow(Provider.SqlServer, "Small", "r => Convert(r.Value, Int16)")]
    [DataRow(Provider.Sqlite, "Small", "r => r.Value")]
    public void A_provider_puts_a_conversion_of_its_own_around_a_member_it_has_no_type_for(Provider provider, string property, string stored)
    {
        using var sides = Resolve(provider, typeof(Gauge));
        var mapping = sides.Context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Gauge))!.FindProperty(property)!.GetTypeMapping();

        Assert.AreEqual(stored, mapping.Converter!.ConvertToProviderExpression.ToString());
    }

    /// <summary>The rule over the pairs of types: which conversion around a member leaves the column holding the member.</summary>
    [TestMethod]
    public void A_conversion_keeps_the_member_when_it_is_a_widening_of_integers_or_to_a_decimal()
    {
        Type[] integers = [typeof(sbyte), typeof(byte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong)];
        Type[] numbers = [.. integers, typeof(float), typeof(double), typeof(decimal), typeof(char)];
        var kept = 0;

        foreach (var from in numbers)
        foreach (var to in numbers)
        {
            var expected = from == to
                           || (from != typeof(char) && Conversions.SilentConversions.Contains((from, to)))
                           || (to == typeof(decimal) && integers.Contains(from));

            Assert.AreEqual(expected, Conversions.KeepsTheMember(from, to), $"{from.Name} to {to.Name}");
            Assert.AreEqual(expected, Conversions.KeepsTheMember(typeof(Nullable<>).MakeGenericType(from), typeof(Nullable<>).MakeGenericType(to)), $"{from.Name}? to {to.Name}?");
            Assert.AreEqual(expected, Conversions.KeepsTheMember(from, typeof(Nullable<>).MakeGenericType(to)), $"{from.Name} to {to.Name}?");
            if (expected && from != to) kept++;
        }

        // Every pair of the translator's table but the char's, and each integer type to a decimal.
        Assert.AreEqual(Conversions.SilentConversions.Count - 1 + integers.Length, kept);

        // The ones the issue is about, by name.
        Assert.IsFalse(Conversions.KeepsTheMember(typeof(decimal), typeof(int)));
        Assert.IsFalse(Conversions.KeepsTheMember(typeof(uint), typeof(int)));
        Assert.IsFalse(Conversions.KeepsTheMember(typeof(float), typeof(double)));
        Assert.IsFalse(Conversions.KeepsTheMember(typeof(char), typeof(int)));
        Assert.IsFalse(Conversions.KeepsTheMember(typeof(int), typeof(double)));
        Assert.IsFalse(Conversions.KeepsTheMember(typeof(Marks), typeof(int)));
        Assert.IsTrue(Conversions.KeepsTheMember(typeof(ulong), typeof(decimal)));
        Assert.IsTrue(Conversions.KeepsTheMember(typeof(int), typeof(long)));
        Assert.IsTrue(Conversions.KeepsTheMember(typeof(string), typeof(string)));
    }

    /// <summary>
    /// The lambda's side of the same: what the translator makes of <c>Nullable&lt;T&gt;.Value</c>
    /// is a path the resolver takes, on both sides of a diff. The last two rows are one struct
    /// read in two places. Taken for a segment, the nullable's value was the struct's own member
    /// <c>Value</c>, and <c>p.Crate.Value.Code</c> was resolved to the column of
    /// <c>Crate.Value.Code</c>, with no refusal (issue 270).
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_lambda_through_a_nullables_value_resolves_on_the_model_and_on_its_snapshot(Provider provider)
    {
        using var sides = Resolve(provider, typeof(Parcel));
        (System.Linq.Expressions.Expression<Func<Parcel, string>> Lambda, string Template, string Sql)[] lambdas =
        [
            (p => p.Nick!.Value.Value, "{Nick.Value}", sides.D("Nick")),
            (p => p.Nick!.Value.Value.ToLower(), "lower({Nick.Value})", $"lower({sides.D("Nick")})"),
            (p => p.Alias!.Value.Value, "{Alias.Value}", sides.D("Alias")),
            (p => p.Depot!.Value.City, "{Depot.City}", sides.D("Depot_City")),
            (p => p.Crate!.Value.Code, "{Crate.Code}", sides.D("Crate_Code")),
            (p => p.Crate!.Value.Value.Code, "{Crate.Value.Code}", sides.D("Crate_Value_Code")),
        ];

        foreach (var (lambda, template, sql) in lambdas)
        {
            Assert.AreEqual(template, CodoMetis.EFCore.SchemaKit.Translation.Internal.LambdaTranslator.Expression(lambda, Shipped.Spelling));

            foreach (var (side, resolver) in sides.Both)
                Assert.AreEqual(sql, resolver.Template(SqlTemplate.FromPlaceholders(template)).ToString(), $"{template} on the {side}");
        }
    }

    [TestMethod]
    [DataRow("Nope", "'Person' has no property 'Nope'")]
    [DataRow("Address.Nope", "has no property 'Nope'")]
    [DataRow("Team.Title", "'Person' has no property 'Team'")]
    [DataRow("Address", "ends on a complex property")]
    [DataRow("Address.Geo", "ends on a complex property")]
    public void A_path_that_names_no_column_is_refused_on_both_sides(string path, string message)
    {
        using var sides = Resolve(Provider.Npgsql);

        foreach (var (side, resolver) in sides.Both)
        {
            StringAssert.Contains(Refused(() => resolver.Column(path)), message, side);
            StringAssert.Contains(Refused(() => resolver.Column(path)), $"'{path}' on Person", side);
            StringAssert.Contains(Refused(() => resolver.Template($"{{{path}}} IS NULL")), message, side);
        }
    }

    /// <summary>
    /// A complex property mapped to a JSON column is that column: a plain column, of the type the
    /// document is stored as, on any provider. What is inside the document is the provider's to
    /// write, as its queries write it, and the kernel's own dialect has no answer: an expression
    /// that is not the query's would be an index no query uses.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_JSON_document_is_its_column_and_a_member_is_the_providers_to_write(Provider provider)
    {
        using var sides = Resolve(provider);
        var column = sides.Context.GetService<ISqlGenerationHelper>().DelimitIdentifier("Prefs");

        foreach (var (side, resolver) in sides.Both)
        {
            var document = resolver.Column("Prefs");
            Assert.AreEqual(column, document.ToString(), side);
            Assert.IsTrue(document.IsColumn, side);
            CollectionAssert.AreEqual(
                new Dependency[] { new Dependency.Column(resolver.Table, resolver.Dialect.Identifier("Prefs"), ColumnRole.Key) },
                document.Dependencies.ToList(),
                side);
            Assert.AreEqual($"{column} IS NULL", resolver.Template($"{{Prefs}} IS NULL").ToString(), side);
            Assert.AreEqual(resolver.StoreType("Prefs"), sides.Model.StoreType("Prefs"), side);

            var refusal = Refused(() => resolver.Column("Prefs.Theme"));
            StringAssert.Contains(refusal, "'Theme' is a member of the JSON document in the column 'Prefs'", side);
            StringAssert.Contains(refusal, "no SchemaKit package for this provider says it", side);
            StringAssert.Contains(Refused(() => resolver.Template($"{{Prefs.Theme}} IS NULL")), "'Theme' is a member of the JSON document", side);
        }
    }

    /// <summary>A column by itself says so, and nothing composed of it does.</summary>
    [TestMethod]
    public void A_fragment_says_whether_it_is_one_column()
    {
        using var sides = Resolve(Provider.Npgsql);
        var resolver = sides.Model;
        var name = resolver.Column("Name");

        Assert.IsTrue(name.IsColumn);
        Assert.IsTrue(name.As(ColumnRole.Included).IsColumn);
        Assert.IsFalse(resolver.Template($"lower({{Name}})").IsColumn);
        Assert.IsFalse(resolver.Sql.Fragment($"{name}").IsColumn);
        Assert.IsFalse(resolver.Sql.Fragment($"({name})").IsColumn);
        Assert.IsFalse(SqlFragment.Empty.IsColumn);
    }

    [TestMethod]
    [DataRow("a b"), DataRow("Name."), DataRow(".Name"), DataRow("Address..City"), DataRow("1Name"), DataRow("Name;--")]
    public void Text_that_is_not_a_property_path_is_not_looked_up(string path)
    {
        using var sides = Resolve(Provider.Sqlite);

        StringAssert.Contains(Refused(() => sides.Model.Column(path)), "is not a property path");
    }

    [TestMethod]
    public void A_property_with_no_column_in_the_table_is_refused()
    {
        using var sides = Resolve(Provider.Npgsql);
        var factory = sides.Context.GetService<SchemaResolverFactory>();
        var entity = sides.Context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Person))!;

        var elsewhere = factory.Create(entity, StoreObjectIdentifier.Table("archive", "app"), Declaration);

        StringAssert.Contains(Refused(() => elsewhere.Column("Name")), "'Name' on Person has no column in the table 'app.archive'");
    }

    // ---- templates ---------------------------------------------------------------------------------------

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_template_has_its_placeholders_replaced_outside_literals_and_nowhere_else(Provider provider)
    {
        using var sides = Resolve(provider);
        const string Template = "lower({Email.Value}) <> 'it''s {Name}' AND {Address.City} IS NOT NULL AND tags = '{{a,b}}' AND {Name} > {Email} {not a path} {} {Name";
        var expected = $"lower({sides.D("Email")}) <> 'it''s {{Name}}' AND {sides.D("town")} IS NOT NULL AND tags = '{{{{a,b}}}}' AND {sides.D("full_name")} > {sides.D("Email")} {{not a path}} {{}} {{Name";

        foreach (var (side, resolver) in sides.Both)
        {
            var fragment = resolver.Template(Template);

            Assert.AreEqual(expected, fragment.ToString(), side);
            CollectionAssert.AreEqual(
                new[] { sides.InExpression("Email"), sides.InExpression("town"), sides.InExpression("full_name") },
                fragment.Dependencies.ToList(),
                $"Each column once, in the order it is first read, on the {side}.");
        }
    }

    /// <summary>
    /// A column named in SQL written by hand cannot be seen, and no scan of SQL can prove there is
    /// none. Such SQL is therefore taken to read every column of its table, beside the columns it
    /// names by a path. Text a package wrote reads the columns of its paths and nothing else.
    /// </summary>
    [TestMethod]
    public void Sql_written_by_hand_depends_on_the_whole_table()
    {
        using var sides = Resolve(Provider.Npgsql);

        foreach (var (side, resolver) in sides.Both)
        {
            var fragment = resolver.Template(SqlTemplate.Raw("deleted_at IS NULL AND note <> '{Name}'"));
            Assert.AreEqual("deleted_at IS NULL AND note <> '{Name}'", fragment.ToString(), side);
            CollectionAssert.AreEqual(new Dependency[] { new Dependency.WholeTable(resolver.Table) }, fragment.Dependencies.ToList(), side);

            var mixed = resolver.Template(SqlTemplate.Raw("{Name} > note"));
            Assert.AreEqual($"{sides.D("full_name")} > note", mixed.ToString(), side);
            CollectionAssert.AreEqual(new[] { sides.InExpression("full_name"), new Dependency.WholeTable(resolver.Table) }, mixed.Dependencies.ToList(), side);

            var written = resolver.Template(SqlTemplate.FromPlaceholders("1 = 1"));
            Assert.AreEqual(0, written.Dependencies.Count, side);
        }
    }

    // The template of a lambda over Sql.Raw, as a declaration stores it.
    private static SqlTemplate ByHand(System.Linq.Expressions.Expression<Func<Person, bool>> condition)
        => CodoMetis.EFCore.SchemaKit.Metadata.Internal.DeclarationBinder.Bind(
            CodoMetis.EFCore.SchemaKit.Translation.Internal.UnboundLambda.Of(condition, Shipped.Spelling, isPredicate: true), entityType: null);

    private static void AssertResolves(Sides sides, params (SqlTemplate Template, string Sql)[] rows)
    {
        foreach (var (side, resolver) in sides.Both)
            foreach (var (template, sql) in rows)
                Assert.AreEqual(sql, resolver.Template(template).ToString(), side);
    }

    /// <summary>
    /// What the kernel writes behind SQL written by hand, a parenthesis or the next condition, is
    /// not in a comment that SQL ends with (#546). A column the SQL names in its own comment is a
    /// part of the comment, and the end of the whole has nothing written into it.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_comment_at_the_end_of_SQL_by_hand_ends_before_what_the_kernel_writes_behind_it(Provider provider)
    {
        using var sides = Resolve(provider);
        var name = sides.D("full_name");
        var email = sides.D("Email");

        AssertResolves(
            sides,
            (ByHand(p => CodoMetis.EFCore.SchemaKit.Sql.Raw<bool>("{Name} > 'a' -- c") && p.Email != null), $"(({name} > 'a' -- c \n) AND {email} IS NOT NULL)"),
            (ByHand(p => p.Email != null && CodoMetis.EFCore.SchemaKit.Sql.Raw<bool>("{Name} > 'a' -- c")), $"({email} IS NOT NULL AND ({name} > 'a' -- c \n))"),
            (ByHand(p => !CodoMetis.EFCore.SchemaKit.Sql.Raw<bool>("{Name} > 'a' -- c")), $"NOT ({name} > 'a' -- c \n)"),
            (new Predicate(SqlTemplate.Raw("{Name} > 'a' -- c")).And(new Predicate(SqlTemplate.Raw("{Email} > 'b' -- d"))).Template, $"({name} > 'a' -- c \n) AND ({email} > 'b' -- d \n)"),
            (ByHand(p => CodoMetis.EFCore.SchemaKit.Sql.Raw<bool>("{Name} > 'a' -- of {Email}, and {Name}") && p.Email != null), $"(({name} > 'a' -- of {email}, and {name} \n) AND {email} IS NOT NULL)"),
            (ByHand(p => CodoMetis.EFCore.SchemaKit.Sql.Raw<bool>("{Name} > 'a' -- c\n AND {Email} > 'b'") && p.Email != null), $"(({name} > 'a' -- c\n AND {email} > 'b') AND {email} IS NOT NULL)"),
            (ByHand(p => CodoMetis.EFCore.SchemaKit.Sql.Raw<bool>("{Name} > 'a' -- c")), $"{name} > 'a' -- c"),
            (ByHand(p => p.Name != "a--b" && p.Email != null), $"({name} <> 'a--b' AND {email} IS NOT NULL)"));
    }

    /// <summary>
    /// A terminator at the end of SQL written by hand goes, for every provider and wherever the
    /// SQL stands (#546, #545): a server took one, so a snapshot holds it. One with nothing but
    /// comments behind it is at the end too (#557). What stands beside it stays, one that is not at
    /// the end stays, and SQL that is nothing else is left to be refused.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_terminator_at_the_end_of_SQL_by_hand_is_taken_off(Provider provider)
    {
        using var sides = Resolve(provider);
        var name = sides.D("full_name");
        var email = sides.D("Email");

        AssertResolves(
            sides,
            (SqlTemplate.Raw("{Name} > 'a';"), $"{name} > 'a'"),
            (SqlTemplate.Raw("{Name} > 'a'; ;\r\n; "), $"{name} > 'a'"),
            (SqlTemplate.Raw("{Name} > 'a' -- c\n;"), $"{name} > 'a' -- c\n"),
            (SqlTemplate.Raw("{Name} > 'a;'"), $"{name} > 'a;'"),
            (SqlTemplate.Raw("{Name};"), name),
            (SqlTemplate.Raw("{Name} > 'a'; -- c"), $"{name} > 'a' -- c"),
            (SqlTemplate.Raw("{Name} > 'a';; /* b */ ; -- of {Email}, too;"), $"{name} > 'a' /* b */  -- of {email}, too"),
            (SqlTemplate.Raw("{Name} ; -- c\n;"), $"{name}  -- c\n"),
            (SqlTemplate.Raw("{Name} ;"), name),
            (SqlTemplate.Raw("{Name} > 'a' -- b; c"), $"{name} > 'a' -- b; c"),
            (SqlTemplate.Raw("{Name} > 'a;' -- c"), $"{name} > 'a;' -- c"),
            (SqlTemplate.Raw("{Name} > 'a'; b"), $"{name} > 'a'; b"),
            (SqlTemplate.Raw("{Name} > 'a'; -- c\n AND 1 = 1"), $"{name} > 'a'; -- c\n AND 1 = 1"),
            // Read alike in every way a database may read it, whatever else is in the text.
            (SqlTemplate.Raw("note > $$a$$; -- c"), "note > $$a$$ -- c"),
            (SqlTemplate.Raw("note > 'c:\\'; -- c"), "note > 'c:\\' -- c"),
            (SqlTemplate.Raw("note > E'it\\'s'; -- c"), "note > E'it\\'s' -- c"),
            (SqlTemplate.Raw("a$b$ > 1; /* it's $c$ */ -- c"), "a$b$ > 1 /* it's $c$ */ -- c"),
            (SqlTemplate.Raw("a$b$ <> 'x'; -- c$b$"), "a$b$ <> 'x' -- c$b$"),
            (SqlTemplate.Raw("tags[1] > 'it''s'; /* a /* b */ c */"), "tags[1] > 'it''s' /* a /* b */ c */"),
            (SqlTemplate.Raw("note > 'a'; /* one comment, as SQLite reads /* it */"), "note > 'a' /* one comment, as SQLite reads /* it */"),
            // A value or a name behind something one database reads otherwise than another.
            (SqlTemplate.Raw("\"it's\" IS NOT NULL AND note <> 'a; -- b'"), "\"it's\" IS NOT NULL AND note <> 'a; -- b'"),
            (SqlTemplate.Raw("[it's] IS NOT NULL AND note <> N'a; -- b'"), "[it's] IS NOT NULL AND note <> N'a; -- b'"),
            (SqlTemplate.Raw("`it's` IS NOT NULL AND note <> 'a; -- b'"), "`it's` IS NOT NULL AND note <> 'a; -- b'"),
            (SqlTemplate.Raw("note <> $größe$a; -- b$größe$"), "note <> $größe$a; -- b$größe$"),
            (SqlTemplate.Raw("n = ANY (ARRAY[1 /* it's */, 2]) AND note <> 'a; -- b'"), "n = ANY (ARRAY[1 /* it's */, 2]) AND note <> 'a; -- b'"),
            (SqlTemplate.Raw("note <> E'it\\'s; -- b' AND note <> 'c:\\'"), "note <> E'it\\'s; -- b' AND note <> 'c:\\'"),
            (SqlTemplate.Raw("1 < [a]]b; --c]"), "1 < [a]]b; --c]"),
            (SqlTemplate.Raw("note <> 'a' /* b /* c */ AND note <> 'd; -- e' /* */ */"), "note <> 'a' /* b /* c */ AND note <> 'd; -- e' /* */ */"),
            // What only looks like one: a value of another kind of literal would lose a character.
            (SqlTemplate.Raw("note > $$a; -- c$$"), "note > $$a; -- c$$"),
            (SqlTemplate.Raw("note > E'it\\'s; -- c'"), "note > E'it\\'s; -- c'"),
            (SqlTemplate.Raw("note > \"a; -- c\""), "note > \"a; -- c\""),
            (SqlTemplate.Raw("[a; --b] > 1 AND note > 'a'"), "[a; --b] > 1 AND note > 'a'"),
            (SqlTemplate.Raw(" ;"), " ;"),
            (SqlTemplate.Raw("; -- c"), "; -- c"),
            (ByHand(p => CodoMetis.EFCore.SchemaKit.Sql.Raw<bool>("{Name} > 'a';") && p.Email != null), $"(({name} > 'a') AND {email} IS NOT NULL)"),
            (new Predicate(SqlTemplate.Raw("{Name} > 'a';")).And(new Predicate(SqlTemplate.Raw("{Email} IS NULL;"))).Template, $"({name} > 'a') AND ({email} IS NULL)"));
    }

    /// <summary>
    /// An apostrophe in a comment opens no literal, so what stands behind the comment is read as
    /// it is without the apostrophe (#547): a path is its column, and a literal's braces are text.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_apostrophe_in_a_comment_turns_nothing_round_behind_it(Provider provider)
    {
        using var sides = Resolve(provider);

        foreach (var comment in new[] { "-- do not count drafts\n", "-- don't count drafts\n", "/* don't */", "/* one /* in */ don't */", "-- '\n/* ' */-- '\n" })
        {
            var sql = "{Name} > 'a' " + comment + " AND note <> '{Email}' AND {Email} IS NULL";
            AssertResolves(sides, (ByHand(p => CodoMetis.EFCore.SchemaKit.Sql.Raw<bool>(sql)), $"{sides.D("full_name")} > 'a' {comment} AND note <> '{{Email}}' AND {sides.D("Email")} IS NULL"));
        }
    }

    /// <summary>
    /// What the translator writes is what the resolver reads: a lambda becomes a template where it
    /// is written, and the template becomes SQL for each side of a diff.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_translated_lambda_resolves_on_the_model_and_on_its_snapshot(Provider provider)
    {
        using var sides = Resolve(provider);
        System.Linq.Expressions.Expression<Func<Person, bool>> lambda = p => p.Address.City.ToLower() != "{x}" && p.Email != null;

        var template = CodoMetis.EFCore.SchemaKit.Translation.Internal.LambdaTranslator.Predicate(lambda, Shipped.Spelling);

        Assert.AreEqual("(lower({Address.City}) <> '{x}' AND {Email} IS NOT NULL)", template);
        foreach (var (side, resolver) in sides.Both)
        {
            var fragment = resolver.Template(SqlTemplate.FromPlaceholders(template));

            Assert.AreEqual($"(lower({sides.D("town")}) <> '{{x}}' AND {sides.D("Email")} IS NOT NULL)", fragment.ToString(), side);
            CollectionAssert.AreEqual(new[] { sides.InExpression("town"), sides.InExpression("Email") }, fragment.Dependencies.ToList(), side);
        }
    }

    // ---- names -------------------------------------------------------------------------------------------

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_default_name_is_made_of_the_prefix_the_table_and_each_parts_token(Provider provider)
    {
        using var sides = Resolve(provider);

        foreach (var (side, resolver) in sides.Both)
        {
            SqlFragment[] parts =
            [
                resolver.Column("Name"),
                resolver.Column("Address.City"),
                resolver.Template("lower({Email.Value}) || '-x'"),
                resolver.Template("<> ''"),
            ];

            // A column gives its name as it is, underscore included, and never its delimiters; a
            // template its letters and digits, with the column's name for a placeholder.
            Assert.AreEqual("EX_people_full_name_town_lowerEmailx_expr", resolver.Name(null, "EX", parts).Name, side);
            Assert.AreEqual("my name", resolver.Name("my name", "EX", parts).Name, side);
        }
    }

    [TestMethod]
    public void A_name_the_database_would_shorten_has_a_finding_declared_or_default()
    {
        using var sides = Resolve(Provider.Npgsql);
        var parts = Enumerable.Repeat(sides.Model.Column("Address.Geo.Lat"), 4).ToList();

        StringAssert.Contains(sides.Model.Name(new string('n', 64), "EX", []).Finding!.Message, "is 64 long and this database keeps 63");
        StringAssert.Contains(sides.Model.Name(null, "EX", parts).Finding!.Message, "'EX_people_Address_Geo_Lat_Address_Geo_Lat_Address_Geo_Lat_Address_Geo_Lat' is 73 long");
        Assert.AreEqual(63, sides.Model.Name(new string('n', 63), "EX", []).Name.Length);
    }

    /// <summary>
    /// A statement is held to what a contributor or a package wrote of it, and not to SQL written by
    /// hand, whose comment may hold the words of a drop (#545). However the pieces are composed,
    /// the contributor's own words are still its own.
    /// </summary>
    [TestMethod]
    public void The_words_of_a_drop_in_SQL_written_by_hand_are_no_drop_and_a_contributors_still_are()
    {
        using var sides = Resolve(Provider.Npgsql);
        var sql = sides.Model.Sql;
        var byHand = sides.Model.Template(SqlTemplate.Raw("{Name} > 'a' /* drop if exists */"));

        sql.Statement($"CREATE INDEX ix ON people (id) WHERE {byHand}");
        sql.Statement($"CREATE INDEX ix ON people (id) WHERE {sql.List([sql.Fragment($"({byHand})"), byHand])}");
        Assert.HasCount(2, sql.Operations);
        StringAssert.Contains(sql.Operations[0].Sql, "/* drop if exists */");

        var verb = sql.Fragment($"DROP INDEX");
        Assert.ThrowsExactly<InvalidOperationException>(() => sql.Statement($"{verb} IF EXISTS {byHand}"));
        Assert.ThrowsExactly<InvalidOperationException>(() => sql.Statement($"{sql.Fragment($"{byHand} DROP INDEX IF")} EXISTS x"));
        Assert.ThrowsExactly<InvalidOperationException>(() => sql.Statement($"{sides.Model.Template(SqlTemplate.Of([new SqlSegment.Text("DROP INDEX IF EXISTS x")]))}"));
    }

    // ---- what a fragment reads ---------------------------------------------------------------------------

    /// <summary>A dependency lost in composition is an operation of EF Core's that can break the object unnoticed.</summary>
    [TestMethod]
    public void A_fragment_composed_of_others_reads_what_they_read()
    {
        using var sides = Resolve(Provider.Npgsql);
        var resolver = sides.Model;
        var name = resolver.Column("Name");
        var filter = resolver.Template("{Address.City} = {Name}");

        var composed = resolver.Sql.Fragment($"({name}) WHERE {filter} AND {resolver.Sql.Literal("x")}");
        var list = resolver.Sql.List([name, filter, resolver.Column("Id")]);

        Assert.AreEqual("(full_name) WHERE town = full_name AND 'x'", composed.ToString());
        // The name is read by itself and in the filter: two ways of reading it, and two dependencies.
        CollectionAssert.AreEqual(
            new[] { sides.Column("full_name"), sides.InExpression("town"), sides.InExpression("full_name") }, composed.Dependencies.ToList());
        CollectionAssert.AreEqual(
            new[] { sides.Column("full_name"), sides.InExpression("town"), sides.InExpression("full_name"), sides.Column("Id") }, list.Dependencies.ToList());

        // Where a contributor puts a fragment says how its columns are read: as a condition, or carried along.
        CollectionAssert.AreEqual(
            new Dependency[]
            {
                new Dependency.Column(resolver.Table, resolver.Dialect.Identifier("town"), ColumnRole.Condition),
                new Dependency.Column(resolver.Table, resolver.Dialect.Identifier("full_name"), ColumnRole.Condition),
            },
            filter.As(ColumnRole.Condition).Dependencies.ToList());
        Assert.AreEqual(filter, filter.As(ColumnRole.Condition), "The same SQL: a fragment compares by its text.");
        CollectionAssert.AreEqual(
            new Dependency[] { new Dependency.Column(resolver.Table, resolver.Dialect.Identifier("full_name"), ColumnRole.Included) },
            name.As(ColumnRole.Included).Dependencies.ToList());
        Assert.AreEqual(0, resolver.Sql.Literal("x").Dependencies.Count);
    }

    /// <summary>A descriptor's equality is its diff identity, and that is the SQL: not where the SQL came from.</summary>
    [TestMethod]
    public void Fragments_compare_by_their_text_alone()
    {
        using var sides = Resolve(Provider.Npgsql);
        var resolver = sides.Model;
        var column = resolver.Column("Name");
        var composed = resolver.Sql.Fragment($"{resolver.Dialect.Identifier("full_name")}");

        Assert.AreEqual(column, composed);
        Assert.AreEqual(column.GetHashCode(), composed.GetHashCode());
        Assert.AreNotEqual(column.Dependencies.Count, composed.Dependencies.Count);
        Assert.AreNotEqual(column, resolver.Column("Id"));
    }

    // ---- under EF Core's renames ---------------------------------------------------------------------------

    private sealed class Renames(ISchemaDialect dialect) : ISchemaRenames
    {
        public TableRef Forward(TableRef table)
            => table.Name.Name == "people" ? new TableRef(dialect.Identifier("crm"), dialect.Identifier("persons")) : table;

        public Identifier Forward(TableRef table, Identifier column)
            => table.Name.Name == "people" && column.Name == "full_name" ? dialect.Identifier("display_name") : column;
    }

    /// <summary>
    /// The source side of a diff, for an object that follows EF Core's renames: its SQL and what it
    /// reads take the names the target has, and its default name does not. So the object differs
    /// from the target's in the name alone, which is a rename of the object.
    /// </summary>
    [TestMethod]
    public void Under_renames_the_sql_takes_the_new_names_and_a_default_name_the_old_ones()
    {
        using var sides = Resolve(Provider.Npgsql);
        var dialect = sides.Dialect;
        var renamed = sides.Context.GetService<SchemaResolverFactory>().Create(sides.SnapshotEntity, Declaration, new Renames(dialect));
        var persons = new TableRef(dialect.Identifier("crm"), dialect.Identifier("persons"));

        var column = renamed.Column("Name");
        var template = renamed.Template("lower({Name}) <> {Address.City}");

        Assert.AreEqual(persons, renamed.Table);
        Assert.AreEqual("display_name", column.ToString());
        Assert.AreEqual("lower(display_name) <> town", template.ToString());
        CollectionAssert.AreEqual(new Dependency[] { new Dependency.Column(persons, dialect.Identifier("display_name")) }, column.Dependencies.ToList());
        CollectionAssert.AreEqual(
            new Dependency[]
            {
                new Dependency.Column(persons, dialect.Identifier("display_name"), ColumnRole.Expression),
                new Dependency.Column(persons, dialect.Identifier("town"), ColumnRole.Expression),
            },
            template.Dependencies.ToList());
        CollectionAssert.AreEqual(new Dependency[] { new Dependency.WholeTable(persons) }, renamed.Template(SqlTemplate.Raw("1 = 1")).Dependencies.ToList());

        Assert.AreEqual("EX_people_full_name_lowerfullnametown", renamed.Name(null, "EX", [column, template]).Name);
        Assert.AreEqual(
            sides.Snapshot.Name(null, "EX", [sides.Snapshot.Column("Name"), sides.Snapshot.Template("lower({Name}) <> {Address.City}")]),
            renamed.Name(null, "EX", [column, template]),
            "The default name is the one the model has without the renames.");
    }

    // ---- the factory -------------------------------------------------------------------------------------

    /// <summary>
    /// An epoch this version does not know is how a later version resolves. Resolving it by today's
    /// rules would give the source side of a diff another answer than the version that wrote it.
    /// </summary>
    [TestMethod]
    [DataRow(2), DataRow(7)]
    public void A_declaration_of_an_epoch_this_version_does_not_know_is_refused(int epoch)
    {
        using var sides = Resolve(Provider.Sqlite);
        var factory = sides.Context.GetService<SchemaResolverFactory>();
        var declaration = new TestGuard.Trigger("Name") { Name = "tr_name", Epoch = epoch };

        var error = Refused(() => factory.Create(sides.SnapshotEntity, declaration));

        StringAssert.Contains(error, $"Test.Guard trigger 'tr_name' on Person was written under the resolution epoch {epoch}; this version of SchemaKit resolves epoch 1");
    }

    [TestMethod]
    public void A_declaration_on_a_type_that_is_mapped_to_no_table_is_refused()
    {
        using var sides = Resolve(Provider.Sqlite);
        var factory = sides.Context.GetService<SchemaResolverFactory>();
        var report = sides.Context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Report))!;

        StringAssert.Contains(Refused(() => factory.Create(report, Declaration)), "Report declares Test.Guard trigger, but is not mapped to a table");
    }
}

/// <summary>A template as a package's own text with placeholders, which is what these tests write.</summary>
internal static class ResolverTemplates
{
    public static SqlFragment Template(this TableResolver resolver, string template) => resolver.Template(SqlTemplate.FromPlaceholders(template));
}
