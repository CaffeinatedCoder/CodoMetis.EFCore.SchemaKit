using System.Reflection;
using System.Text.RegularExpressions;

namespace CodoMetis.EFCore.SchemaKit.Tests.Diagnostics;

/// <summary>
/// A finding is an open kind with a stable id (#317): a later version adds kinds, and what a
/// consumer reads of one it has no case for is the same as of one it has.
/// </summary>
[TestClass]
public sealed class SchemaDiagnosticTests
{
    /// <summary>A kind no version has: what a later one adds is a type like this.</summary>
    private sealed record ALaterKind(string Table) : SchemaDiagnostic("SK1999")
    {
        public override string Message => $"{Id}: something about '{Table}'.";

        public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string> { ["table"] = Table };
    }

    private static readonly SchemaDiagnostic.NameCollision Collision =
        new("ux_name", "the relations of schema 'public'", "Test.Guard 'ux_name' on 'Thing'", "the table 'ux_name'");

    /// <summary>
    /// A kind added later derives from the base type, and a switch with a case for the
    /// unknown reads it by its id, message and details. Over a closed union this file did not
    /// compile: <see cref="ALaterKind" /> could not derive from it.
    /// </summary>
    [TestMethod]
    public void A_kind_added_later_is_read_by_what_every_kind_has()
    {
        var refused = new SchemaValidationException([Collision, new ALaterKind("bookings")]);

        static string Read(SchemaDiagnostic diagnostic) => diagnostic switch
        {
            SchemaDiagnostic.NameCollision collision => $"collision of {collision.Name}",
            _                                        => $"{diagnostic.Id} {string.Join(",", diagnostic.Details.Select(d => $"{d.Key}={d.Value}"))}",
        };

        CollectionAssert.AreEqual(new[] { "collision of ux_name", "SK1999 table=bookings" }, refused.Diagnostics.Select(Read).ToList());
        StringAssert.Contains(refused.Message, "SK1999: something about 'bookings'.");
    }

    [TestMethod]
    public void The_base_type_is_open_and_says_what_every_kind_has()
    {
        var type = typeof(SchemaDiagnostic);
        Assert.IsTrue(type.IsAbstract);
        Assert.IsTrue(type.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Any(c => c.IsFamily && c.GetParameters().Select(p => p.ParameterType).SequenceEqual([typeof(string)])),
            "A kind derives through a protected constructor that takes its id.");
        CollectionAssert.IsSubsetOf(
            new[] { nameof(SchemaDiagnostic.Id), nameof(SchemaDiagnostic.Message), nameof(SchemaDiagnostic.Details) },
            type.GetProperties().Select(p => p.Name).ToList());
        Assert.ThrowsExactly<ArgumentException>(() => new ALaterKindWithoutAnId());
    }

    /// <summary>
    /// The one member of the base type that is the contract's (#652): a package overrides it and the
    /// kernel calls it, so it is marked, no consumer can call it, and what it is handed is text. It has a
    /// default, which is the finding as it is. Nothing else of the type or of a kind carries the mark.
    /// </summary>
    [TestMethod]
    public void Only_the_member_that_says_whose_a_finding_is_carries_the_experimental_mark()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var member = typeof(SchemaDiagnostic).GetMethod("SaidOf", all)!;

        Assert.IsTrue(member is { IsFamilyOrAssembly: true, IsVirtual: true, IsAbstract: false });
        Assert.AreEqual("SK9001", member.GetCustomAttribute<System.Diagnostics.CodeAnalysis.ExperimentalAttribute>()?.DiagnosticId);
        CollectionAssert.AreEqual(new[] { typeof(string), typeof(string) }, member.GetParameters().Select(parameter => parameter.ParameterType).ToList());
        Assert.AreSame(Collision, Collision.SaidOf("Test.Guard unique 'ux' on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing", "Thing"));

