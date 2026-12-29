# Write a package that adds a schema object

SchemaKit declares indexes, exclusion constraints and row guards. If you need another kind of
object, you can write a package for it. `migrations add`, `EnsureCreated()`,
`GenerateCreateScript()` and the check for pending changes then know your object too.

This page builds such a package for PostgreSQL's `bloom` index. It covers several columns, for
queries that compare any of them by `=`. PostgreSQL ships it as an extension, and SchemaKit has no
declaration for it. With the package, an application writes this:

```csharp
public sealed class Product
{
    public int Id { get; set; }
    public string Brand { get; set; } = "";
    public string Color { get; set; } = "";
    public int Size { get; set; }
    public DateOnly? RetiredOn { get; set; }
}

public sealed class CatalogContext(DbContextOptions<CatalogContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Product>().ToTable("products").DeclarePostgres(pg =>
        [
            pg.Bloom([x => x.Brand, x => x.Color, x => x.Size], where: x => x.RetiredOn == null, length: 96),
        ]);
}
```

The first migration contains EF Core's table, with one statement before it and one after it:

```sql
CREATE EXTENSION IF NOT EXISTS bloom;
CREATE INDEX "IX_products_Brand_Color_Size" ON products USING bloom ("Brand", "Color", "Size") WITH (length = 96) WHERE "RetiredOn" IS NULL;
```

