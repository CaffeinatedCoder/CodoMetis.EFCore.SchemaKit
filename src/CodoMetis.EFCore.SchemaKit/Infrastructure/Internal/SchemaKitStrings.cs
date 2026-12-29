using System.Globalization;
using System.Numerics;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;

namespace CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;

/// <summary>
/// SchemaKit's messages. Each names what is wrong, what would have happened without the refusal,
/// and what fixes it.
/// </summary>
internal static class SchemaKitStrings
{
    public static string NotWired(string declaring)
        => $"{declaring} declares a SchemaKit object, but UseSchemaKit() is not on this context's options. " +
           "Without it the declaration would be left out of migrations and of EnsureCreated() without an error. " +
           "Add UseSchemaKit() where the context's options are built, including in an IDesignTimeDbContextFactory." + OnAnotherProvider;

    // The provider is the consumer's to name: the kernel knows none.
    private const string OnAnotherProvider =
        " If the model is used on more than one database and these objects are for one of them, declare them inside a check of " +
        "the context's provider in OnModelCreating, with the method that provider's EF Core package has on Database, named Is… " +
        "as its registration is named Use….";

    public static string NotWiredForOwner(string declaring, string owner, Type declaration, string package)
        => $"{declaring} declares a '{owner}' object ({declaration.Name}), and this context's options do not register what " +
           $"renders it: UseSchemaKit() is there, the registration of {package} is not. No migration could be scaffolded " +
           $"or applied from this model. Call the UseSchemaKit() of {package} on its provider's builder, inside the " +
           "provider's Use…() call, in place of UseSchemaKit() on the context's own builder; with " +
           "UseInternalServiceProvider(), add that package's AddEntityFrameworkSchemaKit…() to the collection as well." + OnAnotherProvider;

    public static string MixedVersions(string package, string packageVersion, string kernel, string kernelVersion)
        => $"{package} {packageVersion} is loaded beside {kernel} {kernelVersion}. A SchemaKit package works with the kernel " +
           "of its own version only: with another, the first call into a member that differs fails with a " +
           $"MissingMethodException. Reference {package} and {kernel} at one version; a direct reference to {kernel} " +
           "is not needed, since the package brings it.";

    public static string DisplacedByReplaceService(Type service, Type replacement)
        => $"ReplaceService<{service.Name}, {replacement.Name}>() was called after UseSchemaKit() and displaced it: " +
           "EF Core keeps one replacement per service. SchemaKit declarations would be left out of migrations without an error. " +
           "Call UseSchemaKit() last; it keeps an earlier replacement as its inner service.";

    public static string NotOutermost(Type service, Type actual)
        => $"{service.Name} is '{actual.FullName}', not SchemaKit's. SchemaKit declarations would be left out of " +
           "migrations without an error. Register the other package before SchemaKit, which keeps it as its inner " +
           "service: before UseSchemaKit() on the options, or before AddEntityFrameworkSchemaKit() in a service " +
           "collection passed to UseInternalServiceProvider().";

    public static string SingletonBehind(Type service)
        => $"Another package registers {service.Name} as a singleton behind SchemaKit. EF Core then makes one of SchemaKit's " +
           "for all contexts, and it needs the context it is asked for. " + ProviderThenOtherThenSchemaKit;

    public static string OnlyKeyedRegistrations(Type service)
        => $"No {service.Name} is registered for SchemaKit to wrap. Another package registers one under a key ahead of the " +
           "provider, and EF Core's provider then adds none of its own. " + ProviderThenOtherThenSchemaKit;

    // One order for both: ahead of the provider a keyed one keeps the provider's away, behind SchemaKit
    // a singleton makes SchemaKit's one.
    private const string ProviderThenOtherThenSchemaKit =
        "Make the calls in this order: the provider's Use…(), the other package's, then UseSchemaKit(), which for a provider's " +
        "SchemaKit package is a second Use…() of the provider with UseSchemaKit() inside. In a service collection passed to " +
        "UseInternalServiceProvider(): AddEntityFramework…(), the other package's, AddEntityFrameworkSchemaKit…().";

    public const string InternalServiceProviderWithoutPlugin =
        "UseSchemaKit() is on the options, and the service provider passed to UseInternalServiceProvider() has SchemaKit's " +
        "services without its IConventionSetPlugin: it was replaced or removed after AddEntityFrameworkSchemaKit(). SchemaKit " +
        "declarations could be left out of migrations without an error. Add another IConventionSetPlugin beside it, with " +
        "services.AddScoped<IConventionSetPlugin, …>(), and remove none.";

    public const string InternalServiceProviderWithoutServices =
        "UseSchemaKit() is on the options, but the service provider passed to UseInternalServiceProvider() has no " +
        "SchemaKit services. Call AddEntityFrameworkSchemaKit() on its collection, after the provider's AddEntityFramework…().";

    public static string NoInnerRegistration(Type service)
        => $"No {service.Name} is registered for SchemaKit to wrap. Call UseSchemaKit() on options that configure a " +
           "relational provider, or AddEntityFrameworkSchemaKit() after the provider's AddEntityFramework…().";

    public static string IdentifierTooLong(string name, int length, int limit)
        => $"The name '{name}' is {length} long and this database keeps {limit}. A longer name is refused or, on " +
           "PostgreSQL, shortened without an error, so that two names can become one. Give the object a shorter name.";

    public static string NotABareName(string name)
        => $"'{name}' cannot be written into a statement without delimiters: only a name of ASCII letters, digits and " +
           "underscores that begins with no digit is written bare.";

    public static string NotAnOperator(string token)
        => $"'{token}' is not an operator: an operator is one to 63 of + - * / < > = ~ ! @ # % ^ & | ` ? and contains no comment start.";

    public static string NothingEnsures(BaseObject needed)
        => $"A declared object needs {needed}, and the dialect in use has no statement that brings one. A provider's SchemaKit " +
           "package has the dialect that knows its database's objects.";

    public static string NeedsWhatNothingBrings(IReadOnlyList<string> neededBy, BaseObject needed)
        => $"{Needing(neededBy)} {needed}, and nothing brings it: the model does not have it, and the dialect in use does not " +
           $"create it. The object would be created without it, or left behind when it changes. " +
           (ReferenceEquals(needed.Kind, BaseObjectKinds.Schema)
               ? "A schema is in the model with a table, a view or a sequence of EF Core's in it: map one into it. "
               : $"Add the {needed.Kind} to the model. ") +
           "If this is a kind of object only a provider's SchemaKit package knows, register that package.";

    public const string NoStringMapping = "The provider maps no string type, so SchemaKit cannot write a string literal.";

    public const string EmptyStatement = "A statement with no text was added.";

    public static string StatementHasTerminator(string statement, string terminator)
        => $"The statement already ends with '{terminator}': {statement} SchemaKit appends the provider's statement " +
           "terminator to every statement; remove it from the text.";

    public static string DropIfExists(string statement)
        => $"The statement drops with IF EXISTS: {statement} SchemaKit never does: a drop that cannot fail hides an " +
           "object that is already gone, which means the database and the model snapshot disagree. Drop it by name.";

    public static string LegacyPackageReferenced(string assembly, string designTimeServices)
        => $"'{assembly}' still references the EFCore.ComplexIndexes packages: it carries a design-time services " +
           $"reference to '{designTimeServices}'. At design time that would put the 5.x differ in front of SchemaKit's, " +
           "and SchemaKit declarations would be left out of migrations without an error. Remove the " +
           "EFCore.ComplexIndexes, EFCore.ComplexIndexes.PostgreSQL and EFCore.ComplexIndexes.SqlServer package " +
           "references; SchemaKit reads their snapshots and migrations.";

    // ---- declarations ---------------------------------------------------------------------------

    // "declaring" is where it is declared, as a sentence begins with it: an entity type's name in quotes, or "The model".
    public static string DeclaredTwice(string declaring, string first, string second)
        => $"{declaring} declares the same schema object twice: {first} and {second}. One would replace the other " +
           "without an error and the database would hold one object where the model declares two. Give them different " +
           "names, or remove one.";

    public static string AlreadyDeclared(string declaring, string declaration)
        => $"{declaring} already declares {declaration}. Declare() never replaces a declaration: the first would be " +
           "gone without an error. Use Redeclare() to change the one that is there.";

    public static string RedeclaredOntoOneKey(string declaring, string first, string second)
        => $"Redeclare() on {declaring} would turn two declarations into one: {first} and {second}. Nothing was changed.";

    public static string AmendReturnedNull(string declaring)
        => $"The function passed to Redeclare() on {declaring} returned null. Return the declaration itself to leave it as it is.";

    public static string NameIsAmbiguous(string declaring, string owner, string name)
        => $"{declaring} has more than one {owner} declaration named '{name}'. Read them with GetDeclarations() and pick by kind.";

    // On an entity type the kind picks one: a key there is over a kind and a name. On the model two
    // of one kind share a schema and a name when their signatures differ, so the kind alone does not.
    public static string ModelNameIsAmbiguous(string owner, string name)
        => $"The model has more than one {owner} declaration named '{name}': two kinds may share a schema and a name, and so may two " +
           "signatures of one kind. Read them with GetDeclarations() and pick by kind and signature, which together name one.";

    public static string InvalidOwner(Type type, string? owner)
        => $"'{type.FullName}' has the owner '{owner}'. An owner is the middle part of an annotation key, " +
           "CodoMetis:{Owner}:{hash}: it is not empty and holds no colon and no white space.";

