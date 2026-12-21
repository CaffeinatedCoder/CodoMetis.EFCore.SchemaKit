using System.Security.Cryptography;
using System.Text;
using CodoMetis.EFCore.SchemaKit.Declarations.Internal;
using CodoMetis.EFCore.SchemaKit.Metadata.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.Tests.Declarations;

/// <summary>
/// The store of the model's own declarations (#382, #443): an object of a schema or of the
/// database is one annotation on the model, under a key that says its schema and its signature
/// beside its name, and by the rules <see cref="DeclarationStoreTests" /> holds for an entity type.
/// </summary>
[TestClass]
public sealed class ModelDeclarationStoreTests
{
    private static readonly TestModelObject.Function Touch = new(["integer", "text"], "text")
    {
        Schema = "audit",
        Name = "touch",
        Body = SqlTemplate.Raw("SELECT $2 || $1"),
        Replace = true,
    };

    private static readonly TestModelObject.Collation German = new("de-u-co-phonebk") { Schema = "audit", Name = "german" };

    private static IMutableModel Model(bool stamped = true)
    {
        var builder = new ModelBuilder();
        if (stamped) SchemaKitModelStamp.Stamp(builder.Model, [("Test.Guard", false), ("Test.Model", true)]);
        builder.Entity<Thing>();
        return builder.Model;
    }

    private static List<IAnnotation> Stored(IReadOnlyAnnotatable declaring)
        => [.. declaring.GetAnnotations()
            .Where(a => a.Name.StartsWith("CodoMetis:", StringComparison.Ordinal) && a.Name != SchemaKitModelStamp.Annotation)
            .OrderBy(a => a.Name, StringComparer.Ordinal)];