> **The API this page uses is experimental, and stays so in `11.0.0`.** What an application calls is
> not. Your package can need a change for any new version of SchemaKit
> ([#495](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/495)). This page
> describes `11.0.0-rc.1`.

## Set up the project

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <NoWarn>$(NoWarn);SK9001</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="CodoMetis.EFCore.SchemaKit.PostgreSQL" Version="[11.0.0-rc.1]" />
  </ItemGroup>
</Project>
```

Two lines are there for the experimental API:

- **`NoWarn` with `SK9001`.** Without it, every type of the API is a build error with that id. Your
  users need no such line, because what they call is not experimental.
- **The version in brackets.** It means exactly this version. A new version can change a member
  your package calls, and your package then fails at run time with a `MissingMethodException`. So
  release your package again for each version of SchemaKit.

Every sample below is a file of this project, and SchemaKit's tests compile them together. They
share these usings and leave out the namespace:

```csharp
global using System.Linq.Expressions;
global using CodoMetis.EFCore.SchemaKit;
global using CodoMetis.EFCore.SchemaKit.PostgreSQL;
global using Microsoft.EntityFrameworkCore;
global using Microsoft.EntityFrameworkCore.Infrastructure;
global using Microsoft.Extensions.DependencyInjection;
global using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;
```

## How a declaration becomes a statement

You write a declaration, a descriptor and a contributor, and around them a factory method and a
registration. This is what SchemaKit does with them:

1. **Declared.** Your user calls your method in `OnModelCreating` and gets a record.
   `DeclarePostgres` stores it in the model, and throws if nobody registered your package
   (`A_declaration_whose_contributor_the_options_do_not_register_is_refused_where_it_is_written`).
2. **Stored.** Each declaration is one annotation on its entity type. The kernel, the package all
   others depend on, computes its key (`A_declaration_is_stored_as_one_annotation_in_the_documented_form`).
3. **Bound.** A lambda becomes SQL when EF Core has finished building the model, because only the
   model knows how a value is stored. From then on the model holds text
   (`A_finalized_model_holds_text_alone`).
4. **Resolved.** For a migration, SchemaKit reads two models: the current one, and the model
   snapshot, the file `migrations add` keeps beside your migrations. Your `Resolve` turns each
   declaration of both into a descriptor, which is what the database will hold.
5. **Planned.** First SchemaKit asks your `ImpactOf` about every object that one of EF Core's changes
   touches. An object you did not change is asked about too, and your answer can have it dropped and
   created again (`An_unchanged_object_is_rebuilt_around_an_operation_that_cannot_run_while_it_exists`).
   Where that settles nothing, two equal descriptors are one object and nothing is written for it. For
   two that differ, SchemaKit asks your `Plan`. Then it puts all statements in order.
6. **Written.** Your `Create` and `Drop` write SQL. It goes into the migration as text, so your
   package takes no part when the migration runs.

## Declare it: what your user says

```csharp
public sealed record BloomIndex : IPostgresObject, ISchemaDeclaration<BloomIndex>
{
    public BloomIndex(ValueList<string> columns) => Columns = columns;

    public static string OwnerId => "Acme.Bloom";

    public string Owner => OwnerId;

    public string Kind => "bloom";

    public string? Name { get; init; }

    public int Epoch { get; init; } = 1;

    /// <summary>The indexed properties, each by its path.</summary>
    public ValueList<string> Columns
    {
        get;
        init => field = value is { Count: > 0 } ? value : throw new ArgumentException("A bloom index needs a column.", nameof(Columns));
    }

    /// <summary>The length of a row's signature in bits, or null for the server's default.</summary>
    public int? Length
    {
        get;
        init => field = value is null or (>= 1 and <= 4096) ? value : throw new ArgumentOutOfRangeException(nameof(Length), value, "The length is 1 to 4096.");
    }

    /// <summary>The rows the index covers, or null for all of them.</summary>
    public Predicate? Where { get; init; }

    /// <summary>Whether the index is built without locking the table against writes.</summary>
    public bool Concurrently { get; init; }

    public void Write(SchemaJsonWriter writer)
    {
        writer.Strings("columns", Columns);
        writer.OptionalInt32("length", Length);
        writer.OptionalTemplate("where", Where?.Template);
        writer.Operational.Boolean("concurrently", Concurrently);
    }

    public static BloomIndex Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => header.Kind != "bloom"
            ? throw new InvalidOperationException($"This version knows no '{header.Kind}' of {OwnerId}.")
            : new(reader.Strings("columns"))
            {
                Name = header.Name,
                Epoch = header.Epoch,
                Length = reader.OptionalInt32("length"),
                Where = reader.OptionalTemplate("where") is { } where ? new Predicate(where) : null,
                Concurrently = reader.Boolean("concurrently"),
            };
}
```

The model now holds this for the sample. The first line is the annotation's name, the second its
value:

```text
CodoMetis:Acme.Bloom:30b79f585bda9f6e
{"$kind":"bloom","v":3,"r":1,"columns":["Brand","Color","Size"],"length":96,"where":[{"col":"RetiredOn"}," IS NULL"],"concurrently":false}
```

This text goes into your users' snapshots and stays there. Treat it as a file format:

- **`OwnerId` is a prefix of your own and a name.** It can never change. A name without a prefix
  is kept for SchemaKit and fails (`An_owner_without_a_prefix_is_reserved`), and so do two packages
  with one owner (`Two_contributors_for_one_owner_are_refused`).
- **Write everything, always.** `Write` leaves out a null and nothing else. A `false` or a zero is
  written too (`A_value_that_is_its_types_default_is_written`). `Read` has no default for a property
  that is missing (`A_property_that_was_not_written_is_not_given_a_default`). Otherwise an option
  could come out of a snapshot as another one, and the next migration would build the index again.
- **Read everything you wrote.** A property that `Read` leaves unread fails
  (`A_property_the_declaration_does_not_read_is_refused`), because your user would lose an option.
- **`writer.Operational` is for how the object is built, not what it is.** An index built
  concurrently is the same index afterwards. What you write there is stored, and does not count
  when SchemaKit compares two declarations
  (`Two_declarations_that_differ_only_in_an_operational_option_are_one`).
- **The kernel writes the kind, the name and the epoch.** You hand them back in `Read`. The epoch
  says by which rules paths are resolved, and yours is 1. A reader that loses either fails
  (`A_reader_that_loses_the_name_or_the_epoch_is_refused`).
- **Check values in `init`.** A `with` and `Read` then go through the same check as the constructor.

Do you have several kinds of one object? Make the record a `closed record` with a case for each, as
`PgIndex` is. The compiler then checks every `switch` over it.

## Describe it: what the database holds

```csharp
public sealed record BloomDescriptor(
    TableRef Table,
    QualifiedName Name,
    ValueList<SqlFragment> Keys,
    int? Length,
    SqlFragment Where,
    Operational<bool> Concurrently,
    BaseObject Extension) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies =>
    [
        .. Keys.Append(Where).SelectMany(part => part.Dependencies).Distinct(),
        new Dependency.OnBaseObject(Extension),
    ];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}
```

- **It is a record, and every member compares by value.** SchemaKit compares the two sides of a
  migration with `Equals`. Use `ValueList<T>` for a list, since an array compares by reference and
  would build your index again in every migration. A descriptor that is no record fails
  (`A_descriptor_that_is_not_a_record_is_refused_when_the_contributor_is_built`).
- **`Operational<T>` is the same idea as `writer.Operational`:** carried to `Create`, never compared
  (`An_operational_value_is_carried_and_never_compared`).
- **`Scope` says where the object lives, `Name` how a statement names it.** PostgreSQL attaches an
  index to its table and names it in the table's schema, so the name carries that schema. A
  constraint or a trigger is named within its table, so its name has none. When the scope and the
  name give two schemas, SchemaKit throws
  (`A_descriptor_whose_scope_and_name_disagree_on_the_schema_is_refused`).
- **`Dependencies` lists everything the object reads or needs.** SchemaKit asks you about a change
  only when it touches something on the list
  (`A_contributor_is_not_asked_about_a_column_its_object_does_not_read`). If you leave a column out,
  EF Core can drop your index with that column and no migration creates it again. Take the list
  from the fragments, which know what they read (`A_fragment_composed_of_others_reads_what_they_read`).

An object can need more than columns:

- **An extension, a sequence or a schema** is a `Dependency.OnBaseObject`. SchemaKit writes
  `CREATE EXTENSION` once and first (`An_extension_created_objects_depend_on_is_ensured_once_and_first`),
  unless the model says the extension is installed some other way.
- **Another declared object** is a `Dependency.SchemaObject`. It is created before yours and dropped
  after it (`A_chain_is_created_from_its_foot_and_dropped_from_its_head`). When the model does not
  declare it, the model is rejected with `SK1005`
  (`A_dependency_on_an_object_the_model_does_not_declare_is_refused_in_the_contexts_own_model`).
  Set `DeclaredWith` to the line your user has to write, and the message shows it. When a change
  builds the other object again and would leave yours alone, `migrations add` fails and names both
  (`An_object_that_stays_while_what_it_needs_is_rebuilt_is_refused_both_ways`).
- **Itself,** as a recursive function does. Override `MayNeedItself` for that. Without it SchemaKit
  throws (`A_descriptor_that_needs_itself_is_refused_unless_the_contributor_allows_it`).

## Resolve it: from paths to SQL

```csharp
public sealed partial class BloomContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<BloomIndex, BloomDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 10);

    protected override BloomDescriptor Resolve(BloomIndex declaration, TableResolver resolver)
    {
        ValueList<SqlFragment> keys = [.. declaration.Columns.Select(path => Key(path, resolver))];

        return new BloomDescriptor(
            resolver.Table,
            resolver.Table.Qualify(resolver.Name(declaration.Name, "IX", keys)),
            keys,
            declaration.Length,
            declaration.Where is { } where ? resolver.Template(where.Template).As(ColumnRole.Condition) : SqlFragment.Empty,
            new Operational<bool>(declaration.Concurrently),
            new BaseObject(PgBaseObjectKinds.Extension, new SchemaScope.Database(), resolver.Dialect.Identifier("bloom")));
    }

    private static SqlFragment Key(string path, TableResolver resolver)
    {
        var key = resolver.Column(path);
        var type = resolver.StoreType(path);
        var taken = key.IsColumn && (type is "integer" or "text" || type.StartsWith("character varying", StringComparison.Ordinal));

        return taken ? key : key.WithFinding(new BloomColumnNotTaken(path, type));
    }
}

