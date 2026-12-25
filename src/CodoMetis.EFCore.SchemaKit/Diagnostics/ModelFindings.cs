using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;

namespace CodoMetis.EFCore.SchemaKit;

// What the kernel refuses of the context's own model beside its names (#44, the ids and the names
// of the details confirmed by the maintainer on 2026-12-22). One id for one thing a consumer does
// about it: two refusals with one way out are one kind, and its message says which it was. That
// text is more than the properties say, so SchemaKit alone makes these, through an internal
// constructor.

public abstract partial record SchemaDiagnostic
{
    /// <summary>What stands between the values of a detail that has several.</summary>
    private const string Separator = "; ";

    /// <summary>
    /// The model declares one object twice: two declarations that are the same object in the
    /// database, so that one of them says nothing the other does not. The way out is to take one
    /// of them out. Two objects under one name are a <see cref="NameCollision" /> or
    /// <see cref="OneNameForTwoObjects" />.
    /// </summary>
    public sealed record DeclaredTwice : SchemaDiagnostic
    {
        /// <summary>The id of an object declared twice: <c>SK1003</c>.</summary>
        public const string DiagnosticId = "SK1003";

        internal DeclaredTwice(string name, string first, string second) : base(DiagnosticId) => (Name, First, Second) = (name, first, second);

        /// <summary>The object's name in the database.</summary>
        public string Name { get; }

        /// <summary>The first declaration, as the model has it.</summary>
        public string First { get; }

        /// <summary>The second.</summary>
        public string Second { get; }

        /// <inheritdoc />
        public override string Message
            => $"{Id}: The model declares the object '{Name}' twice, as {First} and as {Second}: two declarations of one object. What " +
               "tells them apart is nothing the database keeps, as when one leaves its schema unsaid and the other names the schema it " +
               "is then in. Take one of the two declarations out of the model.";