    public static string ReservedOwner(Type type, string owner)
        => $"'{type.FullName}' has the owner '{owner}', without a prefix. An owner is {{Prefix}}.{{Name}}, with a prefix of the package's " +
           "own, such as 'Acme.View': a name without one is kept for a declaration that every provider's SchemaKit package can " +
           "render, and there is none yet.";

    public static string DeclarationWithoutKind(Type type)
        => $"A declaration of type '{type.FullName}' has no kind. The kind names the case of the union in the model snapshot.";

    public static string InvalidKind(Type type, string kind)
        => $"A declaration of type '{type.FullName}' has the kind '{kind}'. A kind holds no white space and no control " +
           "character: a declaration's key is over its kind and its name, with a line break between the two.";

    public static string EmptyDeclarationName(string owner, string kind)
        => $"A {owner} {kind} declaration has an empty name. Leave the name null for a default name.";

    public static string InvalidEpoch(string owner, string kind, int epoch)
        => $"A {owner} {kind} declaration has the resolution epoch {epoch}. Epochs start at 1.";

    public static string ReservedPropertyName(string name, bool ofTheModel)
        => ofTheModel
            ? $"A declaration of the model wrote a property named '{name}'. '$kind', 'v', 'r', 'schema', 'name' and 'signature' are written by SchemaKit, " +
              "from the declaration's Schema, Name and Signature."
            : $"A declaration wrote a property named '{name}'. '$kind', 'v', 'r' and 'name' are written by SchemaKit.";

    public static string EmptyDeclarationSchema(string owner, string kind)
        => $"A {owner} {kind} declaration has an empty schema. Leave the schema null for an object without one.";

    public static string NullInSignature(string owner, string kind)
        => $"A {owner} {kind} declaration has a null in its signature. A signature is the text that tells the object from another of its name, part by part.";

    public static string DeclaredOnAnEntityType(string entityType, string declaration, Type type)
        => $"'{entityType}' declares {declaration}, and {type.Name} is a declaration of the model: its object belongs to a schema or to the " +
           "database, and to no table. On an entity type it would be stored without its schema and created once for each table the type is " +
           "mapped to. Declare it on the model.";

    public static string LambdaOnTheModel(string declaration)
        => $"The model declares {declaration}, which holds a lambda. A lambda becomes SQL from an entity type's properties and columns when " +
           "the model is finalized, and a declaration of the model is on none. Write the SQL itself.";

    public static string ColumnOnTheModel(string declaration, string path)
        => $"The model declares {declaration}, whose SQL names a column by the property path '{path}'. A path is resolved to a column in the " +
           "table of the entity type a declaration is on, and a declaration of the model is on none. Name the column in the SQL itself. " +
           "SQL whose braces are no placeholder is handed over as a segment, SqlTemplate.Of with a SqlSegment.Raw, where nothing is read as one.";

    public static string StoredColumnOnTheModel(string declaration, string path)
        => $"The model carries {declaration}, whose SQL names a column by the property path '{path}'. A path is resolved to a column in the " +
           "table of the entity type a declaration is on, and a declaration of the model is on none, so nothing could write its statement. " +
           "No declaration API stores one there: it was written by hand, as in a snapshot edited by hand. Name the column in the SQL " +
           "itself, or take the declaration off the model.";

    public static string InvalidPropertyName(string name)
        => $"A declaration wrote a property named '{name}'. A property name is made of ASCII letters, digits and '_': " +
           "those are written the same by every runtime, and the declaration's key is a hash over what is written.";

    public static string TextIsNotUnicode(string property, int index)
        => $"The text written for the property '{property}' is not well-formed UTF-16: the character at index {index} is half of a " +
           "surrogate pair. It cannot be stored as it is, and replacing it would store another declaration.";

    public static string PropertyWrittenTwice(string name)
        => $"A declaration wrote the property '{name}' twice in one object. A reader would see one of the two values.";

    public static string DeclarationNotJson(string key)
        => $"The annotation '{key}' is not a SchemaKit declaration: its value is not a JSON object. The model snapshot " +
           "was edited, or written by something else.";

    /// <param name="key">The annotation.</param>
    /// <param name="found">The version as it is stored, or "none".</param>
    /// <param name="version">The version when it is a whole number written as its digits, however large.</param>
    /// <param name="known">The version this package reads.</param>
    public static string UnknownFormatVersion(string key, string found, BigInteger? version, int known)
        => $"The annotation '{key}' has the format version {found}; this version of SchemaKit reads {known}. " + version switch
        {
            null => "A format version is a whole number, written as its digits: the snapshot was edited by hand or is damaged.",
            var higher when higher > known => "The snapshot was written by a newer SchemaKit: reading it as the older format would resolve it wrongly. Update the package.",
            var preview when preview == 2 =>
                "That is the format of 11.0.0-preview.1, which this version does not read: it kept SQL as one string, and what a " +
                "string leaves out cannot be read back. Take each database that has the migrations that hold it back to the migration before them, " +
                "'dotnet ef database update <migration>', while the project still references that version. Then delete the files of those migrations, " +
                "put the model snapshot back as it was before them, or delete it where they were the first, and scaffold them again with this version: " +
                "'dotnet ef migrations remove' reads the snapshot too, and is refused as this is.",
            _ => "That is an older format, which this version does not read: reading it as the newer one would resolve it wrongly.",
        };

    public static string DeclarationPropertyTwice(string path, string name)
        => $"The declaration '{path}' has the property '{name}' twice. SchemaKit writes a property once, and taking " +
           "either value would be a guess: the model snapshot was edited by hand or is damaged.";

    public static string DeclarationPropertyMissing(string path, string name)
        => $"The declaration '{path}' has no '{name}'. SchemaKit does not assume a value for a property that was not " +
           "written; the snapshot was edited, or written by another version of the package that owns the declaration.";

    public static string DeclarationPropertyMalformed(string path, string name, string expected)
        => $"The declaration '{path}' has a '{name}' that is not {expected}.";

    public static string DeclarationPropertyNotRead(string path, string name)
        => $"The declaration '{path}' has a property '{name}' that the package owning it does not read. It was written " +
           "by a newer version of that package; dropping it would change the object without an error. Update the package.";

    public static string ReadReturnedNull(Type declaration, string key)
        => $"{declaration.Name}.Read returned null for the annotation '{key}'.";

    public static string ReadLostTheHeader(Type declaration, string key)
        => $"{declaration.Name}.Read built a declaration for the annotation '{key}' whose kind, name or epoch is not the " +
           "one that was stored. Stored again, it would be another declaration.";

    public static string ReadChangedTheDeclaration(Type declaration, string key, string stored, string rewritten)
        => $"{declaration.Name}.Read built a declaration for the annotation '{key}' that is not the one that was stored. " +
           $"Stored: {stored}. What it read writes: {rewritten}. Read must keep every property it takes from the reader.";

    // ---- resolution ------------------------------------------------------------------------------

    public static string SegmentNotAPropertyPath(string path)
        => $"'{path}' is not a property path. A path is property names separated by dots, such as 'Address.City'.";

    public static string NoMappingForLiteral(string entity, string path)
        => $"A value compared with '{path}' on {entity} cannot be written: the provider has no mapping for the property that writes a literal.";

    public static string LiteralRefusedByMapping(string entity, string path, string reason)
        => $"A value compared with '{path}' on {entity} cannot be written as that column stores it: {reason}";

    public static string NoOrderThatLasts(string entity, string path, Type collection, Type ordered)
        => $"'{path}' on {entity} is compared with what {Article(TypeName(collection))} {TypeName(collection)} holds, in the order of hash codes. Those are not known to be the same in every process: .NET makes " +
           "a string's anew in each. So the declaration could be another one at each build, and the next migration would drop its object and create it again. Sql.Unchecked changes nothing about that. " +
           $"Use a {TypeName(ordered)} in its place, and for the property where its type holds none, and fill it in an order of your own: a copy has the order of what it was copied from. " +
           $"Or write the comparison as SQL with the property's path, Sql.Raw<bool>(\"{{{path}}} = …\").";

    public static string ReadThroughAnotherMember(string lambda, string member, string entityType)
        => $"The lambda '{lambda}' reads {member}, which {entityType} implements otherwise than as its own public property of that " +
           $"name: the declaration would read another property of {entityType}, or none. Declare it on {entityType} itself, " +
           "with a lambda over that type.";

    public static string LambdaForAnotherType(string lambda, string parameterType, string entityType)
        => $"The lambda '{lambda}' is written for {parameterType}, and its declaration is on {entityType}, which is no " +
           $"{parameterType}: each member the lambda reads would be read on {entityType} by its name, another property of " +
           $"{entityType} or none. Write the lambda over {entityType}, a type it derives from, an interface it implements, or object.";

    public static string NeedsTheModel(string lambda)
        => $"The lambda '{lambda}' compares a property with a value only the model can write: an enum, or a value of a type with no " +
           "literal of its own. It becomes SQL when its model is finalized.";

    public static string OrderOfConverted(object comparison, string path)
        => $"The comparison '{comparison}' orders by '{path}', which is stored through a value converter: what is stored may order otherwise " +
           $"than the property does. Write the order of what is stored as SQL with the property's path, Sql.Raw<bool>(\"… {{{path}}} …\").";