public sealed record BloomColumnNotTaken(string Property, string StoreType) : SchemaDiagnostic("ACME1001")
{
    public string Table { get; init; } = "";

    public string Object { get; init; } = "";

    public string WayOut => "Map the property to an integer or a text column, or take it out of the index.";

    protected override SchemaDiagnostic SaidOf(string declaredObject, string table)
        => this with { Object = declaredObject, Table = table };

    public override string Message
        => $"{Id}: {Object} on the table '{Table}' has the key '{Property}', which is {StoreType}. A bloom index takes an integer or a text column. {WayOut}";

    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>
    {
        ["table"] = Table,
        ["object"] = Object,
        ["property"] = Property,
        ["storeType"] = StoreType,
        ["wayOut"] = WayOut,
    };
}
```

Your contributor is one class. This page splits it into `partial` parts, one for each step.

- **Ask the resolver for every column.** `resolver.Column` knows renamed columns, value converters
  and members of a complex type, and it gives the same answer for a model and for its snapshot
  (`A_path_resolves_to_the_declared_propertys_column_on_the_model_and_on_its_snapshot`). Do not look
  at the CLR type: a snapshot has none.
- **Let `resolver.Name` make the name.** It takes the name your user gave, or builds
  `IX_{table}_{columns}`. On a type of a TPC hierarchy your object is created in each table, and
  only this method gives each copy a name of its own. Otherwise the model is rejected with `SK1001`
  (`A_name_made_without_the_resolver_is_one_name_for_every_copy_and_is_refused`).
- **Say how each column is read.** The database treats a key otherwise than a column in a condition,
  and so will your `ImpactOf`. The resolver marks a key and an expression.
  `As(ColumnRole.Condition)` and `As(ColumnRole.Included)` mark the rest.
- **SQL your user wrote by hand reads the whole table.** The resolver lists it as a
  `Dependency.WholeTable`, since nothing can tell which columns the text names
  (`Sql_written_by_hand_depends_on_the_whole_table`).
- **Attach a finding, never throw.** `Resolve` runs for the snapshot too. If you throw there, your
  user cannot create the migration that removes the object. With `WithFinding`, the current model is
  rejected and a snapshot is still read
  (`A_finding_attached_to_a_statement_is_of_the_own_model_alone`).
- **Override `SaidOf` to name the object and its table.** Where you attach a finding, you know the
  column and not how SchemaKit calls the index. SchemaKit calls `SaidOf` with both, such as
  `Acme.Bloom bloom 'IX_products_Size' on Shop.Product` and `products`. Two indexes with one mistake are
  then two findings, and your user sees which index to change
  (`A_finding_is_said_of_each_object_whose_statement_carries_it`). Without the override, your finding
  is reported as you made it, once for each index
  (`A_finding_that_takes_no_object_is_reported_unchanged_once_for_each`).
- **Use the names SchemaKit's own findings have in `Details`:** `table`, `object`, `property`, `column`,
  `member`, `storeType`, `reason` and `wayOut`. The documentation of `SchemaDiagnostic` says what each one
  holds. Code that reads the details of a finding then works with yours too. Put `table` and `object`
  first and `wayOut` last: it says what your user changes in the model.
- **A finding counts only when `Create` writes the fragment that carries it.** SchemaKit writes the
  statement for every object in the model and collects what its parts carry. If your statement leaves
  the fragment out, nobody hears of the finding
  (`A_finding_on_a_part_the_create_leaves_out_is_not_reported`). Then attach it to a fragment you do
  write. SchemaKit's own index does this for a collation it leaves out because the column has it
  already (`A_collation_the_server_would_shorten_is_refused_also_where_it_is_the_columns_own`).
- **`Create` writes its statement and does nothing else.** SchemaKit calls it for every object in the
  model, also when no migration creates the object. If it throws, no migration can be created.
- **Give your findings a prefix of your own.** The id is permanent and your users search for it.
  `SK` belongs to SchemaKit, and an id in the kernel's ranges throws
  (`A_finding_under_an_id_of_SchemaKits_own_is_refused`).

`Placement` puts your objects among the others. `AfterTables` is for what is attached to a table: it
is dropped before EF Core's operations and created after them. A lower order is created earlier.
SchemaKit's own indexes have 10, its exclusion constraints 20 and its row guards 30.
`BeforeTables` is for what a column is made of, such as a type
(`Contributors_are_ordered_by_their_placement_around_ef_cores_operations`).

## Write the statements

```csharp
public sealed partial class BloomContributor
{
    protected override void Create(BloomDescriptor index, SchemaSql sql)
    {
        var concurrently = index.Concurrently.Value ? sql.Fragment($"CONCURRENTLY ") : SqlFragment.Empty;
        var with = index.Length is { } length ? sql.Fragment($" WITH (length = {length})") : SqlFragment.Empty;
        var where = index.Where.IsEmpty ? SqlFragment.Empty : sql.Fragment($" WHERE {index.Where}");

        sql.Statement(
            $"CREATE INDEX {concurrently}{index.Name.Name} ON {index.Table} USING bloom ({sql.List(index.Keys)}){with}{where}",
            suppressTransaction: index.Concurrently.Value);
    }