        /// <summary><c>name</c>, <c>first</c> and <c>second</c>, as the properties of the same names.</summary>
        public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["name"] = Name,
            ["first"] = First,
            ["second"] = Second,
        };
    }

    /// <summary>
    /// Two objects of the model of one owner have one name, such as two overloads of a function.
    /// The database may keep both; SchemaKit tells two objects of the model apart by their schema
    /// and their name alone. The way out is another name for one of them.
    /// </summary>
    public sealed record OneNameForTwoObjects : SchemaDiagnostic
    {
        /// <summary>The id of two objects of the model under one name: <c>SK1004</c>.</summary>
        public const string DiagnosticId = "SK1004";

        internal OneNameForTwoObjects(string name, string owner, string first, string second)
            : base(DiagnosticId) => (Name, Owner, First, Second) = (name, owner, first, second);

        /// <summary>The name both have.</summary>
        public string Name { get; }

        /// <summary>The owner both are of: <c>Pg.RowConstraintFunction</c>.</summary>
        public string Owner { get; }

        /// <summary>The first declaration, as the model has it.</summary>
        public string First { get; }

        /// <summary>The second.</summary>
        public string Second { get; }

        /// <inheritdoc />
        public override string Message
            => $"{Id}: The model declares two objects of '{Owner}' under the one name '{Name}': {First} and {Second}. SchemaKit tells two " +
               "objects of the model apart by their schema and their name, and by nothing else: two overloads of a function, or two objects " +
               "the database keeps once under a name, would be paired with each other in a migration, or one dropped while the model still " +
               "declares it. Give one of them another name, or take one out.";

        /// <summary><c>name</c>, <c>owner</c>, <c>first</c> and <c>second</c>, as the properties of the same names.</summary>
        public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["name"] = Name,
            ["owner"] = Owner,
            ["first"] = First,
            ["second"] = Second,
        };
    }

    /// <summary>
    /// Declared objects need something the model does not have: another declared object, such as
    /// the function a trigger calls, or an object of EF Core's or the provider's, such as a
    /// sequence. The way out is to add it to the model. One finding for each thing that is
    /// missing, with everything that needs it.
    /// </summary>
    public sealed record MissingDependency : SchemaDiagnostic
    {
        /// <summary>The id of something needed that the model does not have: <c>SK1005</c>.</summary>
        public const string DiagnosticId = "SK1005";

        private readonly string _text;

        internal MissingDependency(string kind, string name, ValueList<string> neededBy, string text)
            : base(DiagnosticId) => (Kind, Name, NeededBy, _text) = (kind, name, neededBy, text);

        /// <summary>
        /// What is missing: the owner of a declared object, <c>Pg.RowConstraintFunction</c>, or the
        /// kind of any other, <c>sequence</c>.
        /// </summary>
        public string Kind { get; }

        /// <summary>Its name, with its schema where it has one.</summary>
        public string Name { get; }

        /// <summary>Every declared object that needs it, as the model declares it.</summary>
        public ValueList<string> NeededBy { get; }

        /// <inheritdoc />
        public override string Message => $"{Id}: {_text}";

        /// <summary><c>kind</c>, <c>name</c> and <c>neededBy</c>, as the properties of the same names; several objects are separated by <c>; </c>.</summary>
        public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["kind"] = Kind,
            ["name"] = Name,
            ["neededBy"] = string.Join(Separator, NeededBy),
        };
    }

    /// <summary>
    /// No order creates these objects: they need each other in a circle, or one is created before
    /// the tables and needs one created after them. The way out is to take one of the needs away.
    /// </summary>
    public sealed record NoCreationOrder : SchemaDiagnostic
    {
        /// <summary>The id of objects no order creates: <c>SK1006</c>.</summary>
        public const string DiagnosticId = "SK1006";

        private readonly string _text;

        internal NoCreationOrder(ValueList<string> objects, string text) : base(DiagnosticId) => (Objects, _text) = (objects, text);

        /// <summary>The members of the circle, or the object and what it needs, as the model declares them.</summary>
        public ValueList<string> Objects { get; }

        /// <inheritdoc />
        public override string Message => $"{Id}: {_text}";

        /// <summary><c>objects</c>, as the property of the same name, separated by <c>; </c>.</summary>
        public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["objects"] = string.Join(Separator, Objects),
        };
    }

    /// <summary>
    /// A declaration on a derived entity type that belongs on a base type: the two share a table,
    /// or the declaration reads a column that is in the base type's table. An object there holds
    /// among the rows of every type of the hierarchy. The way out is to declare it on the base type.
    /// </summary>
    public sealed record BelongsToBaseType : SchemaDiagnostic
    {
        /// <summary>The id of a declaration that belongs on a base type: <c>SK1007</c>.</summary>
        public const string DiagnosticId = "SK1007";

        private readonly string _text;

        internal BelongsToBaseType(string entityType, string declaration, string baseType, string text)
            : base(DiagnosticId) => (EntityType, Declaration, BaseType, _text) = (entityType, declaration, baseType, text);

        /// <summary>The entity type the declaration is on, by the full name EF Core has for it: <c>Shop.Account</c>.</summary>
        public string EntityType { get; }

        /// <summary>The declaration, as the model has it.</summary>
        public string Declaration { get; }

        /// <summary>The base type to declare it on, by its full name as well.</summary>
        public string BaseType { get; }

        /// <inheritdoc />
        public override string Message => $"{Id}: {_text}";

        /// <summary><c>entityType</c>, <c>declaration</c> and <c>baseType</c>, as the properties of the same names.</summary>
        public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["entityType"] = EntityType,
            ["declaration"] = Declaration,
            ["baseType"] = BaseType,
        };
    }

    /// <summary>
    /// A declaration for which there is no one table: its entity type is mapped to none, or is
    /// split over several and none of them has everything the declaration reads, or nothing says
    /// which of them its hand-written SQL means. The way out is the mapping, or what the
    /// declaration reads.
    /// </summary>
    public sealed record NoSingleTable : SchemaDiagnostic
    {
        /// <summary>The id of a declaration without one table: <c>SK1008</c>.</summary>
        public const string DiagnosticId = "SK1008";

        private readonly string _text;

        internal NoSingleTable(string entityType, string declaration, ValueList<string> tables, string text)
            : base(DiagnosticId) => (EntityType, Declaration, Tables, _text) = (entityType, declaration, tables, text);

        /// <summary>The entity type the declaration is on, by the full name EF Core has for it: <c>Shop.Account</c>.</summary>
        public string EntityType { get; }

        /// <summary>The declaration, as the model has it.</summary>
        public string Declaration { get; }

        /// <summary>The tables the entity type is split over, each with its schema where the model states one, <c>s.Parcels</c>; empty when it is mapped to none.</summary>
        public ValueList<string> Tables { get; }

        /// <inheritdoc />
        public override string Message => $"{Id}: {_text}";

        /// <summary>
        /// <c>entityType</c>, <c>declaration</c> and <c>tables</c>, as the properties of the same names; several
        /// tables are separated by <c>; </c>, and the value is empty when there is none.
        /// </summary>
        public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["entityType"] = EntityType,
            ["declaration"] = Declaration,
            ["tables"] = string.Join(Separator, Tables),
        };
    }

    /// <summary>
    /// An entity type of the context's own model carries an annotation of an earlier package, such
    /// as <c>EFCore.ComplexIndexes</c> 5.x, which is read from a snapshot alone. The way out is to
    /// remove the annotation and to declare the object.
    /// </summary>
    public sealed record LegacyAnnotation : SchemaDiagnostic
    {
        /// <summary>The id of an earlier package's annotation in the model: <c>SK1009</c>.</summary>
        public const string DiagnosticId = "SK1009";

        private readonly string _text;

        internal LegacyAnnotation(string entityType, string annotation, string text)
            : base(DiagnosticId) => (EntityType, Annotation, _text) = (entityType, annotation, text);

        /// <summary>The entity type that carries it, itself or on one of its properties, by the full name EF Core has for it: <c>Shop.Account</c>.</summary>
        public string EntityType { get; }

        /// <summary>The annotation's name: <c>CustomIndex:CompositeIndexes</c>.</summary>
        public string Annotation { get; }

        /// <inheritdoc />
        public override string Message => $"{Id}: {_text}";

        /// <summary><c>entityType</c> and <c>annotation</c>, as the properties of the same names.</summary>
        public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["entityType"] = EntityType,
            ["annotation"] = Annotation,
        };
    }

    /// <summary>
    /// A name in the statement that creates a declared object is longer than the database keeps:
    /// the object's own, its table's or a column's, or one the database defines, a collation. The
    /// database refuses such a name or, on PostgreSQL, shortens it without an error, so that the
    /// object takes another name, or reads another one's.
    /// </summary>
    public sealed record NameTooLong : SchemaDiagnostic
    {
        /// <summary>The id of a name that is too long: <c>SK1010</c>.</summary>
        public const string DiagnosticId = "SK1010";

        private readonly string _text;

        internal NameTooLong(string name, int length, int limit, ValueList<string> usedBy, string text)
            : base(DiagnosticId) => (Name, Length, Limit, UsedBy, _text) = (name, length, limit, usedBy, text);

        internal NameTooLong By(ValueList<string> usedBy) => new(Name, Length, Limit, usedBy, _text);

        /// <summary>The name.</summary>
        public string Name { get; }

        /// <summary>How long it is, as the database counts: characters on SQL Server, bytes on PostgreSQL.</summary>
        public int Length { get; }

        /// <summary>The longest name the database keeps, or the model says it keeps.</summary>
        public int Limit { get; }

        /// <summary>The declared objects whose statements write the name.</summary>
        public ValueList<string> UsedBy { get; }

        /// <inheritdoc />
        public override string Message => $"{Id}: {_text}{(UsedBy.Count == 0 ? "" : $" It is written for {string.Join(Separator, UsedBy)}.")}";

        /// <summary><c>name</c>, <c>length</c>, <c>limit</c> and <c>usedBy</c>, as the properties of the same names.</summary>
        public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["name"] = Name,
            ["length"] = Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["limit"] = Limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["usedBy"] = string.Join(Separator, UsedBy),
        };
    }

    /// <summary>
    /// An object reads a member of a JSON document that has another type in the model snapshot than
    /// in the model, so that the two read it by two expressions: every migration would drop the
    /// object and create it again.
    /// </summary>
    public sealed record JsonMemberTypeNotKept : SchemaDiagnostic
    {
        /// <summary>The id of such a member: <c>SK1011</c>.</summary>
        public const string DiagnosticId = "SK1011";

        internal JsonMemberTypeNotKept(string entityType, string property, string storeType, string snapshotType, ValueList<string> usedBy)
            : base(DiagnosticId) => (EntityType, Property, StoreType, SnapshotType, UsedBy) = (entityType, property, storeType, snapshotType, usedBy);

        internal JsonMemberTypeNotKept By(ValueList<string> usedBy) => new(EntityType, Property, StoreType, SnapshotType, usedBy);

        /// <summary>The entity type, by the full name EF Core has for it: <c>Shop.Account</c>.</summary>
        public string EntityType { get; }

        /// <summary>The member, as the path of its property.</summary>
        public string Property { get; }

        /// <summary>The type the model and EF Core's queries read it as: what to state.</summary>
        public string StoreType { get; }

        /// <summary>The type the snapshot is read as.</summary>
        public string SnapshotType { get; }

        /// <summary>The declared objects that read the member.</summary>
        public ValueList<string> UsedBy { get; }

        /// <inheritdoc />
        public override string Message
            => $"{Id}: {SchemaKitStrings.JsonMemberTypeNotKept(EntityType, Property, StoreType, SnapshotType)}{(UsedBy.Count == 0 ? "" : $" It is read by {string.Join(Separator, UsedBy)}.")}";

        /// <summary>
        /// <c>entityType</c>, <c>property</c>, <c>storeType</c>, <c>snapshotType</c> and <c>usedBy</c>, as the
        /// properties of the same names; several objects are separated by <c>; </c>.
        /// </summary>
        public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["entityType"] = EntityType,
            ["property"] = Property,
            ["storeType"] = StoreType,
            ["snapshotType"] = SnapshotType,
            ["usedBy"] = string.Join(Separator, UsedBy),
        };
    }
}