    public static string EqualityOfDifferentlyStored(object comparison, string left, string right)
        => $"The comparison '{comparison}' compares '{left}' with '{right}', which are stored differently: through two value converters, or one " +
           "of them through a converter and the other as it is. Equal values can be stored as different ones, and the condition would compare " +
           $"what is stored. Write the comparison of what is stored as SQL with the properties' paths, Sql.Raw<bool>(\"… {{{left}}} … {{{right}}} …\").";

    public static string DeclaredTwice(string first, string second, QualifiedName name)
        => $"The model declares the object '{name}' twice, as {first} and as {second}: one object under two annotations. Each would be " +
           "compared on its own, and the one left over dropped while the other still declares the object. A model snapshot holds this after a " +
           "merge that kept both of two branches' declarations: delete one of the two annotations from the snapshot.";


    public static string ValueBesideConverted(object node, string path)
        => $"'{node}' writes a value beside '{path}', which is stored through a value converter: only a value compared with the property itself is " +
           "written as the column stores it, and this one would be compared with the stored column as it is in C#. Compare the property with the value " +
           $"directly, or write the expression over what is stored as SQL with the property's path, Sql.Raw<bool>(\"… {{{path}}} …\").";

    public static string OwnOperatorBesideAnotherType(object node, string path, object value, Type type, Type owner)
        => $"'{node}' compares '{path}' with {Written(value)}, which is no {TypeName(type)}, by an operator of {TypeName(owner)}'s own. What that operator calls equal " +
           "only its code says, and the column would be compared with the one value: an == that passes over case is true of more rows than the declaration would " +
           // The operator may be the value's type's, and for BigInteger's beside a long EF Core does have a query.
           $"cover. {(owner == type ? "EF Core has no query for it either. " : "")}Compare the property with a value of its own type{(owner == type ? $" (x.{path} == new {TypeName(type)}(…))" : "")}, or write the comparison of " +
           $"what is stored as SQL with the property's path, Sql.Raw<bool>(\"{{{path}}} = …\").";

    public static string ColumnsNotCompared(object node, string entityType, string reason)
        => $"'{node}' on {entityType} puts two columns beside each other that the database does not compare as C# does. {reason}";