    protected override void Drop(BloomDescriptor index, SchemaSql sql)
        => sql.Statement($"DROP INDEX {index.Name}");
}
```

A statement is an interpolated string. Its holes take identifiers, tables, fragments, operators and
whole numbers, and each is delimited as the provider does it. There is no hole for a string, so a
name from the model cannot get into your SQL without its quotes: `{index.Name.Name.Name}` does not
compile (`KernelProbeTests`).

- **The text between the holes is yours, and nobody checks it.** The same is true if you build a
  `SqlHandler` yourself and call its `AppendLiteral`. The compiler warns when you pass it anything
  but a constant (CA1857), and that is all. SchemaKit trusts you here.
- **Make names and values through the dialect:** `sql.Dialect.Identifier` for a name of the model,
  `Name` for one the database defines, `Collation` for a collation, `sql.Literal` for a text.
- **Do not write the terminator.** `Statement` adds it, and one of yours fails
  (`A_statement_that_brings_its_own_terminator_is_refused`).
- **Never write `DROP … IF EXISTS`.** It fails (`A_drop_that_cannot_fail_is_refused`). If the object
  is gone, the database and the model disagree, and your user has to know. Do not write
  `IF NOT EXISTS` or `CREATE OR REPLACE` either: with a name that is taken, the migration has to fail.
- **Drop an object as your database names it.** `DROP INDEX {index.Name}` writes the schema.
  Without it, PostgreSQL drops the first index of that name on the search path, which can be
  another schema's (`An_unqualified_drop_removes_another_schemas_index`). A constraint is dropped
  through its table instead: `ALTER TABLE … DROP CONSTRAINT`.
- **`suppressTransaction` is for a statement that cannot run in a transaction,** such as
  `CREATE INDEX CONCURRENTLY`. PostgreSQL cannot run it in an idempotent script. Generating that
  script then fails and names your object (`The_way_that_does_not_carry_it_is_refused_and_no_other`).

## Say how it changes

```csharp
public sealed partial class BloomContributor
{
    protected override SchemaChange Plan(BloomDescriptor from, BloomDescriptor to, SchemaSql sql)
    {
        if (!from.WithName(to.Name).Equals(to)) return new SchemaChange.Rebuild();

        sql.Statement($"ALTER INDEX {from.Name} RENAME TO {to.Name.Name}");
        return new SchemaChange.InPlace();
    }
}
```

SchemaKit calls `Plan` with two descriptors of one object that are not equal. For an object that is
placed `AfterTables`, as an index is, there are three answers:

- **`SchemaChange.InPlace`:** you wrote the statements that change it, and they run after EF Core's
  own. If EF Core gives the object's old or new name to something else in the same migration,
  SchemaKit drops and creates the object instead
  (`A_rename_whose_old_name_EF_Core_takes_is_a_drop_before_and_a_create_after`).
- **`SchemaChange.Rebuild`:** SchemaKit calls `Drop` and `Create`. You write nothing.
- **`SchemaChange.None`:** the database holds no difference. You write nothing.

An answer that does not fit the statements throws
(`A_plan_whose_answer_and_statements_disagree_is_refused`). If you do not know whether your database
can change something in place, answer `Rebuild`.

**An object placed `BeforeTables` cannot be rebuilt,** because tables are made of it:

- **`Rebuild` throws** (`What_tables_are_made_of_changes_in_place_or_not_at_all`). So does
  `RebuildAround` from `ImpactOf`
  (`What_tables_are_made_of_cannot_be_rebuilt_around_an_operation`), and an `InPlace` rename whose old
  or new name something else holds (`What_tables_are_made_of_is_not_rebuilt_around_a_collision`). If your
  database cannot change the object in place, your user declares the changed one under another name.
- **`InPlace` runs earlier.** Its statements run before the first table EF Core creates and the first
  column it adds or alters, so a new table can already use the change
  (`What_tables_are_made_of_is_changed_ahead_of_the_tables`).

## Say what EF Core's changes do to it

This is the method to get right. EF Core renames, alters and drops the columns your object reads. It
does not know your object, so you say what the database does to it. SchemaKit asks before it asks
`Plan`, and also when your user did not change the object:

```csharp
public sealed partial class BloomContributor
{
    private const ColumnAlteration ReadAgain = ColumnAlteration.Type | ColumnAlteration.Collation | ColumnAlteration.Other;