        CollectionAssert.AreEqual(
            new[] { "SchemaDiagnostic.SaidOf" },
            typeof(SchemaDiagnostic).Assembly.GetExportedTypes().Where(typeof(SchemaDiagnostic).IsAssignableFrom).SelectMany(type => type.GetMembers(all))
                .Where(found => found.GetCustomAttribute<System.Diagnostics.CodeAnalysis.ExperimentalAttribute>() is not null).Select(found => $"{found.DeclaringType!.Name}.{found.Name}").ToList());
    }

    private sealed record ALaterKindWithoutAnId() : SchemaDiagnostic(" ")
    {
        public override string Message => "";

        public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>();
    }

    /// <summary>The id of a name collision is permanent from 11.0.0, and so are the names of its details.</summary>
    [TestMethod]
    public void A_name_collision_keeps_its_id_and_says_its_details_by_name()
    {
        Assert.AreEqual("SK1001", SchemaDiagnostic.NameCollision.DiagnosticId);
        Assert.AreEqual("SK1001", Collision.Id);
        StringAssert.StartsWith(Collision.Message, "SK1001: ");
        Assert.AreEqual(Collision.Message, Collision.ToString());
        CollectionAssert.AreEquivalent(
            new Dictionary<string, string>
            {
                ["name"] = "ux_name",
                ["namespace"] = "the relations of schema 'public'",
                ["first"] = "Test.Guard 'ux_name' on 'Thing'",
                ["second"] = "the table 'ux_name'",
            },
            Collision.Details.ToDictionary());
        Assert.AreEqual(Collision, Collision with { });
    }

    private static readonly SchemaDiagnostic.PossibleNameCollision Possible =
        new("IX_orders", "the indexes of table 'dbo.Orders'", "Test.Guard 'IX_orders' on 'Order'", "IX_ORDERS", "the indexes of table 'dbo.ORDERS'", "the index 'IX_ORDERS' on 'dbo.ORDERS'");

    /// <summary>
    /// Two names that may be one have an id of their own beside the collision's (#396): it is
    /// permanent from the version that ships it, and so are the names of its details. The two
    /// namespaces differ here, as they do where the tables of the two claims may be one table:
    /// with one namespace written twice, a message that names the first where the second
    /// stands reads the same.
    /// </summary>
    [TestMethod]
    public void Two_names_that_may_be_one_keep_their_id_and_say_their_details_by_name()
    {
        Assert.AreEqual("SK1002", SchemaDiagnostic.PossibleNameCollision.DiagnosticId);
        Assert.AreEqual("SK1002", Possible.Id);
        Assert.AreEqual(Possible.Message, Possible.ToString());
        Assert.AreEqual(
            "SK1002: Test.Guard 'IX_orders' on 'Order' claims the name 'IX_orders' among the indexes of table 'dbo.Orders', " +
            "and the index 'IX_ORDERS' on 'dbo.ORDERS' the name 'IX_ORDERS' among the indexes of table 'dbo.ORDERS'. " +
            "The database may take the two for one name in one place: whether it does is a rule of its own, such as a collation, " +
            "which the model does not state and nothing but the database says. " +
            "Give one of them a name that differs in more than case, accents, the width of its characters, trailing blanks or a soft hyphen.",
            Possible.Message);
        CollectionAssert.AreEquivalent(
            new Dictionary<string, string>
            {
                ["firstName"] = "IX_orders",
                ["firstNamespace"] = "the indexes of table 'dbo.Orders'",
                ["first"] = "Test.Guard 'IX_orders' on 'Order'",
                ["secondName"] = "IX_ORDERS",
                ["secondNamespace"] = "the indexes of table 'dbo.ORDERS'",
                ["second"] = "the index 'IX_ORDERS' on 'dbo.ORDERS'",
            },
            Possible.Details.ToDictionary());
        Assert.AreEqual(Possible, Possible with { });
    }

    /// <summary>Every kind the kernel ships has an id of the form <c>SK</c> and four digits, of its own.</summary>
    [TestMethod]
    public void Every_kind_the_kernel_ships_has_an_id_of_its_own()
    {
        var kinds = typeof(SchemaDiagnostic).Assembly.GetExportedTypes().Where(t => t.IsSubclassOf(typeof(SchemaDiagnostic))).ToList();
        Assert.IsNotEmpty(kinds);
        var ids = kinds.Select(kind => (string)kind.GetField("DiagnosticId")!.GetValue(null)!).ToList();
        Assert.IsTrue(ids.All(id => Regex.IsMatch(id, "^SK[0-9]{4}$")), string.Join(", ", ids));
        Assert.HasCount(ids.Count, ids.Distinct());
    }

    /// <summary>
    /// The properties of the kernel's kinds, by which a consumer reads one in a pattern: as permanent
    /// as the ids and the names of the details, which <c>ModelFindingTests</c> and the tests above
    /// write out (#654).
    /// </summary>
    [TestMethod]
    public void The_properties_of_each_kind_the_kernel_ships_are_the_ones_written_out()
    {
        var shipped = typeof(SchemaDiagnostic).Assembly.GetExportedTypes().Where(type => type.IsSubclassOf(typeof(SchemaDiagnostic)))
            .Select(kind => $"{kind.GetField("DiagnosticId")!.GetValue(null)} {kind.Name}: " + string.Join(", ",
                kind.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .Where(property => property.Name is not (nameof(SchemaDiagnostic.Message) or nameof(SchemaDiagnostic.Details)))
                    .OrderBy(property => property.MetadataToken)
                    .Select(property => $"{(property.PropertyType == typeof(ValueList<string>) ? "texts" : property.PropertyType.Name)} {property.Name}")))
            .Order(StringComparer.Ordinal);

        Assert.AreEqual(
            """
            SK1001 NameCollision: String Name, String Namespace, String First, String Second
            SK1002 PossibleNameCollision: String FirstName, String FirstNamespace, String First, String SecondName, String SecondNamespace, String Second
            SK1003 DeclaredTwice: String Name, String First, String Second
            SK1004 OneNameForTwoObjects: String Name, String Owner, String First, String Second
            SK1005 MissingDependency: String Kind, String Name, texts NeededBy
            SK1006 NoCreationOrder: texts Objects
            SK1007 BelongsToBaseType: String EntityType, String Declaration, String BaseType
            SK1008 NoSingleTable: String EntityType, String Declaration, texts Tables
            SK1009 LegacyAnnotation: String EntityType, String Annotation
            SK1010 NameTooLong: String Name, Int32 Length, Int32 Limit, texts UsedBy
            SK1011 JsonMemberTypeNotKept: String EntityType, String Property, String StoreType, String SnapshotType, texts UsedBy
            """,
            string.Join("\n", shipped));
    }
}