    private static string? Written(object value) => value is string ? $"\"{value}\"" : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);

    public static string NoValueOfTheConverted(object node, string path, object value, Type type, bool stated)
        => $"'{node}' compares '{path}' with {Written(value)}, " +
           $"which is no value of the type {TypeName(type)}, and '{path}' is stored through a value converter{(stated ? "" : $", which your provider or a library has for a {TypeName(type)}")}: nothing writes the value as the column stores it, and " +
           "as it is the database would read it as what the converter wrote. Compare the property with a value of its own type, or write the comparison of " +
           $"what is stored as SQL with the property's path, Sql.Raw<bool>(\"{{{path}}} = …\").";

    public static string ConvertedInsideAnExpression(object node, string path)
        => $"'{node}' reads '{path}' inside an expression, and '{path}' is stored through a value converter: the column holds what the converter " +
           "writes, and the rest of the expression is in C#'s terms, so the condition would hold for other rows than the lambda. Compare the property " +
           "by itself, with a value or with a property stored through the same converter, or write the expression over what is stored as SQL with the " +
           $"property's path, Sql.Raw<bool>(\"… {{{path}}} …\").";

    public static string ConvertedInsideAKey(object node, string path)
        => $"The key '{node}' reads '{path}' inside an expression, and '{path}' is stored through a value converter: the column holds what the " +
           "converter writes, and the rest of the expression is in C#'s terms, so the key would have another value than the lambda, and a unique index " +
           "would compare those. Name the property by itself, or a ?? of properties stored through one converter, or write the key over what is stored " +
           $"as SQL with the property's path, Sql.Raw<T>(\"… {{{path}}} …\").";

    public static string KeyReadsNothing(object lambda, object endedBy)
        => $"The key '{lambda}' has one value for every row: a ?? ends at its first operand that is not null, which is {endedBy}, and the property behind " +
           "it is never read. By itself such a key serves no query, and under a unique index it lets one row into the table. Drop the value in front of the " +
           "property, or write it behind the property (x.Nick ?? \"none\"). If one value for every row is meant, write a value alone (x => 1).";

    public static string ModelChangedAfterBinding(string entity, string declaration, string? stored, string now)
        => $"The model changed after the declaration {declaration} on {entity} was bound: a convention that runs after SchemaKit's changed a " +
           $"column's nullability or a property's conversion. Stored: {stored}. Bound on the finalized model: {now}.";

    public static string DeclaredAfterBinding(string within, string declaration)
        => $"The declaration {declaration} on {within} has a lambda, and the convention that declares it runs when the model is finalized, after " +
           "SchemaKit made SQL of the model's lambdas: this one would stay a lambda. Declare it at the end of OnModelCreating, in a loop over the " +
           "entity types. An entity type that only a convention adds is not in the model by then: add it in OnModelCreating as well.";

    public static string RedeclaredAfterBinding(string within, string declaration)
        => $"The declaration {declaration} on {within} was declared with a lambda or gets one here, and the convention that changes it runs when " +
           "the model is finalized, after SchemaKit made SQL of the model's lambdas. Change it at the end of OnModelCreating, in a loop over the entity types.";

    public static string TemplateNotBound(string template)
        => $"The SQL of '{template}' is not there yet: a lambda becomes SQL when its model is finalized. Read the declaration from the " +
           "finalized model, or compare and combine it as it is.";

    public static string DeclarationNotBound(string declaration)
        => $"The declaration {declaration} holds a lambda that is not bound, and its stored form was asked for. That is a defect in SchemaKit.";

    public static string BoundToOneKey(string entity, string first, string second)
        => $"Two declarations on {entity} are one object: {first} and {second} were written differently and are the same once their " +
           "lambdas are SQL. Remove one of them; a declaration never replaces another.";

    public const string TemplateWithoutSegments = "SQL in a declaration has at least one segment.";

    public static string NotAPropertyPath(string entity, string path)
        => $"'{path}' on {entity} is not a property path. A path is property names separated by dots, such as 'Address.City'.";

    public static string PathNamesTheDeclaringType(string entity, string path, string name)
        => $"The path '{path}' on {entity} names the type '{name}', which is the entity type the declaration is on. Write the " +
           "path without it: a type in parentheses names a derived type that shares the table.";

    public static string PathNamesNoDerivedType(string entity, string path, string name)
        => $"The path '{path}' on {entity} names the type '{name}', which is no entity type derived from {entity}. A type in " +
           "parentheses names a derived type that shares the table, by its full name as EF Core names it.";

    public static string PathNamesATypeOfAnotherTable(string entity, string path, string derived)
        => $"The path '{path}' on {entity} names {derived}, which has a table of its own, so its column is not in the table " +
           $"of {entity}. Declare the object on {derived}, the type that owns that table.";

    public static string PathNotFound(string entity, string path, string segment, string type)
        => $"The path '{path}' on {entity} cannot be resolved: '{type}' has no property '{segment}'. A path goes through " +
           "complex properties to a mapped property; a navigation is another table and cannot be part of one.";

    public static string PathEndsOnComplexProperty(string entity, string path, Resolution.Internal.PropertyPaths.NullTestAdvice? nullTest = null)
        => $"The path '{path}' on {entity} ends on a complex property, which is several columns. Name one of its properties." + nullTest switch
        {
            Resolution.Internal.PropertyPaths.NullTestAdvice.Member member =>
                $" To ask whether it is null, test the member EF Core's own query tests for that: {member.Access} != null where it " +
                $"has a value, and {member.Access} == null where it is null.",
            Resolution.Internal.PropertyPaths.NullTestAdvice.Discriminator discriminator =>
                " To ask whether it is null, test its discriminator, which EF Core's own query tests for that and no lambda names: " +
                $"Sql.Raw<bool>(\"{{{discriminator.Path}}} IS NOT NULL\") where it has a value, and " +
                $"Sql.Raw<bool>(\"{{{discriminator.Path}}} IS NULL\") where it is null.",
            _ => "",
        };

    public static string PathEndsOnDocument(string entity, string path)
        => $"The path '{path}' on {entity} ends on a JSON document, or on an object or a collection inside one, which has no value " +
           "a condition can compare or order. In a condition a document is asked whether it is null alone; compare one of its members.";

    public static string NullTestInsideDocument(string entity, string path, string document)
        => $"The path '{path}' on {entity} ends on an object or a collection inside the JSON document '{document}', and whether it " +
           "is null cannot be asked in a condition. A dialect writes such a member as JSON, where EF Core's query on PostgreSQL " +
           "reads it as text ('->' against '->>'), and a member that holds JSON null is no SQL NULL as JSON: the condition would " +
           "hold for other rows than the query's. A null test on the document itself is taken.";

    public static string PathPastScalar(string entity, string path, string property, string member)
        => $"The path '{path}' on {entity} goes past the property '{property}' to '{member}'. That resolves to the property's " +
           $"column only when '{property}' has a value converter that stores exactly that member, as " +
           $"HasConversion(x => x.{member}, …) does: otherwise the object would be built on the whole column while the " +
           "declaration names a part of it.";

    public static string PathPastConverterWithoutMember(string entity, string path, string property, string member, string propertyPath)
        => $"The path '{path}' on {entity} goes past the property '{property}' to '{member}'. That resolves to the property's " +
           $"column only when the value converter of '{property}' is written as that member, as HasConversion(x => x.{member}, …) " +
           "is. This converter is written otherwise, as one a library generates may be, and nothing in it says which member the " +
           "column holds: the object would be built on the whole column while the declaration names a part of it. Where the " +
           $"column holds exactly '{member}', name the property and not its member: x.{propertyPath} where the member stands by " +
           $"itself, x.{propertyPath} compared by == or != with a value of the property's own type, and for anything else SQL " +
           $"with the property's path, Sql.Raw<T>(\"… {{{propertyPath}}} …\").";

    public static string PathPastConvertedMember(string entity, string path, string property, string member, string propertyPath, Type from, Type to)
        => $"The path '{path}' on {entity} goes past the property '{property}' to '{member}'. That resolves to the property's " +
           $"column only when the column holds that member, and the value converter of '{property}' stores it converted from " +
           $"{TypeName(from)} to {TypeName(to)}, which does not keep every value: a value compared with the member would be " +
           "written as it is and compared with what the conversion left of the member, as 2.5 with a column that holds 2. The " +
           "member is the column under a conversion to Nullable<T>, from an integer type to a wider one or to decimal, and of " +
           $"an enum to its number. Name the property and not its member: x.{propertyPath} where the member stands by itself, " +
           $"x.{propertyPath} compared by == or != with a value of the property's own type, which is written as the column " +
           $"stores it, and for anything else SQL with the property's path, Sql.Raw<T>(\"… {{{propertyPath}}} …\").";

    public static string NoJsonMembers(string container, string member)
        => $"'{member}' is a member of the JSON document in the column '{container}'. What a member is in SQL is the provider's to " +
           "say, as its queries write it, and no SchemaKit package for this provider says it.";

    public static string PathThroughCollection(string entity, string path, string segment)
        => $"The path '{path}' on {entity} goes through '{segment}', which is a collection. A member of one of its elements " +
           "has no single value in a row: the collection as a whole can be named, and nothing inside it.";

    public static string JsonMemberTypeNotKept(string entity, string path, string storeType, string snapshotType)
        => $"The path '{path}' on {entity} names a member of a JSON document whose type the model snapshot does not keep. EF Core's queries read it as " +
           $"{storeType}, and the snapshot holds it as {snapshotType}, so every migration would drop the object that " +
           $"reads the member and create it again. State the type on the member, HasColumnType(\"{storeType}\").";

    public static string JsonMemberStatesACollation(string entity, string path, string collation)
        => $"The path '{path}' on {entity} names a member of a JSON document whose collation is stated with UseCollation('{collation}'). " +
           "A member has no column of its own, so the database holds no collation for it, and what the model states would not be " +
           "what the database compares by. Take UseCollation off the member, or write the collation into SQL with the member's path.";

    public static string JsonMemberWithoutAMapping(string entity, string path)
        => $"The path '{path}' on {entity} names a member of a JSON document that has no type mapping in this model.";

    public static string NotAStoreType(string storeType)
        => $"'{storeType}' cannot be written into a statement as a store type: only a type name of plain words, with numbers " +
           "in parentheses where it has them, or a name in double quotes, each with its schema in front where it has one. Write the expression that needs it as SQL by hand.";

    public static string PathHasNoColumn(string entity, string path, string table)
        => $"The path '{path}' on {entity} has no column in the table '{table}'.";

    public static string ReadsAnInheritedColumn(string entity, string declaration, string path, string owner)
        => $"{entity} declares {declaration}, which reads '{path}'. {entity} inherits that property from {owner}, and its column is " +
           $"in the table of {owner}, not in the table of {entity}. An object there holds among the rows of every type of the " +
           $"hierarchy: declare it on {owner}.";

    public static string ReadsColumnsOfSeveralFragments(string entity, string declaration, string tables)
        => $"{entity} declares {declaration}, and {entity} is split over the tables {tables}. No one of them has a column for " +
           "everything the declaration reads, and an object is in one table. Map the properties it reads to the same table.";

    public static string HandWrittenSqlOnASplitEntity(string entity, string declaration, string tables)
        => $"{entity} declares {declaration} with SQL written by hand, and {entity} is split over the tables {tables}. Nothing " +
           "says which table the SQL means: the columns the declaration names by a property are in every one of them. Name a " +
           "column of the table by its property, or map the entity to one table.";

    /// <param name="neededBy">What needs the object, as findings name it.</param>
    /// <param name="owner">The object's owner.</param>
    /// <param name="name">Its name.</param>
    /// <param name="declaredWith">The code that declares it, where the contributor that needs it says so.</param>
    public static string DependsOnAnUndeclaredObject(IReadOnlyList<string> neededBy, string owner, QualifiedName name, string? declaredWith)
        => $"{Needing(neededBy)} the object '{name}' of {owner}, and the model declares no such object. It would be created on " +
           "something that is not there, or on something in the database no model describes. Declare what is needed in the model" +
           (declaredWith is null ? "." : $", in OnModelCreating: {declaredWith}");

    private static string Needing(IReadOnlyList<string> neededBy) => $"{string.Join("; ", neededBy)} {(neededBy.Count == 1 ? "needs" : "need")}";

    public static string NeedsWhatIsCreatedLater(string dependent, string later)
        => $"{dependent} is created before the tables and needs {later}, which is created after them. No order creates both.";

    public static string StaysWhileWhatItNeedsDoesNot(IReadOnlyList<string> stale)
        => "This migration keeps objects as the database has them while an object they need is dropped, created again or " +
           $"taken away: {string.Join("; ", stale)}. Nothing in the migration drops such an object before what it needs and " +
           "creates it after: it would be left pointing at an object that is gone or that is not the one it was made on, or " +
           "the drop of what it needs would fail at apply. This version of SchemaKit does not rebuild an object around what " +
           "it needs (https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/384). Make it two migrations: take " +
           "the declarations of the objects that stay out of the model, with anything else that needs them, and add a " +
           "migration; then declare them again and add a second.";

    public static string StaysWhileItNeeds(string stays, string needed, string what)
        => $"{stays} stays and needs {needed}, {what}";

    public static string DependencyCycle(IReadOnlyList<string> members)
        => $"These objects need each other in a circle, and no order creates or drops them: {string.Join("; ", members)}.";

    public static string EffectOfReturnedNull(Type dialect)
        => $"{dialect.Name}.EffectOf returned null. An operation nobody describes is OperationEffect.Unknown.";

    public static string OperationNotWritten(string declaration, TableRef table, Type operation, string wayOut)
        => $"{declaration} is on the table '{table}', and this migration holds a {operation.Name} for that table for which the " +
           "provider writes no statement: the database would stay as it is while the model and the migration say otherwise, " +
           $"and the object would be created or kept where the table is not. {wayOut}";

    public static string TheObject(string owner, object name, string place) => $"{owner} '{name}' {place}";

    public static string OperationNotWritten(string declaration, BaseObject needed, Type operation, string wayOut)
        => $"{declaration} needs {needed}, and this migration holds a {operation.Name} for it for which the provider writes no " +
           "statement: the database would stay as it is while the model and the migration say otherwise, and the object would be " +
           $"created or kept on what is not there. {wayOut}";

    public const string NoStatementConstant =
        "No SchemaKit package for this provider says how its database reads a statement written as a string constant, and a " +
        "constant the database reads otherwise than it was written runs another statement, or none. A provider's package writes " +
        "it where its database runs a statement from a string; a contributor for a provider without one writes the statement " +
        "as it is.";

    public const string NotKnownToCarry =
        "No SchemaKit package for this provider says that an idempotent script carries a statement outside a transaction, and on " +
        "a provider that does not, the script loses the statement and records the migration. Write the script without " +
        "--idempotent, or apply the migration with a bundle or with 'dotnet ef database update'.";

    public static string NotCarriedOutsideATransaction(string subject, string statement, string why)
        => $"The statement for {subject} runs outside a transaction, and the migration cannot be written this way with it: " +
           $"{statement} {why}";

    public static string CreateOnARebuiltTable(string entity, string declaration, TableRef table)
        => $"{entity} declares {declaration}, which this migration has to create on the table '{table}', and the migration " +
           "changes that table in a way SQLite's provider writes as a rebuild: a new table, the rows copied, the old table " +
           "dropped. The provider writes the rebuild at the end of the migration, behind the create, so the object would be " +
           "created on the old table and dropped with it. This version of SchemaKit does not place the create behind the " +
           "rebuild (https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/145). Make it three migrations: " +
           "remove the declaration and add a migration, change the table in a second, and declare the object again in a third.";

    public static string DeclaredOnUnmappedType(string entity, string declaration)
        => $"{entity} declares {declaration}, but is not mapped to a table. The declaration would produce nothing, without an error.";

    public static string DeclaredOnDerivedTypeOfSharedTable(string entity, string declaration, string owner)
        => $"{entity} declares {declaration}, but shares its table with its base type {owner}. An object belongs to the table, " +
           $"not to the rows of {entity} in it: it would hold among the rows of every type in the table. Declare it on {owner}, " +
           "which says what it does.";

    public static string UnknownEpoch(string entity, string declaration, int epoch, int known)
        => $"{declaration} on {entity} was written under the resolution epoch {epoch}; this version of SchemaKit resolves " +
           $"epoch {known}. Resolving it by other rules could describe another object than the database holds. Update the package.";

    // ---- translation -----------------------------------------------------------------------------

    private const string WriteItAsSql = "Write that part of the declaration as SQL, with Sql.Raw<T>(\"…\").";

    public const string RawIsAMarker
        = "Sql.Raw<T> stands for SQL written by hand in the lambda of a declaration, such as x => Sql.Raw<bool>(\"{DeletedOn} IS NULL\"). " +
          "It is read from the lambda and cannot be called.";

    public const string UncheckedIsAMarker
        = "Sql.Unchecked stands around a part of the lambda of a declaration whose column has a type nobody has measured, such as " +
          "x => Sql.Unchecked(x.Zone == home). It is read from the lambda and cannot be called.";

    public static string PairNotMeasured(object node, string entityType, string path, string storeType, Type type, string provider)
        => $"'{node}' on {entityType} puts something beside '{path}', which is stored as '{storeType}' and is {Article(TypeName(type))} {TypeName(type)} in C#. SchemaKit's package for {provider} has not " +
           "measured whether the database makes of the two what C# does. Put Sql.Unchecked(…) around that part of the lambda: the declaration then means what the " +
           $"same lambda means in an EF Core query on the database. Or write that part as SQL with the property's path, Sql.Raw<T>(\"… {{{path}}} …\").";

    private static string Article(string word) => !word.StartsWith("UInt", StringComparison.Ordinal) && !word.StartsWith("Uri", StringComparison.Ordinal) && word[0] is 'A' or 'E' or 'I' or 'O' or 'U' or 'a' or 'e' or 'i' or 'o' or 'u' ? "an" : "a";

    public static string ValueDoesNotComeBack(object node, string entityType, string path, string storeType, TranslationFacts.Cut cut)
        => $"'{node}' on {entityType} compares '{path}' with a value that does not come back from its column, a '{storeType}'. Its converter makes {Article(TypeName(cut.To))} {TypeName(cut.To)} of " +
           $"{Invariant(cut.Held)}, and {(cut.Reason is null ? $"a row saved with it is read back with {Invariant(cut.Back) ?? "null"}" : $"reading that back fails: {cut.Reason.TrimEnd().TrimEnd('.')}")}. " +
           "Store the property in a type that holds the value, with HasConversion<T>() or HasColumnType(…). Or put Sql.Unchecked(…) around the comparison: the declaration then means what the " +
           "same lambda means in an EF Core query on the database.";

    private static string? Invariant(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture);

    public static string OrderOfAnEnum(object node, string entityType, string path, string reason)
        => $"'{node}' on {entityType} orders by '{path}'. {reason} Or put Sql.Unchecked(…) around the comparison: the declaration then means what the same " +
           "lambda means in an EF Core query on the database, which orders as the database does.";

    public static string NotJoined(object concatenation, string entityType, string reason)
        => $"A key over {entityType} reads '{concatenation}'. {reason} Or put Sql.Unchecked(…) around the key: it then is what the same lambda is in an EF Core query, " +
           "and the database can use the index for that query. If that query fails on your database, write the key as SQL with the properties' paths, Sql.Raw<string>(\"… {Name} …\").";

    public static string NotJoinedInAQuery(object concatenation, string entityType, string reason)
        => $"A key over {entityType} reads '{concatenation}'. {reason} Sql.Unchecked(…) makes a key what the same lambda is in an EF Core query, and SchemaKit knows of no such query " +
           "for this one. Write the key as SQL with the properties' paths, Sql.Raw<string>(\"… {Name} …\").";

    public static string RawFromTheEntity(System.Linq.Expressions.Expression marker)
        => $"The SQL of '{marker}' is read from the entity. Sql.Raw<T> takes text: a column is written into it as its property path " +
           "in braces, {Name}.";

    public static string RawWithoutSql(System.Linq.Expressions.Expression marker)
        => $"'{marker}' holds no SQL.";

    public static string RawWithALiteralNotRead(System.Linq.Expressions.Expression marker)
        => $"The SQL of '{marker}' holds braces and a literal that is not read: a backslash before a quote, or a dollar quote. " +
           "A {Property} is told from text in a literal by single quotes alone, so it could be replaced inside such a literal, " +
           "or left as it is outside one. Write the literal with plain quotes, a quote in it doubled, or write the columns' " +
           "names into the SQL yourself, without braces.";

    public static string RawWithANameNotRead(System.Linq.Expressions.Expression marker)
        => $"The SQL of '{marker}' holds braces and can be read in two ways: brackets or backticks with a quote or a comment sign in them " +
           "are a name to one database and not to another, and so is a comment inside another one comment or two. By one of the two a {Property} " +
           "is a column and by the other it is text. Write the name in double quotes, or as the property's own placeholder, take the inner comment " +
           "out, or write the columns' names into the SQL yourself, without braces.";

    public static string RawHoldsAMark(System.Linq.Expressions.Expression marker)
        => $"The SQL of '{marker}' holds U+FDD0 or U+FDD1, which are no characters and which SchemaKit keeps for itself.";

    public static string LambdaTakesOneParameter(System.Linq.Expressions.LambdaExpression lambda)
        => $"The lambda '{lambda}' takes {lambda.Parameters.Count} parameters. A declaration's lambda takes one: the entity it is declared on.";

    public static string ExpressionNotTranslated(System.Linq.Expressions.Expression node)
        => $"The expression '{node}' has no translation in a declaration. Translated are property paths, ToLower, ToUpper, " +
           "Trim, TrimStart and TrimEnd without arguments, Substring, Replace, string.Length, string concatenation (+), " +
           $"null coalescing (??) and constants. {WriteItAsSql}";

    public static string PredicateNotTranslated(System.Linq.Expressions.Expression node)
        => $"The expression '{node}' has no translation in a declaration's predicate. Translated are comparisons (==, !=, <, " +
           "<=, >, >=; == null and != null become IS NULL and IS NOT NULL), &&, ||, !, boolean properties, and on the " +
           $"operands what an expression translates. {WriteItAsSql}";

    public static string EnumNotTranslated(System.Linq.Expressions.Expression node)
        => $"The expression '{node}' compares an enum. How an enum is stored depends on the property's value conversion, " +
           $"which is not known where the lambda is written: the comparison could be against a number on a text column. {WriteItAsSql}";

    public static string NotAValueOfTheEnum(System.Linq.Expressions.Expression comparison, Type enumType, object value)
        => $"The comparison '{comparison}' compares the enum {enumType.Name} with " +
           $"{Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)}, which no {enumType.Name} is: its type is " +
           $"{Enum.GetUnderlyingType(enumType).Name}. C# compares the enum as a wider number, so the comparison has one answer for " +
           "every row, and the column holds no such value to compare with. Compare the property with a value of the enum.";

    public static string NotACharacter(System.Linq.Expressions.Expression node, object code)
        => $"The expression '{node}' compares a char with {Convert.ToString(code, System.Globalization.CultureInfo.InvariantCulture)}, which no char has. C# compares the char as a number, so " +
           "the comparison has one answer for every row, while the column is compared with a character and the number " +
           $"would be stored as another one. Compare the property with a char ('A'); where a number is meant: {WriteItAsSql}";

    public static string ConversionNotTranslated(System.Linq.Expressions.Expression node, Type from, Type to)
        => $"The expression '{node}' converts {TypeName(from)} to {TypeName(to)}. A declaration has no spelling for a conversion: " +
           "it would be left out, and the database would read the value as it is stored, so (int)x.Amount == 2 would hold " +
           "for 2 alone where the lambda holds for 2.5 too. Left out are only the conversions that keep every value on every " +
           "database: to and from Nullable<T>, to object, and from an integer type to a wider one. Compare " +
           "the property with a value of its own type (x.Amount == 2m, x.Ratio > 0.5f); where the conversion is what is " +
           $"meant: {WriteItAsSql}";

    public static string CastToAnInterface(System.Linq.Expressions.Expression node, Type from, Type to)
        => $"The expression '{node}' converts {Article(TypeName(from))} {TypeName(from)} to {TypeName(to)}. Two values under such a cast are two references to C#, and the database compares what the columns hold. " +
           $"Take the cast off. {OrUncheckedAroundTheCast}";

    public static string CastToObjectInAConcatenation(System.Linq.Expressions.Expression node)
        => $"The expression '{node}' converts what a + joins to object. C# makes the same text with the cast and without it, and a database that joins the column as something else than a text does not. " +
           $"Take the cast off. {OrUncheckedAroundTheCast}";

    private const string OrUncheckedAroundTheCast = "Or put Sql.Unchecked(…) around that part of the lambda, the cast included: it is then taken with the meaning EF Core's query gives it on the database, where EF Core has one.";

    public static string WidenedByCoalesce(System.Linq.Expressions.Expression node, Type from, Type to)
        => $"C# makes a {TypeName(to)} of the left side of '{node}', which is a {TypeName(from)}, and the database compares it otherwise: " +
           "it keeps a number C# rounds, or rounds the other side, so the declaration would be about other rows than the lambda. " +
           "Taken are an integer of up to 32 bits beside a double and one of up to 16 bits beside a float. Give the ?? a value of " +
           $"the property's own type (x.Total ?? 0L); where the conversion is what is meant: {WriteItAsSql}";

    public static string CharacterBesideANumber(System.Linq.Expressions.Expression node, Type to)
        => $"C# makes a {TypeName(to)} of the char in '{node}', its code. The column stores the character, unless a converter says otherwise, and a database puts that beside no number. " +
           $"Give the ?? a char (x.Grade ?? 'A'); where the code is what is meant: {WriteItAsSql}";

    public static string CharacterComparedWithANumber(System.Linq.Expressions.Expression node)
        => $"'{node}' compares a char with a number, and both are read from the entity. C# compares the char's code, and the database what " +
           "the column stores: the character, unless a converter says otherwise, which it compares with a number in another way or not at all. Compare the property with a char " +
           $"(x.Grade == 'A'); where the code is what is meant: {WriteItAsSql}";

    public static string CodeOfAChar(System.Linq.Expressions.Expression node)
        => $"'{node}' reads a char as a number, its code. The conversion would be left out, and the database reads what the column stores, " +
           "the character unless a converter says otherwise: x.Code + (int)x.Grade would join the character and not its code. Use the char itself " +
           $"(x.Code + x.Grade); where the code is what is meant: {WriteItAsSql}";

    public static string TwoKindsUnderObject(System.Linq.Expressions.Expression node, string left, string right)
        => $"'{node}' puts a {left} beside a {right}, which C# takes under object and a database does not. Compare the property with, or give " +
           $"the ??, a value of its own type (x.Code == \"5\"); where the two are what is meant: {WriteItAsSql}";

    public static string TextBesideAnotherType(System.Linq.Expressions.Expression node, object text, Type type)
        => $"'{node}' puts the text \"{text}\" beside a {TypeName(type)}, which C# takes under object. The database reads the text as a value of the " +
           $"column's type, so the declaration would be about rows that C# finds unequal. Compare the property with a value of its own type; where the text is what is meant: {WriteItAsSql}";

    public static string NumberMadeAnother(System.Linq.Expressions.Expression node, object number, Type type)
        => $"'{node}' compares {Convert.ToString(number, System.Globalization.CultureInfo.InvariantCulture)} with a value of type {TypeName(type)}, " +
           $"which C# takes under object. No {TypeName(type)} is that number, and written as one it would be another. Compare the property with a value " +
           $"of its own type (x.Count == 65); where the number is what is meant: {WriteItAsSql}";

    public static string NotFiniteBesideAnInteger(System.Linq.Expressions.Expression node, Type from)
        => $"'{node}' gives a NaN or an infinity for a {TypeName(from)}, whose column has no such number: the database reads it as the " +
           $"column's type and refuses it. Give the ?? a number (x.Count ?? 0.5); where the value is what is meant: {WriteItAsSql}";

    private static string TypeName(Type type)
        => Nullable.GetUnderlyingType(type) is { } underlying ? underlying.Name + "?"
         : type.IsArray ? TypeName(type.GetElementType()!) + "[]"
         : type.IsGenericType ? GenericName(type)
         : type.Name;

    // A type inside a generic one has that one's arguments ahead of its own, and none in its name: ImmutableDictionary<String, String>.Builder (#778).
    private static string GenericName(Type type)
    {
        List<string> names = [];
        var arguments = type.GetGenericArguments();
        for (var one = type; one is { IsGenericType: true }; one = one.DeclaringType)
        {
            var own = (one.DeclaringType?.GetGenericArguments().Length ?? 0)..one.GetGenericArguments().Length;
            names.Insert(0, one.Name.Split('`')[0] + (own.Start.Value == own.End.Value ? "" : $"<{string.Join(", ", arguments[own].Select(TypeName))}>"));
        }

        return string.Join(".", names);
    }

    public static string MemberOfScalarNotTranslated(System.Linq.Expressions.Expression member, string name, Type owner)
        => $"The expression '{member}' reads {name} of a {owner.Name}, which is not a property the model maps and has no " +
           $"translation. {WriteItAsSql}";

    public static string NullHandedToMethod(System.Linq.Expressions.MethodCallExpression call, string? parameter)
        => $"'{call}' hands null to {call.Method.DeclaringType?.Name}.{call.Method.Name} as " +
           $"{(parameter is null ? "the value it is called on" : $"its argument '{parameter}'")}. The function a declaration " +
           "writes for the method is NULL when any of its inputs is, so the expression is NULL for every row and a condition " +
           "over it holds for none, where C# answers otherwise: string.Replace takes a null newValue for an empty string, and " +
           "throws for a null oldValue. Write the value that is meant: an empty string (\"\") where a text is to be taken out. " +
           "A value that is null where the lambda is written is no input of a function in a declaration.";

    public static string NullableHandedToMethod(System.Linq.Expressions.MethodCallExpression call, object input, string? parameter)
        => $"'{call}' hands '{input}', which can be null, to {call.Method.DeclaringType?.Name}.{call.Method.Name} as its argument '{parameter}'. " +
           "The function a declaration writes for the method is NULL for the rows where it is, where C# answers otherwise: string.Replace takes a " +
           "null newValue for an empty string, and throws for a null oldValue. Say what a null stands for, x.Nick ?? \"\", or leave those rows out " +
           "with a null test in front, x.Nick != null && …, or write the expression as SQL, Sql.Raw<T>(\"…\").";

    public static string TextOfAValue(object operand, Type type)
        => $"'{operand}' is a {type.Name} in a concatenation, and the text a database makes of one is not C#'s: 'true' where C# has \"True\", an " +
           "enum's number where C# has its name, a date, a decimal and a floating-point number in a format of its own. The condition would hold for " +
           "other rows than the lambda. An integer, a Guid and a char are written as C# writes them. Compare the property by itself, or write its " +
           "text as SQL with the property's path, Sql.Raw<string>(\"… {Name} …\"). A database may reject the text of a date, a TimeSpan or an enum in an index " +
           "or a constraint: compare the property by itself there.";

    public static string TextOfAnIntegerStoredOtherwise(object operand, string storeType)
        => $"'{operand}' is stored as {storeType}, and its text in a concatenation is that column's and not the integer's: 5 is \"5.00\" in a column with two " +
           "decimal places. The condition would hold for other rows than the lambda. Compare the property by itself, or write its text as SQL with the " +
           "property's path, Sql.Raw<string>(\"… {Name} …\").";

    public static string JoinedAsNoText(object concatenation, IReadOnlyList<(object Operand, string? StoreType)> operands)
        => $"The condition reads '{concatenation}', and the database joins values there by an operator of their type's own, and not as texts: " +
           $"{string.Join(" and ", operands.Select(o => $"'{o.Operand}' is stored as {o.StoreType}"))}. The condition would hold for other rows than the lambda. " +
           "Write the text of each as SQL with the property's path and a cast to the database's text type, Sql.Raw<string>(\"… {Name} …\").";

    public static string MembersJoinedAsJson(object concatenation, IReadOnlyList<(object Member, string? StoreType)> members)
        => $"The condition reads '{concatenation}', and the database reads members of a JSON document there as JSON, with the quotes JSON has around a text: " +
           $"{string.Join(" and ", members.Select(o => $"'{o.Member}' is stated as {o.StoreType}"))}. The condition would hold for other rows than the lambda. " +
           "Read each out of the document as a text by SQL with the path of the document, Sql.Raw<string>(\"… {Document} …\"): a cast of the member to a text keeps the quotes.";

    public static string LiteralNotTranslated(Type type)
        => $"A value of type '{type.Name}' cannot be written as a SQL literal in a declaration: only strings, booleans and " +
           $"numbers have a spelling that does not depend on the database's settings. {WriteItAsSql}";

    // ---- contributors ---------------------------------------------------------------------------

    public static string DescriptorIsNotARecord(Type contributor, Type descriptor)
        => $"'{contributor.FullName}' has the descriptor '{descriptor.FullName}', which is not a record. Descriptors are " +
           "compared by value: with reference equality every migration would drop and create the object again.";

    public static string RoutedToTheWrongContributor(Type value, string owner, Type expected)
        => $"A '{value.FullName}' was handed to the {owner} contributor, which takes '{expected.FullName}'.";

    public static string ContributorNotDerived(Type contributor)
        => $"'{contributor.FullName}' implements ISchemaContributor without deriving from SchemaContributor<TDeclaration, " +
           "TDescriptor> or ModelSchemaContributor<TDeclaration, TDescriptor>. The base class checks a contributor's answers before " +
           "SchemaKit acts on them; derive from the one for where its objects are: a table's, or the model's.";

    public static string TableContributorWithoutATable(Type contributor, string owner)
        => $"'{contributor.FullName}' resolves the objects of '{owner}' in a table, and was handed a resolver without one: a declaration " +
           "of the model's. Its objects are declared on an entity type.";

    public static string ModelDescriptorInATable(Type contributor, QualifiedName name)
        => $"'{contributor.FullName}'.Resolve answered '{name}' in a table. It derives from ModelSchemaContributor: its objects are " +
           "the model's, of a schema or of the database, and on no table. An object of a table is a SchemaContributor's, declared on " +
           "its entity type.";

    public static string TableOwnerOnTheModel(string owner, Type declaration)
        => $"The model declares a '{owner}' object ({declaration.Name}), and the contributor this context registers for '{owner}' " +
           "derives from SchemaContributor: it resolves its objects in a table, and the model has none. Declare it on its entity " +
           $"type, or register a contributor of '{owner}' that derives from ModelSchemaContributor.";

    public static string ModelOwnerOnAnEntityType(string entityType, string owner, Type declaration)
        => $"{entityType} declares a '{owner}' object ({declaration.Name}), and the contributor this context registers for '{owner}' " +
           "derives from ModelSchemaContributor: its objects are the model's, of a schema or of the database, and on no table. " +
           "Declare it on the model.";

    public static string ModelOwnerAnnotationOnAnEntityType(string entityType, string owner)
        => $"{entityType} carries a declaration of '{owner}', and the contributor of '{owner}' derives from ModelSchemaContributor: " +
           "its objects are the model's and on no table. No declaration API stores one there: it was written by hand, as in a snapshot " +
           "edited by hand. " +
           "Resolved there, it would be handed the entity type's table. Move the annotation to the model, or take it off.";

    public static string TableOwnerAnnotationOnTheModel(string annotation, string owner)
        => $"The model carries a declaration of '{owner}', '{annotation}', and the contributor of '{owner}' derives from " +
           "SchemaContributor: it resolves its objects in a table, and the model has none. No declaration API stores one there: it " +
           "was written by hand, as in a snapshot edited by hand. Move the annotation to the entity type it belongs to, or take it off.";

    public static string ResolveReturnedNull(Type contributor)
        => $"'{contributor.FullName}'.Resolve returned null. A declaration resolves to a descriptor, or Resolve throws.";

    public static string DescriptorNeedsItself(Type contributor, QualifiedName name)
        => $"'{contributor.FullName}'.Resolve answered '{name}' with a dependency on itself. Such an object cannot be created on a database " +
           "that does not hold it yet. A contributor whose objects may need themselves, as a recursive function does, overrides MayNeedItself.";

    public static string ScopeAndNameDisagree(Type contributor, QualifiedName name, SchemaScope? scope)
        => $"'{contributor.FullName}'.Resolve answered '{name}' in {Of(scope)}. " + (scope switch
           {
               SchemaScope.Schema schema => $"The name of an object of a schema carries that schema: '{(schema.Name is null ? name.Name.Name : $"{schema.Name.Name}.{name.Name.Name}")}'.",
               SchemaScope.Table table   => $"The name of an object of a table carries no schema, or its table's{(table.Ref.Schema is null ? ", which has none" : $", '{table.Ref.Schema.Name}'")}.",
               SchemaScope.Database      => "The name of an object of the database carries no schema.",
               _                         => "A descriptor needs a scope.",
           });

    private static string Of(SchemaScope? scope) => scope switch
    {
        SchemaScope.Schema { Name: null } => "the default schema",
        SchemaScope.Schema schema         => $"the schema '{schema.Name.Name}'",
        SchemaScope.Table table           => $"the table '{table.Ref}'",
        SchemaScope.Database              => "the database",
        _                                 => "no scope",
    };

    public static string ClaimsReturnedNull(Type contributor)
        => $"'{contributor.FullName}'.Claims returned null. Answer the names the object occupies, or an empty list for none.";

    public static string CheckReturnedNull(Type contributor)
        => $"'{contributor.FullName}'.Check returned null. Answer the findings about the model, or an empty list for none.";

    public static string CheckReturnedANullFinding(Type contributor)
        => $"'{contributor.FullName}'.Check answered a null among its findings. Answer each finding as a kind of SchemaDiagnostic.";

    public static string SaidOfReturnedNull(Type finding)
        => $"'{finding.FullName}'.SaidOf returned null. Return the finding with the object and the table in it, or the finding as it is.";

    public static string CheckAnsweredAKernelId(Type contributor, string id)
        => $"'{contributor.FullName}' answered a finding with the id '{id}', which is in a range of SchemaKit's own: " +
           "SK1xxx for the kernel's findings, SK2xxx for the analyzer's, SK9xxx for the contract's mark. " +
           "A package's finding carries an id of the package's own range.";

    public static string LegacyReaderNotDerived(Type reader)
        => $"'{reader.FullName}' does not derive from LegacyDeclarationReader<TDeclaration>. A reader of another format's " +
           "annotation derives from it.";

    public static string LegacyReaderReturnedNull(Type reader)
        => $"'{reader.FullName}'.Read returned null, or a list that holds one. An annotation reads into its declarations, or Read throws.";

    public static string TwoReadersForOneAnnotation(string annotation, Type first, Type second)
        => $"Two readers read the annotation '{annotation}': '{first.FullName}' and '{second.FullName}'. Each would read " +
           "the same objects out of a model snapshot, and the second copy would be dropped by a migration while the model " +
           "still declares it. One annotation has one reader: register one of them.";

    public static string LegacyAnnotationIsNotText(string entity, string annotation, Type? found)
        => $"{entity} carries the annotation '{annotation}' with a value of type {found?.Name ?? "null"}, and it is read as text. " +
           "Its objects would be left out of every migration, so it is not skipped.";

    public static string LegacyAnnotationInTheModel(string entity, string annotation)
        => $"{entity} carries the annotation '{annotation}' in the context's own model. It is the format of an earlier " +
           "package, which this version reads from a model snapshot only: nothing renders it from the model, and beside a " +
           "declaration of the same object it would be a second one. Remove the annotation and declare the object.";

    public static string LegacyObjectsGoWithNothingInTheirPlace(IReadOnlyList<string> objects, IReadOnlyList<string> lines, IReadOnlyList<string> stay)
        => "This migration would drop what an earlier package declared, and the model has nothing in its place:\n" +
           $"  {string.Join("\n  ", objects)}\n" +
           "A replacement is something of the same name on the same table, declared with SchemaKit or an index or a key of EF " +
           "Core's. If an object was forgotten, declare it. If it is meant to go, or its replacement has another name, confirm the " +
           "drop at the end of OnModelCreating, with 'using CodoMetis.EFCore.SchemaKit;' in the file:\n" +
           $"  {string.Join("\n  ", lines)}\n" +
           "The call can be deleted once the migration is there." +
           (stay.Count == 0 ? "" : $"\n{TablesThatStay(string.Join(", ", stay.Select(table => $"'{table}'")))}");

    /// <summary>The end of that message, for the tables the model no longer has and the migration does not drop.</summary>
    public static string TablesThatStay(string tables)
        => $"The model no longer has {tables}, and the migration does not drop what the database has under that name: EF Core writes " +
           "nothing for a table that is or was excluded from migrations. Map it again as the last migration has it, declare the " +
           "object or confirm its drop, and take the table out of the model in the migration after that one.";

    /// <summary>One of those objects whose name an index or a key of EF Core's has in the model, and not in the database.</summary>
    public static string WhereEFCoreCreatesNothing(string gone, bool isExcluded)
        => $"{gone}: the model has an index or a key of EF Core's with that name, which no migration creates, since the table {(isExcluded ? "is" : "was")} excluded from migrations";

    /// <summary>One of those objects: its name, its table and what it is.</summary>
    public static string AnObjectThatGoes(string name, TableRef table, string owner, string kind) => $"'{name}' on the table '{table}' ({owner} {kind})";

    /// <summary>The line that confirms the drops of one entity type, to be pasted.</summary>
    public static string AcknowledgingLine(string entity, IReadOnlyList<string> names)
        => $"modelBuilder.{entity}.AcknowledgeLegacyDrop({string.Join(", ", names.Select(Quoted))});";

    /// <summary>A text as a C# literal, on one line: C# ends a line at five characters.</summary>
    public static string Quoted(string text) => $"\"{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal)
        .Replace("\u0085", "\\u0085", StringComparison.Ordinal).Replace("\u2028", "\\u2028", StringComparison.Ordinal).Replace("\u2029", "\\u2029", StringComparison.Ordinal)}\"";

    public const string AcknowledgedWithoutSchemaKit =
        "AcknowledgeLegacyDrop() was called on a context whose options have no UseSchemaKit(). Nothing there reads what " +
        "EFCore.ComplexIndexes 5.x declared, so the drop is neither made nor refused. Add UseSchemaKit() where the context's " +
        "options are built, including in an IDesignTimeDbContextFactory.";

    public static string UnreadLegacyAnnotation(string entity, string what, string annotation, string advice)
        => $"The model snapshot holds {what} of {entity} as EFCore.ComplexIndexes 5.x stored them ('{annotation}'), and nothing " +
           "registered with this context reads that. They are in the database: passed over, the next migration would create " +
           $"them a second time or never drop them, without an error. {advice}";

    public const string VerifyWithoutSchemaKit =
        "VerifySchemaKitAsync() was called on a context whose options have no UseSchemaKit(). Such a context declares " +
        "no SchemaKit object, so there is nothing it could be asked about. Call it on the context that declares the objects.";

    public static string NoCatalogProbe(Type contributor)
        => $"'{contributor.FullName}' has no catalog probe (ICatalogProbe), so nothing read the database for this object.";

    public static string ProbeAnsweredOtherwise(Type probe, int asked, int? answered)
        => $"'{probe.FullName}'.ProbeAsync was asked about {asked} object(s) and answered " +
           (answered is { } count ? $"{count}, or a null among them" : "null") +
           ". It answers one finding for each object, in the order given: with any other answer an object would be " +
           "reported with another one's finding, or with none.";

    public const string DifferentWithoutAFacet =
        "A Different finding names what differs. With nothing named, answer Present, or Unverifiable with the reason.";

    public static string NoContributorForOwner(string entity, string owner)
        => $"{entity} carries a declaration of '{owner}', and no contributor with that owner is registered. The " +
           "declaration would be left out of every migration without an error. Add the package that declares it to " +
           "the context's options.";

    public static string MadeBeforeWhatItMayNeed(string declaration, Type user, Type prerequisite)
        => $"{declaration} is created or changed before the tables, so ahead of the {user.Name} of this migration, and the migration " +
           $"holds a {prerequisite.Name} behind that operation, which can create what the object needs. EF Core's own differ writes no " +
           "migration in that order, so another package's put it there. Make it two migrations: the change of the tables, and then " +
           "the declaration.";

    public static string DroppedBeforeWhatUsesIt(string declaration, Type drop, Type user)
        => $"{declaration} needs what the {drop.Name} of this migration drops, so it goes ahead of it, and the migration holds a " +
           $"{user.Name} behind that operation, which can use the object until then. EF Core's own differ writes no migration in that " +
           "order, so another package's put it there. Make it two migrations: take the declaration out of the model and add one, and " +
           "then take out what it needs.";

    public static string RebuildBeforeTables(Type contributor, QualifiedName name)
        => $"'{contributor.FullName}'.Plan answered Rebuild for '{name}', and its placement is BeforeTables: tables are " +
           "made of its objects, so one cannot be dropped and created again around them. Answer InPlace, or change the object under another name.";

    public static string RenameBeforeTablesCollides(Type contributor, QualifiedName from, QualifiedName to)
        => $"'{contributor.FullName}'.Plan answered InPlace for '{from}' becoming '{to}', and the migration has something else " +
           "hold one of the two names while the change runs. An object of another kind would be rebuilt around it, and this " +
           "one's placement is BeforeTables: tables are made of it. Move the rename to a migration of its own.";

    public static string UnknownOperation(Type operation)
        => $"The migration holds an operation of type '{operation.FullName}', which SchemaKit does not know. What it does " +
           "to the schema objects this model declares cannot be told, and one of them could be dropped or left broken " +
           "without an error. Report the operation type to SchemaKit. Until it is known, make it three migrations: " +
           "take the declarations out of the model and add a migration, add the one that holds the operation, and declare the objects again in a third.";

    public static string RebuildAroundBeforeTables(Type contributor, QualifiedName name)
        => $"'{contributor.FullName}'.ImpactOf answered RebuildAround for '{name}', and its placement is BeforeTables: " +
           "tables are made of its objects, so one cannot be dropped and created again around an operation on a table.";

    public static string PlanReturnedNull(Type contributor)
        => $"'{contributor.FullName}'.Plan returned null. Answer None, InPlace or Rebuild.";

    public static string ImpactReturnedNull(Type contributor)
        => $"'{contributor.FullName}'.ImpactOf returned null. Answer Unaffected, Follows, Lost or RebuildAround.";

    public static string InPlaceWithoutStatements(Type contributor, QualifiedName name)
        => $"'{contributor.FullName}'.Plan answered InPlace for '{name}' and wrote no statement, so the change would not " +
           "reach the database. Write the statements, or answer None or Rebuild.";

    public static string StatementsWithoutInPlace(Type contributor, QualifiedName name, string answer)
        => $"'{contributor.FullName}'.Plan answered {answer} for '{name}' and wrote statements, which that answer does " +
           "not run. Answer InPlace, or write none.";

    public static string ContributorWithoutPlacement(Type contributor)
        => $"'{contributor.FullName}' has no placement. Answer SchemaPlacement.BeforeTables or SchemaPlacement.AfterTables(order).";

    public static string TwoContributorsForOneOwner(string owner, Type first, Type second)
        => $"Two contributors have the owner '{owner}': '{first.FullName}' and '{second.FullName}'. A declaration is " +
           "rendered by the one contributor of its owner; with two, which one rendered would depend on the order of registration.";

    public static string UnreplayedLegacyOperation(string operation, string annotation, string rendered, string advice, string issue)
        => $"The migration holds {operation} with the annotation '{annotation}' of EFCore.ComplexIndexes 5.x. Only that " +
           $"package's SQL generator read it, and wrote {rendered}. {advice}, " +
           "and passed on as it is the migration would apply and build another object, or fail on a name " +
           "nobody wrote. Apply the migration with EFCore.ComplexIndexes 5.x, or replace the operation in the migration " +
           $"with migrationBuilder.Sql(…) of the statement 5.x wrote for it. {issue}";

    public static string UnreplayedBesideReplayed(Type rewriter, IReadOnlyList<string> replayed, string annotation)
        => $"'{rewriter.FullName}' replays the operation for its {Annotations(replayed)} and does not name " +
           $"'{annotation}', which no other rewriter names either: replaced, the operation would take that annotation " +
           "along unread.";

    public static string UnreplayedInsideReplayed(Type rewriter, IReadOnlyList<string> replayed, string operation)
        => $"'{rewriter.FullName}' replays {operation} for its {Annotations(replayed)}, and is not asked for an operation " +
           "inside it: replaced, the operation would take that annotation along unread.";

    public static string RewritersAnnotationInside(string operation, string annotation, Type rewriter, string container)
        => $"The migration holds {operation} with the annotation '{annotation}', which '{rewriter.FullName}' replays. A " +
           "rewriter is asked for an operation in the migration's list, whose place its answer takes, and not for one inside " +
           "another, which has no place for several operations: passed on, the provider's generator would write the " +
           "operation as if the annotation were not there. Write it as an operation of its own in the migration's list, " +
           $"after {container}.";

    public static string TwoRewritersForOneOperation(string operation, string firstAnnotation, Type first, string secondAnnotation, Type second)
        => $"Two rewriters replay {operation}: '{first.FullName}' for its annotation '{firstAnnotation}' and " +
           $"'{second.FullName}' for its annotation '{secondAnnotation}'. A rewriter is handed the whole operation, so " +
           "one of the two would write the statement and the other would be passed over without a word. An operation " +
           "has one rewriter, which names every annotation it replays: register the one that replays both.";

    public static string LegacyRewriterNamesNothing(Type rewriter)
        => $"'{rewriter.FullName}'.Annotations is null or empty, or holds a name that is: a rewriter names every " +
           "annotation it replays, and one that names none is asked for no operation.";

    public static string LegacyRewriterReturnedNothing(Type rewriter, IReadOnlyList<string> annotations)
        => $"'{rewriter.FullName}'.Rewrite returned null, an empty list, or a list that holds a null, for an operation with " +
           $"the {Annotations(annotations)}. The operation stands for an object the migration builds: it is replaced by " +
           "what writes that object, or Rewrite throws.";

    public static string LegacyRewriterPassedOn(Type rewriter, string annotation, string? inside)
        => (inside is null
               ? $"'{rewriter.FullName}'.Rewrite returned an operation that still carries the annotation '{annotation}'. "
               : $"'{rewriter.FullName}'.Rewrite returned an operation that holds one that still carries the annotation '{annotation}': {inside}. ") +
           "The provider's generator does not read it and would write the operation as if it were not there.";

    public static string LegacyRewriterAnsweredForAnother(Type rewriter, string operation, string answer, string annotation, Type other)
        => $"'{rewriter.FullName}'.Rewrite answered {operation} with {answer}, which carries the annotation '{annotation}' " +
           $"that '{other.FullName}' replays. An answer is generated as it is and is not handed to the rewriters again, so " +
           "the provider's generator would write it as if the annotation were not there, and the other rewriter would not be " +
           "asked. A rewriter answers with operations the provider writes as they are, none with an annotation a registered " +
           "rewriter names.";

    public static string LegacyRewriterChangedTheOperation(Type rewriter, string annotation)
        => $"'{rewriter.FullName}'.Rewrite took the annotation '{annotation}' off the operation it was asked for. A " +
           "migration's operations are generated from again, each time the migration is applied or written into a " +
           "script, and the next time this one would be the provider's to write, as if nothing had been stamped on it. " +
           "Return new operations and leave the one that came as it is.";

    public static string LegacyRewriterTookOffAnother(Type rewriter, string annotation)
        => $"'{rewriter.FullName}'.Rewrite took the annotation '{annotation}' off the operation it was asked for. " + ReadAsItWasLeft;

    public static string LegacyRewriterRevalued(Type rewriter, string annotation)
        => $"'{rewriter.FullName}'.Rewrite gave the annotation '{annotation}' another value on the operation it was asked for. " + ReadAsItWasLeft;

    public static string LegacyRewriterAdded(Type rewriter, string annotation)
        => $"'{rewriter.FullName}'.Rewrite put the annotation '{annotation}' on the operation it was asked for. " + ReadAsItWasLeft;

    private const string ReadAsItWasLeft =
        "A migration's operations are generated from again, each time the migration is applied or written into a script, " +
        "and the next time this one would be read as the rewriter left it and not as the migration holds it. Return new " +
        "operations and leave the one that came as it is.";

    public static string TwoRewritersForOneAnnotation(string annotation, Type first, Type second)
        => $"Two rewriters replay the annotation '{annotation}': '{first.FullName}' and '{second.FullName}'. Each has a " +
           "statement for the same operation of a migration, and which of them the database got would be the order of two " +
           "registrations. One annotation has one rewriter: register one of them.";

    /// <summary>What a replayed statement is for, where a message names it.</summary>
    public static string ReplayedOperation(string operation, IReadOnlyList<string> annotations)
        => $"{operation}, which the migration holds with the {Annotations(annotations)} of an earlier package";

    /// <summary>One annotation or several, as a sentence names them.</summary>
    private static string Annotations(IReadOnlyList<string> names) => names.Count == 1
        ? $"annotation '{names[0]}'"
        : $"annotations {string.Join(", ", names.Take(names.Count - 1).Select(name => $"'{name}'"))} and '{names[^1]}'";
}