    protected override Impact ImpactOf(BloomDescriptor index, BaseChange change)
    {
        // SQL written by hand in the condition: the index may read any column of its table.
        var byHand = index.Dependencies.Any(read => read is Dependency.WholeTable);

        return change switch
        {
            BaseChange.ColumnRenamed or BaseChange.TableRenamed or BaseChange.TableMoved
                => byHand ? new Impact.RebuildAround() : new Impact.Follows(),

            BaseChange.ColumnAltered altered when (altered.What & ReadAgain) != 0 && (byHand || Reads(altered.Column, ColumnRole.Condition))
                => new Impact.RebuildAround(),
            BaseChange.ColumnAltered altered when byHand || Reads(altered.Column) => new Impact.Unaffected(),
            BaseChange.ColumnAltered => new Impact.RebuildAround(),

            BaseChange.ColumnDropped dropped when Reads(dropped.Column) => new Impact.Lost(),
            BaseChange.ColumnDropped => new Impact.RebuildAround(),

            BaseChange.TableDropped or BaseChange.TableRebuilt => new Impact.Lost(),
            BaseChange.BaseObjectChanged => new Impact.RebuildAround(),
        };

        bool Reads(Identifier column, ColumnRole? role = null)
            => index.Dependencies.OfType<Dependency.Column>().Any(read => read.Name.Equals(column) && (role is null || read.Role == role));
    }
}
```

| Answer | What it means | What SchemaKit does |
|---|---|---|
| `Impact.Unaffected` | The object stays as it is | Nothing |
| `Impact.Follows` | The database carries the rename into the object | Nothing, and compares the two descriptors under the new names |
| `Impact.Lost` | The database drops the object without a word | Creates it again, if the model still declares it |
| `Impact.RebuildAround` | The change fails while the object exists, or leaves it wrong | Drops it before the change, creates it after |

A wrong `Unaffected` or `Follows` is the worst mistake you can make here. The migration runs without
an error, and the database is not what the model says. So:

- **Ask the server for every row, not the documentation.** Create the object, run the `ALTER` EF Core
  writes, and read the catalog. `PackageOfThePageLiveTests` does it for this page on PostgreSQL 16
  and 18. For the first two answers, also compare with a new database.
- **Answer `RebuildAround` when you do not know.** For an object placed `AfterTables` it costs time and
  is never wrong.
- **Write no default arm.** `BaseChange` is closed, so the compiler reports a case you left out
  (CS8509, or CS8846 where another arm for it has a `when`), and a new case in a later version too.
  `GuideProbeTests` takes each case out of the method above and holds that.
- **SQL written by hand is built again around a rename.** PostgreSQL carries the new name into the
  index. The text in the model still has the old one.
- **Look at the condition for a changed type.** PostgreSQL keeps the condition as it was parsed for
  the old type. An index on a new database compares by the new one.
- **Every name is the one from before the migration,** as in your descriptor, whatever else the
  migration renames (`Every_change_of_a_column_is_told_in_the_sources_names`).

If several changes touch your object, the answer that asks for most counts, and `Plan` is not asked
(`The_answer_that_asks_most_decides`, `A_changed_object_is_not_planned_when_the_operation_decides`).

## Claim the name and check the model

```csharp
public sealed partial class BloomContributor
{
    // An index is named among the relations of its table's schema.
    protected override IEnumerable<NameClaim> Claims(BloomDescriptor index)
        => [new NameClaim(PgNameKinds.Relation, new SchemaScope.Schema(index.Name.Schema), index.Name.Name)];

