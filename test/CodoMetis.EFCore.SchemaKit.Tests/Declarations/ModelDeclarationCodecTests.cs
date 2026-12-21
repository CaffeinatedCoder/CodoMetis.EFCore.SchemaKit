using System.Text.Json.Nodes;
using CodoMetis.EFCore.SchemaKit.Declarations.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.Tests.Declarations;

/// <summary>
/// The stored form of a declaration of the model (#443): the schema and the signature are the
/// kernel's to write and to read back, as the name is, and what comes out of a snapshot as
/// another declaration is refused.
/// </summary>
[TestClass]
public sealed class ModelDeclarationCodecTests
{
    private static TestModelObject RoundTrip(TestModelObject declaration)
        => DeclarationCodec.Read<TestModelObject>(DeclarationCodec.Key(declaration), DeclarationCodec.Value(declaration));

    private static string Edit(TestModelObject declaration, Action<JsonObject> edit)
    {
        var json = JsonNode.Parse(DeclarationCodec.Value(declaration))!.AsObject();
        edit(json);
        return json.ToJsonString();
    }

    public static IEnumerable<object[]> Declarations =>
    [
        [new TestModelObject.Function(["integer", "text"], "text") { Schema = "audit", Name = "touch", Body = SqlTemplate.Raw("SELECT 1"), Replace = true }],
        [new TestModelObject.Function([], "void")],
        [new TestModelObject.Function([""], "void") { Name = "f" }],
        [new TestModelObject.Function(["a \"quoted\" \\ type", "名前\n\u2028\U0001F600"], "x") { Schema = "naïve \"schema\"\n", Name = "f\n", Epoch = 7 }],
        [new TestModelObject.Collation("de") { Name = "german" }],
        [new TestModelObject.Collation("de") { Schema = "audit" }],
        [new TestModelObject.Collation("de")],
    ];

    [TestMethod]
    [DynamicData(nameof(Declarations))]
    public void A_declaration_of_the_model_reads_back_as_the_value_it_was(TestModelObject declaration)
    {
        var read = RoundTrip(declaration);

        Assert.AreEqual(declaration, read);
        Assert.AreEqual(DeclarationCodec.Value(declaration), DeclarationCodec.Value(read), "Storing what was read must write the same text, or every Redeclare would rewrite the snapshot.");
        Assert.AreEqual(DeclarationCodec.Key(declaration), DeclarationCodec.Key(read));
    }

    /// <summary>The header is in one order, whatever a declaration has: the kind, the version, the epoch, the schema, the name, the signature.</summary>
    [TestMethod]
    public void The_kernel_writes_the_schema_before_the_name_and_the_signature_behind_it()
    {
        Assert.AreEqual(
            """{"$kind":"function","v":3,"r":2,"schema":"audit","name":"touch","signature":["integer"],"returns":"text","replace":false}""",
            DeclarationCodec.Value(new TestModelObject.Function(["integer"], "text") { Schema = "audit", Name = "touch", Epoch = 2 }));
        Assert.AreEqual(
            """{"$kind":"function","v":3,"r":1,"signature":[],"returns":"void","replace":false}""",
            DeclarationCodec.Value(new TestModelObject.Function([], "void")));
        Assert.AreEqual(
            """{"$kind":"collation","v":3,"r":1,"schema":"audit","locale":"de"}""",
            DeclarationCodec.Value(new TestModelObject.Collation("de") { Schema = "audit" }));
    }

    // ---- whose names "schema" and "signature" are ---------------------------------------------------------

    /// <summary>A declaration of the model made of one function, for the writer's own rules.</summary>
    private sealed record WrittenOnTheModel(Action<SchemaJsonWriter> Content) : IModelSchemaObject
    {
        public string Owner => "Test.Written";
        public string Kind => "written";
        public string? Schema => null;
        public string? Name => null;
        public ValueList<string>? Signature => null;
        public int Epoch => 1;
        public void Write(SchemaJsonWriter writer) => Content(writer);
    }