    private static string Hash(string identity) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16];

    private static string Key(TestModelObject declaration) => DeclarationCodec.Key(declaration);

    // ---- the stored form, which is permanent -------------------------------------------------------

    [TestMethod]
    public void A_declaration_of_the_model_is_stored_as_one_annotation_on_the_model_in_the_documented_form()
    {
        var model = Model();

        model.Declare([Touch]);

        var annotation = Stored(model).Single();
        Assert.AreEqual("CodoMetis:Test.Model:76970202b2cdafee", annotation.Name);
        Assert.AreEqual(
            """{"$kind":"function","v":3,"r":1,"schema":"audit","name":"touch","signature":["integer","text"],"returns":"text","body":[{"raw":"SELECT $2 || $1"}],"replace":true}""",
            annotation.Value);
        Assert.AreEqual(0, Stored(model.FindEntityType(typeof(Thing))!).Count, "It is the model's, and on no entity type.");
    }

    [TestMethod]
    public void What_has_no_schema_and_no_signature_is_stored_without_them()
    {
        var model = Model();

        model.Declare([German with { Schema = null }]);

        var annotation = Stored(model).Single();
        Assert.AreEqual("CodoMetis:Test.Model:879021c71777c034", annotation.Name);
        Assert.AreEqual("""{"$kind":"collation","v":3,"r":1,"name":"german","locale":"de-u-co-phonebk"}""", annotation.Value);
    }

    [TestMethod]
    public void A_named_declarations_key_is_over_its_kind_its_schema_its_name_and_its_signature()
    {
        Assert.AreEqual(
            $"CodoMetis:Test.Model:{Hash("model\nname\nfunction\n{\"schema\":\"audit\",\"name\":\"touch\",\"signature\":[\"integer\",\"text\"]}")}",
            Key(Touch));
        Assert.AreEqual(
            $"CodoMetis:Test.Model:{Hash("model\nname\ncollation\n{\"schema\":\"audit\",\"name\":\"german\"}")}",
            Key(German));
        Assert.AreEqual(
            $"CodoMetis:Test.Model:{Hash("model\nname\ncollation\n{\"name\":\"german\"}")}",
            Key(German with { Schema = null }));

        // A function without arguments has a signature, the empty one, and a kind without one has none.
        Assert.AreEqual(
            $"CodoMetis:Test.Model:{Hash("model\nname\nfunction\n{\"name\":\"now\",\"signature\":[]}")}",
            Key(new TestModelObject.Function([], "text") { Name = "now" }));

        // What it holds besides is not its identity: it changes in place, under the key it has.
        Assert.AreEqual(Key(Touch), Key(Touch with { Returns = "bytea", Body = null, Replace = false }));
    }

    [TestMethod]
    public void An_unnamed_declarations_key_is_over_its_kind_its_schema_its_signature_and_everything_that_is_not_operational()
    {
        var model = Model();

        model.Declare([Touch with { Name = null }]);

        var identity = """{"schema":"audit","signature":["integer","text"],"returns":"text","body":[{"raw":"SELECT $2 || $1"}]}""";
        var annotation = Stored(model).Single();
        Assert.AreEqual($"CodoMetis:Test.Model:{Hash("model\ncontent\nfunction\n" + identity)}", annotation.Name);
        Assert.AreEqual("CodoMetis:Test.Model:447f06e019578128", annotation.Name);
        StringAssert.Contains((string)annotation.Value!, "\"replace\":true", "An operational option is stored; it is only left out of the key.");
    }

    /// <summary>
    /// Why the key is not the entity type's, a hash over the kind and the name (#382): each pair
    /// below had one key, and the second declaration was refused as a repetition of the first.
    /// </summary>
    [TestMethod]
    public void Two_schemas_and_two_signatures_are_two_declarations_of_one_name()
    {
        var model = Model();
        TestModelObject[] declared =
        [
            Touch,
            Touch with { Schema = "billing" },
            Touch with { Schema = null },
            Touch with { Arguments = ["integer"] },
            Touch with { Arguments = [] },
            German,
            German with { Schema = "billing" },
        ];

        model.Declare(declared);

        Assert.AreEqual(7, Stored(model).Count);
        CollectionAssert.AreEquivalent(declared, model.GetDeclarations<TestModelObject>().ToList());
    }

    /// <summary>
    /// A schema and a name may each hold a line break, so the two are not lines of the identity:
    /// written one under the other, <c>a</c> with <c>b\nc</c> and <c>a\nb</c> with <c>c</c> were
    /// one text. A signature's parts are a list for the same reason.
    /// </summary>
    [TestMethod]
    public void A_line_break_in_a_schema_or_a_name_does_not_make_two_declarations_one()
    {
        Assert.AreNotEqual(Key(German with { Schema = "a", Name = "b\nc" }), Key(German with { Schema = "a\nb", Name = "c" }));
        Assert.AreNotEqual(Key(Touch with { Arguments = ["a,b"] }), Key(Touch with { Arguments = ["a", "b"] }));
        Assert.AreNotEqual(Key(Touch with { Arguments = ["a\",\"b"] }), Key(Touch with { Arguments = ["a", "b"] }));
        Assert.AreEqual(
            $"CodoMetis:Test.Model:{Hash("model\nname\ncollation\n{\"schema\":\"a\\nb\",\"name\":\"c\"}")}",
            Key(German with { Schema = "a\nb", Name = "c" }));
    }

    /// <summary>A schema is taken as it is written, as a name is (issue 395): no database is known here that could fold it.</summary>
    [TestMethod]
    public void A_schema_and_a_signature_are_compared_as_they_are_written()
    {
        var model = Model();

        model.Declare([German, German with { Schema = "Audit" }, Touch, Touch with { Arguments = ["int", "text"] }]);

        Assert.AreEqual(4, Stored(model).Count);
        Assert.AreEqual(German, model.FindDeclaration<TestModelObject>("audit", "german"));
        Assert.AreEqual(German with { Schema = "Audit" }, model.FindDeclaration<TestModelObject>("Audit", "german"));
        Assert.IsNull(model.FindDeclaration<TestModelObject>("AUDIT", "german"));
    }

    /// <summary>The key of a declaration on an entity type is what it was: the same name and kind there hash without a word of the model's.</summary>
    [TestMethod]
    public void A_key_on_an_entity_type_is_over_what_it_was_over()
    {
        TestGuard named = new TestGuard.Trigger("Name") { Name = "touch" };
        TestGuard unnamed = new TestGuard.Trigger("Name");

        Assert.AreEqual($"CodoMetis:Test.Guard:{Hash("name\ntrigger\ntouch")}", DeclarationCodec.Key(named));
        Assert.AreEqual("CodoMetis:Test.Guard:be58e9655e135471", DeclarationCodec.Key(named));
        Assert.AreEqual($"CodoMetis:Test.Guard:{Hash("content\ntrigger\n{\"column\":\"Name\"}")}", DeclarationCodec.Key(unnamed));
        Assert.AreEqual("""{"$kind":"trigger","v":3,"r":1,"name":"touch","column":"Name"}""", DeclarationCodec.Value(named));
    }

    // ---- the rule: no declaration replaces another ---------------------------------------------------

    [TestMethod]
    public void The_same_declaration_twice_in_one_call_is_refused_and_nothing_is_stored()
    {
        var model = Model();

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => model.Declare([German, Touch, Touch with { Returns = "bytea" }]));

        StringAssert.StartsWith(error.Message, "The model declares the same schema object twice");
        StringAssert.Contains(error.Message, """Test.Model function {"schema":"audit","name":"touch","signature":["integer","text"]}""");
        Assert.AreEqual(0, Stored(model).Count, "A refused call must leave nothing behind, the declarations before the repeated one included.");
    }

    [TestMethod]
    public void A_declaration_that_is_already_there_is_refused_and_the_first_stays()
    {
        var model = Model();
        model.Declare([Touch]);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => model.Declare([German, Touch with { Returns = "bytea" }]));

        StringAssert.StartsWith(error.Message, "The model already declares Test.Model function");
        StringAssert.Contains(error.Message, "Redeclare()");
        Assert.AreEqual(Touch, model.GetDeclarations<TestModelObject>().Single(), "The first declaration must be the one still there, unchanged.");
    }

    [TestMethod]
    public void Two_unnamed_declarations_that_differ_only_in_an_operational_option_are_one()
    {
        var model = Model();
        var unnamed = Touch with { Name = null };

        Assert.ThrowsExactly<InvalidOperationException>(() => model.Declare([unnamed, unnamed with { Replace = false }]));
        Assert.AreEqual(0, Stored(model).Count);
    }

    // ---- where a declaration belongs ------------------------------------------------------------------

    /// <summary>
    /// On an entity type the declaration had a key over its kind and its name alone, and the
    /// planner landed it once for each table of the type: the two things the model's store is for.
    /// </summary>
    [TestMethod]
    public void A_declaration_of_the_model_is_refused_on_an_entity_type()
    {
        var model = Model();
        var entity = model.FindEntityType(typeof(Thing))!;

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => entity.Declare([new TestGuard.Trigger("Name"), Touch]));

        StringAssert.Contains(error.Message, "is a declaration of the model");
        StringAssert.Contains(error.Message, "Declare it on the model.");
        Assert.AreEqual(0, Stored(entity).Count, "Nothing of the call is stored, the trigger before it included.");
        Assert.AreEqual(0, Stored(model).Count);
    }

    /// <summary>A lambda becomes SQL from an entity type's columns when the model is finalized. Held on the model it would never be stored.</summary>
    [TestMethod]
    public void A_declaration_that_holds_a_lambda_is_refused_on_the_model()
    {
        var model = Model();
        var lambda = Predicate.Of<Thing>(x => x.Name == "a", Shipped.Spelling).Template;
        Assert.IsFalse(lambda.IsBound, "The template of this test has to be a lambda that is not bound.");

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => model.Declare([German, Touch with { Body = lambda }]));

        StringAssert.Contains(error.Message, "holds a lambda");
        Assert.AreEqual(0, Stored(model).Count);

        // And where a declaration is amended into one.
        model.Declare([Touch]);
        error = Assert.ThrowsExactly<InvalidOperationException>(
            () => model.Redeclare<TestModelObject>(d => d is TestModelObject.Function f ? f with { Body = lambda } : d));
        StringAssert.Contains(error.Message, "holds a lambda");
        Assert.AreEqual(Touch, model.GetDeclarations<TestModelObject>().Single());
    }

    /// <summary>
    /// A column segment is a property path, resolved in the table a declaration lands on. A
    /// declaration of the model lands on none, so the path would name nothing: refused where it
    /// is written, whichever call made the segment (the review of #447).
    /// </summary>
    [TestMethod]
    [DataRow("a package's text with a placeholder")]
    [DataRow("SQL by hand with a placeholder")]
    [DataRow("a column segment")]
    public void A_declaration_whose_SQL_names_a_column_by_a_path_is_refused_on_the_model(string made)
    {
        var template = made switch
        {
            "a package's text with a placeholder" => SqlTemplate.FromPlaceholders("SELECT $1 || {Name}"),
            "SQL by hand with a placeholder"      => SqlTemplate.Raw("SELECT $1 || {Name}"),
            _                                     => SqlTemplate.Of([new SqlSegment.Raw("SELECT $1 || "), new SqlSegment.Column("Name")]),
        };
        Assert.IsTrue(template.IsBound, "The template of this test is segments, and no lambda.");
        Assert.IsTrue(template.Segments.Any(segment => segment is SqlSegment.Column), "The template of this test has to hold a column segment.");

        var model = Model();
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => model.Declare([German, Touch with { Body = template }]));

        StringAssert.Contains(error.Message, "names a column by the property path 'Name'");
        StringAssert.Contains(error.Message, "a declaration of the model is on none");
        Assert.AreEqual(0, Stored(model).Count, "Nothing of the call is stored, the collation before it included.");

        // Without a name too, where the key is over the content.
        error = Assert.ThrowsExactly<InvalidOperationException>(() => model.Declare([Touch with { Name = null, Body = template }]));
        StringAssert.Contains(error.Message, "names a column by the property path 'Name'");
        Assert.AreEqual(0, Stored(model).Count);

        // And where a declaration is amended into one.
        model.Declare([Touch]);
        error = Assert.ThrowsExactly<InvalidOperationException>(
            () => model.Redeclare<TestModelObject>(d => d is TestModelObject.Function f ? f with { Body = template } : d));
        StringAssert.Contains(error.Message, "names a column by the property path 'Name'");
        Assert.AreEqual(Touch, model.GetDeclarations<TestModelObject>().Single());
    }

    /// <summary>
    /// What the refusal leaves, and the way it names: SQL written by hand and a package's own
    /// text are taken, and SQL whose braces are no placeholder goes in as a segment, where
    /// nothing is read as one. It is stored and read back as it was written.
    /// </summary>
    [TestMethod]
    public void SQL_without_a_column_path_is_taken_on_the_model_also_with_braces_handed_over_as_a_segment()
    {
        var model = Model();
        var byHand = Touch;
        var ownText = Touch with { Schema = "billing", Body = SqlTemplate.FromPlaceholders("SELECT $2 || $1") };
        var braces = Touch with { Schema = "braces", Body = SqlTemplate.Of([new SqlSegment.Raw("SELECT $1 || {Name}")]) };
        Assert.IsTrue(SqlTemplate.Raw("SELECT $1 || {Name}").Segments.Any(segment => segment is SqlSegment.Column),
            "The same text through Raw has a column segment: that is the form the refusal sends away from.");

        model.Declare([byHand, ownText, braces]);

        CollectionAssert.AreEquivalent(
            new TestModelObject[] { byHand, ownText, braces },
            model.GetDeclarations<TestModelObject>().ToList());
        StringAssert.Contains(
            (string)model.FindAnnotation(Key(braces))!.Value!,
            "\"body\":[{\"raw\":\"SELECT $1 || {Name}\"}]");
        StringAssert.Contains(
            (string)model.FindAnnotation(Key(ownText))!.Value!,
            "\"body\":[\"SELECT $2 || $1\"]");
    }

    /// <summary>On an entity type a column path is what a template is for: the refusal is the model's alone.</summary>
    [TestMethod]
    public void A_column_path_on_an_entity_type_is_taken_as_before()
    {
        var model = Model();
        var entity = model.FindEntityType(typeof(Thing))!;

        entity.Declare([new OnATable(SqlTemplate.Raw("{Name} IS NOT NULL"))]);

        StringAssert.Contains((string)Stored(entity).Single().Value!, "\"sql\":[{\"col\":\"Name\"},{\"raw\":\" IS NOT NULL\"}]");
    }

    /// <summary>A declaration of an entity type that holds SQL.</summary>
    private sealed record OnATable(SqlTemplate Sql) : ISchemaObject
    {
        public string Owner => "Test.Guard";
        public string Kind => "sql";
        public string? Name => null;
        public int Epoch => 1;
        public void Write(SchemaJsonWriter writer) => writer.Template("sql", Sql);
    }

    // ---- the wiring ---------------------------------------------------------------------------------

    [TestMethod]
    public void Declaring_on_a_model_without_the_stamp_fails_at_the_declaration()
    {
        var model = Model(stamped: false);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => model.Declare([Touch]));

        StringAssert.StartsWith(error.Message, "The model declares a SchemaKit object, but UseSchemaKit() is not on this context's options");
        Assert.AreEqual(0, Stored(model).Count);
        Assert.ThrowsExactly<InvalidOperationException>(() => model.Redeclare<TestModelObject>(d => d));
    }

    [TestMethod]
    public void Declaring_an_owner_the_context_has_no_contributor_for_fails_at_the_declaration()
    {
        var builder = new ModelBuilder();
        SchemaKitModelStamp.Stamp(builder.Model, [("Test.Guard", false)]);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => builder.Model.Declare([Touch]));

        StringAssert.StartsWith(error.Message, "The model declares a 'Test.Model' object");
        Assert.AreEqual(0, Stored(builder.Model).Count);
    }

    // ---- the read model -----------------------------------------------------------------------------

    [TestMethod]
    public void The_read_model_returns_the_values_that_were_declared_in_the_order_of_their_keys()
    {
        TestModelObject[] declared = [Touch, German, Touch with { Schema = null, Epoch = 3 }, German with { Schema = null }];
        var forward = Model();
        var backward = Model();

        forward.Declare(declared);
        backward.Declare(declared.Reverse());

        var byKey = declared.OrderBy(Key, StringComparer.Ordinal).ToList();
        CollectionAssert.AreEqual(byKey, forward.GetDeclarations<TestModelObject>().ToList());
        CollectionAssert.AreEqual(byKey, backward.GetDeclarations<TestModelObject>().ToList());
    }

    /// <summary>The stamp is the one annotation of SchemaKit's a model had before, <c>CodoMetis:SchemaKit</c>: it is no declaration, of any owner.</summary>
    [TestMethod]
    public void The_stamp_is_no_declaration()
    {
        var model = Model();

        Assert.AreEqual(0, model.GetDeclarations<TestModelObject>().Count);
        Assert.IsNull(DeclarationCodec.OwnerOf(SchemaKitModelStamp.Annotation));
        Assert.IsNotNull(model.FindAnnotation(SchemaKitModelStamp.Annotation));
    }

    [TestMethod]
    public void A_declaration_is_found_by_its_schema_and_its_name()
    {
        var model = Model();
        model.Declare([Touch, Touch with { Schema = "billing" }, German, German with { Schema = null }]);

        Assert.AreEqual(Touch, model.FindDeclaration<TestModelObject>("audit", "touch"));
        Assert.AreEqual(Touch with { Schema = "billing" }, model.FindDeclaration<TestModelObject>("billing", "touch"));
        Assert.AreEqual(German with { Schema = null }, model.FindDeclaration<TestModelObject>(null, "german"));
        Assert.IsNull(model.FindDeclaration<TestModelObject>(null, "touch"), "A declaration with a schema is not the one without.");
        Assert.IsNull(model.FindDeclaration<TestModelObject>("audit", "no_such_name"));
    }

    [TestMethod]
    public void Two_overloads_of_one_name_are_not_found_as_one()
    {
        var model = Model();
        model.Declare([Touch, Touch with { Arguments = ["integer"] }]);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => model.FindDeclaration<TestModelObject>("audit", "touch"));

        StringAssert.StartsWith(error.Message, "The model has more than one Test.Model declaration named 'audit.touch'");
    }

    /// <summary>
    /// The refusal names a way to the one that was meant, and the way has to work (the review of
    /// #447): two overloads are of one kind, so "pick by kind", the advice for an entity type,
    /// picks two. The kind and the signature together are one, since a key is over both.
    /// </summary>
    [TestMethod]
    public void What_the_refusal_of_two_under_one_name_says_to_pick_by_picks_one()
    {
        var model = Model();
        var twoArguments = Touch;
        var oneArgument = Touch with { Arguments = ["integer"] };
        var collation = German with { Name = "touch" };
        model.Declare([twoArguments, oneArgument, collation]);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => model.FindDeclaration<TestModelObject>("audit", "touch"));

        StringAssert.Contains(error.Message, "Read them with GetDeclarations() and pick by kind and signature");
        Assert.IsFalse(error.Message.Contains("pick by kind.", StringComparison.Ordinal), "By the kind alone, two overloads are still two.");

        var named = model.GetDeclarations<TestModelObject>().Where(d => d.Schema == "audit" && d.Name == "touch").ToList();
        Assert.AreEqual(3, named.Count);
        Assert.AreEqual(2, named.Count(d => d.Kind == twoArguments.Kind), "The premise: the kind alone does not pick one of two overloads.");
        foreach (var meant in new TestModelObject[] { twoArguments, oneArgument, collation })
        {
            Assert.AreEqual(
                meant,
                named.Single(d => d.Kind == meant.Kind && Equals(d.Signature, meant.Signature)),
                $"The kind and the signature pick {meant.Kind} {meant.Signature}.");
        }
    }

    /// <summary>On an entity type the kind does pick one, and the message there is the one it was.</summary>
    [TestMethod]
    public void On_an_entity_type_two_under_one_name_are_two_kinds_and_the_message_says_so()
    {
        var model = Model();
        var entity = model.FindEntityType(typeof(Thing))!;
        entity.Declare([new TestGuard.Unique([new GuardKey("Name")]) { Name = "one" }, new TestGuard.Trigger("Name") { Name = "one" }]);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => entity.FindDeclaration<TestGuard>("one"));

        Assert.AreEqual(
            "'Thing' has more than one Test.Guard declaration named 'one'. Read them with GetDeclarations() and pick by kind.",
            error.Message);
        Assert.AreEqual(2, entity.GetDeclarations<TestGuard>().Where(d => d.Name == "one").Select(d => d.Kind).Distinct().Count());
    }

    // ---- Redeclare: the one replacing path ------------------------------------------------------------

    [TestMethod]
    public void Redeclare_changes_a_named_declaration_in_place()
    {
        var model = Model();
        model.Declare([Touch, German]);

        var changed = model.Redeclare<TestModelObject>(d => d is TestModelObject.Function f ? f with { Returns = "bytea" } : d);

        Assert.AreEqual(1, changed);
        Assert.AreEqual(Touch with { Returns = "bytea" }, model.FindDeclaration<TestModelObject>("audit", "touch"));
        Assert.AreEqual(2, Stored(model).Count);
        Assert.IsNotNull(model.FindAnnotation(Key(Touch)), "A named declaration keeps its key when its content changes.");
    }

    [TestMethod]
    public void Redeclare_moves_a_declaration_whose_schema_or_signature_changes_to_its_new_key()
    {
        var model = Model();
        model.Declare([Touch]);

        Assert.AreEqual(1, model.Redeclare<TestModelObject>(d => d with { Schema = "billing" }));
        Assert.AreEqual(Key(Touch with { Schema = "billing" }), Stored(model).Single().Name);

        Assert.AreEqual(1, model.Redeclare<TestModelObject>(d => ((TestModelObject.Function)d) with { Arguments = ["text"] }));
        Assert.AreEqual(Key(Touch with { Schema = "billing", Arguments = ["text"] }), Stored(model).Single().Name);

        Assert.AreEqual(0, model.Redeclare<TestModelObject>(d => d with { }));
    }

    [TestMethod]
    public void Redeclare_that_would_turn_two_declarations_into_one_is_refused_and_changes_nothing()
    {
        var model = Model();
        model.Declare([Touch, Touch with { Schema = "billing" }]);
        var before = Stored(model).Select(a => (a.Name, a.Value)).ToList();

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => model.Redeclare<TestModelObject>(d => d with { Schema = null }));

        StringAssert.StartsWith(error.Message, "Redeclare() on the model would turn two declarations into one");
        CollectionAssert.AreEqual(before, Stored(model).Select(a => (a.Name, a.Value)).ToList());
    }

    /// <summary>The declarations of an entity type and of the model are two stores: amending the one leaves the other.</summary>
    [TestMethod]
    public void Redeclare_on_the_model_leaves_an_entity_types_declarations_alone_and_the_other_way_round()
    {
        var model = Model();
        var entity = model.FindEntityType(typeof(Thing))!;
        TestGuard trigger = new TestGuard.Trigger("Name") { Name = "touch" };
        model.Declare([Touch]);
        entity.Declare([trigger]);

        model.Redeclare<TestModelObject>(d => d with { Schema = "billing" });
        entity.Redeclare<TestGuard>(d => d with { Name = "renamed" });

        Assert.AreEqual(Touch with { Schema = "billing" }, model.GetDeclarations<TestModelObject>().Single());
        Assert.AreEqual(trigger with { Name = "renamed" }, entity.GetDeclarations<TestGuard>().Single());
        Assert.AreEqual(0, entity.GetDeclarations<TestModelObject>().Count);
    }
}