    // Nothing of the model as a whole: PostgreSQL keeps any number of indexes on a table.
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<BloomIndex, BloomDescriptor> model) => [];
}
```

**`Claims`** says where the object's name is taken. SchemaKit compares it with every other declared
object and with EF Core's own tables, keys and indexes. When two take one name, the model is
rejected with `SK1001`, before a migration exists. Use the kinds of name your provider's package
hands out, here `PgNameKinds`. A kind is an object and not a text: if you make a new one with the
same words, it collides with nothing (`A_kind_of_name_is_the_value_it_was_made_as`). An object can
claim several names. An exclusion constraint claims its name as a constraint and as an index.

**`Check`** is for a rule about several objects, such as "one clustered index for each table". It
gets all your objects of the current model at once, and EF Core's tables with their keys and
indexes (`The_check_is_handed_every_object_of_its_owner_and_the_relational_model`). It is never asked
about a snapshot (`A_snapshot_is_never_checked`). SchemaKit shows its findings together with all
others.

Both are mandatory, like `Plan` and `ImpactOf`: a contributor without one does not compile
(`KernelProbeTests`). When there is nothing to check, return an empty list. A null throws
(`An_answer_that_is_null_or_holds_a_null_is_refused_and_an_empty_one_is_taken`).

One more member has a default. Override `OrderOf` when the order of your own objects matters for
speed, and only then: SQL Server builds all other indexes of a table again when its clustered index
comes last. An object that must exist first is a dependency, not an order
(`A_contributor_orders_its_own_objects_and_no_others`).

## Give your users a method

```csharp
public static class PgSchemaBloomExtensions
{
    public static PgDeclaration<TEntity, BloomIndex> Bloom<TEntity>(
        this PgSchema<TEntity> pg,
        [DeclarationLambda("PostgreSQL", Role = "Path")] IEnumerable<Expression<Func<TEntity, object?>>> columns,
        [DeclarationLambda("PostgreSQL")] Expression<Func<TEntity, bool>>? where = null,
        int? length = null,
        bool concurrently = false,
        string? name = null)
        where TEntity : class
        => new(new BloomIndex([.. columns.Select(PathOf)])
        {
            Name = name,
            Length = length,
            Where = where is null ? null : PgSchema.Where(where).Predicate,
            Concurrently = concurrently,
        });

    private static string PathOf(LambdaExpression column)
        => KeyTarget.Of(column, PgSchema.Spelling) is KeyTarget.Column { Path: var path }
            ? path
            : throw new ArgumentException($"A bloom index takes a property, and '{column}' is more than one.", nameof(column));
}

[AttributeUsage(AttributeTargets.Parameter)]
internal sealed class DeclarationLambdaAttribute(string spelling) : Attribute
{
    public string Spelling { get; } = spelling;

    public string? Role { get; set; }
}
```

- **`KeyTarget.Of` and `PgSchema.Where` translate a lambda.** What they cannot translate throws in
  `OnModelCreating`, on your user's line. The SQL is spelled as Npgsql's queries spell it. If it were
  spelled another way, PostgreSQL would not use the index for them.
- **The attribute reports that error in the build.** SchemaKit's analyzer looks for a parameter with
  an attribute named `DeclarationLambdaAttribute`, in any namespace. Its one constructor argument
  names the provider. `Role = "Path"` says that the parameter takes one property and nothing else
  (`SK2012`). The only other role is `"SqlServerFilter"`, for the condition of a filtered index
  (`SK2013` to `SK2016`). Your package declares the attribute itself, and it can be internal
  (`A_lambda_written_into_Hnsw_is_reported_exactly_when_the_factory_refuses_it`).
- **`PgDeclaration` carries the entity type.** So an index made for one entity does not compile on
  another.
- **An index cannot be declared over an interface.** `DeclarePostgres` rejects a declaration of
  another package that was made for an interface, because it cannot see which members it reads
  (`A_key_made_over_an_interface_is_refused_by_DeclarePostgres`).

## Register it

```csharp
public static class BloomRegistration
{
    public static NpgsqlDbContextOptionsBuilder UseSchemaKitBloom(this NpgsqlDbContextOptionsBuilder builder)
    {
        builder.UseSchemaKit();

        var core = ((IRelationalDbContextOptionsBuilderInfrastructure)builder).OptionsBuilder;
        ((IDbContextOptionsBuilderInfrastructure)core).AddOrUpdateExtension(new BloomOptionsExtension());
        return builder;
    }
}