    /// <summary>
    /// A column is looked for in everything a declaration writes: an operational property is part
    /// of the stored value, and a nested object and an item of a list hold SQL too. The first one
    /// met is the one a refusal names.
    /// </summary>
    [TestMethod]
    public void A_column_segment_is_found_wherever_a_declaration_writes_SQL()
    {
        var column = SqlTemplate.FromPlaceholders("lower({A.B})");
        var text = SqlTemplate.Raw("SELECT 1");

        Assert.AreEqual("A.B", DeclarationCodec.ColumnOf(new WrittenOnTheModel(w => w.Template("sql", column))));
        Assert.AreEqual("A.B", DeclarationCodec.ColumnOf(new WrittenOnTheModel(w => w.OptionalTemplate("sql", column))));
        Assert.AreEqual("A.B", DeclarationCodec.ColumnOf(new WrittenOnTheModel(w => { w.String("a", "x"); w.Operational.Template("sql", column); })));
        Assert.AreEqual("A.B", DeclarationCodec.ColumnOf(new WrittenOnTheModel(w => w.Object("o", o => o.Template("sql", column)))));
        Assert.AreEqual("A.B", DeclarationCodec.ColumnOf(new WrittenOnTheModel(w => w.Array("items", [text, column], (item, sql) => item.Template("sql", sql)))));
        Assert.AreEqual("A.B", DeclarationCodec.ColumnOf(new WrittenOnTheModel(w => { w.Template("first", column); w.Template("second", SqlTemplate.FromPlaceholders("{C}")); })));

        Assert.IsNull(DeclarationCodec.ColumnOf(new WrittenOnTheModel(w => w.Template("sql", text))));
        Assert.IsNull(DeclarationCodec.ColumnOf(new WrittenOnTheModel(w => w.Template("sql", SqlTemplate.FromPlaceholders("SELECT '{A}'")))), "Inside a literal a brace is text.");
        Assert.IsNull(DeclarationCodec.ColumnOf(new WrittenOnTheModel(w => w.Template("sql", SqlTemplate.Of([new SqlSegment.Raw("{A}")])))), "A segment is what it was handed over as.");
        Assert.IsNull(DeclarationCodec.ColumnOf(new WrittenOnTheModel(w => w.String("a", "{A}"))));
    }

    /// <summary>A declaration of an entity type that has a property of its own under each of the two names, as one could before the model had declarations.</summary>
    private sealed record OnAnEntityType(string Schema, ValueList<string> Signature) : ISchemaDeclaration<OnAnEntityType>
    {
        public static string OwnerId => "Test.OnAnEntityType";
        public string Owner => OwnerId;
        public string Kind => "own";
        public string? Name { get; init; }
        public int Epoch { get; init; } = 1;

        public void Write(SchemaJsonWriter writer)
        {
            writer.String("schema", Schema);
            writer.Strings("signature", Signature);
        }

        public static OnAnEntityType Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        {
            Assert.IsNull(header.Schema, "The header of a declaration on an entity type has no schema: the property is the declaration's.");
            Assert.IsNull(header.Signature);
            return new(reader.String("schema"), reader.Strings("signature")) { Name = header.Name, Epoch = header.Epoch };
        }
    }

    [TestMethod]
    [DataRow("$kind"), DataRow("v"), DataRow("r"), DataRow("name"), DataRow("schema"), DataRow("signature")]
    public void A_declaration_of_the_model_cannot_write_a_property_the_kernel_writes(string name)
    {
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Value(new WrittenOnTheModel(w => w.String(name, "x"))));

        StringAssert.Contains(error.Message, $"wrote a property named '{name}'");

        // "$kind" is no name a declaration can write at all, and is refused as that.
        if (name != "$kind") StringAssert.Contains(error.Message, "'schema', 'name' and 'signature' are written by SchemaKit");

