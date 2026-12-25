# CodoMetis.EFCore.SchemaKit: types, surface and engines

Design for #11, written 2026-10-19 against `EFCore.ComplexIndexes` 5.4.1, the .NET 11 SDK
11.0.100-rc.2, EF Core 11.0.0-rc.2 (dotnet/efcore `release/11.0` at `c8a9187`) and Npgsql 11.0.0-rc.2
(`b038505`), in CaffeinatedCoder/EFCore.ComplexIndexes; `ROADMAP.md` means that repository's. Its public
surface (sections 1 to 8) was accepted on 2026-11-11. Sections 9 and 10 were rewritten on 2026-12-24 to
the core that was decided and built (#36), and the other sections corrected where the plan had
overridden them. [schemakit-core-plan.md](schemakit-core-plan.md) has the decisions, the measurements and
the order of the releases, and holds where the two disagree. Sections 8, 11 and 14 are the record of what
was weighed and planned then.

The rule is the one the CodoMetis.ValueRanges range types follow: **a declaration PostgreSQL or SQL
Server would reject does not compile.** It reaches past the public surface: the same closed
vocabulary governs the engines underneath, so an extension package cannot render an unresolved path
or an unquoted name either. Every "does not compile" claim below names a probe, which compiles the
forbidden code as a separate assembly, warnings as errors, and asserts the diagnostic. Each probe also
compiles an allowed twin that differs only in the forbidden part, so no probe can pass on an unrelated
typo. The probes run against the shipped assemblies: in
[`test/SchemaKit.ApiProbes`](../test/SchemaKit.ApiProbes) with the SDK's own compiler (`KernelProbeTests`,
`PostgresProbeTests`, `WalkthroughProbeTests`), and beside each package's tests (`PgIndexProbeTests`,
`PgExclusionProbeTests`, `SqlServerIndexProbeTests`). `ProbeCatalogue` compiles the P probes against the
prototype this design was written with, and is the only one with `P3.overlaps-on-text`,
`P7.filter-of-another-entity` and `V1.operand-by-extension-member`.