internal sealed class BloomOptionsExtension : IDbContextOptionsExtension
{
    public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services) => services.AddSchemaContributor<BloomContributor>();

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "using SchemaKit.Bloom ";

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) => debugInfo["Acme:SchemaKit:Bloom"] = "1";
    }
}
```

Your users call your method in place of `UseSchemaKit()`:

```csharp
services.AddDbContext<CatalogContext>(options => options.UseNpgsql(connectionString, o => o.UseSchemaKitBloom()));
```

- **`AddSchemaContributor` is what allows the declaration.** A contributor that gets into the
  services another way is not counted, and `OnModelCreating` throws. It takes a class that derives
  from `SchemaContributor` or `ModelSchemaContributor`, since those check your answers. One that
  implements `ISchemaContributor` itself throws
  (`A_contributor_that_implements_the_interface_itself_is_refused_where_it_is_added`).
- **Do not replace EF Core's differ or its SQL generator.** SchemaKit throws when somebody replaces
  one after it (`C06_replace_service_after_schemakit_is_refused`). Your contributor is all you need.
- **Resolve nothing while the model is built.** `ApplyServices` adds services and makes none. The
  dialect reads the finished model, and so may your contributor's constructor. A service that asks
  for either while `OnModelCreating` runs asks for a model that is not there yet. SchemaKit
  itself makes them for the first migration it compares
  (`A_context_that_declares_nothing_never_builds_the_dialect`).
- **`SchemaKitPackages.RequireKernel` is not for you.** SchemaKit's own packages call it first, to
  reject a kernel of another version. It compares your package's version with the kernel's, so it
  throws for any package that has version numbers of its own
  (`A_package_of_another_version_is_refused_with_both_versions_and_both_names`). The exact version in
  your project file is your check.

## Let your users check the database

`VerifySchemaKitAsync()` [compares a database with the model](check-the-database.md). Your
contributor takes part when it implements `ICatalogProbe`:

```csharp
public sealed partial class BloomContributor : ICatalogProbe
{
    public async Task<IReadOnlyList<CatalogFinding>> ProbeAsync(
        IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken)
    {
        List<CatalogFinding> findings = [];
        foreach (var index in objects.Cast<BloomDescriptor>())
            findings.Add(await FindAsync(index, context, cancellationToken));

        return findings;
    }