        // Not through the operational part either, and not in the key.
        Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Value(new WrittenOnTheModel(w => w.Operational.String(name, "x"))));
        Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Key(new WrittenOnTheModel(w => w.String(name, "x"))));
    }

    [TestMethod]
    public void A_nested_object_of_a_declaration_of_the_model_may_use_the_two_names()
        => Assert.AreEqual(
            """{"$kind":"written","v":3,"r":1,"argument":{"schema":"x","signature":"y"}}""",
            DeclarationCodec.Value(new WrittenOnTheModel(w => w.Object("argument", a => { a.String("schema", "x"); a.String("signature", "y"); }))));

    /// <summary>
    /// What a declaration on an entity type stores under the two names is its own, in the place it
    /// wrote it, and its key is over what it was over: making the names the kernel's there would
    /// have refused a declaration that was taken before.
    /// </summary>
    [TestMethod]
    public void On_an_entity_type_the_two_names_are_a_declarations_own()
    {
        var declaration = new OnAnEntityType("audit", ["integer"]) { Name = "n" };

        var value = DeclarationCodec.Value(declaration);

        Assert.AreEqual("""{"$kind":"own","v":3,"r":1,"name":"n","schema":"audit","signature":["integer"]}""", value);
        Assert.AreEqual(declaration, DeclarationCodec.Read<OnAnEntityType>("K", value));
        Assert.AreEqual(DeclarationCodec.Key(declaration), DeclarationCodec.Key(declaration with { Schema = "billing", Signature = [] }), "A named declaration's key is over its kind and its name there.");
    }

    // ---- what comes out as another declaration is refused ------------------------------------------------

    /// <summary>A reader that drops the header's schema or signature would store another declaration, under another key, the next time.</summary>
    private sealed record Forgetful(string? Schema, ValueList<string>? Signature) : ISchemaDeclaration<Forgetful>, IModelSchemaObject
    {
        public static string OwnerId => "Test.Forgetful";
        public string Owner => OwnerId;
        public string Kind => "forgetful";
        public string? Name => "f";
        public int Epoch => 1;
        public bool KeepSchema { get; init; }
        public void Write(SchemaJsonWriter writer) => writer.Boolean("keepSchema", KeepSchema);

        public static Forgetful Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        {
            var keepSchema = reader.Boolean("keepSchema");
            return new(keepSchema ? header.Schema : null, keepSchema ? null : header.Signature) { KeepSchema = keepSchema };
        }
    }

    [TestMethod]
    public void A_reader_that_loses_the_schema_or_the_signature_is_refused()
    {
        foreach (var kept in new[] { new Forgetful("audit", null) { KeepSchema = true }, new Forgetful(null, ["integer"]) })
            Assert.AreEqual(kept, DeclarationCodec.Read<Forgetful>("K", DeclarationCodec.Value(kept)));

        foreach (var lost in new[] { new Forgetful("audit", null), new Forgetful(null, ["integer"]) { KeepSchema = true }, new Forgetful(null, []) { KeepSchema = true } })
        {
            var error = Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<Forgetful>("K", DeclarationCodec.Value(lost)));
            StringAssert.Contains(error.Message, "is not the one that was stored");
        }
    }

    [TestMethod]
    public void A_schema_that_is_empty_and_a_signature_with_a_null_are_refused()
    {
        var collation = new TestModelObject.Collation("de") { Name = "german" };

        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Key(collation with { Schema = "" })).Message,
            "has an empty schema");
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Value(new TestModelObject.Function([null!], "void"))).Message,
            "a null in its signature");

        // A stored value cannot hold either: it is read into a declaration, and written again.
        var function = new TestModelObject.Function(["integer"], "void") { Schema = "audit", Name = "f" };
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestModelObject>("K", Edit(function, json => json["schema"] = ""))).Message,
            "has an empty schema");
    }

    [TestMethod]
    public void A_stored_schema_or_signature_of_another_shape_is_refused()
    {
        var function = new TestModelObject.Function(["integer"], "void") { Schema = "audit", Name = "f" };

        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestModelObject>("K", Edit(function, json => json["schema"] = 1))).Message,
            "'schema' that is not a string");
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestModelObject>("K", Edit(function, json => json["signature"] = "integer"))).Message,
            "'signature' that is not a list");
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => DeclarationCodec.Read<TestModelObject>("K", Edit(function, json => json["signature"] = new JsonArray(1)))).Message,
            "'signature' that is not a list of strings");
    }

    /// <summary>A stored value edited by hand reads as what it now says, which is another declaration with another key: nothing reads the schema it had.</summary>
    [TestMethod]
    public void A_stored_value_says_its_schema_and_its_signature_itself()
    {
        var function = new TestModelObject.Function(["integer"], "void") { Schema = "audit", Name = "f" };

        Assert.AreEqual(function with { Schema = null }, DeclarationCodec.Read<TestModelObject>("K", Edit(function, json => json.Remove("schema"))));
        Assert.AreEqual(function with { Schema = "billing" }, DeclarationCodec.Read<TestModelObject>("K", Edit(function, json => json["schema"] = "billing")));
        Assert.AreEqual(function with { Arguments = [] }, DeclarationCodec.Read<TestModelObject>("K", Edit(function, json => json["signature"] = new JsonArray())));
    }
}