- [1. Summary](#1-summary)
- [2. Code culture: what SchemaKit takes from EF Core and Npgsql](#2-code-culture-what-schemakit-takes-from-ef-core-and-npgsql)
- [3. Language features this design relies on](#3-language-features-this-design-relies-on)
- [4. The type model, from declaration to SQL](#4-the-type-model-from-declaration-to-sql)
- [5. Principles](#5-principles)
- [6. Core concepts](#6-core-concepts)
- [7. The chosen surface: declarations are values](#7-the-chosen-surface-declarations-are-values)
- [8. The alternatives and why they lose](#8-the-alternatives-and-why-they-lose)
- [9. The engines](#9-the-engines)
- [10. Extending SchemaKit from a CodoMetis package](#10-extending-schemakit-from-a-codometis-package)
- [11. CodoMetis.TypeKit](#11-codometistypekit)
- [12. What is left out (#3)](#12-what-is-left-out-3)
- [13. Every 5.x call and its new form](#13-every-5x-call-and-its-new-form)
- [14. The first slice: 11.0.0-preview.1 (#2)](#14-the-first-slice-1100-preview1-2)
- [15. Room for the horizon](#15-room-for-the-horizon)
- [16. Open questions for the maintainer](#16-open-questions-for-the-maintainer)

## 1. Summary

**Declarations are immutable values. A typed factory builds them from lambdas, one call applies a
list of them to EF's model, and engines with typed stages carry them to SQL.** Each contributor
(indexes, exclusion constraints, later guards, policies, ltree paths) owns a C# 15 `closed` record
union whose cases carry exactly the options the database accepts, so an option the database would
refuse is a parameter or a method that does not exist. Underneath, a declaration is resolved into a
value-equal descriptor of identifiers and SQL fragments, and rendered through a builder that has no
hole for a string. The kernel stores, diffs and orders declarations through one open interface and
never switches over a contributor's types.

```csharp
public sealed class RoleGrantConfiguration : IEntityTypeConfiguration<RoleGrant>
{
    public void Configure(EntityTypeBuilder<RoleGrant> b) => b.DeclarePostgres(pg =>
    [
        pg.Exclusion(
            pg.Equal(x => x.GranteeId).Equal(x => x.RoleId).Overlaps(x => x.Period),
            where: x => x.RevokedAt == null,
            name: "ex_role_grant_active_period"),

        pg.Unique(x => x.Code.ToLower(), where: x => x.RevokedAt == null, nullsDistinct: false),

        pg.Gin(x => x.Payload, GinOpClass.JsonbPathOps),
    ]);
}
```

- **Surface** ([7](#7-the-chosen-surface-declarations-are-values)): of three surfaces compared
  ([8](#8-the-alternatives-and-why-they-lose)), this one makes all nine principles hold, is immutable
  all the way through, and puts each method's options in signature help.
- **Engines** ([9](#9-the-engines)): type mapping defers to the provider's mappings
  and never to a CLR type; expressions are checked at declaration and become SQL when the model is
  finalized, with EF's query pipeline as the test oracle; the differ is a decorator that places
  design-time `SqlOperation`s among EF's sorted operations; annotations are
  `CodoMetis:{Owner}:{hash}` with the 5.x format read forever.
- **Extension** ([10](#10-extending-schemakit-from-a-codometis-package)): an ltree contributor is
  compiled end to end against the shipped assemblies, and most mistakes its author could make are
  compile errors.
- **TypeKit** ([11](#11-codometistypekit)): not adopted for 11.0.0; its `[Record]` analyzer is the
  one piece worth a later dependency.
- **First preview** ([14](#14-the-first-slice-1100-preview1-2)): the kernel plus exclusion
  constraints end to end.

## 2. Code culture: what SchemaKit takes from EF Core and Npgsql

SchemaKit sits inside EF Core's migrations pipeline and beside Npgsql's provider, so it should read
like them: services with explicit dependencies, plugins resolved as lists, annotations as the
model's extension slot, one generator method per operation, type mappings as the single source of
store-type truth. Read at dotnet/efcore `release/11.0` (`c8a9187`, 2026-10-16) and npgsql/efcore.pg
`v11.0.0-rc.2` (`b038505`, 2026-10-18). Where SchemaKit departs, the departure is the point of the
row.

| EF Core / Npgsql | What it does | SchemaKit |
|---|---|---|
| `*Dependencies` sealed records (`MigrationsSqlGeneratorDependencies`, `RelationalTypeMappingSourceDependencies`) | A service's constructor takes one record, so adding a dependency never breaks a derived class; consumers swap members with `with` | **Follows.** What a package derives from takes a record: `SchemaContributorDependencies`, which holds nothing yet, and `SchemaDialectDependencies` (the provider's `ISqlGenerationHelper` and `IRelationalTypeMappingSource`) |
| `MigrationsModelDiffer`'s positional five-parameter constructor, "internal API" docs on `GetDifferences` | The one service without a record; a subclass breaks when EF adds a parameter (EF 12 adds a sixth) | **Departs.** SchemaKit's differ is a decorator and derives from nothing of EF's, so a sixth parameter is nobody's problem ([9.1](#91-services-and-registration)). Contributors never see EF's differ |
| Plugin interfaces resolved as `IEnumerable<T>` (`IRelationalTypeMappingSourcePlugin` singleton, `IMethodCallTranslatorPlugin` scoped, `IConventionSetPlugin` scoped) | Extension without replacing a single service; first non-null wins for type mappings | **Follows.** `ISchemaContributor` is a multi-registration, scoped, since a contributor may take what reads the context's model |
| `UseNodaTime()` on `NpgsqlDbContextOptionsBuilder`, `NpgsqlNodaTimeOptionsExtension`, `AddEntityFrameworkNpgsqlNodaTime()`, `Validate` checking the plugin reached the internal provider, `PopulateDebugInfo["Npgsql:UseNodaTime"]` | The provider-plugin idiom, copied by CodoMetis.ValueRanges | **Follows:** `UseSchemaKit()`, `SchemaKitOptionsExtension`, `AddEntityFrameworkSchemaKitNpgsql()`, `PopulateDebugInfo["CodoMetis:SchemaKit"]` |
| `ReplaceService` | Last registration wins, silently | **Departs.** SchemaKit wraps what was there before it and checks nobody replaced it afterwards ([9.9](#99-the-ownership-check-8)) |
| `IAnnotatable`, `ConfigurationSource`, prefixes (`Relational:`, `SqlServer:`, `Npgsql:`) | Annotations are the model's extension slot; explicit configuration outranks conventions | **Follows.** Declarations are annotations under `CodoMetis:` ([9.7](#97-annotations-and-the-snapshot-9)) |
| `NpgsqlAnnotationCodeGenerator` turns `Npgsql:*` annotations into fluent calls in snapshots | Snapshots read like configuration | **Departs.** SchemaKit annotations stay `HasAnnotation("CodoMetis:…", json)` in snapshots: a snapshot must not depend on public method names, and the declaration API is the part most likely to change between majors |
| `MigrationsSqlGenerator`: one virtual `Generate(XOperation, …)` per operation, dispatch by exact type, `UnknownOperation` on a miss | A new operation type is impossible without replacing the generator and the C# operation generator | **Follows the consequence.** Contributors emit only `SqlOperation`, the one operation type that round-trips through scaffolding, `Sort` and apply unchanged ([9.6](#96-sql-generation)) |
| `ISqlGenerationHelper.DelimitIdentifier`; Npgsql's quotes only when needed | Identifiers are delimited in one place | **Follows.** The dialect delegates to the provider's helper; nothing in a contributor spells a quote |
| `RelationalTypeMapping` (`StoreType`, `GenerateSqlLiteral`, `ElementTypeMapping`), `NpgsqlRangeTypeMapping.SubtypeMapping`, **`INpgsqlRangeTypeMapping`** (new in Npgsql 11, PR #3975) | The provider knows the store type; Npgsql's validator asks the mapping, not the CLR type, whether a column is a range | **Follows for the store type and for a value compared with a property** ([9.2](#92-type-mapping)). It does not ask for range-ness: a ValueRanges column goes in by `WithUncheckedOperator`, and SchemaKit knows nothing of ValueRanges |
| `RelationalSqlTranslatingExpressionVisitor` + `IMethodCallTranslator` plugins + `QuerySqlGenerator` | LINQ to SQL, inside a query compilation context | **Departs, with EF as the oracle** ([9.3](#93-expression-translation)): declaration lambdas are translated without a query context, into segments of SQL, and checked against EF's query rendering in tests |
| `IModelValidator`, `CoreStrings`/`RelationalStrings`, `IDiagnosticsLogger<DbLoggerCategory.Migrations>` | Validation throws the first error; warnings are logged events with ids | **Departs:** SchemaKit collects every finding of the model into one exception, each naming its objects, and has no warnings ([9.8](#98-validation-and-diagnostics)) |
| Closed unions | None in EF Core or Npgsql: hierarchies there are open (`SqlExpression`, `MigrationOperation`) and dispatch by `switch` with a default or by dictionary | **Departs**, on purpose: this is what the design adds ([section 4](#4-the-type-model-from-declaration-to-sql)) |

## 3. Language features this design relies on

Checked on 2026-10-19, on the installed SDK 11.0.100-rc.2.26504.105 (Roslyn 5.12.0-1.26504.105),
against Microsoft Learn's [What's new in C# 15](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-15)
(2026-09-11), the [`closed` modifier](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/keywords/closed)
and [union types](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/builtin-types/union)
pages (2026-08-14), the csharplang [closed hierarchies](https://github.com/dotnet/csharplang/blob/main/proposals/csharp-15.0/closed-hierarchies.md)
and [unions](https://github.com/dotnet/csharplang/blob/main/proposals/csharp-15.0/unions.md) speclets,
and CaffeinatedCoder/CodoMetis.ValueRanges#148's probe.

| Feature | Version | What this design uses it for | Verified |
|---|---|---|---|
| `closed` classes | C# 15 | Every contributor's declaration union and every fixed option set | `closed` is implicitly abstract (`abstract closed` is CS9384), class-only (CS0106 on a struct or interface). A switch over the direct cases needs no discard; a missing case is CS8509, a warning, an error under `TreatWarningsAsErrors`. Deriving in another assembly is CS9382. Exhaustiveness holds **across assemblies** with the SDK's compiler: a consumer's complete switch over `PgIndex` compiles clean. Roslyn 5.9.0 gets that last point wrong, which is why the probes compile with the SDK's own compiler (#15). `IsClosedTypeAttribute` is in `System.Private.CoreLib` on net11.0, so no polyfill. |
| Extension members | C# 14 | The seam for other packages to add factory methods | Shipped with .NET 10 |
| `field` keyword | C# 14 | `init => field = Check(value)`: the run-time guard for what bypasses the types (`with`, the annotation reader) | Shipped |
| Collection expressions, `[CollectionBuilder]` | C# 12 | Key lists: `[pg.Key(x => x.A), pg.Key(x => x.B).Desc()]`, each element converted to the method's key type | Shipped |
| Interpolated string handlers | C# 10 | `SqlHandler`: DDL holes that accept dialect-checked values and no `string` ([9.6](#96-sql-generation)) | Shipped |
| Static abstract interface members | C# 11 | `ISchemaDeclaration<TSelf>`: the read model deserializes a contributor's annotations without a service provider | Shipped |
| `union` | C# 15 | **Not used** in the first slice ([below](#why-closed-records-and-not-union)) | Compiles on net11.0 rc.2 with the runtime's `UnionAttribute` and `IUnion` |

Both C# 15 features compile at the default `LangVersion` (15.0) on rc.2, with no `preview` switch,
and `LangVersion` 14 rejects them (CS9327 for `closed`). Learn still labels C# 15 preview and no page
says the features are final. (.NET 11 is out since: `global.json` pins SDK `11.0.100` with
`rollForward: latestPatch`, and the probes run on that SDK's compiler, #15.)

### Why closed records and not `union`

ValueRanges reached the same answer in its CaffeinatedCoder/CodoMetis.ValueRanges#148 and CaffeinatedCoder/CodoMetis.ValueRanges#149, and the reasons carry over:

- A union combines types that already exist; SchemaKit's cases are its own types, and they share
  members (`Name`, `Where`, `Concurrently`) that a union cannot declare.
- A union is a struct over `object? Value`: value-type cases box, the default value is an empty
  union, and there is no `with`. Records give value equality, `with` and inheritance for free.
- System.Text.Json's union support recognizes the BCL attribute only, and the annotation format
  is JSON ([section 9.7](#97-annotations-and-the-snapshot-9)).

`union` stays available for a place where it does fit: combining existing, unrelated types, such as
a storage-parameter value of `int`, `bool` or `string` if a contributor needs one.

## 4. The type model, from declaration to SQL

The public surface is the visible end of one type model that also governs the internals. A
declaration passes four stages, and each stage is a type the next one cannot be handed in place of
another:

```
  OnModelCreating                         dotnet ef migrations add / EnsureCreated / pending check
  ────────────────                        ─────────────────────────────────────────────────────────
  PgSchema<TEntity>                        TableResolver                 SchemaSql
  typed factory          ──►  PgIndex  ──► (paths → columns,  ──►  PgIndexDescriptor ──► (holes: Identifier,  ──► SqlOperation
  (lambdas, options)          (closed       JSON, store types)      (Identifier,          SqlFragment, SqlName,
                               union,                               SqlFragment,          SqlOperator, numbers)
                               value)       annotation              value equality)
                                  │         CodoMetis:Pg.Index:…        │
                                  ▼                                     ▼
                              read model                         the differ: equal → nothing,
                              GetDeclarations<PgIndex>()         a changed pair → Plan,
                                                                 else Drop + Create, by placement
```

| Stage | Types | Holds | Closed where | Who builds it |
|---|---|---|---|---|
| **Declaration** | `PgIndex` (`BTree`, `Hash`, `Gist`, `SpGist`, `Gin`, `Brin`), `PgExclusion` (`Gist`, `SpGist`), `SqlServerIndex` (`Clustered`, `Nonclustered`); keys `BTreeKey`, `GinKey`, …; `KeyTarget` (`Column`, `Template`); `Predicate`; options `Deferral`, `GistBuffering`, `NullOrder`, `Compression` | Property paths, placeholder templates, typed options. What the model says, unresolved | Every union and every option set | The typed factory, from lambdas; the annotation reader |
| **Descriptor** | `PgIndexDescriptor`, `PgExclusionDescriptor`, `SqlServerIndexDescriptor` (`ISchemaDescriptor`) | `Identifier`s, `SqlFragment`s, `Operational<T>` flags. What the database will hold | Value equality is the diff identity | The contributor's `Resolve`, through `TableResolver`, or `SchemaResolver` for an object of the model |
| **Statement** | `SchemaSql`, `SqlHandler` | DDL text whose holes are only dialect-checked values | No `AppendFormatted(string)` | The contributor's `Create`, `Drop` and `Plan` |
| **Operation** | `SqlOperation` | The text EF scaffolds, sorts and applies | One operation type | The kernel |

Three properties hold across the stages, and each is a probe:

- **A contributor renders only what was resolved.** `Create` takes the descriptor, not the
  declaration (`E10.render-a-declaration`, CS0115), and the descriptor holds identifiers and SQL, not
  paths.
- **Nothing reaches the DDL unquoted.** `SchemaSql`'s interpolation holes accept `Identifier`,
  `TableRef`, `QualifiedName`, `SqlName`, `SqlOperator`, `SqlFragment`, `int` and `long`; a `string`
  hole is CS1503
  (`E1.string-in-ddl`). `Identifier` and `SqlFragment` have no public constructor and no conversion
  from `string` (`E2.fragment-from-string` CS1729, `E3.identifier-from-string` CS0029); only the
  dialect makes an `Identifier`, after measuring it. The guarantee is the holes': the
  handler is public, as the compiler needs it, and a hand-built one's `AppendLiteral` expects a
  constant, which a contributor's build checks (CA1857, #109).
- **Every switch is over a union its owner closed.** The declaration union, the option singletons,
  `KeyTarget`, `SchemaScope`, `Dependency`, `BaseChange`, `SchemaChange`, `Impact`: no switch has a
  discard, so a new case is CS8509 at every switch over it (`P9.missing-arm`,
  `X1.extension-misses-its-own-case`). Two were closed in the draft and are not: `NameClaim` is one
  record, whose kind the provider's package hands out (#396), and `SchemaDiagnostic` is an open base
  type, since a consumer switches over it (#317).

This is where the design goes past ValueRanges. There, a range union is closed by a private
constructor and a throwing `_` arm, which C# could not prove. Here `closed` proves it, and the same
discipline carries from the value a user declares down to the operation EF executes. The open
points are exactly two: `ISchemaObject`/`ISchemaContributor` at the seam, and `Sql.Raw<T>` in a
lambda. Both are named, and neither is reachable by accident.

## 5. Principles

Each principle comes with the 5.x declaration it retires, the forbidden SchemaKit declaration, and
the diagnostic the probe asserts. In 5.x every one of these compiled; most failed only when the
migration was applied. These are the principles of the public surface (P probes); the engine seam
has its own in [section 4](#4-the-type-model-from-declaration-to-sql) (E probes), and the extension
walkthroughs in [section 10](#10-extending-schemakit-from-a-codometis-package) (X and V probes).

### P1. The access method decides which options exist

`PgIndex` is a closed hierarchy with one case per access method, and each case carries exactly what
PostgreSQL accepts for that method: ordering, `NULLS FIRST/LAST`, `UNIQUE` and
`NULLS NOT DISTINCT` on B-tree only; `INCLUDE` on B-tree, GiST and SP-GiST; one key on Hash and
SP-GiST; operator classes typed by method. The factory takes options as parameters, so an option
the method does not have is not there to pass.

```csharp
// 5.x: compiled, scaffolded, and failed at apply with "access method "gin" does not support unique indexes"
c.Property(x => x.Tags).HasComplexIndex(ix => ix.UseGin().IsUnique());

pg.Gin(x => x.Tags, unique: true);                              // CS1739  P1.gin-unique
pg.Unique([pg.Key(x => x.Tags).Ops(GinOpClass.ArrayOps)]);      // CS0029  P1.gin-unique-key
pg.Gin(x => x.Tags, include: [x => x.Rank]);                    // CS1739  P1.gin-include
pg.Hash(x => x.Name, include: [x => x.Rank]);                   // CS1739  P1.hash-include
pg.Gin([pg.Key(x => x.Tags).Desc()]);                           // CS0029  P1.gin-desc
pg.Gist([pg.Key(x => x.Period).NullsLast()]);                   // CS0029  P1.gist-nulls
pg.Hash([pg.Key(x => x.Name), pg.Key(x => x.Rank)]);            // CS9174  P1.hash-two-keys
pg.BTree(x => x.Name, nullsDistinct: false);                    // CS1739  P1.nulls-not-distinct-without-unique
pg.BTree([pg.Key(x => x.Payload).Ops(GinOpClass.JsonbPathOps)]);// CS0029  P1.opclass-of-other-method
```

How the keys do it: `pg.Key(x => …)` returns a `PgKey<TEntity, TValue>` that belongs to no method yet
and is a key of each through `IBTreeKey<TEntity>` and its five siblings. `Desc()`, `NullsFirst()`,
`NullsLast()` and `Ops(BTreeOpClass)` return a `BTreeKey<TEntity>`, which is a B-tree's alone;
`Ops(GinOpClass)` returns a GIN key, and so on. A key made for another entity type does not compile
(#316). The step that adds a method-specific option is the step that decides where the
key may go.

### P2. A declaration's stage is its type

An exclusion constraint of equality elements only is a unique constraint, and one with no elements
is a syntax error. The element list is built in stages: `pg.Equal(…)` starts an
`ExclusionDraft<TEntity>`, which converts to nothing, and the first non-equality element turns it
into `ExclusionElements<TEntity>`, the only type `pg.Exclusion` accepts. Order is kept, so the
5.x scheduling shape renders the same DDL.

The factory starts the elements in three ways (#257, decided 2026-11-29): `pg.Equal(…)` starts a
draft, and `pg.Overlaps(…)` and `pg.WithUncheckedOperator(key, operator)` start
`ExclusionElements<TEntity>` at once, since their element is compared by something other than
`=`. The unchecked form is how a constraint begins with an operand the typed `Overlaps` does not
take, such as another library's range, alone or before an equality element. Its operator is a
string, so that it is not `=` is checked when it is called and not by the compiler
([below](#what-the-compiler-cannot-see)): with `=` it would make a draft's elements a
constraint's in one call. No other package can make an `ExclusionElements<TEntity>` or a draft:
their constructors are internal, and a package that could would pass the stages.

```csharp
// 5.x: R34/R35, an ArgumentException in OnModelCreating
pg.Exclusion(pg.Equal(x => x.GranteeId).Equal(x => x.RoleId));   // CS1503  P2.exclusion-without-overlap
```

Stages are immutable values, which is what makes them work. A mutating builder that stored each call
as it went would leave the half-built constraint in the model when the chain stopped early
([section 8](#8-the-alternatives-and-why-they-lose)).

### P3. Operands and options are typed by the CLR type, where the CLR type decides the store type

`Overlaps` has overloads for `NpgsqlRange<T>`, `NpgsqlRange<T>?`, `NpgsqlRange<T>[]` and
`List<NpgsqlRange<T>>` (ranges and multiranges) and nothing else. A plain array is left out: GiST
has no operator class for one, and PostgreSQL refuses the constraint at apply (42704, #104). `Collate`
is an extension on `PgKey<TEntity, string>` and `PgKey<TEntity, char>` only.

```csharp
// 5.x: R43 at migrations add for temporal; for exclusion, "operator does not exist" at apply
pg.Equal(x => x.GranteeId).Overlaps(x => x.Kind);         // CS0411  P3.overlaps-on-text
pg.Key(x => x.Rank).Collate("C");                         // CS1929  P3.collate-on-integer
```

Where only the model knows the store type, the compiler cannot help: a `ToJson()` complex property
is a `Payload` in C# and `jsonb` in the database, so `GinOpClass.JsonbPathOps` on it is checked at
`migrations add`, not at compile time. Other packages add overloads for their own types through
C# 14 extension members on `PgSchema<TEntity>`, `ExclusionDraft<TEntity>` and
`ExclusionElements<TEntity>`: the ValueRanges EF satellite can make `Overlaps(x => x.Validity)`
compile for a `DateRange` without SchemaKit knowing the type.

### P4. Each provider has its own vocabulary, and its own list

SQL Server's index is `Clustered | Nonclustered`, because SQL Server allows `INCLUDE` and a filter
only on a nonclustered index; its key has `Desc()` and no null ordering. Each provider's apply call
takes a list of its own marker interface (`IPostgresObject`, `ISqlServerObject`), so a declaration for
one provider does not go into the other's list.

```csharp
// 5.x: R51-R53 at migrations add, R29/R49 for the cross-provider case
ss.Nonclustered([ss.Key(x => x.Name).NullsLast()]);                 // CS1061  P4.sqlserver-nulls-order
ss.Clustered(x => x.Name, include: [x => x.Rank]);                  // CS1739  P4.sqlserver-clustered-include
ss.Clustered(x => x.Name, where: x => x.DeletedAt == null);         // CS1739  P4.sqlserver-clustered-filter
people.DeclareSqlServer(ss => [PgSchema.For<Person>().Gin(x => x.Tags)]); // CS0029  P4.postgres-declaration-on-sqlserver
```

### P5. SQL is a call you write, never a string you pass

Every filter, key and element is a typed lambda. Verbatim SQL is `Sql.Raw<T>("…")` inside one, with
the same `{Property.Path}` placeholders 5.x filters take: one greppable escape hatch, typed by `T`, so
`Collate` and `Overlaps` still apply to it. A string where a lambda is expected does not convert.

```csharp
// 5.x: filter: "deleted_at IS NULL" was the default spelling, and a typo surfaced at apply
pg.BTree(x => x.Name, where: "deleted_at IS NULL");                          // CS1503  P5.string-filter
pg.BTree(x => x.Name, where: x => Sql.Raw<bool>("{DeletedAt} IS NULL"));     // compiles
```

### P6. Options with a fixed set of values are closed

`Deferral`, `GistBuffering`, `NullOrder` and SQL Server's `Compression` are closed records with
private cases and public singletons. A C# enum is an `int`: `(DbNullSort)7` compiles, and every
switch over an enum needs a discard. A closed option has no spelling outside its set, and "initially
deferred but not deferrable" has none at all.

```csharp
pg.Exclusion(pg.Overlaps(x => x.Period), deferral: (Deferral)2);   // CS0030  P6.deferral-out-of-range
```

### P7. Lambdas are bound to the entity being configured

The factory is `PgSchema<TEntity>`, handed in by `DeclarePostgres` on `EntityTypeBuilder<TEntity>`,
so every lambda's parameter is the configured entity. 5.x's `HasFilter<TEntity>` took a free type
argument and resolved same-named members against the wrong entity without an error.

```csharp
pg.BTree(x => x.Name, where: (Order o) => !o.Cancelled);   // CS1661  P7.filter-of-another-entity
```

A condition as a value is typed too (#385): `PgSchema.Where<TEntity>` returns a
`PgPredicate<TEntity>` and `SqlServerSchema.Where<TEntity>` a `SqlServerPredicate<TEntity>`,
contravariant through `IPgPredicate<in TEntity>` and `ISqlServerPredicate<in TEntity>`, and
`AndWhere` on what a factory hands out takes one made for that entity type, an interface it
implements, a base type or `object`. For a convention over an interface
([section 7](#conventions-are-functions)) the stored `Predicate` is its `.Predicate`, added to a
record with `AndWhereUnchecked`; its paths are checked against each entity it is applied to. A
`Predicate` held where the declaration is known goes onto what a factory hands out by
`AndWhereUnchecked` too (#457), offered for the kinds `AndWhere` is: it joins, as the record's
does, and returns the declaration in its own type, where `Map` needed a cast on PostgreSQL and
`with { Where = … }` replaced the declaration's condition.

### P8. Declarations are values

Every declaration is a record with `init` properties. It can be compared, put in a collection,
shared across configurations and changed with `with`; it cannot be changed in place. No case has a
property whose valid values depend on another property, so `with` cannot build what the factory
would refuse (`NULLS NOT DISTINCT` lives inside `Uniqueness`, which only `PgIndex.BTree` has).

```csharp
var index = PgSchema.For<Person>().BTree(x => x.Name);
index.Declaration.Name = "ix_people_name";                  // CS8852  P8.no-mutation
var named = index.Map(i => i with { Name = "ix_people_name" });   // compiles
```

What a factory hands out is a `PgDeclaration<TEntity, TDeclaration>`: the record, and the entity type it was
made for (#316). `Map` changes the record and keeps the entity type.

### P9. Closed inside: a contributor's union is complete, and only it can extend it

A case declared outside the contributor's assembly is refused, and a switch that misses a case is an
error in every contributor (and every consumer switch) at once.

```csharp
public sealed record LtreeIndex(ValueList<BTreeKey> Keys) : PgIndex;   // CS9382  P9.no-foreign-case

index switch { PgIndex.BTree => …, …, PgIndex.Gin => … }               // CS8509  P9.missing-arm (Brin)
```

ValueRanges could only guarantee this at run time (a private constructor and a throwing `_` arm);
`closed` makes it a compile-time property. Other packages extend SchemaKit at the seam instead
([section 9.10](#910-the-contributor-contract-at-a-glance-7)): `LtreeIndex` implements `IPostgresObject` and is its own
contributor's union.

### What the compiler cannot see

The type system covers structure: which options exist, which stage a value is in, which operand
types an operator takes, which provider a declaration belongs to. These stay checks at declaration
(`OnModelCreating`) or at `migrations add`:

| Check | When | Why the compiler cannot | Future |
|---|---|---|---|
| Lambda bodies outside the translator's subset (`x.Name.Normalize()`, an enum comparison, a `DateTime` literal, an expression key on SQL Server) | Declaration | C# cannot restrict what an expression tree contains | Built: SchemaKit's analyzer reports it in the build (`SK2001` and up, #31) |
| An empty key list (`pg.BTree([])`) | Declaration | No collection type a collection expression can target is non-empty | |
| Operator classes and operators against a store type only the model knows (`jsonb_path_ops` on a `ToJson()` property) | `migrations add` | The CLR type is not the store type | Built for the package's own operator classes (`SK4004`) |
| Identifier length (63 bytes, 128 characters), name collisions within a kind and across kinds | `migrations add` | Strings, and the default names depend on resolved columns | Built: `SK1010`, `SK1001`, `SK1002` |
| A second clustered index on a SQL Server table, or one next to a clustered primary key | `migrations add` | A property of the whole table, not of one declaration | Built: `SK3001` |
| Server-version gates (`INCLUDE` on GiST needs 12, on SP-GiST 14; `NULLS NOT DISTINCT` 15) | Not checked: the server refuses the statement | The server version is configuration | Open: [Q8](#16-open-questions-for-the-maintainer) |
| `with` or the annotation reader building an equality-only exclusion constraint | Construction (`init` guard) | `with` bypasses the stage types | |
| `WithUncheckedOperator(…, "=")`, on the factory and after another element | Declaration (`ArgumentException`) | The operator is a string | |

## 6. Core concepts

| Concept | Type (kernel unless noted) | What it is |
|---|---|---|
| Declaration | `ISchemaObject` (open), `ISchemaDeclaration<TSelf>` | One schema object a model declares. Open interface for the kernel; each contributor's union implements it, with static codec members |
| Declaration union | `PgIndex`, `PgExclusion` (PostgreSQL), `SqlServerIndex` (SQL Server) | A `closed` record hierarchy, one case per shape the database distinguishes |
| Provider marker | `IPostgresObject`, `ISqlServerObject` | What a provider's apply call accepts; open, so other packages' declarations join the same list |
| Key target | `KeyTarget` = `Column(path)` \| `Template(sql)` | What a key or element is built from, unresolved |
| Key | `PgKey<TValue>`, `BTreeKey`, `GinKey`, `GistKey`, `SpGistKey`, `HashKey`, `BrinKey` (PostgreSQL); `SqlServerKey` | A key target plus the options its method allows |
| Operator class | `BTreeOpClass`, `GinOpClass`, … | Typed by method; well-known ones as statics, any other by name |
| Exclusion element | `ExclusionElement`, `ExclusionOperator`, stages `ExclusionDraft<T>` → `ExclusionElements<T>` | A key and the operator two rows must not both satisfy |
| Predicate | `Predicate` (stored as segments); `PgPredicate<TEntity>`, `SqlServerPredicate<TEntity>` from `PgSchema.Where<T>(…)`, `SqlServerSchema.Where<T>(…)` | A partial-index or constraint condition; the typed one carries the entity type and the provider it was written for, and holds the stored one as `.Predicate` |
| Template | `SqlTemplate`, `SqlSegment` | What a lambda becomes and what is stored: text, columns by path, SQL by hand ([9.3](#93-expression-translation)) |
| Spelling | `SqlSpelling` | How one provider's queries write what a lambda holds |
| Raw SQL | `Sql.Raw<T>("…")` | The one escape hatch, inside a lambda |
| Fixed option | `Deferral`, `GistBuffering`, `NullOrder`, `Compression` | Closed singletons, never enums |
| Factory | `PgSchema<TEntity>`, `SqlServerSchema<TEntity>` | Stateless struct of pure functions; `PgSchema.For<T>()` outside a configuration |
| Apply | `DeclarePostgres`, `DeclareSqlServer` (on `EntityTypeBuilder<T>`); `Declare` (on `IMutableEntityType`) | Stores each declaration as one annotation |
| Read model | `GetDeclarations<T>()`, `FindDeclaration<T>(name)` | Returns the values that were declared, on an entity type and on the model; the differ reads the same |
| Amend | `Redeclare<T>(Func<T, T>)`; `AndWhereUnchecked(Predicate)` on a record; `AndWhere(…)` with a lambda or a typed condition, `AndWhereUnchecked(Predicate)` and `Map`, on what a factory hands out | Replace declarations with a function of themselves |
| Key | computed by the kernel | Over kind and name, or kind and content; a second declaration with one is refused ([9.7](#97-annotations-and-the-snapshot-9)) |
| Descriptor | `ISchemaDescriptor`; `PgIndexDescriptor`, … | A resolved declaration with its scope, its name and its dependencies; its value equality is the diff identity, `WithName` detects renames |
| Operational flag | `Operational<T>` | A descriptor field never compared (`CONCURRENTLY`) |
| Resolver | `TableResolver`, `SchemaResolver` | Paths to SQL for one table, both diff sides alike; the second has no table ([9.4](#94-resolution)) |
| SQL vocabulary | `Identifier`, `TableRef`, `QualifiedName`, `SqlName`, `SqlOperator`, `SqlFragment` | Values only the dialect, the builder or the resolver can make |
| Statement builder | `SchemaSql`, `SqlHandler` | Interpolated DDL with no hole for a string ([9.6](#96-sql-generation)) |
| Dialect | `ISchemaDialect`, `SchemaDialect` | Delimiting (through the provider's `ISqlGenerationHelper`), identifier limits, operator grammar, literals, what EF Core's operations do, how names compare |
| Change and impact | `SchemaChange`, `Impact`, `BaseChange`, `Dependency` | What a contributor answers, and is asked about ([9.5](#95-model-diffing)) |
| Name claim | `NameClaim`: a `NameClaimKind`, a `SchemaScope`, a name | The namespaces a name occupies ([9.8](#98-validation-and-diagnostics)) |
| Diagnostic | `SchemaDiagnostic` (open), `SchemaValidationException` | A finding with a permanent id; all findings thrown together |
| Contributor | `ISchemaContributor`, `SchemaContributor<TDeclaration, TDescriptor>`, `ModelSchemaContributor<TDeclaration, TDescriptor>` | Resolves, renders, plans and claims names for one union ([9.10](#910-the-contributor-contract-at-a-glance-7)) |
| Placement | `SchemaPlacement` = `BeforeTables` \| `AfterTables(order)` | Where a contributor's operations go relative to EF's |

## 7. The chosen surface: declarations are values

The same declarations throughout this section and [section 8](#8-the-alternatives-and-why-they-lose),
so the three surfaces can be compared line by line:

1. a unique, partial index on a complex-type member, nulls not distinct, covering a second column
2. a GIN index with `jsonb_path_ops` on a JSON document
3. an expression index on `lower(email)`, descending on a second key with nulls last
4. the scheduling exclusion constraint: no overlapping periods per grantee and role among rows not revoked
5. on SQL Server, a clustered index and a covering nonclustered one

```csharp
public sealed class PersonConfiguration : IEntityTypeConfiguration<Person>
{
    public void Configure(EntityTypeBuilder<Person> b) => b.DeclarePostgres(pg =>
    [
        pg.Unique(x => x.Email.Value,                                       // 1
            where: x => x.DeletedAt == null,
            include: [x => x.Name],
            nullsDistinct: false,
            name: "ux_people_email"),

        pg.Gin(x => x.Payload, GinOpClass.JsonbPathOps),                    // 2

        pg.BTree([pg.Key(x => x.Email.Value.ToLower()),                     // 3
                  pg.Key(x => x.ReviewedAt).Desc().NullsLast()],
            name: "ix_people_email_reviewed"),
    ]);
}

public sealed class RoleGrantConfiguration : IEntityTypeConfiguration<RoleGrant>
{
    public void Configure(EntityTypeBuilder<RoleGrant> b) => b.DeclarePostgres(pg =>
    [
        pg.Exclusion(                                                        // 4
            pg.Equal(x => x.GranteeId).Equal(x => x.RoleId).Overlaps(x => x.Period),
            where: x => x.RevokedAt == null,
            deferral: Deferral.InitiallyDeferred,
            name: "ex_role_grant_active_period"),
    ]);
}

// 5, in a SQL Server model
b.DeclareSqlServer(ss =>
[
    ss.Clustered(x => x.CreatedAt),
    ss.Nonclustered(x => x.Email.Value, unique: true, where: x => x.DeletedAt == null,
        include: [x => x.Name], fillFactor: 80, online: true),
]);
```

The DDL is 5.x's, clause for clause, but for one statement 5.x wrote ahead of a constraint, a
`DROP CONSTRAINT IF EXISTS`. A name that is taken fails the migration and replaces nothing:

```sql
CREATE UNIQUE INDEX "ux_people_email" ON "people" ("email_value") INCLUDE ("name") NULLS NOT DISTINCT WHERE "deleted_at" IS NULL;
CREATE INDEX "IX_people_payload" ON "people" USING gin ("payload" jsonb_path_ops);
CREATE INDEX "ix_people_email_reviewed" ON "people" ((lower("email_value")), "reviewed_at" DESC NULLS LAST);
ALTER TABLE "role_grants" ADD CONSTRAINT "ex_role_grant_active_period"
  EXCLUDE USING gist ("grantee_id" WITH =, "role_id" WITH =, "period" WITH &&)
  WHERE ("revoked_at" IS NULL) DEFERRABLE INITIALLY DEFERRED;
```

### Values outside a configuration

A declaration is a value, so it can live in a field, be shared, and be tested without a model:

```csharp
static class Grants
{
    static readonly PgSchema<RoleGrant> Pg = PgSchema.For<RoleGrant>();

    public static readonly PgDeclaration<RoleGrant, PgExclusion.Gist> ActivePeriod = Pg.Exclusion(
        Pg.Equal(x => x.GranteeId).Overlaps(x => x.Period), where: x => x.RevokedAt == null);
}
```

Its condition is the lambda until a model that declares it is finalized (`SqlTemplate.IsBound`), so a test
that asks for the SQL reads the declaration back from the model.

### Conventions are functions

5.x's mutable API (`AddComplexIndex`, `AddComplexIndexFilter`, `AddExclusionConstraintFilter`) becomes
two calls on `IMutableEntityType`: `Declare` takes values, `Redeclare` maps them. The convention "every
unique index and exclusion constraint on a withdrawable aggregate ignores revoked rows" is:

```csharp
var notRevoked = PgSchema.Where<IWithdrawable>(x => x.RevokedAt == null).Predicate;

foreach (var entity in modelBuilder.Model.GetEntityTypes().Where(e => e.ClrType.IsAssignableTo(typeof(IWithdrawable))))
{
    entity.Redeclare<PgIndex>(ix => ix is PgIndex.BTree { Unique: not null } ? ix.AndWhereUnchecked(notRevoked) : ix);
    entity.Redeclare<PgExclusion>(ex => ex.AndWhereUnchecked(notRevoked));
}
```

`AndWhereUnchecked` keeps 5.x's idempotence rule (a predicate already present as the whole filter or
as the last conjunct is not added twice). Like 5.x, it amends what is declared at the time of the call,
so it belongs after the configurations. Its name says that nothing compares the condition's entity type
with the record's: a loop over the model knows none at compile time. Where the entity type is known,
`pg.BTree(…).AndWhere(notRevoked)` in `DeclarePostgres` takes the typed condition, and one made for
another entity type does not compile there (#385).

### Reading declarations back

`GetDeclarations<PgIndex>()` and `GetDeclarations<PgExclusion>()` on an entity type, and
`FindDeclaration<T>(name)` beside them, return the values that were declared: the same records,
deserialized from the annotations of a finalized model, and as written before that. The differ builds its descriptors from the same
reader and resolves columns on top, which keeps 5.x's rule that the read model is the differ's reader
true by construction. Declarations stay unresolved, as in 5.x: parts are property paths, and a
default-named declaration has a null `Name`.

### Why this one

- **Most uncompilable.** Every probe in [section 5](#5-principles) holds. P2 holds only because
  stages are immutable, and P8 only because declarations are values.
- **Immutable all the way.** Factories are pure, values are records, the apply call is the one
  mutation, and it is EF's own annotation store.
- **Discoverable.** `pg.` lists the methods by the names PostgreSQL uses (`BTree`, `Unique`, `Hash`,
  `Gist`, `SpGist`, `Gin`, `Brin`, `Exclusion`, `Key`, `Equal`, `Overlaps`); signature help on
  `pg.Gin(` shows exactly the options GIN has; a wrong option is CS1739 naming the parameter.
- **Fits `ModelBuilder`.** One extension call on `EntityTypeBuilder<T>`, inside or outside
  `IEntityTypeConfiguration<T>`, returning the builder for chaining. Nothing new to learn about where
  configuration goes.
- **Open at the seam, closed inside.** Other packages add factory methods by extension members and
  declarations by implementing `IPostgresObject`; nobody adds a case to SchemaKit's unions.
- **Snapshot.** The annotation is the value's JSON, so the format follows the type and the read model
  cannot drift from it ([section 9.7](#97-annotations-and-the-snapshot-9)).

The cost: two kinds of syntax for options (named parameters for indexes, a staged chain for exclusion
elements), and a list in a lambda (`pg => [ … ]`) that EF users have not seen before.

## 8. The alternatives and why they lose

### A. Staged, mutating fluent builders (EF style)

Extension methods on `EntityTypeBuilder<T>` returning builders whose type encodes the method and the
stage, writing annotations as each call is made, the way EF's `HasIndex(…).IsUnique()` does.

```csharp
b.HasPostgresIndex(x => x.Email.Value)                                  // 1
    .UsingBTree().IsUnique(nullsDistinct: false)
    .HasFilter(x => x.DeletedAt == null).Include(x => x.Name).HasName("ux_people_email");
b.HasPostgresIndex(x => x.Payload).UsingGin().HasOperators(GinOpClass.JsonbPathOps);      // 2
b.HasPostgresIndex(k => k.Key(x => x.Email.Value.ToLower())                                // 3
                         .Key(x => x.ReviewedAt).Desc().NullsLast())
    .UsingBTree().HasName("ix_people_email_reviewed");
b.HasExclusionConstraint()                                              // 4
    .Equal(x => x.GranteeId).Equal(x => x.RoleId).Overlaps(x => x.Period)
    .HasFilter(x => x.RevokedAt == null).IsDeferrable(Deferral.InitiallyDeferred)
    .HasName("ex_role_grant_active_period");
b.HasSqlServerIndex(x => x.CreatedAt).IsClustered();                     // 5
b.HasSqlServerIndex(x => x.Email.Value).IsNonclustered().IsUnique()
    .HasFilter(x => x.DeletedAt == null).Include(x => x.Name).HasFillFactor(80).IsCreatedOnline();
```

- **Uncompilable:** most of P1 and P4 (`UsingGin()` returns a builder without `IsUnique`), but the
  method has to be chosen before any method-specific option, and anything called before
  `UsingGin()` — `HasPostgresIndex(…).Include(…)` — is already stored. P2 fails outright: the
  builder has written the equality elements by the time the chain stops short of `Overlaps`, so the
  half-built constraint is in the model and the error moves to `migrations add`. P8 fails: builders
  are the opposite of values.
- **Immutability:** none; each call writes an annotation.
- **Discoverability:** good for a single option, poor for the whole: `b.` lists SchemaKit's entry
  points among EF's hundred members, and what a GIN index accepts is spread over a chain of return
  types.
- **Fit with `ModelBuilder`:** the best of the three; it is EF's own idiom.
- **Seam:** other packages add extension methods on SchemaKit's builder types, which then have to be
  public and stable as well, a second public surface beside the declarations.
- **Snapshot:** the same format is possible, but a re-declaration has to find and update what earlier
  calls stored, which is the class of bug 5.x had ("property-level re-declaration keeps stale
  annotations").

Augmenting EF's own `IndexBuilder` (`HasIndex(…).HasMethod("gin")`, which Npgsql already offers as
strings) was considered as a variant of A and set aside: EF's builder cannot be made method-typed from
outside, so none of P1 is reachable, and expression keys cannot be EF indexes at all.

### B. Declarations as values (chosen)

[Section 7](#7-the-chosen-surface-declarations-are-values).

### C. Data-first records with object initializers

The same closed records as B, built with `new` and `required` members instead of a factory.

```csharp
b.DeclarePostgres(
[
    new PgIndex.BTree([Key.Of<Person>(x => x.Email.Value)])                                  // 1
    {
        Unique = new Uniqueness(NullsDistinct: false),
        Where = Predicate.Of<Person>(x => x.DeletedAt == null),
        Include = [Path.Of<Person>(x => x.Name)],
        Name = "ux_people_email",
    },
    new PgIndex.Gin([Key.Of<Person>(x => x.Payload).Ops(GinOpClass.JsonbPathOps)]),          // 2
    new PgExclusion.Gist(                                                                      // 4
        Exclusion.Of<RoleGrant>().Equal(x => x.GranteeId).Equal(x => x.RoleId).Overlaps(x => x.Period))
    {
        Where = Predicate.Of<RoleGrant>(x => x.RevokedAt == null),
        Deferral = Deferral.InitiallyDeferred,
    },
]);
```

- **Uncompilable:** P1 and P4 hold (`new PgIndex.Gin { Unique = … }` is CS0117), P2 holds through
  the element type, P6 and P8 hold. **P7 is lost:** every lambda names its entity
  (`Key.Of<Person>`), so nothing ties it to the entity being configured, which is 5.x's
  `HasFilter<TEntity>` hole again.
- **Immutability:** as B.
- **Discoverability:** object-initializer completion lists the properties, but nothing guides the
  constructor-versus-initializer split, and every lambda needs its type argument spelled out.
- **Fit with `ModelBuilder`:** as B for the apply call; the declarations read like data rather than
  configuration.
- **Seam, snapshot:** as B; it is B without the factory.

C is what B's values look like underneath, and remains available: the records' constructors are
public, so a code generator or a test can build them directly. As the authoring surface it loses P7
and the inferred entity type for nothing in return.

### Comparison

| | A. Staged builders | **B. Values** | C. Records |
|---|---|---|---|
| Uncompilable (of P1–P9) | P1 partly, P3–P7, P9; not P2 or P8 | **all nine** | all but P7 |
| Immutable | no | **yes** | yes |
| Discoverable | per call | **signature help shows each method's options** | property lists, explicit types |
| Fit with `ModelBuilder` | best | **one call per entity** | one call per entity |
| Extensible at the seam | builder types become public API | **extension members on the factory; new unions implement `IPostgresObject`** | new unions only |
| Snapshot | stale-state risk on re-declaration | **value's JSON, one annotation each** | as B |

## 9. The engines

Rewritten on 2026-12-24 to what the plan decided and the code does (#36); until then this section
described a differ derived from EF's, a `.targets` registration and optional hooks, none of which was
built. [The plan](schemakit-core-plan.md) has the reasons and the measurements, and holds where the
two disagree. `CLAUDE.md` names the test for each rule.

The kernel is a set of engines, each with one responsibility and one seam. A contributor plugs into
the seam and never reimplements an engine.

| Engine | Input | Output | What a contributor gives |
|---|---|---|---|
| [9.1 Services](#91-services-and-registration) | options | one differ and one generator, each a decorator | its registration, `AddSchemaContributor` |
| [9.2 Type mapping](#92-type-mapping) | a path, a compared value | a store type, a literal | nothing: the provider is asked |
| [9.3 Expression translation](#93-expression-translation) | a lambda | a `SqlTemplate`: segments | a `SqlSpelling`, one per provider |
| [9.4 Resolution](#94-resolution) | a declaration and a relational model | a descriptor | `Resolve` |
| [9.5 Model diffing](#95-model-diffing) | two relational models | one ordered list of operations | `Plan`, `ImpactOf`, `OrderOf`, `Placement` |
| [9.6 SQL generation](#96-sql-generation) | a descriptor | `SqlOperation`s | `Create`, `Drop` |
| [9.7 Annotations and the snapshot](#97-annotations-and-the-snapshot-9) | declarations | `CodoMetis:` annotations, and back | `Write`, `Read` |
| [9.8 Validation and diagnostics](#98-validation-and-diagnostics) | the context's own model | one exception with every finding | `Claims`, `Check`, findings on fragments |
| [9.9 The ownership check](#99-the-ownership-check-8) | the services of a context | a refusal, or nothing | nothing |
| [9.11 The catalog verifier](#911-the-catalog-verifier-30) | the model and a database | a report | `ICatalogProbe`, the one optional part |

### 9.1 Services and registration

```csharp
options.UseNpgsql(cs, o => o.UseSchemaKit());          // the provider-builder idiom, as UseNodaTime()
options.UseSqlServer(cs, o => o.UseSchemaKit());
```

- **One wiring point.** That call is the whole registration. There is no `.targets` file and no
  `DesignTimeServicesReferenceAttribute`: EF Core hands the context's own differ to design time
  (spike B, measured from a packed consumer).
- **Decorators, never subclasses.** `SchemaKitModelDiffer` and `SchemaKitSqlGenerator` wrap whatever
  `IMigrationsModelDiffer` and `IMigrationsSqlGenerator` the context would have had, the provider's
  or another package's. No EF-internal type is derived from or named; `EF1001` is an error.
- **Three parts keep SchemaKit outermost:** it takes over the `ReplaceService` entries, adds
  registrations of its own, and checks that nobody displaced either ([9.9](#99-the-ownership-check-8)).
- **A contributor is registered from a package's own options extension** with
  `services.AddSchemaContributor<T>()`, which records its owner and which of the two base classes it
  derives from. That is what lets a model declare its objects. Contributors are scoped, made at the
  first diff that meets a declaration. Their order is their placement's, never the registration's.
- **Nothing the differ or the generator is built from may need the model.** Both are resolved while
  a model is being built. So the planner, the rewriters and the dialect are resolved on first use,
  and a contributor may take what reads the design-time model.
- **A mixed pair of packages is refused.** A package of this repository calls
  `SchemaKitPackages.RequireKernel` first, and depends on the kernel at exactly its own version. A
  package released on its own has the version range alone.

### 9.2 Type mapping

**Responsibility:** say what a key is in the database, without SchemaKit owning a store-type rule.

- **The store type is the model's fact.** `TableResolver.StoreType(path)` is the type of the declared
  property's column, never looked up from the CLR type and never through
  `IColumn.PropertyMappings[0]`, which on a shared column is another property's. The draft had a
  `StoreFacts` record of answers here; what a contributor needed was the type and the column's
  `Collation(path)`.
- **What a type means is the package's to know, as a table held to its server:** which operator
  classes take a column (`PgOperatorClasses`), which types are a key at all (`PgKeyTypes`,
  `SqlServerKeyTypes`), whether `btree_gist` is needed. The draft asked Npgsql's
  `INpgsqlRangeTypeMapping` whether a column is a range. That interface sits in Npgsql's
  `Storage.Internal`, and nothing here asks it: the typed `Overlaps` decides by the CLR type, and an operand of
  another library's goes in by `WithUncheckedOperator`.
- **A value compared with a property is written by that property's mapping,** through its converter,
  when the model is finalized ([9.3](#93-expression-translation)).
- **No plugin seam.** A package that adds a store type adds an `IRelationalTypeMappingSourcePlugin`
  to the provider, and SchemaKit sees its mappings through the same source.

### 9.3 Expression translation

**Responsibility:** turn the lambdas in declarations (keys, `where:`) into SQL that is the expression
EF's queries have, without a query context.

**Two options weighed.**

| | A. EF Core's query pipeline | **B. A dedicated translator** |
|---|---|---|
| When it can run | Only with a `QueryCompilationContext`, which needs a `DbContext` and its scoped services | Where the lambda is written, with nothing but the lambda |
| Captured variables | Become parameters; an index predicate needs literals | Constants from the call on |
| Fidelity to queries | Identical by construction, for the EF version that rendered it | Identical by test: every construct is swept against `ToQueryString()`, in every operand slot of every other |
| Stability | EF changes its rendering in a major, and an index that follows is rebuilt or no longer used | What is stored is text, and it changes when somebody changes it |
| Function semantics | Translators may emit functions PostgreSQL refuses in an index | The set is closed, a table per spelling |

**Chosen: B, with A as the oracle.**

- **Checked at the call, bound at finalization** (#114). The factory translates a lambda once where
  it is written, so that a refusal is on the consumer's line, and throws the result away. It becomes
  SQL when the model is finalized, from the model's facts: whether a column can be null, how a value
  is stored. A second binding on the finalized model refuses a convention that changed those facts
  afterwards.
- **What is stored is segments, not a tree:** a package's text, a column by its property path, SQL
  written by hand. The draft's `SchemaExpression` was not built. A tree rendered on both sides of a
  diff would hide a change of rendering, which is the trap of 5.x's `RenderingVersion`.
- **The kernel keeps what is C#'s and the same SQL everywhere,** and asks the provider's
  `SqlSpelling` for the rest: methods, members, literals, `??`, concatenation, a boolean where a
  condition stands. The kernel has no spelling of its own (#184).
- **A conversion is left out only when it keeps every value on every database.** Any other cast of
  what the lambda reads from the entity is refused, the ones the compiler adds included.
- **An analyzer reports the refusals where a lambda is compiled** (#31), `SK2001` and up, for every
  parameter marked with an attribute named `DeclarationLambdaAttribute`, in any namespace. The
  run-time refusal stays.
- **`Sql.Raw<T>("…")` is the way out,** with `{Path}` for a column. `[SchemaFunction]` markers, the
  draft's way for a package to add a function, are not built (#349).

### 9.4 Resolution

**Responsibility:** one place that turns a declaration's paths into a table's SQL, identically for
both sides of a diff.

- **The resolver is two** (#444). `SchemaResolver` has what needs no table: `Dialect`, `Sql`,
  `DefaultSchema`. `TableResolver` derives from it with `Table`, `Column(path)`,
  `Template(template)`, `StoreType(path)`, `Collation(path)` and `Name(declared, prefix, parts)`. A
  contributor is written against the one its base class hands it. Neither can be derived from outside
  the kernel, since one that answered the two sides differently would be a migration nobody asked for.
- **It reads metadata alone,** which is what a configured model and a snapshot have in common: complex
  types and `HasColumnName`, a member a converter stores, the property bag of a snapshot. A member of
  a JSON document is written by the dialect, `ISchemaDialect.JsonMember`, as the provider's queries
  write it.
- **A declaration lands on each table that has it.** On a type of a TPC hierarchy it is one object in
  each table below it (#118). On a split entity it is in the one table that has its columns (#191).
  On a derived type that shares its table it is refused (#82). A path names such a derived type's
  column as `(Shop.Stay).GuestId` (#85).
- **Every fragment records what it reads,** each column with its `ColumnRole`, and SQL written by hand
  the whole table. A descriptor lists that as its `Dependencies`.
- **What a method returns for an input it accepted is epoch 1.** A declaration carries its epoch, and a
  golden corpus of statements fails the build when one moves without a new epoch.

### 9.5 Model diffing

**Responsibility:** compute SchemaKit's operations and place them among EF's.

1. The inner differ runs, and its list is only read. Each operation is told as `BaseChange`s, by
   `ISchemaDialect.EffectOf`, in the names the source model has. An operation nobody describes is
   refused where a model declares an object.
2. Both models are read alike: every declaration through its contributor's `Resolve`, and what an
   earlier package stored through its reader.
3. The context's own model is held to its rules ([9.8](#98-validation-and-diagnostics)), on whichever
   side of the diff it stands. It is told by reference, since EF Core asks for `Down` with the two
   sides swapped. A snapshot is only read.
4. Each object of the source is asked about each change that touches one of its dependencies, whether
   the declaration changed or not: `ImpactOf` answers `Unaffected`, `Follows`, `Lost` or
   `RebuildAround`, and the answer that asks most decides. An object that follows a rename is compared
   under the new names.
5. The two sides are paired: equal descriptors first, then the same kind, scope and name, then equal
   but for the name. A pair whose impact is `Lost` is created again, and one whose impact is
   `RebuildAround` is dropped and created again, equal or not. Otherwise an equal pair produces
   nothing, and one that differs is the contributor's to `Plan`: `None`, `InPlace` or `Rebuild`. What
   is left unpaired is drops and creates.
6. The result is one list, EF's operations in their order and as the objects they were:

```text
what a created object needs of the database (an extension), once and first
  → drops of what is attached to a table, dependents first
  → EF Core's operations; ahead of the first table or column that can use them, the schemas of
    declared objects and what tables are made of (SchemaPlacement.BeforeTables), created and then
    changed in place; ahead of the drop of a sequence, the drop of such an object that needs it
  → changes in place of what is attached to a table
  → creates of what is attached to a table, what is needed first
  → drops of what tables were made of
```

- **What tables are made of cannot be rebuilt.** Tables use it, so `Rebuild` and `RebuildAround` are
  refused for an object placed `BeforeTables`, and so is a rename in place that meets a name still held.

- **`Plan` and `ImpactOf` are mandatory.** The draft had `Rename → bool` with a default and an optional
  `ISchemaRebuildAround` and `ISchemaDependent`. A contributor that never heard of an optional hook
  loses an object without a word, so those are not there. Two members have a default, `MayNeedItself`
  and `OrderOf`: whoever leaves one out gets a refusal, or a migration that is as right and slower.
- **Dependencies are data.** A descriptor lists the columns, tables, declared objects and objects of
  EF Core's it needs, and the kernel orders by them. A circle is refused, and so is an object that
  would stay while one it needs is built again (#384).
- **A rename in place whose name is still held when it runs becomes a rebuild** (#99), for what is
  attached to a table.
- **`HasDifferences` runs the same plan,** so the pending-changes check cannot disagree with it.

### 9.6 SQL generation

**Responsibility:** turn a descriptor into DDL, with no way to emit an unquoted name.

- A contributor writes `sql.Statement($"CREATE INDEX {d.Name.Name} ON {d.Table} ({sql.List(d.Keys)})")`.
  The literal parts are its own code. The holes go through `SqlHandler`, which has an `AppendFormatted`
  for `Identifier`, `TableRef`, `QualifiedName`, `SqlName`, `SqlOperator`, `SqlFragment`, `int` and
  `long`, and none for `string`, `bool` or `object` (`E1`, `E7`, `X2`).
- **The builder holds a statement to four rules:** it adds the provider's terminator and refuses one
  that is there, refuses an empty statement, and refuses a `DROP … IF EXISTS`. A statement that is
  handed to the database as a string goes through `StatementConstant`.
- **Only `SqlOperation`s, rendered at design time,** for every object, indexes included.
  `CSharpMigrationOperationGenerator` throws for any operation type of one's own, and EF's own JSON
  index shows what rendering at apply time costs: it is built from whatever model the generator is
  handed then. Nothing is lowered into EF's index metadata.
- **A statement outside a transaction says which object it is for,** and is refused where the way the
  migration is applied does not carry it: `CREATE INDEX CONCURRENTLY` in an idempotent script on
  PostgreSQL (`ISchemaDialect.WhyNotOutsideTransaction`, #155).
- **A line comment of SQL written by hand ends before what is written behind it** (#546), and the
  dialect writes a text that a script or a migration's code would change so that every way carries it
  (`ISchemaDialect.Carried`, #541).
- **The generator decorator has one job:** operations of migrations an earlier package scaffolded. A
  `LegacyOperationRewriter` replaces one with the statement that package wrote. An operation that still
  carries an annotation only 5.x's generator read is refused.

### 9.7 Annotations and the snapshot (#9)

**Naming.** One annotation per declaration, on the declaring entity type, or on the model for an object
of a schema or of the database (#443):

```text
CodoMetis:{Owner}:{hash}
```

- `Owner` is the declaration union's, a prefix and a name: `Pg.Index`, `Pg.Exclusion`,
  `Pg.RowConstraint`, `SqlServer.Index`. A name without a prefix is reserved for a declaration every
  provider's package can render, and refused (#22). One owner has one contributor in a context.
- `hash` is over the kind and the name for a named declaration, and over the kind and everything that
  is not operational for one without a name. On the model the schema and the signature are in it too.
  The kernel computes it, from what the declaration writes.
- **Declaring the same key again is refused,** where the draft replaced: `pg.Unique(x => x.Code)`
  followed by `pg.BTree(x => x.Code)` lost the unique index without an error. `Redeclare` is the one
  way that changes a declaration.

**Values.** One JSON object: `$kind`, the format version `v` (3), the epoch `r`, `name` when there is
one, then what the declaration writes, in its order.

```text
CodoMetis:Pg.Exclusion:6c399f7765274bfa
{"$kind":"gist","v":3,"r":1,"name":"ex_role_grant_active_period","elements":[{"column":"GranteeId","op":"="},{"column":"RoleId","op":"="},{"column":"Period","op":"&&"}],"where":[{"col":"RevokedOn"}," IS NULL"],"deferral":"initiallyDeferred"}

CodoMetis:Pg.Index:58046382c460ad72
{"$kind":"btree","v":3,"r":1,"name":"ux_role_grant_active","keys":[{"column":"GranteeId","desc":false},{"column":"RoleId","desc":false}],"unique":{"nullsDistinct":false},"include":["Note"],"where":[{"col":"RevokedOn"}," IS NULL"],"concurrently":false}
```

The two are held verbatim by `A_named_gist_constraint_is_stored_as_this` and its twin for the index.

- **Nothing is left out but a null, and the reader has no default.** The prototype dropped a `false` on
  the way out, the reader took the constructor's `true`, and a `NULLS NOT DISTINCT` index came back as
  a plain unique one.
- **A property nobody read is refused,** as are one stored twice, an unknown `v` or `r`, and a reader
  that loses the name or the epoch.
- **A string is written by the kernel's own rule,** since a runtime encoder's output moves with the
  runtime's Unicode tables, and the key is a hash over it.
- **`ISchemaDeclaration<TSelf>` has `static abstract string OwnerId` and `static abstract TSelf
  Read(header, reader)`,** so `GetDeclarations<PgIndex>()` works without a service provider.

**In the snapshot** EF's `CSharpSnapshotGenerator` writes them as `.HasAnnotation(name, value)`. SchemaKit
registers no `IAnnotationCodeGenerator` that would turn them into `DeclarePostgres(…)`: a snapshot
outlives every version of the API.

**The 5.x format is read forever,** by a `LegacyDeclarationReader` for each annotation, into the
declaration that says the same object. It is read in a snapshot and refused in the context's own
model, where nothing would render it.

| 5.x annotation | Read as |
|---|---|
| `CustomIndex:CompositeIndexes` (entity), `CustomIndex:IsIndexed` and what stands beside it (property) | A `PgIndex` or `SqlServerIndex` for each. What the record cannot say is refused by name |
| `CustomExclusion:Constraints` | A `PgExclusion` for each |
| `CustomTemporal:Constraints` | A declaration of the PostgreSQL package's own that no model can make. The migration drops the constraint, and Npgsql creates its key (#18). There is no handover without a migration |
| `CustomTemporal:ForeignKeys` | Refused, with the way out on 5.6.0 (#478) |
| `CustomTemporal:SuppressAutoExtension` | The same switch, `SuppressExtensionCreation()` |
| `CustomIndex:IndexParts` (on operations in old migrations) | Replayed on PostgreSQL as the statement 5.x wrote (#28). The four other annotations 5.x put on operations are refused |

A model declared here against a 5.x snapshot produces **no operations** where the declarations resolve
alike, both ways: the fixtures scaffolded by the published 5.6.0 hold it. What 5.x declared and the
model neither declares nor lets go is refused, and not dropped (#479).

### 9.8 Validation and diagnostics

**What is left once the types forbid what they can** is listed under
[what the compiler cannot see](#what-the-compiler-cannot-see).

- **When.** Where a declaration is written: what the value or the lambda alone decides. When the model
  is finalized: what the binding decides. At `migrations add`, `EnsureCreated()`, the pending-changes
  check and by the verifier: the rest.
- **Shape.** `SchemaDiagnostic` is an open base type with `Id`, `Message` and `Details` (#317), so that
  a kind added later breaks no consumer's switch. `SK1xxx` are the kernel's, `SK2xxx` the analyzer's,
  `SK3xxx` the SQL Server package's, `SK4xxx` the PostgreSQL package's. A package outside the repository
  has a prefix of its own. An id is permanent once it ships, and so are the names of the details: one
  thing has one name and one format in every kind (#653), which `SchemaDiagnostic`'s documentation lists.
- **All at once.** Every finding of the context's own model arrives in one `SchemaValidationException`,
  and none is a consequence of another (#44).
- **Of the own model alone.** Nothing on the way to a statement throws for what a declaration says: a
  name or a fragment carries its finding (`Identifier.Finding`, `SqlFragment.WithFinding`), which is
  reported of the own model, where the object's create writes that value, and passed over in a
  snapshot. It is said of each such object: `SaidOf` hands it the object and its table (#652). Thrown, it would keep a project from the
  migration that takes the object out (#545).
- **A name claim is a kind, a scope and a name** (#396). A kind is a value the provider's package hands
  out, `PgNameKinds.Relation` for one. The dialect claims EF Core's own objects, and says whether two
  names are one: one name is `SK1001`, two that only the database's collation could tell apart are
  `SK1002`.
- **`Check` is asked once for each contributor,** with all its objects and the relational model: a
  second clustered index on a table (`SK3001`).
- **No warnings.** Every finding is a refusal. The first warning brings its channel.

### 9.9 The ownership check (#8)

SchemaKit owns `IMigrationsModelDiffer` and `IMigrationsSqlGenerator`. When another package replaces
either behind its back, every declaration disappears from migrations without an error. Three guards
make that a refusal:

- **The stamp.** A convention marks the model when it is created, and a declaration without the mark
  throws where it is written: `UseSchemaKit()` was forgotten.
- **Ownership.** `Validate` refuses a `ReplaceService` made after `UseSchemaKit()`. Whatever the options
  do not show is `WiringCheck`'s, asked of every context that reads a model: it resolves both services
  and throws unless the outermost is SchemaKit's (#599). What was registered before SchemaKit is kept
  inside.
- **5.x still referenced.** An assembly that carries 5.x's design-time reference is refused, with the
  packages to remove.

The draft's design-time half was dropped as unprovable: a user's own `IDesignTimeServices` is added
last, and nothing can see it. The four cases no plugin can guard are in the plan's section 3.2, and the
verifier is the answer to them.

### 9.10 The contributor contract at a glance (#7)

```csharp
public interface ISchemaContributor                       // the kernel's view
{
    string Owner { get; }
    SchemaPlacement Placement { get; }
    ISchemaDescriptor Resolve(ISchemaObject declaration, SchemaResolver resolver);
    void Create(ISchemaDescriptor descriptor, SchemaSql sql);
    void Drop(ISchemaDescriptor descriptor, SchemaSql sql);
    SchemaChange Plan(ISchemaDescriptor from, ISchemaDescriptor to, SchemaSql sql);
    Impact ImpactOf(ISchemaDescriptor descriptor, BaseChange change);
    int OrderOf(ISchemaDescriptor descriptor);
    IEnumerable<NameClaim> Claims(ISchemaDescriptor descriptor);
    IReadOnlyList<SchemaDiagnostic> Check(SchemaCheck<ISchemaObject, ISchemaDescriptor> model);
}

public interface ISchemaDescriptor
{
    SchemaScope Scope { get; }
    QualifiedName Name { get; }
    ValueList<Dependency> Dependencies { get; }
    ISchemaDescriptor WithName(QualifiedName name);
}
```

- **A package derives from a base class,** typed over its own declaration union and descriptor:
  `SchemaContributor<TDeclaration, TDescriptor>` for objects of a table,
  `ModelSchemaContributor<TDeclaration, TDescriptor>` for objects of a schema or of the database. A
  class that implements the interface itself is refused, since the base class is where an answer is
  checked.
- **Closed inside, open at the seam.** The kernel routes each declaration by its owner and never
  switches over a contributor's types. Inside a contributor every switch is over a union its owner
  closed, with no discard. The built-in objects are contributors, written against the public contract:
  the kernel grants no package its internals.
- **The descriptor has value equality,** since equality is the diff identity. A type that is no record
  is refused when its contributor is built.
- **Experimental through `11.0.0`** (`SK9001`, #495). What is stored, annotation names and diagnostic
  ids are final from `11.0.0`; the contract is not, and no release is named for its freeze. The outcome
  unions (`SchemaChange`, `Impact`) stay closed: an answer the kernel does not know leads to no
  migration.

[docs/write-your-own-package.md](../docs/write-your-own-package.md) builds a contributor step by step,
with each rule, its reason and its test.

### 9.11 The catalog verifier (#30)

`context.Database.VerifySchemaKitAsync()` reads the database and not the pipeline, so it does not depend
on which differ wrote a migration.

- It reads the model as the planner does and refuses what the planner refuses. For each object it asks
  the contributor's `ICatalogProbe` for a finding: `Present`, `Missing`, `Different` or `Unverifiable`.
- **Only `Present` is clean,** and a probe says it only for what it compared in full. A contributor
  without a probe is `Unverifiable`, never passed over.
- PostgreSQL keeps an expression as its own text, so the package creates the object on a temporary table,
  compares the two texts and rolls back. `ReadOnly` forbids it.
- `11.0.0` has probes for the PostgreSQL kinds. SQL Server's indexes are `Unverifiable`.

## 10. Extending SchemaKit from a CodoMetis package

Extension is the reason SchemaKit exists (#1, #7), so it has two depths. A package that only adds
**vocabulary** (factory methods, operands) writes extension members and reuses SchemaKit's declarations.
A package that adds a **schema object** writes a contributor.

### 10.1 A new schema object: CodoMetis.Hierarchies' ltree contributor

The ltree support planned in CodoMetis.Hierarchies needs a trigger that maintains a materialized path and
a check on it. Its type mapping and query translation live in Hierarchies itself and never touch
SchemaKit. The migration-aware part ships in a satellite that references the PostgreSQL package;
SchemaKit references nothing of it.

`WalkthroughProbeTests` reads the code below out of this page and compiles it against the shipped kernel
and PostgreSQL package, with the SDK's own compiler and warnings as errors. It is a walkthrough of the
types: no migration of it was applied to a server.

**1. Its own closed union,** with its codec:

```csharp
public closed record LtreeObject : IPostgresObject, ISchemaDeclaration<LtreeObject>
{
    public static string OwnerId => "Ltree.Path";
    public string Owner => OwnerId;
    public string? Name { get; init; }
    public int Epoch { get; init; } = 1;

    public string Kind => this switch
    {
        MaintainedPath => "maintained",
        PathCheck => "check",
    };

    public void Write(SchemaJsonWriter writer)
    {
        switch (this)
        {
            case MaintainedPath maintained:
                writer.String("path", maintained.Path);
                writer.String("parent", maintained.Parent);
                break;
            case PathCheck check:
                writer.String("path", check.Path);
                break;
        }
    }

    public static LtreeObject Read(SchemaDeclarationHeader header, SchemaJsonReader reader) => header.Kind switch
    {
        "maintained" => new MaintainedPath(reader.String("path"), reader.String("parent")) { Name = header.Name, Epoch = header.Epoch },
        "check" => new PathCheck(reader.String("path")) { Name = header.Name, Epoch = header.Epoch },
        _ => throw new InvalidOperationException($"This version knows no '{header.Kind}' of {OwnerId}."),
    };

    public sealed record MaintainedPath(string Path, string Parent) : LtreeObject;
    public sealed record PathCheck(string Path) : LtreeObject;
}
```

**2. Its descriptor:** identifiers and SQL, and what the object needs. A trigger and a constraint are named
within their table, so the name has no schema.

```csharp
public sealed record LtreeDescriptor(TableRef Table, QualifiedName Name, SqlFragment Definition, QualifiedName? Function) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies => Function is null
        ? Definition.Dependencies
        : [.. Definition.Dependencies, new Dependency.SchemaObject("Ltree.Function", new SchemaScope.Schema(Function.Schema), Function)];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}
```

The function the trigger calls is an object of its own, declared once on the model through a
`ModelSchemaContributor` with the owner `Ltree.Function`, as the row guard's function is (#446). It is left
out here. Because the trigger lists it, a model that does not declare it is refused with `SK1005`, and it
is created before the trigger.

**3. Its contributor:**

```csharp
public sealed class LtreeContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<LtreeObject, LtreeDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 40);

    protected override LtreeDescriptor Resolve(LtreeObject declaration, TableResolver resolver) => declaration switch
    {
        LtreeObject.MaintainedPath maintained => Trigger(maintained, resolver),
        LtreeObject.PathCheck check => Check(check, resolver),
    };

    private static LtreeDescriptor Trigger(LtreeObject.MaintainedPath maintained, TableResolver resolver)
    {
        var (path, parent) = (resolver.Column(maintained.Path), resolver.Column(maintained.Parent));
        var function = new QualifiedName(resolver.DefaultSchema, resolver.Dialect.Identifier("codometis_ltree_path"));

        return new(
            resolver.Table,
            new QualifiedName(null, resolver.Name(maintained.Name, "TR", [path])),
            resolver.Sql.Fragment($"BEFORE INSERT OR UPDATE OF {path}, {parent} ON {resolver.Table} FOR EACH ROW EXECUTE FUNCTION {function}()"),
            function);
    }

    private static LtreeDescriptor Check(LtreeObject.PathCheck check, TableResolver resolver)
    {
        var path = resolver.Column(check.Path);
        return new(resolver.Table, new QualifiedName(null, resolver.Name(check.Name, "CK", [path])), resolver.Sql.Fragment($"CHECK (nlevel({path}) > 0)"), null);
    }

    protected override void Create(LtreeDescriptor descriptor, SchemaSql sql)
    {
        if (descriptor.Function is null) sql.Statement($"ALTER TABLE {descriptor.Table} ADD CONSTRAINT {descriptor.Name.Name} {descriptor.Definition}");
        else sql.Statement($"CREATE TRIGGER {descriptor.Name.Name} {descriptor.Definition}");
    }

    protected override void Drop(LtreeDescriptor descriptor, SchemaSql sql)
    {
        if (descriptor.Function is null) sql.Statement($"ALTER TABLE {descriptor.Table} DROP CONSTRAINT {descriptor.Name.Name}");
        else sql.Statement($"DROP TRIGGER {descriptor.Name.Name} ON {descriptor.Table}");
    }

    protected override SchemaChange Plan(LtreeDescriptor from, LtreeDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    // The cautious answer throughout. An answer that leaves the object where it is comes with a
    // test on a server that shows it.
    protected override Impact ImpactOf(LtreeDescriptor descriptor, BaseChange change) => change switch
    {
        BaseChange.ColumnRenamed or BaseChange.ColumnAltered or BaseChange.ColumnDropped => new Impact.RebuildAround(),
        BaseChange.TableRenamed or BaseChange.TableMoved => new Impact.RebuildAround(),
        BaseChange.TableDropped or BaseChange.TableRebuilt => new Impact.Lost(),
        BaseChange.BaseObjectChanged => new Impact.RebuildAround(),
    };

    // A constraint's error and a trigger's reach the application by the name, so both claim it as a constraint.
    protected override IEnumerable<NameClaim> Claims(LtreeDescriptor descriptor) => descriptor.Function is null
        ? [new NameClaim(PgNameKinds.Constraint, descriptor.Scope, descriptor.Name.Name)]
        : [new NameClaim(PgNameKinds.Trigger, descriptor.Scope, descriptor.Name.Name), new NameClaim(PgNameKinds.Constraint, descriptor.Scope, descriptor.Name.Name)];

    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<LtreeObject, LtreeDescriptor> model) => [];
}
```

**4. Its factory method,** an extension member of the PostgreSQL package's factory, and **5. a consumer:**
one list, two contributors, one differ.

```csharp
public static class LtreeSchemaExtensions
{
    extension<TEntity>(PgSchema<TEntity> pg) where TEntity : class
    {
        public PgDeclaration<TEntity, LtreeObject> MaintainedPath(Expression<Func<TEntity, TreePath>> path, Expression<Func<TEntity, int?>> parent)
            => new(new LtreeObject.MaintainedPath(PathOf(path), PathOf(parent)));

        public PgDeclaration<TEntity, LtreeObject> PathCheck(Expression<Func<TEntity, TreePath>> path)
            => new(new LtreeObject.PathCheck(PathOf(path)));
    }

    private static string PathOf(LambdaExpression property)
        => KeyTarget.Of(property, PgSchema.Spelling) is KeyTarget.Column { Path: var path }
            ? path
            : throw new ArgumentException($"'{property}' is more than one property.", nameof(property));
}

public static class CategoryConfiguration
{
    public static void Configure(EntityTypeBuilder<Category> b) => b.DeclarePostgres(pg =>
        [pg.MaintainedPath(x => x.Path, x => x.ParentId), pg.PathCheck(x => x.Path), pg.Gist([pg.Key(x => x.Path)])]);
}
```

| The package **implements** | The package **reuses** |
|---|---|
| `LtreeObject` (closed union, codec) | `IPostgresObject`, `ISchemaDeclaration<T>`: storage, keys, read model, `Redeclare` |
| `LtreeDescriptor` | `Identifier`, `TableRef`, `SqlFragment`, value equality as diff identity |
| `LtreeContributor` (`Resolve`, `Create`, `Drop`, `Plan`, `ImpactOf`, `Claims`, `Check`) | `TableResolver`: columns, default names, identifier limits, what a fragment reads |
| `MaintainedPath` and `PathCheck` on `PgSchema<T>` | `PgSchema<T>.Gist` and every other declaration in the same list |
| An options extension with `AddSchemaContributor` | The differ: matching, impact, ordering, names across every contributor, the ownership check, the snapshot |

**What it cannot get wrong, because the types forbid it.** Each is the code above with one change, compiled
the same way:

| Mistake | Diagnostic | Probe |
|---|---|---|
| A case of the union not handled in `Resolve` | CS8509 | `X1.extension-misses-its-own-case` |
| A name interpolated as a string into DDL (`{descriptor.Name.Name.Name}`) | CS1503, `string` → `Identifier` | `X2.extension-renders-a-raw-name` |
| Its declaration in a SQL Server list | CS0029 | `X3.extension-declaration-on-sqlserver` |
| Rendering from the declaration instead of the resolved descriptor | CS0115 | `X6.render-a-declaration` |
| A change of EF Core's not answered in `ImpactOf` | CS8509 | `X7.impact-misses-a-base-change` |
| No `Plan`, no `ImpactOf` or no `Check` | CS0534 | `M1`, `M2`, `M4` of `KernelProbeTests` |
| A `SqlFragment` or an `Identifier` made from a string | CS1729, CS0029 | `E2`, `E3` of `KernelProbeTests` |
| A case added to SchemaKit's `PgIndex` instead of its own union | CS9382 | `P9.no-foreign-case` |

What stays its responsibility: that `Read` gives back what `Write` wrote, the SQL text in its literals, and
that each answer of `ImpactOf` is what the database does. For the first the kernel refuses what it can see;
for the other two only a server has the word.

### 10.2 New vocabulary only: CodoMetis.ValueRanges

ValueRanges needs no contributor. Its columns already appear in exclusion constraints, and what it
adds is the right to write them typed:

```csharp
// CodoMetis.ValueRanges.EFCore.PostgreSQL.SchemaKit, or the EF package itself behind a reference
public static class ValueRangesSchemaExtensions
{
    extension<TEntity>(ExclusionDraft<TEntity> draft) where TEntity : class
    {
        public ExclusionElements<TEntity> Overlaps(Expression<Func<TEntity, DateRange>> range) => draft.WithUncheckedOperator(range, "&&");
        public ExclusionElements<TEntity> Overlaps(Expression<Func<TEntity, DateTimeOffsetRange>> range) => draft.WithUncheckedOperator(range, "&&");
        // one overload per range and set type, as its aggregates already do (constraints don't drive inference)
    }
}

b.DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.RoomId).Overlaps(x => x.Validity))]);   // Validity : DateRange
```

- **Implements:** extension members on `PgSchema<T>`, `ExclusionDraft<T>` and
  `ExclusionElements<T>`. A range function in an index expression is `Sql.Raw<T>` for now: markers
  for a package's own functions are #349.
- **Reuses:** every SchemaKit type. `WithUncheckedOperator` is the named escape hatch the typed
  overloads are built on; ValueRanges' overloads make it typed again for its own types. The
  factory has it too (#257), so the overload that starts the elements, `pg.Overlaps(x => x.Validity)`,
  is an extension member on `PgSchema<TEntity>` over `pg.WithUncheckedOperator(range, "&&")`.
- **Checked at compile time,** where the overload set makes `Overlaps(x => x.Name)` fail as P3 shows. The
  column's store type is not asked again at `migrations add`: a range stored as something else is the
  server's to refuse.
- **Cannot get wrong:** it cannot add a case to `PgExclusion` (CS9382), cannot bypass the stage types
  (`ExclusionDraft` still converts to nothing), and cannot emit SQL at all.

ValueRanges' own rule (CaffeinatedCoder/CodoMetis.ValueRanges#334) already forbids it to replace the
differ or generator; with SchemaKit it never needs to.

## 11. CodoMetis.TypeKit

The maintainer allowed SchemaKit to depend on CodoMetis.TypeKit packages where that serves its
purpose. TypeKit 2.x (read at `~/RiderProjects/CodoMetis.TypeKit`, README and `design/roadmap.md`,
2026-10-19) offers value objects with one `Create`, smart enums (`IClosedSet`) whose `Match` breaks
the build on a new member, `Option`/`Result` that cannot be misused, analyzers CMTK0001–0014
(including generic-constraint attributes `[Sealed]`, `[Record]`, `[Distinct]`, …), Metalama-based
generators, and an EF Core package that maps value objects to columns.

**Where it could fit, one by one:**

| Candidate | Fit | Verdict |
|---|---|---|
| `Identifier` as a validated value object | The rule is the same ("an invalid name is never constructed"), but the limit belongs to the **dialect** (63 bytes, 128 characters), and a TypeKit value object validates in one dialect-free `Create`. SchemaKit's `Identifier` is made only by `ISchemaDialect.Identifier`, which is the shape the rule needs | Own type |
| `Result`/`Option` in the differ and diagnostics | EF's contract for `GetDifferences` is an exception; inside, SchemaKit accumulates `SchemaDiagnostic`s into one exception ([9.8](#98-validation-and-diagnostics)). `Result` would be an internal style choice with no consumer-visible gain | Not needed |
| Smart enums for small vocabularies (`Deferral`, `GistBuffering`, operators) | Both give exhaustiveness. `closed` records give it through `switch` patterns, carry data per case (`Uniqueness`, `AfterTables(order)`), support `with`, and need no generator; `IClosedSet` gives JSON by name for free, which SchemaKit wrote in 15 lines. TypeKit's own roadmap moves to C# 15 unions at 3.0 | `closed` |
| `[Record]` analyzer on `SchemaContributor<, TDescriptor>` | **The best fit.** A descriptor must have value equality because equality is the diff identity, and C# cannot say "a record" in a `where` clause. TypeKit's analyzer would make a class-typed descriptor a build error in the contributor's own project | Wanted, later |
| `[Sealed]`/`[Distinct]` elsewhere | `TDeclaration` is already constrained through `ISchemaDeclaration<TSelf>`; nothing else needs them | Not needed |
| `CodoMetis.TypeKit.EntityFrameworkCore` | Pins EF Core 10.0.12; cannot sit beside EF Core 11 without NU1605/binding conflicts. SchemaKit does not map value objects anyway | Excluded |

**The costs that decide it:**

- **Platform.** The core package targets `net10.0` and runs on a `net11.0` consumer; the EF package
  does not. TypeKit plans a `net11.0` target "in a 2.x minor when a feature needs it".
- **Coupling.** Any reference to the core package, even for internal use, is a nuspec dependency, and
  the core package deliberately brings the analyzers to everyone who references it. Every SchemaKit
  consumer would compile under CMTK0001–0014, including CMTK0010's measured cost on large files. If
  TypeKit types appeared in SchemaKit's public API, SchemaKit's majors and support window would also
  be tied to TypeKit's (TypeKit 3.0 plans to drop `net10.0`).
- **Native AOT, trimming, Metalama.** Not a concern: TypeKit's run-time packages are AOT-checked,
  and Metalama is only in its Generators package, which SchemaKit would not reference.
- **The alternative** costs little: `Identifier`, the singleton JSON converter, and a registration-time
  check plus a convention test for record descriptors are already in the prototype or specified.

**Decision: not adopted for 11.0.0; adopt the analyzers partly, later.** SchemaKit's public API stays
free of TypeKit types. The one thing worth taking is the `[Record]` constraint on `TDescriptor`,
which only an analyzer can enforce at compile time. That becomes worth the dependency when TypeKit has
a `net11.0` line and the maintainer wants TypeKit's analyzers to be part of what every CodoMetis
family consumer gets. Both are the maintainer's call
([Q10, Q11](#16-open-questions-for-the-maintainer)), and neither changes TypeKit here.

## 12. What is left out (#3)

| 5.x feature | SchemaKit | Why |
|---|---|---|
| `HasTemporalConstraint` | **Left out** (decided) | Npgsql 11's `HasKey(…).WithoutOverlaps()` / `HasAlternateKey(…).WithoutOverlaps()` covers it, and since CaffeinatedCoder/CodoMetis.ValueRanges#335 every ValueRanges range and multirange column too |
| `HasTemporalForeignKey` | **Left out** (decided) | Npgsql 11's `WithPeriod()`. Its one gap, Npgsql's own `NpgsqlRange<T>[]` multirange, is Npgsql's to close, and the guide names it |
| `UseBtreeGist()` | Left out | `modelBuilder.HasPostgresExtension("btree_gist")` is the native spelling; SchemaKit keeps the automatic injection for exclusion constraints with `=` elements |
| Column-only indexes (plain, composite, unique, filtered with plain SQL) | **Kept** (#3, decided 2026-11-11), beside native `HasIndex` | EF Core 11's `HasIndex` covers complex-type, JSON and complex-collection paths, and Npgsql's and EF SQL Server's `IndexBuilder` extensions carry the options as strings and flags. SchemaKit's form adds P1–P7 and typed filters, and the migration guide offers both |
| Expression and JSON-member indexes, `NULLS FIRST/LAST` on expressions, typed and placeholder filters, exclusion constraints | **Kept** | No native form for expressions, typed filters or exclusion. JSON members do have one on EF Core 11, but not a usable one on Npgsql 11 rc.2: scaffolding a member-path index fails ("Cannot scaffold C# literals of type `RelationalJsonIndex`", asserted by Npgsql's own `JsonIndexTest`), and mixed sort directions fail inside EF's differ. Where the native form works, its DDL is rebuilt at apply time from the model rather than stored in the migration ([9.6](#96-sql-generation)) |
| SQL Server index options | Kept in SchemaKit's typed form | EF's SQL Server `IndexBuilder` has native counterparts; SchemaKit's adds P4 |

## 13. Every 5.x call and its new form

"Native" names the EF Core 11 or Npgsql 11 API; "dropped" means there is no replacement on purpose.
Signatures as of 5.4.1. This was the input for #10 and the migration guide.
[The guide](../docs/moving-from-complexindexes-5x.md) covers every entry point of 5.6.0, names the test for
each row, and holds where this table says otherwise.

### Core (`EFCore.ComplexIndexes`)

| 5.x | SchemaKit |
|---|---|
| `ComplexTypePropertyBuilder.HasComplexIndex(isUnique, filter, indexName)` and `<TProperty>` overload | Entity-level, path from the root: `pg.BTree(x => x.Address.City, where: …, name: …)` / `pg.Unique(…)`; `ss.Nonclustered(…)`. Or native `HasIndex(x => x.Address.City)` (#3) |
| `ComplexTypePropertyBuilder.HasComplexIndex(Action<ComplexIndexBuilder>)` and `<TProperty>` overload | As above; the builder's options become parameters of the method's factory |
| `EntityTypeBuilder<T>.HasComplexIndex(x => x.A, isUnique, filter, indexName)` | `pg.BTree(x => x.A, …)` / `pg.Unique(x => x.A, …)`; or native `HasIndex(x => x.A).IsUnique().HasFilter(sql).HasDatabaseName(…)` when the filter has no placeholders |
| `EntityTypeBuilder<T>.HasComplexIndex(x => x.A, Action<ComplexIndexBuilder>)` | As above |
| `HasComplexCompositeIndex(x => new { … }, isUnique, filter, indexName)` and the callback overload | `pg.BTree([pg.Key(x => x.A), pg.Key(x => x.B)], …)`; or native `HasIndex(x => new { … })` |
| `ComplexIndexBuilder.IsUnique()`, `HasFilter(string)`, `HasName(string)` | `pg.Unique(…)` / `unique:` on SQL Server; `where: x => …` (or `Sql.Raw<bool>`); `name:` |
| `DbOrder.Asc`, `DbOrder.Desc` | `pg.Key(…)` / `pg.Key(…).Desc()`; `ss.Key(…).Desc()`; native `IsDescending(…)` |
| `DbOrder.NullsFirst`, `DbOrder.NullsLast`, `DbNullSort` | `pg.Key(…).NullsFirst()` / `.NullsLast()`; no SQL Server form (P4); native `HasNullSortOrder(…)` for column keys |
| `IIndexExpression`, `SqlIndexExpression` | `Sql.Raw<T>("…")` inside a key lambda |
| `IndexNameScope` | Dropped from the public surface; a dialect property |
| `CompositeIndexDefinition`, `IndexPartDefinition`, `ResolvedIndexPart`, `CompositeIndexSerializer`, `IndexPartsSerializer` | Dropped; the declaration records replace them, and the readers of the 5.x format are internal |
| `ComplexIndexDeclaration` | The declaration records themselves |
| `GetDeclaredComplexIndexes()`, `GetComplexIndexes()` (entity and model) | `GetDeclarations<PgIndex>()` / `GetDeclarations<SqlServerIndex>()` on the declaring type |
| `FindComplexIndex(name)` | `FindDeclaration<PgIndex>(name)` |
| `IMutableEntityType.AddComplexIndex(CompositeIndexDefinition)` | `entityType.Declare([index])` |
| `AddComplexIndexFilter(string, where)` | `entityType.Redeclare<PgIndex>(ix => …ix.AndWhereUnchecked(PgSchema.Where<object>(x => Sql.Raw<bool>("…")).Predicate))` |
| `UseComplexIndexes()`, `UseComplexIndexes<TContext>()`, `AddComplexIndexes()` | `UseSchemaKit()` (kernel only, for a provider without a SchemaKit package) |
| `CustomDesignTimeServices` | Dropped: nothing is registered at design time |
| `CustomMigrationsModelDiffer` and its virtuals (`ValidateCreateIndexOperation`, `ValidateCreatedIndexes`, `CanRenameIndexes`, `IndexNameScope`, `IsForwardedIndexAnnotation`, `ToOperationAnnotationName`, `TransformIndexAnnotation`, `ResolveUnmappedPart`, `ResolveTemplatePart`, `ResolveFilter`, `QuoteIdentifier`, `MeasureIdentifier`, `ThrowIfIdentifierTooLong`, `ThrowIfDeclaredOnUnmappedType`, `ResolveColumnName`, `ResolveProperty`) | Dropped as public API; replaced by `ISchemaContributor` and `ISchemaDialect` ([section 9.10](#910-the-contributor-contract-at-a-glance-7)) |
| `CustomMigrationsModelDiffer.RuntimeWiringSentinel` | Dropped; nothing new needs runtime wiring |
| `ComplexIndexAnnotations.*` constants | Dropped as public API; read by the 5.x readers ([section 9.7](#97-annotations-and-the-snapshot-9)) |

### PostgreSQL (`EFCore.ComplexIndexes.PostgreSQL`)

| 5.x | SchemaKit |
|---|---|
| `UseGin()`, `UseGist()`, `UseBrin()`, `UseHash()`, `UseSpGist()`; B-tree by default | `pg.Gin(…)`, `pg.Gist(…)`, `pg.Brin(…)`, `pg.Hash(…)`, `pg.SpGist(…)`; `pg.BTree(…)` / `pg.Unique(…)`. Native: `HasMethod("gin")` |
| `HasOperators(params string[])` | Per key, typed by method: `pg.Key(x => x.Doc).Ops(GinOpClass.JsonbPathOps)`, `new GinOpClass("gin_trgm_ops")`; `pg.Gin(x => x.Doc, GinOpClass.JsonbPathOps)` for one key. Native: `HasOperators(…)` |
| `IncludeProperties(params string[])` | `include: [x => x.A]` on `BTree`, `Unique`, `Gist`, `SpGist` only. Native: `IncludeProperties(…)` |
| `IsCreatedConcurrently()` | `concurrently: true` on every method |
| `AreNullsDistinct(false)` | `pg.Unique(…, nullsDistinct: false)` |
| `UseCollation(params string[])` | Per key, string keys only: `pg.Key(x => x.Name).Collate("C")`. Native: `UseCollation(…)` |
| `HasStorageParameter(name, value)` | Method-specific parameters: `fillFactor` (B-tree, Hash, GiST, SP-GiST), `deduplicateItems` (B-tree), `buffering` (GiST), `fastUpdate`, `pendingListLimit` (GIN), `pagesPerRange`, `autosummarize` (BRIN) |
| `HasExpressionIndex(string, isUnique, filter, indexName)` | `pg.BTree(x => Sql.Raw<string>("lower(email)"), …)` / `pg.Unique(…)` |
| `HasExpressionIndex(Expression<Func<T, TResult>>, …)` | `pg.BTree(x => x.Email.ToLower(), …)`: any key lambda may be an expression |
| `HasExpressionIndex(Action<ExpressionIndexBuilder>)`; `ExpressionIndexBuilder.Expression`, `Descending`, `NullsFirst`, `NullsLast`, `IsUnique`, `HasFilter`, `HasName` | A key list: `pg.BTree([pg.Key(…), pg.Key(…).Desc().NullsLast()], where: …, name: …)` |
| `ComplexIndexBuilder.HasFilter<TEntity>(predicate)`, `ExpressionIndexBuilder.HasFilter<TEntity>(predicate)` | `where: x => …`, bound to the configured entity (P7) |
| Typed-filter overloads of `HasComplexIndex`, `HasComplexCompositeIndex`, `HasExpressionIndex`, `HasExclusionConstraint` | `where:` on every factory |
| `AddComplexIndexFilter<TEntity>(predicate, where)` | `Redeclare<PgIndex>(ix => ix.AndWhereUnchecked(PgSchema.Where<TEntity>(…).Predicate))`; `pg.BTree(…).AndWhere(…)` where the entity type is known |
| `HasExclusionConstraint(equalityColumns, overlapsColumn, filter, name)` | `pg.Exclusion(pg.Equal(x => x.A).Equal(x => x.B).Overlaps(x => x.Period), where: …, name: …)` |
| `HasExclusionConstraint(Action<ExclusionConstraintBuilder<T>>)` | The same, built in the order written |
| `ExclusionConstraintBuilder.WithEquality`, `WithOverlaps` | `.Equal(x => …)`, `.Overlaps(x => …)` (typed operand, P3) |
| `ExclusionConstraintBuilder.WithColumn(column, op)`, `WithExpression(sql, op)` | `.WithUncheckedOperator(x => …, "-|-")`, also on `pg` as the first element; `.Equal(x => Sql.Raw<T>("…"))` for `=` |
| `ExclusionConstraintBuilder.UseMethod("gist")` | `pg.Exclusion(…)` is GiST; `pg.SpGistExclusion(…)` for one range; `gin`, `brin`, `hash`, `btree` dropped (PostgreSQL refuses or degenerates) |
| `ExclusionConstraintBuilder.HasFilter(string)`, `HasFilter(predicate)`, `HasName`, `IsDeferrable(initiallyDeferred)` | `where:`, `name:`, `deferral: Deferral.InitiallyImmediate` / `Deferral.InitiallyDeferred` |
| `ExclusionConstraintDeclaration`, `ExclusionPartDefinition`, `ExclusionConstraintDefinition` | `PgExclusion`, `ExclusionElement` |
| `GetDeclaredExclusionConstraints()`, `GetExclusionConstraints()`, `FindExclusionConstraint(name)` | `GetDeclarations<PgExclusion>()`, `FindDeclaration<PgExclusion>(name)` |
| `AddExclusionConstraintFilter(string)`, `AddExclusionConstraintFilter<TEntity>(predicate)` | `Redeclare<PgExclusion>(ex => ex.AndWhereUnchecked(…))` |
| `HasTemporalConstraint(keys, period, name)` | **Native**: `HasAlternateKey(x => new { x.RoomId, x.Period }).WithoutOverlaps()` (Npgsql 11) |
| `HasTemporalForeignKey(…)` | **Native**: `HasOne(…).WithMany(…).HasForeignKey(…).WithPeriod()` (Npgsql 11) |
| `UseBtreeGist()` | **Native**: `HasPostgresExtension("btree_gist")` |
| `SuppressTemporalExtensionAutoInjection()` | `modelBuilder.SuppressExtensionCreation()` (same annotation) |
| `UseNpgsqlComplexIndexes()`, `<TContext>`, `AddNpgsqlComplexIndexes()` | `UseNpgsql(cs, o => o.UseSchemaKit())` |
| `NpgsqlComplexIndexSqlGenerator`, `NpgsqlComplexIndexMigrationsModelDiffer`, `NpgsqlComplexIndexDesignTimeServices` | Dropped |
| `NpgsqlExclusionAnnotations.Constraints` | Dropped as public API; read by the 5.x reader |

### SQL Server (`EFCore.ComplexIndexes.SqlServer`)

| 5.x | SchemaKit |
|---|---|
| `IsClustered()` | `ss.Clustered(…)`; non-clustered is `ss.Nonclustered(…)`. Native: `IsClustered()` |
| `IncludeProperties(params string[])` | `include: [x => x.A]` on `Nonclustered` only (P4). Native: `IncludeProperties(…)` |
| `IsCreatedOnline()` | `online: true`. Native: `IsCreatedOnline()` |
| `HasFillFactor(int)` | `fillFactor:`. Native: `HasFillFactor(…)` |
| `SortInTempDb()` | `sortInTempDb: true`. Native: `SortInTempDb()` |
| `UseDataCompression(DataCompressionType)` | `compression: Compression.Page` |
| `UseSqlServerComplexIndexes()`, `<TContext>`, `AddSqlServerComplexIndexes()` | `UseSqlServer(cs, o => o.UseSchemaKit())` |
| `SqlServerComplexIndexMigrationsModelDiffer`, `SqlServerComplexIndexDesignTimeServices` | Dropped |

## 14. The first slice: 11.0.0-preview.1 (#2)

*The plan of 2026-10-19, kept as written. `preview.1` shipped as this slice, on the engines of
[section 9](#9-the-engines) and not on the ones the table names: `SchemaExpression`, `StoreFacts`, the
derived differ and the optional interfaces were not built. The releases since are in the plan's
[section 6](schemakit-core-plan.md#6-sequence).*

**The kernel plus exclusion constraints, end to end.** Exclusion constraints are the smallest
feature that exercises the whole design: a closed union (GiST, SP-GiST), the stage types (P2), a
typed operator (P3), a closed option (`Deferral`), the apply call, the read model, `Redeclare`, a
contributor with a rename, the name registry across kinds, `btree_gist` injection, and the v1 reader
for one 5.x annotation. They have no native counterpart, so nothing in the slice waits on #3.

| In preview.1 | Not yet |
|---|---|
| Kernel values: `ISchemaObject`, `ISchemaDeclaration<T>`, `KeyTarget`, `Predicate`, `Sql.Raw`, `ValueList`, `SchemaExpression` and the lambda translator moved from the PostgreSQL package (ROADMAP 5.4) | The dialect's SQL Server spellings |
| Kernel engines: `SchemaResolver` over EF's relational model, `StoreFacts` from the provider's mappings, `SchemaSql`/`SqlHandler`, `Identifier`/`SqlFragment`/`SqlName`/`SqlOperator`, `SchemaDiagnostic` with collect-all validation | `[SchemaFunction]` markers for other packages: preview.2 |
| `Declare`, `GetDeclarations`, `FindDeclaration`, `Redeclare` | |
| `ISchemaContributor`, `SchemaContributor<TDeclaration, TDescriptor>` with `SchemaContributorDependencies`, `SchemaPlacement`, `NameClaim`, the generic descriptor differ | The optional rewrite and below-table placement interfaces ([section 15](#15-room-for-the-horizon)) |
| Snapshot v2 for `Pg.Exclusion`, the v1 reader for `CustomExclusion:Constraints`, the #10 test for exclusion constraints | v2 and v1 for indexes |
| `PgSchema<T>`: `Equal`, `Overlaps`, `Exclusion`; `DeclarePostgres`; `UseSchemaKit()` on Npgsql's builder | `PgIndex` and its six methods: preview.2 |
| The ownership check, runtime half | Design-time half: after its spike |
| The compile probes, moved from `test/SchemaKit.ApiProbes` into the kernel's test project against the real assemblies | SQL Server: preview.6 |

Done when `migrations add`, `EnsureCreated()`, `GenerateCreateScript()` and the pending-changes check
all see a declared exclusion constraint on PostgreSQL 16 and 18, a 5.x model with exclusion
constraints swaps to SchemaKit with no operations, and the exclusion-constraint and engine probes
(P2, `P3.overlaps-on-text`, P6, P8, P9, E1–E4, V1) hold against the shipped assemblies. The X probes
move with the first contributor written outside the repository.

## 15. Room for the horizon

ROADMAP section 7 lists what the umbrella admits. Each is a contributor with its own closed union. The
draft had an optional interface for what one of them needs beyond the contract. The contract has no
optional hook but the probe, so such a need is a member of the contract or a base class of its own:

| Item | Declaration shape | Needs |
|---|---|---|
| Row constraints / delete guard (ROADMAP 4.2, CaffeinatedCoder/EFCore.ComplexIndexes#64) | A **kernel** union `RowGuard` (`OnDelete(when?)`, `OnUpdate(when?)`, `OnTruncate`, `Immutable(path)`), owner `RowConstraint`, because the same guard must render on PostgreSQL, SQL Server and the SQLite test database alike. Per-provider factories (`pg.`, `ss.`, `sqlite.`) offer only what the provider renders, and the provider markers sit on the **cases**, not the base, so an `OnTruncate` built for PostgreSQL does not compile into a SQLite list (P4 holds). Each provider package registers its own contributor for the owner; one context has one provider, so one contributor per owner per context still holds. `name` is required wherever a predicate is given (a parameter without a default: CS7036, since the application dispatches on it). Claims a trigger name and a constraint name. Designed for 5.x first in `design/delete-guard.md` (draft PR CaffeinatedCoder/EFCore.ComplexIndexes#65), stored there as the v1 blob `CustomRowConstraint:Constraints`. **Superseded by [row-guard.md](row-guard.md)** (#47, decided 2026-12-21): PostgreSQL alone in 11.0.0, `pg.DeleteGuard(…)` under the owner `Pg.RowConstraint`, and no guard shipped on 5.x | Built on PostgreSQL, on the contract as it is |
| 7.1 Row-level security policies | `pg.Policy(name, PolicyCommand.Select, using: x => …, withCheck: x => …)`, `PolicyCommand` closed | A session-setting marker in the translator (`Session.Setting("app.tenant")`) |
| 7.2 Extended statistics | `pg.Statistics(name, StatisticsKind.Dependencies \| …, [pg.Key(…)])` | Contract as-is |
| 7.3 Domain types | `model.DeclarePostgres(pg => [pg.Domain<Email>("email", check: v => v.Value.Length <= 320)])` on the model | Contract as-is since #443 to #446: a declaration of the model, a `ModelSchemaContributor` and `SchemaPlacement.BeforeTables`; a type-mapping plugin through the same options extension |
| 7.4 Deferrable keys | An annotation on EF's own key, set through a SchemaKit extension on `KeyBuilder` | A change to an operation of EF Core's, which the contract does not have: its operations are read and never changed |
| 7.5 Trigger templates | `pg.Touch(x => x.UpdatedAt)`, `pg.VersionBump(x => x.Version)` | Contract as-is |
| 7.6 Views and procedure bodies | `pg.ViewDefinition(Sql.Raw<…>(…))`, text-diffed, with the caveat the roadmap states | Contract as-is |
| 7.7 Partitioning | `pg.RangePartitions(x => x.OccurredAt, Monthly, from, to)` | The same |
| 7.8 Closure tables | `pg.ClosureTable(x => x.ParentId)` | From 7.5 |

## 16. Open questions for the maintainer

*Answered, but for Q8, Q10, Q11 and Q13. The decisions are in [the plan's section 7](schemakit-core-plan.md#7-decisions):
Q1 names as drafted, Q2 column-only indexes kept, Q3 the chain stays, Q4 the analyzer in `11.0.0`, Q5 indexes
rendered at design time, Q6 a dedicated translator that stores templates and no tree, Q7 all findings at
once (#44), Q9 the design-time half dropped, Q12 a small satellite, Q14 exclusion constraints first. The
questions are kept as they were asked.*

**Surface**

1. **Names.** `DeclarePostgres` / `DeclareSqlServer` were chosen over `HasPostgresSchema` (in
   PostgreSQL "schema" is a namespace) and over one `Declare` with overloads (with both providers
   referenced, overload resolution between the two lambdas depends on the lambda body). Also to
   confirm: `PgSchema<T>` / `SqlServerSchema<T>` for the factories, `pg.Unique` as B-tree's unique
   form, `Sql.Raw<T>`, and the owners `Pg.Index`, `Pg.Exclusion`, `SqlServer.Index` (and
   `RowConstraint` for the delete guard's kernel union, CaffeinatedCoder/EFCore.ComplexIndexes#64) that land in snapshots for good.
2. **Column-only indexes (#3).** Keep SchemaKit's typed index for column-only keys next to the native
   `HasIndex`, as this design does, or leave column-only indexes to the platform and keep `PgIndex`
   for expression and JSON-member keys only? Keeping it is what makes P1 reach plain indexes.
   Npgsql 11 rc.2 cannot scaffold a native member-path JSON index at all
   ([section 12](#12-what-is-left-out-3)).
3. **Exclusion element syntax.** The staged chain (`pg.Equal(…).Overlaps(…)`) is the one place the
   surface is not named parameters. The alternative, `pg.Exclusion(overlaps: x => x.Period, equal:
   [x => x.A, x => x.B])`, is flatter but fixes the element order and loses arbitrary operators. Keep
   the chain?

**Engines**

4. **An analyzer.** Lambda bodies are the one place the type system cannot reach. A SchemaKit
   analyzer could make the translator's refusals (an enum comparison, an expression key on SQL
   Server, a non-`Immutable` function) compile errors. In scope for 11.0.0, or later?
5. **Rendering indexes at design time** ([9.6](#96-sql-generation)) ends runtime wiring for new code
   but means scaffolded migrations show `migrationBuilder.Sql(…)` for indexes instead of
   `CreateIndex(…)`. Agreed?
6. **Expression translation** ([9.3](#93-expression-translation)): a dedicated closed tree with
   `[SchemaFunction]` markers and EF's query pipeline as the test oracle, rather than EF's pipeline
   itself. Agreed? And should a package register functions it does not own (EF's or Npgsql's own
   methods) through a mapping table, or only through markers it declares?
7. **Diagnostics all at once** ([9.8](#98-validation-and-diagnostics)) rather than EF's first-error
   validation. Agreed?
8. **Server-version gates.** `INCLUDE` on GiST (12), SP-GiST (14) and `NULLS NOT DISTINCT` (15).
   Npgsql's `SetPostgresVersion` is available at `migrations add`; this design logs a warning. Make it
   an error when a version is set?
9. **The design-time ownership check** depends on EF's design-time registration order; if the spike
   in #8 finds no reliable hook, is a runtime-only check acceptable for 11.0.0?

**Family**

10. **TypeKit on .NET 11.** SchemaKit would take TypeKit's analyzers (the `[Record]` constraint on
    descriptors) once TypeKit has a `net11.0` line. Does TypeKit get one before SchemaKit 11.0.0, and
    should TypeKit's analyzers be part of what every CodoMetis family consumer compiles under?
11. **TypeKit's EF Core package** pins EF Core 10. If the family is to share it on the 11 line, it
    needs an EF Core 11 build; SchemaKit itself does not need it.
12. **Where ValueRanges' SchemaKit vocabulary lives** ([10.2](#102-new-vocabulary-only-codometisvalueranges)):
    in a small satellite (`CodoMetis.ValueRanges.EFCore.PostgreSQL.SchemaKit`), so ValueRanges' EF
    package keeps no SchemaKit dependency, or inside the EF package?
13. **Collation and operator-class typing.** `Collate` is limited to string and char keys (P3). Extend
    the same treatment to operator classes for CLR types that decide their store type
    (`NpgsqlRange<T>` → `GistOpClass.RangeOps`), or keep operator classes typed by method only?
14. **First slice.** Exclusion constraints first ([section 14](#14-the-first-slice-1100-preview1-2)),
    or `PgIndex` first because more consumers use indexes?