    private static async Task<CatalogFinding> FindAsync(BloomDescriptor index, CatalogProbeContext context, CancellationToken cancellationToken)
    {
        await using var command = context.Connection.CreateCommand();
        command.Transaction = context.Transaction;
        command.CommandText =
            """
            SELECT am.amname::pg_catalog.text
            FROM pg_catalog.pg_class i
            JOIN pg_catalog.pg_namespace n ON n.oid = i.relnamespace
            JOIN pg_catalog.pg_am am ON am.oid = i.relam
            WHERE i.relname = @name AND n.nspname = COALESCE(@schema::pg_catalog.text, 'public')
            """;
        command.Parameters.Add(new Npgsql.NpgsqlParameter("name", index.Name.Name.Name));
        command.Parameters.Add(new Npgsql.NpgsqlParameter("schema", (object?)index.Name.Schema?.Name ?? DBNull.Value));

        return await command.ExecuteScalarAsync(cancellationToken) switch
        {
            null    => new CatalogFinding.Missing(),
            "bloom" => new CatalogFinding.Unverifiable("only its name and its access method are compared"),
            var other => new CatalogFinding.Different([new CatalogDifference("access method", "bloom", (string)other)]),
        };
    }
}
```

- **`Present` means compared in full.** This probe looks at the name and the access method. It does
  not compare the columns, the condition or the length, so it says `Unverifiable` and names what it
  did compare. A report is clean only when every object is `Present`
  (`A_report_is_clean_only_when_every_object_is_present`).
- **It is optional, and leaving it out is not silent.** Without a probe, each of your objects is
  `Unverifiable` (`A_contributor_without_a_probe_is_unverifiable_and_the_report_is_not_clean`).
- **Answer once for each object, in the order you got them.** Anything else throws
  (`An_answer_that_is_not_one_finding_for_each_object_is_refused`).
- **Write nothing when `context.MayWrite` is false.** Otherwise you may write what you roll back.
- **Put `pg_catalog` in front of every name.** Without it, a temporary table named `pg_class` is
  read in the catalog's place
  (`A_temporary_table_named_like_one_of_the_catalogs_is_not_read_in_its_place`).

## Test it

SchemaKit's own objects are held to these four checks. There is no package for them yet. One is
planned for 11.1 ([#120](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/120)).

1. **A model against its own snapshot is an empty migration, both ways.** This finds an option you
   lose in `Write` or `Read`, and a descriptor that does not compare by value.
2. **A migration leaves what `EnsureCreated()` creates.** Migrate one database, create another, and
   compare the catalog.
3. **Each answer of `ImpactOf` is what the server does.**
4. **Each name you claim is refused by the server when it is taken,** and each name you do not claim
   is not.

Two test projects of this repository are packages like yours. Neither can see SchemaKit's internals:

- [the pgvector index](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/tree/main/test/CodoMetis.EFCore.SchemaKit.Pgvector.Tests),
  with a longer probe
- [the second provider](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/tree/main/test/CodoMetis.EFCore.SchemaKit.SecondProvider.Tests),
  an index and a trigger for SQL Server and an index for SQLite, with a dialect of its own for each

`PackageOfThePageTests` and `PackageOfThePageLiveTests` run the first three checks for the package on
this page.

## Other kinds of object

**An object on no table,** such as a function or a type. Its declaration also implements
`IModelSchemaObject`, which adds a schema and a signature. The contributor derives from
`ModelSchemaContributor`, and its `Resolve` gets a `SchemaResolver`, which has no table. Your user
declares it on the model's builder. On an entity type it throws, and so does a table's object on the
model (`An_owner_declared_where_its_contributor_does_not_resolve_is_refused_where_it_is_written`).
The function of the [row guards](row-guards.md) is such an object.

**A statement that has to stand alone,** such as `CREATE TRIGGER` on SQL Server. EF Core writes a
migration into a script as one batch, and SQL Server takes a trigger only as the first statement of
one. So hand it to `EXEC` as a constant, which the dialect writes with its quotes escaped:

```csharp
internal static class StockTrigger
{
    public static void Create(QualifiedName name, TableRef table, SchemaSql sql)
    {
        var create = sql.Fragment($"CREATE TRIGGER {name} ON {table} AFTER DELETE AS SET NOCOUNT ON");
        sql.Statement($"EXEC({sql.StatementConstant(create)})");
    }
}
```

`SqlServerTriggerLiveTests` applies one that way, from a script and from code. A provider without a
SchemaKit package has no such constant, and the call throws
(`The_kernels_own_dialect_writes_no_constant`).

**A database without a SchemaKit package.** Reference the kernel, `CodoMetis.EFCore.SchemaKit`, and
call its `UseSchemaKit()`. Your user then declares through `Declare` on the entity type's metadata,
or through a method you write around it. You get the kernel's dialect. It quotes as the provider
does, and guesses which names collide from what most databases share. For what it cannot know it
throws: an extension, a member of a JSON document, `StatementConstant`. Derive your own from
`SchemaDialect`, and replace the service `ISchemaDialect` with it in `ApplyServices`. To take
lambdas, derive from `SqlSpelling` as well.

A spelling can say which columns it knows. Override `IsMeasured`, and return `false` for a pair of a
store type and a C# type you have not checked on your database. Your user's model then fails to build when
a value stands beside such a column, and the message names `Sql.Unchecked(…)` as the way to take it. If you
do not override it, every column is taken (`A_spelling_that_says_nothing_takes_every_column`). Override
`WhyNotOrdered` as well if your database has enum types with an order of their own, and `WhyNotJoined` if a `+` beside one
of its column types makes something else than a text, as an array does on PostgreSQL. Your user's key then
fails to build with the reason you return (`A_key_is_refused_for_what_its_spelling_does_not_join`). If you do
not override it, every key is joined (`A_spelling_that_does_not_say_what_it_joins_joins_every_key`). Inside `Sql.Unchecked(…)` it is taken where
EF Core has a query for it, and `IsCastInTheQuery` and `IsCoalescedInTheQuery` of each operand tell you what
that query does with it. Override `ConcatenationWithGroups` if your users' keys should serve a query that puts the
empty text in place of a whole group, as in `x.Code + (x.Data + x.Nick)`. Look at what your provider's query writes
inside the group first: SQLite's has a `+` there, which adds two numbers. If you do not override it, the key is
joined from left to right (`A_group_the_query_coalesces_as_one_is_one_operand_of_a_key`).

If you take lambdas with PostgreSQL's or SQL Server's own spelling, `PgSchema.Spelling` or
`SqlServerSchema.Spelling`, that package's list holds for your lambdas too. It has none of an extension's
types, so your users put a comparison with one into `Sql.Unchecked(…)`
(`A_vector_beside_anything_is_refused_without_the_marker`).

**An object an earlier package of yours declared.** Two classes let your users keep their
migrations:

- `LegacyDeclarationReader` reads the earlier annotation out of a snapshot and returns your
  declarations. If they are the same objects, the first migration is empty
  (`What_the_old_format_holds_and_the_model_declares_is_the_same_object`). Throw for anything it
  cannot say: an object you leave out is created a second time.
- `LegacyOperationRewriter` replaces an operation in an old migration that only the earlier package
  could write as SQL. It names each annotation it reads, and changes nothing on the operation itself
  (`A_rewriter_that_changes_an_annotation_of_the_operation_is_refused_and_the_annotations_are_put_back`).

## What your package cannot do yet

SchemaKit's own packages have more than you do. Each point has an issue:

- **Compare an expression or a condition with the catalog.** PostgreSQL stores its own text of it.
  SchemaKit creates the object on a temporary table and compares the two texts. You can only say
  `Unverifiable` ([#425](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/425)).
- **Read a storage parameter as PostgreSQL does.** The server reads `fillfactor = 070` as 56, since
  a zero in front makes the number octal
  ([#433](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/433)).
- **Read the catalog without a risk to your user's transaction.** A query of yours that fails inside
  one ends it. SchemaKit's own readers use a savepoint
  ([#434](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/434)).
- **Reuse the answers for an index.** SchemaKit has the table of what PostgreSQL does to an index.
  This page's `ImpactOf` is written by hand
  ([#435](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/435)).
- **Reject a JSON member PostgreSQL does not take in an index,** such as a date. The migration fails
  when it runs (42P17)
  ([#436](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/436)).

Two limits hold for SchemaKit's own packages too:

- **Name the row a column belongs to.** The resolver writes a condition's columns bare. A trigger
  needs `OLD.` in front of each, so you have to walk the condition's segments yourself
  ([#629](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/629)).
- **Keep two routines of one name.** PostgreSQL tells them apart by their arguments. A descriptor, a
  dependency and a claim have no place for those, so the model is rejected with `SK1004`
  (`Two_overloads_of_a_function_are_refused_in_the_contexts_own_model`)
  ([#630](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/630)).
