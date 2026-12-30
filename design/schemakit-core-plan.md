# SchemaKit core: the plan after EF Core 11 GA

Written 2026-11-11 and **decided the same day**: the maintainer's answers are in
[section 7](#7-decisions). It revises `design/schemakit-api.md` (written against rc.2) and does not
replace it: the public surface there stands, the core underneath changes in the places listed in
[section 5](#5-the-draft-section-by-section). Where the two disagree, this document holds.

Inputs:

- **Upstream**, read at dotnet/efcore tag `v11.0.0` and npgsql/efcore.pg tag `v11.0.0-rc.3`.
- **A second design.** GPT-6.1 designed the core cold, without seeing the draft, then attacked the
  draft and this plan's positions over two more rounds. Every claim of its that this plan adopts
  was checked in the code first.
- **Two decisions of the maintainer:** SchemaKit has an entirely new core, and it lives in its own
  repository. This repository is not renamed.

## 1. The verdict

1. **Decorate, do not subclass.** SchemaKit wraps `IMigrationsModelDiffer` and
   `IMigrationsSqlGenerator` instead of deriving from EF's and Npgsql's classes. No EF-internal
   type is in the inheritance chain, EF 12's sixth constructor parameter is nobody's problem, and
   a package that replaced the differ before SchemaKit keeps working inside it.
2. **One wiring point, no `.targets`.** `UseSchemaKit()` is the only registration. EF 11 hands the
   context's own differ to design time (measured from a packed consumer, spike B), so the injected
   `DesignTimeServicesReferenceAttribute`, its `build/` and `buildTransitive/` copies and the
   order-independence machinery of 5.x go.
3. **Missing wiring fails where the declaration is written.** A convention stamps the model when it
   is created; `DeclarePostgres` throws in `OnModelCreating` without the stamp.
4. **No lowering into EF's native index metadata.** A native JSON-member index is rendered at apply
   time from the model present then. That is the failure this package exists to prevent.
5. **Contributors answer two more questions, and both are mandatory:** what to do with a changed
   pair (`None`, `InPlace`, `Rebuild`), and what an EF operation on a column or table they depend
   on does to their object (`Unaffected`, `Follows`, `Lost`, `RebuildAround`). The second one replaces
   five separate 5.x bug fixes with one mechanism.
6. **A declaration never replaces another one silently.** The draft's identity rule loses an index
   without a word (confirmed in the prototype).
7. **Three oracles decide correctness, not example tests:** catalog equivalence, behaviour on a
   live server, and a golden corpus per renderer epoch.
8. **A catalog verifier ships as a feature.** It is the one guard that does not depend on which
   differ ran.

The draft's surface (declarations as immutable values, provider-typed factories, closed unions,
`Sql.Raw<T>`, one annotation per declaration, the compile probes) is unchanged. Both designs
arrived at it or kept it.

## 2. Upstream on 2026-11-11

| Fact | Where | Consequence |
|---|---|---|
| EF Core 11.0.0 is on nuget.org. Npgsql EF is at 11.0.0-rc.3 and depends on EF Core `[11.0.0-rc.3.26522.148]`, exactly | nuspec of rc.3 | The whole solution stays on EF rc.3 until Npgsql ships 11.0.0. A stable package cannot depend on a prerelease (NU5104), so SchemaKit ships previews until then |
| Design-time services: the context's services are seeded first (`TryAdd(_ => context.GetService<IMigrationsModelDiffer>())`), then assembly attributes, provider, EF's own, the user's `IDesignTimeServices` last | `DesignTimeServicesBuilder.cs:59-63` | The context's differ is the design-time differ. No `.targets` needed. Anything registered later still wins, which is the residual in [3.2](#32-wiring-one-registration-three-guards) |
| `ReplaceService` entries are applied after every extension's `ApplyServices`, and a service-only entry replaces any registration, factories included | `ServiceProviderCache.cs:93-104` | A decorator has to take over the `ReplacedServices` entry, not only the descriptor |
| The `Model` constructor dispatches `IModelInitializedConvention` before `OnModelCreating`; `RelationalMaxIdentifierLengthConvention` stamps the model there | `Model.cs:77` | The wiring stamp has a public, precedented hook |
| `HasDifferences` calls `Diff` directly. `Sort` buckets by exact type; a `SqlOperation` lands in the leftovers. `SqlOperation` has `Sql` and `SuppressTransaction` only, on `main` too. No differ plugin point, on 11 or on `main` | `MigrationsModelDiffer.cs` | Splice around EF's sorted list, as the draft says. Nothing upstream replaces this package's seam before EF 13 at the earliest |
| `CommandBatchPreparerDependencies` takes no `IModel` | its constructor | Resolving the differ while the model is being built should not cycle. Spike A proves it |
| Native JSON-member indexes: all three upstream bugs are fixed (dotnet/efcore#39064, #39065, npgsql/efcore.pg#3918). The DDL is built **at apply time** from `Relational:JsonIndex`, which the annotation provider yields at design time only and the C# operation generator skips on purpose. The generator falls back to the index in the model it is handed. SQL Server rejects unique, descending, filter and `INCLUDE` on a JSON index | `RelationalAnnotationProvider.cs`, `CSharpMigrationOperationGenerator.cs`, `SqlServerMigrationsSqlGenerator.cs:964`, Npgsql PR #3974 | A migration's JSON index depends on the model at apply, not at scaffold. SchemaKit's own JSON-member indexes stay, rendered at design time |
| Native `HasIndex` over complex paths: `HasFilter` is string-only; `INCLUDE` cannot name a non-JSON complex path on SQL Server | `RelationalIndexBuilderExtensions.cs`, `SqlServerModelValidator.cs:247` | Typed filters and `INCLUDE` on complex members stay SchemaKit's |
| Npgsql rc.3: no `EXCLUDE` (efcore.pg#1975 open), no general expression index (efcore.pg#119 open). `WithoutOverlaps()` on keys only, PostgreSQL 18 only. `INpgsqlRangeTypeMapping` is in `Storage.Internal.Mapping` | rc.3 source | Exclusion constraints and expression indexes have no native rival. The range test stays behind one internal helper |
| C# 15 `closed` hierarchies and `union` are in Roslyn's shipped C# 15.0 table. System.Text.Json in .NET 11 infers closed-hierarchy polymorphism | Roslyn `Language Feature Status.md`, Learn | The draft's type model holds. Not yet run here on the GA compiler: only SDK 11.0.100-rc.1 is installed on this machine (gate 0) |
| EF 11 writes the latest migration id into the snapshot | Learn, What's New | Snapshots conflict across branches more often. One annotation per declaration matters more, not less |

## 3. The core

### 3.1 Repository and packages

This repository, `CaffeinatedCoder/CodoMetis.EFCore.SchemaKit`. `net11.0` only.

| Package | Holds | References |
|---|---|---|
| `CodoMetis.EFCore.SchemaKit` | Kernel: declarations and the read model, the host (differ and generator decorators), resolver, change planner, impact analysis, SQL vocabulary, diagnostics, wiring guards, the provider-agnostic 5.x readers | `Microsoft.EntityFrameworkCore.Relational` |
| `CodoMetis.EFCore.SchemaKit.PostgreSQL` | `PgIndex`, `PgExclusion`, their contributors, the dialect, the PostgreSQL 5.x readers and replay, the catalog verifier | kernel `[x.y.z]`, Npgsql EF |
| `CodoMetis.EFCore.SchemaKit.SqlServer` | `SqlServerIndex`, its contributor and dialect | kernel `[x.y.z]`, EF SQL Server |

The analyzer of [3.9](#39-expression-translation) ships inside the kernel package
(`analyzers/dotnet/cs`), so whoever can write a declaration has it.

What this repository takes from `EFCore.ComplexIndexes`, as files, not as history: the convention tests
(changelog, packaging, documentation links and API names, workflow gate, CI inputs, release
wiring, security policy), `release.yml` and `dotnet.yml`, `MigrationHarness`, the translator
parity sweep, the three skills, and `design/` with the probes project from PR CaffeinatedCoder/EFCore.ComplexIndexes#63.

What it does not take: `.targets` files, `ComplexIndexDesignTimeRegistration`, the consumer smoke
test's reason for neutering `.targets` (the test stays, with a different break: remove
`UseSchemaKit()` and it must fail).

5.x compatibility is tested against the **published** 5.x packages: a fixture project on
`net10.0` restores `EFCore.ComplexIndexes` 5.6.x from nuget.org, scaffolds real snapshots and
migrations, and the results are checked in as golden files. No shared source tree is needed, and
the fixtures are what a consumer actually has.

### 3.2 Wiring: one registration, three guards

```csharp
options.UseNpgsql(cs, o => o.UseSchemaKit());
options.UseSqlServer(cs, o => o.UseSchemaKit());
options.UseSqlite(cs).UseSchemaKit();                 // the kernel alone, for a provider without a package
```

No option ignores another provider's declarations: a model used on two databases declares inside EF
Core's own check, `if (Database.IsNpgsql())` ([3.12](#312-other-providers-and-sqlite), #22).

| Guard | Catches | How |
|---|---|---|
| **Stamp** | `UseSchemaKit()` forgotten, at run time or in an `IDesignTimeDbContextFactory` | The options extension adds an `IConventionSetPlugin` whose `IModelInitializedConvention` stamps the model. `DeclarePostgres` and `DeclareSqlServer` throw without the stamp, naming the call to add |
| **Ownership** | Another package in front of SchemaKit's differ or generator | Two checks. `Validate`, when the context is constructed, refuses a service-only `ReplaceService` made after `UseSchemaKit()`. When a context reads its model, the plugin resolves both services and throws unless the outermost instance is SchemaKit's: that one catches what the options do not show, a registration added to a caller-owned provider after SchemaKit's, a replacement keyed on SchemaKit's own type, and a singleton behind SchemaKit's, of which EF Core makes a decorator without a context (#611). `Validate` also refuses a caller-owned provider whose convention plugin of SchemaKit's was taken away, since that plugin asks. It is asked also of a context that is handed its model or finds it in a cache (#599) |
| **5.x still referenced** | The old packages left in the project, whose `.targets` would put the 5.x differ in front at design time | The context's assembly or the entry assembly carries a `DesignTimeServicesReferenceAttribute` into an `EFCore.ComplexIndexes` assembly: throw, naming the packages to remove. The attribute is what does the damage, so it is what the guard looks for; a loaded assembly would be a guess |

**The decorator's registration,** as spike A measured it on Npgsql, SQL Server and SQLite
(`spikes/A.DecoratorOwnership`, 69 conditions, each mechanism shown to fail its conditions when
removed). It takes three parts, and none is redundant:

- `UseSchemaKit()` reads the `ReplacedServices` entry of the service, keeps its type as the inner, and
  takes the entry over. EF applies that entry after every extension's `ApplyServices`, so it also
  beats a differ another extension registers directly, in either order.
- `ApplyServices` adds SchemaKit's own registration as well. Without it, a replacement keyed on EF's
  type (`ReplaceService<IMigrationsModelDiffer, MigrationsModelDiffer, X>()`) rewrites the provider's
  only registration and SchemaKit is gone.
- The inner service is found by replaying every other extension's `ApplyServices` into a scratch
  collection and taking the last registration, then applying the replacements EF would. No
  EF-internal type is named: the spike compiles with `EF1001` as an error.

What another package's registration becomes:

| The other package | Before `UseSchemaKit()` | After it |
|---|---|---|
| `ReplaceService<TService, X>()` | SchemaKit's inner | Refused when the context is constructed: EF keeps one entry per service, so the two cannot both hold it |
| `ReplaceService<TService, TCurrent, X>()` keyed on EF's type | Inner | Inner |
| A registration in its extension's `ApplyServices`, by type or factory | Inner | Inner |
| A registration added to a caller-owned provider (`UseInternalServiceProvider`) | Inner | Refused when a context reads its model |

With `UseInternalServiceProvider`, the caller adds `AddEntityFrameworkSchemaKit()` to the collection
after the provider's `AddEntityFramework…()`, and calls `UseSchemaKit()` after
`UseInternalServiceProvider()`. The other order records `ReplaceService` entries EF then refuses, with
its own message.

Resolving both services while the model is being built does not cycle on any of the three providers.
The check runs for every context that reads its model, its own or one it is handed: EF Core makes the
convention plugins before it looks at `UseModel` or at its cache, so the plugin's constructor asks
(#599). It ran once per model build until then, and a context that built none was not asked: with a
model handed in or found in a shared cache, a differ registered behind SchemaKit's scaffolded without
the declared objects and without an error.

**Design time needs nothing more.** Spike B measured it from a packed consumer outside the
repository (`spikes/B.DesignTime`): a package with no `build/` folder, on SQLite, Npgsql and SQL
Server, with a parameterless constructor, an `IDesignTimeDbContextFactory` and a host with
`AddDbContext`. `migrations add`, `has-pending-model-changes`, `migrations script` with and without
`--idempotent`, `database update`, a bundle and `dbcontext optimize` all use the context's differ. A
change that only SchemaKit can see is reported by `has-pending-model-changes` and refused by
`Migrate()`. A factory that forgets `UseSchemaKit()` fails at the declaration and writes no
migration.

**A compiled model is not the gap it was taken for.** `EnsureCreated()` and `Migrate()` build the
design-time model from `OnModelCreating` even when a compiled model is in use, so a compiled model
without `UseSchemaKit()` throws at the declaration there (measured, both providers). A context that
only queries runs no SchemaKit code and needs none.

**What no plugin can guard**, stated in the docs instead of promised away:

- a model cache shared through `UseMemoryCache` between options with and without `UseSchemaKit()`: the
  context without it gets the stamped model from the cache, so nothing throws, and its create script
  lacks every declaration (measured in spike A, condition C18);
- the same without a cache: options without `UseSchemaKit()` that are handed the design-time model of
  a context that has it, through `UseModel` (#599, condition C23). No code of SchemaKit's runs there;
- a user's own `IDesignTimeServices` that registers a differ: EF adds it last, and a simulation of
  EF's design-time composition cannot prove what the real collection holds. Measured in spike B:
  the migration scaffolds the tables without the index, the snapshot records the declaration, and
  no later diff ever notices;
- a host with no SchemaKit at all applying 5.x migrations with pre-5.0.2 temporal operations, which
  carry no failure marker.

The catalog verifier ([3.11](#311-the-catalog-verifier)) is the answer to all four, since it reads
the database and not the pipeline.

### 3.3 The seam

- **`SchemaKitModelDiffer : IMigrationsModelDiffer`**, scoped, a decorator. `GetDifferences` calls the
  inner differ, then plans and splices SchemaKit's operations around the sorted list.
  `HasDifferences` runs the same plan and returns whether it is empty, so the pending-changes check,
  `has-pending-model-changes` and `migrations remove` see SchemaKit's changes without the 5.x
  override. What 5.x took from protected members (renamed tables, renamed columns) is read from the
  inner differ's output operations.
- **The host knows nothing of declarations.** It asks an internal `ISchemaOperationPlanner` for the
  operations before and after the inner differ's, and an `IMigrationOperationRewriter` list for the
  generator. Declarations, descriptors and contributors arrive behind the planner, so the host could
  be built and tested first (#21).
- **Only `SqlOperation`, rendered at design time**, for every new object, indexes included. Unchanged
  from the draft, and both designs chose it.
- **`SchemaKitSqlGenerator : IMigrationsSqlGenerator`**, a decorator with one job: rewrite operations
  that carry 5.x annotations into `SqlOperation`s and hand the whole list to the inner generator, so
  order, transaction suppression and script options are the provider's. It never derives from
  `NpgsqlMigrationsSqlGenerator`. An owned annotation in a shape it does not know is an error, not a
  pass-through.
- **No EF-internal API in the kernel.** `EF1001` is an error with an allowlist file, checked by a
  convention test. Today's list would be one entry, the range-mapping interface in the PostgreSQL
  package.

### 3.4 Declarations, identity, storage

The draft's values, factories and one-annotation-per-declaration stand. The identity rule changes.

**The defect.** The prototype's identity is `Method|Targets|Where`, and `Declare` calls
`SetAnnotation`. `pg.Unique(x => x.Code)` followed by `pg.BTree(x => x.Code)` in one list writes the
same key twice: the unique index is gone, no error, and the migration applies clean
(`PgDeclarations.cs:35`, `Seam.cs:62`). 5.x has the same rule, where a fluent call re-declaring an
index made sense. A list of values has no such reading.

**The rule:**

- Annotation key: `CodoMetis:{Owner}:{hash}`. The hash is over `(kind, explicit name)` for a named
  declaration, and over `(kind, canonical content with every non-operational option)` for an
  unnamed one.
- `Declare` never replaces. A second declaration with the same key throws at the call, naming both.
- `Redeclare` is the only replacing path. It computes every resulting key first and throws if two
  declarations map onto one, before it changes anything.
- Two unnamed declarations that differ only in options get different keys and the same default
  name, which the name-claim check reports at diff.
- A name is hashed as it is written, and two declarations are one by their names when the names
  are equal code point by code point, for every provider (#395; decided 2026-12-04 with #200,
  question 2). The draft had the declaration say its provider's rule, ordinal on PostgreSQL and
  case-insensitive on SQL Server. Neither is SQL Server's, which compares by the database's
  collation, and no database is known where a declaration is written. Whether two names that
  differ are one name to the database is the dialect's to say, at the diff (#396).

**Built in #7 and #9,** in the kernel, public and experimental (`SK9001`):

- **The kind in the key is the case of the union** (`$kind`), not the owner, which the key carries
  already. So an index and a trigger of one name under one owner are two declarations. Whether the
  name is taken twice depends on the namespaces of the two kinds, which is the database's rule and
  the name claims' to answer, not the store's.
- **The kernel computes the key, not the contributor.** A declaration writes its properties through
  `SchemaJsonWriter`, and what does not change the object through `writer.Operational`. The value is
  everything written; the identity of an unnamed declaration is the same call with the operational
  part left out. A contributor cannot hash one thing and store another.
- **The value** is one JSON object in a fixed order: `$kind`, `v`, `r`, `name` when there is one,
  then the declaration's properties as it writes them. `v` is the format version and is 3 (2 until #178 stored SQL as segments); a reader
  that meets another refuses it. The wiring stamp `CodoMetis:SchemaKit` = `1` stays a mark of
  presence and is not the format version: a per-declaration `v` lets one snapshot hold declarations
  of two formats while it is being rewritten, and a model-wide number could not.
- **Nothing is omitted but a null, and the reader has no default.** The writer has no way to leave
  out a `false`, a zero or an empty list; the reader's methods either require the property or
  return null. A property a declaration does not read is refused, since it is an option a newer
  version wrote and this one would drop.
- **`Declare` is all or nothing,** and so is `Redeclare`, which compares results only: two names
  can be swapped in one call.

**Built in #443,** the first slice of #382: the model has the same store, for an object of a schema
or of the database that is on no table.

- **A declaration says that it is the model's by its type,** `IModelSchemaObject`, with its schema
  and its signature, and the store refuses it on an entity type.
- **Its key is over more than its name.** Two schemas may each hold a function of one name, and a
  database may keep two of one name in one schema and tell them apart by their arguments. The
  identity is `model`, then `name` or `content`, then the kind, each on a line, and then one object
  written by the store's own rule for a string: the schema, the name and the signature, or the
  schema, the signature and everything that is not operational. An object, because a schema and a
  name may each hold a line break and so cannot be lines themselves. The schema and the signature
  are hashed as written, as a name is.
- **The value has `schema` before `name` and `signature` behind it,** written by the kernel, each
  when there is one. `v` is still 3: no value that existed changed, and no key on an entity type.
- **A lambda that is not bound is refused on the model.** A lambda is bound from an entity type's
  facts ([3.5](#35-resolution-and-renderer-epochs)), and the model has none.
- **SQL that names a column by a property path is refused on the model too,** a `{Path}` or a
  column segment, where it is written: a path is resolved in the table a declaration lands on,
  and a declaration of the model lands on none. SQL written by hand and a package's own text
  are taken as they are, and SQL whose braces are no placeholder goes in as a segment.
- Until the slice that lands such a declaration (#445), a model that holds one is refused at the
  diff and by the verifier.
- **The annotation's name is reserved on the model, as it is on an entity type**
  ([section 7](#7-decisions), decided 2026-12-21 with #443). An annotation of the model named
  `CodoMetis:` and two more parts is a declaration, whoever wrote it and whatever it holds, so
  one that is none refuses the diff. The stamp has two parts and is none, and an annotation of
  a property is not read.

### 3.5 Resolution and renderer epochs

- *Superseded in its moment and its stored form by the decision of 2026-11-24 ([section 7](#7-decisions), #114): a lambda is bound when the model is finalized and stored as segments. The principle of this point holds.*
- **Templates at declaration, not a tree at diff.** A lambda is translated where it is written into
  provider-specific placeholder text (`lower({Email.Value})`), and that text is what the annotation
  stores. When a later version spells a function differently, the target's text differs from the
  snapshot's and the differ sees it. A tree rendered on both sides would hide exactly that, which is
  the 5.x `RenderingVersion` trap. GPT proposed the tree in round 1 and conceded this in round 2.
- **Epochs for the resolution layer only:** path to column or JSON extraction, casts, converter
  unwrapping. Each declaration carries its epoch `r`. An unknown epoch is an error.
- **A golden corpus enforces the epoch.** Checked-in triples of declaration, model fixture and
  resolved descriptor, per epoch, for configured models **and** for compiled snapshots (the
  converter-less property-bag case). A renderer change without a new epoch fails the corpus. This
  turns "remember to bump the version" into a build failure.
- **The mapping is the declared property's**, found through the property and the store object.
  The draft's `IColumn.PropertyMappings[0]` picks another property's converter on a shared column
  and renders a valid, wrong literal.
- **The snapshot lock is deferred, not rejected.** Recording the resolved descriptor in the snapshot
  would end old-renderer retention for new snapshots. It needs a decorated
  `ICSharpSnapshotGenerator`, so a design-time registration again, and a second permanent format.
  It is additive (a reader that prefers the lock when present), so it can come in an 11.x minor.

### 3.6 Change planning

The draft's `Rename(from, to) → bool` becomes a plan for any changed pair:

```csharp
public closed record SchemaChange
{
    public sealed record None : SchemaChange;                       // operational difference only
    public sealed record InPlace(ValueList<Statement> Statements) : SchemaChange;
    public sealed record Rebuild : SchemaChange;                    // drop before EF's operations, create after
}
```

**As built (#7):** `InPlace` carries no statements. `Plan` is handed the `SchemaSql` the statements
are written into, so the answer is `None`, `InPlace` or `Rebuild` alone, and the base class refuses
an answer that disagrees with what was written: an `InPlace` with no statement, or statements beside
a `None` or a `Rebuild`.

A rename is one `InPlace`. So are `ALTER INDEX … SET (fillfactor = …)`, `ALTER POLICY` and, where
PostgreSQL allows it for the constraint kind, a deferrability change. A statement carries its
transaction requirement. Matching: exact descriptor equality first; the rest are paired on
`(kind, scope, resolved name)`, then on equality modulo name; what is left is drops and creates.

Order, generalising 5.x's load-bearing one:

```
drops and rebuild-drops (source names, dependents first)
  → the inner differ's operations, untouched
  → in-place statements
  → creates and rebuild-creates (dependencies first)
```

**As built (#115, slice C):** one list, with what tables are made of created and changed among the
inner differ's operations, ahead of the first that uses it, and the schemas of declared objects
ensured there.

### 3.7 Dependencies and impact

5.x fixed the interaction with EF's own operations one bug at a time: a renamed table, a renamed
column (CaffeinatedCoder/EFCore.ComplexIndexes#182), `ALTER COLUMN` on SQL Server (CaffeinatedCoder/EFCore.ComplexIndexes#84, CaffeinatedCoder/EFCore.ComplexIndexes#141, CaffeinatedCoder/EFCore.ComplexIndexes#186), a dropped column taking an index in
silence (CaffeinatedCoder/EFCore.ComplexIndexes#142), a schema move (CaffeinatedCoder/EFCore.ComplexIndexes#185), a generated column (CaffeinatedCoder/EFCore.ComplexIndexes#184), SQLite's table rebuild (CaffeinatedCoder/EFCore.ComplexIndexes#95). The
new core has one mechanism.

- **Every descriptor lists what it depends on**, as a closed union: `Column(table, name)`,
  `WholeTable(table)`, `SchemaObject(owner, scope, name)`, `OnBaseObject(object)` for a sequence, a schema or an
  extension (#383). Placeholders give the columns
  of an expression exactly.
- **The kernel normalises EF's operations into a closed `BaseChange`:** `ColumnRenamed`,
  `ColumnAltered`, `ColumnDropped`, `TableRenamed`, `TableMoved`, `TableDropped`, `TableRebuilt`,
  `BaseObjectChanged`. Each names what it is about as the source has it, whatever name the
  operation has for it (#552, decided 2026-12-22).
- **Every contributor answers `ImpactOf(descriptor, change)`**, a mandatory member:

  | Answer | Meaning | The kernel then |
  |---|---|---|
  | `Unaffected` | The object survives as it is | does nothing |
  | `Follows` | The database renames or moves it along | compares the source under its new identity, emits nothing |
  | `Lost` | The database drops it without saying so | requires the target not to declare it, or re-creates it after |
  | `RebuildAround` | The object cannot stay as it is: the operation fails while it exists, or leaves it broken | drops it before and creates it after, even if unchanged |

- **Measured (spike E, #20),** on PostgreSQL 16 and 18, which answer alike, and on SQL Server
  2022. Each cell ran the statements EF Core's own generator writes for the operation and then read
  the catalog; `spikes/E.ImpactTable` holds a live test per cell.

  | PostgreSQL 16 and 18 | Rename column | Alter column, type | Alter column, nullability | Drop column | Rename table | Schema move | Drop table |
  |---|---|---|---|---|---|---|---|
  | Index on the column, on an expression of it, with it in `INCLUDE`, or in its predicate | Follows | Unaffected | Unaffected | **Lost** | Follows | Follows | Lost |
  | Exclusion constraint with the column as an element | Follows | Unaffected | Unaffected | **Lost** | Follows | Follows | Lost |
  | Exclusion constraint with the column in an element's expression only | Follows | Unaffected | not measured | Blocks | not measured | not measured | Lost |
  | Exclusion constraint with the column in its predicate only | Follows | Unaffected | Unaffected | Blocks | Follows | Follows | Lost |
  | Trigger `UPDATE OF` the column, or with it in `WHEN` | Follows | Blocks | Blocks | Blocks | Follows | Follows | Lost |
  | Trigger whose function body reads the column | **Stale** | Unaffected | Unaffected | **Stale** | Follows | Follows | Lost |

  | SQL Server 2022 | Rename column | Alter column, type | Alter column, nullability | Drop column | Rename table | Schema move | Drop table |
  |---|---|---|---|---|---|---|---|
  | Index on the column, or with it in `INCLUDE` | Follows | Blocks | Unaffected to nullable, blocks to required | Blocks | Follows | Follows | Lost |
  | Filtered index whose predicate reads the column | Blocks | Blocks | Blocks | Blocks | Follows | Follows | Lost |
  | Trigger whose body does not name the column | Unaffected | Unaffected | Unaffected | Unaffected | Follows | Follows | Lost |
  | Trigger whose body reads the column, `IF UPDATE` included | **Stale** | Unaffected | Unaffected | **Stale** | Follows | Follows | Lost |

  What the table says beyond its cells:

  - **On PostgreSQL a changed type is answered `RebuildAround` where the column is read in an
    expression or in the predicate** (#515, decided 2026-12-22), where the table has `Unaffected`. The
    cells are what was observed: the object is there afterwards. But PostgreSQL keeps the definition as
    it was parsed for the old type, so a predicate over `text` that becomes `citext` goes on comparing
    text. The same holds for a changed collation, and for SQL written by hand under a change of any
    column of its table (#532). A column that is a key, an element or included stays `Unaffected`, and
    so does a change of the default or of the nullability alone.
  - **`Blocks` and `Stale` in these tables are what was observed, and both are answered
    `RebuildAround`.** Stale is an outcome the draft's four answers did not have: the operation
    succeeds, the trigger stays in the catalog, and it fails when it next fires
    (`record "new" has no field "a"`, Msg 207), so every write to the table fails from then on.
    Neither server tracks a column named in a function or trigger body. `Lost` would leave the
    broken trigger in place. The action that is right is the one for an operation that fails,
    drop before and create after, so the answer was renamed from `Blocks` to `RebuildAround`
    (decided 2026-11-12, #61): it names what SchemaKit does and covers both.
  - **PostgreSQL drops an index, and an exclusion constraint, with a column in silence,** also
    when the column is only in the index's predicate. An exclusion constraint with the column in
    its predicate only blocks the drop instead (2BP01). The same predicate, two answers.
  - **For an exclusion constraint, what decides is whether the column is an element by itself**
    (measured 2026-11-14 on PostgreSQL 16 and 18, #102). Such a column takes the constraint with
    it whatever else reads it too: another element's expression, the predicate, SQL that names no
    column. A column that only an element's expression reads, `(lower("Note")) WITH =`, blocks the
    drop like one in the predicate (2BP01). An index is lost in both cases; the constraint is not.
    The row was not a cell of spike E: `PgExclusionLiveTests` holds it, one assertion for each way
    of reading a column.
  - **On PostgreSQL an `AlterColumn` that changes only nullability blocks under a trigger,**
    because Npgsql's generator writes `ALTER COLUMN … TYPE` for every `AlterColumnOperation`, and
    PostgreSQL refuses to alter the type of a column a trigger definition uses (0A000). The answer
    is for EF Core's statement, not for `DROP NOT NULL` alone.
  - **PostgreSQL rebuilds an index and an exclusion constraint under a new OID on a type change.**
    The object is the same by name and definition; a catalog check must not compare OIDs.
  - **SQL Server refuses a type change under any index that reads the column (Msg 5074), and a
    column that becomes required, but not one that becomes nullable,** unless the index is
    filtered on the column. Spike E ran the nullable way alone; the other was measured with the
    SQL Server package, for a key, an included column and a clustered key (#402), and
    `ColumnAlteration` has a flag for each way. 5.x recorded the refusal for `ALTER COLUMN` as a
    whole (its issues 84 and 141).
  - **SQL Server refuses `sp_rename` of a column under a filtered index** (Msg 5074), as 5.x found
    (its issue 182); a plain index follows the rename.
  - **A change of a column's computation is a drop and an add** (measured 2026-11-12 on
    PostgreSQL 16 and 18, #80). Npgsql's and SQL Server's generators both write `DROP COLUMN` and
    `ADD COLUMN` for an `AlterColumnOperation` whose `ComputedColumnSql` or `IsStored` differs, so
    the column's row of the table is "Drop column", not "Alter column". The kernel says
    `ColumnDropped` for it. On SQL Server this is read from the generator's text, not run.
  - **A type change makes PostgreSQL rebuild the constraint's index under the new type,** which
    needs that type's operator class: an extension the object did not need before is ensured
    although nothing is created (#81).
  - Not measured by the spike: on PostgreSQL a change from nullable to not null, and
    SQLite, whose table rebuild is `TableRebuilt` and has no statement to run here.

- **Fail closed.** A convention test holds a table of every `MigrationOperation` type in EF Core
  Relational and the two providers, each mapped to a `BaseChange` or marked harmless. An operation
  type outside the table that touches a table with SchemaKit objects is an error naming the type,
  and the newest-patch CI lane finds a new type before a consumer does.
- **`Sql.Raw` and columns.** A column named outside a `{placeholder}` is invisible to all of this.
  A token scan cannot prove its absence (GPT's objection, accepted), so the rule is the conservative
  one: raw text without placeholders depends on every column of its table.

The draft's optional `ISchemaRebuildAround` and `ISchemaDependent` go: an optional hook lets a
contributor compiled against an older contract miss a rebuild without anyone noticing.

### 3.8 SQL vocabulary

- **`QualifiedName`** joins `Identifier`. The prototype drops an index as `DROP INDEX IF EXISTS "ix"`
  while creating it on a schema-qualified table: with `tenant.ix` and `public.ix`, the drop resolves
  through `search_path` and can remove the wrong one (`PgContributors.cs:99`). Held on a live server
  since #23: the unqualified form removes the public schema's index and leaves the one meant. The
  types cannot enforce it for every kind, because a constraint and a trigger are legitimately named
  within their table; a contributor writes `table.Qualify(name)`, and its own live test holds it.
- **Built in #23,** as the first part of the contributor contract, public and marked experimental
  (`SK9001`): `Identifier`, `TableRef`, `QualifiedName`, `SqlName`, `SqlOperator`, `SqlFragment`,
  `SchemaScope`, `SchemaSql` with its handler, `ISchemaDialect` and `SchemaDialect`. The handler has
  no `bool` hole, unlike the prototype's: how a boolean is spelled is the dialect's (`true`, `ON`,
  `1`), so a contributor composes it. The builder itself refuses a `DROP … IF EXISTS`.
- **`ISchemaDescriptor.Scope`** is a closed `Table | Schema | Database`, replacing the mandatory
  `TableRef`. Domains and extensions are not table objects, and the contract is permanent.
- **Every statement ends with the provider's terminator** (`ISqlGenerationHelper.StatementTerminator`).
  EF runs a `SqlOperation` as it is. Spike B's first statement had none: `migrations add`,
  `database update`, a bundle and `Migrate()` all accepted it, and both generated scripts failed to
  apply with a syntax error, while a check of the script's text found the index in it. `SchemaSql`
  appends the terminator itself, so a contributor cannot leave it out.
- **No `IF EXISTS` on a drop, and no `DROP CONSTRAINT IF EXISTS` before an `ADD`.** 5.x's adoption
  shortcut is how a same-named exclusion constraint replaced a temporal one in silence. A collision
  fails. Adopting an existing object becomes an explicit operation, if it is wanted at all.

### 3.9 Expression translation

The draft's choice stands: a dedicated translator, EF's query pipeline as the oracle. Two release
criteria are added, because the prototype's miniature shows what a shortcut costs:

- **The full 5.x translator is ported, null compensation included.** The prototype renders
  `x.Tag != "blocked"` as `"Tag" <> 'blocked'`, which leaves out rows whose tag is null where C#
  keeps them. Under a partial unique index that admits duplicates.
- **The parity sweep and its answers-alike test come with it**, read from the translator's own
  tables as in 5.x.

**An analyzer ships in 11.0.0** (decided; the draft's Q4). A lambda body is the one place the type
system cannot reach, so the translator's refusals (an enum comparison, a literal with no portable
spelling, a method outside the subset, an expression key on SQL Server) become build errors. Two
rules keep it honest:

- It reads the translator's own tables, the ones the sweep reads. A test holds that every construct
  the translator refuses at declaration is reported by the analyzer and every one it accepts is not.
- The run-time refusal stays. The analyzer is absent under an older compiler, a disabled
  diagnostic, or a declaration built outside a lambda.

### 3.10 The contributor contract

```csharp
public interface ISchemaContributor
{
    string Owner { get; }
    SchemaPlacement Placement { get; }
    ISchemaDescriptor Resolve(ISchemaObject declaration, SchemaResolver resolver);
    void Create(ISchemaDescriptor descriptor, SchemaSql sql);
    void Drop(ISchemaDescriptor descriptor, SchemaSql sql);
    SchemaChange Plan(ISchemaDescriptor from, ISchemaDescriptor to, SchemaSql sql);
    Impact ImpactOf(ISchemaDescriptor descriptor, BaseChange change);
    IEnumerable<NameClaim> Claims(ISchemaDescriptor descriptor);
}

public interface ISchemaDescriptor
{
    SchemaScope Scope { get; }
    QualifiedName Name { get; }
    ValueList<Dependency> Dependencies { get; }
    ISchemaDescriptor WithName(QualifiedName name);
}
```

- The typed base class `SchemaContributor<TDeclaration, TDescriptor>` and its dependencies record
  stay as drafted. An optional `ICatalogProbe` serves the verifier.
- **Built in #7:** the interface, the base class, `ISchemaDescriptor`, the closed unions
  (`SchemaChange`, `Impact`, `BaseChange`, `Dependency`, `NameClaim`, `SchemaPlacement`; `NameClaim`
  is one record since #396, section 7),
  `ValueList<T>`, `Operational<T>`, and `AddSchemaContributor<T>()`, which adds a contributor to a
  context's services without touching the two EF services. Two contributors for one owner are
  refused. A descriptor type that is not a record is refused when its contributor is built.
  `SchemaResolver` exists as what `Resolve` is handed (the table, the dialect, a fragment builder)
  and cannot be derived outside the kernel; turning paths into SQL is #43. Nothing calls a
  contributor yet: that is the planner (#24).
- **The contract freezes only after a contributor outside the repository compiles against it.**
  ValueRanges' vocabulary and the ltree contributor are the candidates. Until then it is marked
  experimental with a diagnostic id, so a release can change it, `11.0.0` and its minors included
  (#495, decided 2026-12-21). What is stored, annotation names and diagnostic ids are final from
  `11.0.0`.
- **A public closed union is closed for the major.** Adding a case breaks every exhaustive switch
  of a consumer who builds with warnings as errors. That is the design's intent, so a new case
  waits for the next major.

### 3.11 The catalog verifier

```csharp
var report = await context.Database.VerifySchemaKitAsync(ct);
// per declared object: Present | Missing | Different(facet) | Unverifiable(reason)
```

- It resolves the model's declarations and asks the database's catalog for each: existence, kind,
  keys, uniqueness, predicate, and for a constraint its operators and deferrability, for a
  PostgreSQL index its validity.
- **`Unverifiable` is a result.** A contributor without a probe, or a role that cannot read the
  catalog, never reports clean.
- It shares its catalog readers with the test oracle, so the feature and the tests cannot drift.
- Use: a startup check, a health check, a CI step after `database update`. 11.0.0 covers the
  built-in PostgreSQL kinds.

### 3.12 Other providers and SQLite

- A declaration whose owner has no contributor in the active provider is an **error**: where it is
  written in the context's own model (#113), and at diff in a snapshot.
- There is no option that ignores a provider's declarations (#22, decided 2026-12-22, in place of
  the `IgnoreDeclarationsOf` of 2026-11-11). A model used on two databases declares inside EF Core's
  own check, `if (Database.IsNpgsql())`, and the error says so. A warning in place of the error
  would let a suite pass on SQLite while saying nothing about the invariant.
- An owner without a prefix is reserved for a declaration every provider's package can render.
- **11.0.0 creates no objects on SQLite,** and its row guard is PostgreSQL's alone (#47, decided
  2026-12-03 and 2026-12-21): `pg.DeleteGuard(…)`, owner `Pg.RowConstraint`, with no kernel union
  every provider renders. [row-guard.md](row-guard.md) has its design. SQL Server and SQLite get
  one in 11.x, SQLite with slice D of #115: a generator decorator with a fail-closed marker, as
  5.x does it.
- **A statement after a rebuild has to be placed by the generator, not by the differ** (measured
  2026-11-12, #65). SQLite's generator moves a table rebuild to the end of the migration, behind
  every statement that follows the operation it was written for. The planner knows the rebuild
  (`TableRebuilt`) and re-creates what a contributor reports as lost, but its create runs before
  the rebuild: on the object that is still there, where it fails, or under a name that is free
  then, where it succeeds on the table the rebuild drops (#145). So until the generator decorator
  places such a create after the rebuild, the diff is refused, with the declaration and the table
  named (decided 2026-11-25 with #115); without the planner's answer the migration applied and
  left the database without the object.
- **SQLite replay is still owed.** 5.x migrations hold `CustomIndex:AfterTableRebuild` operations
  and a deliberate failing marker; the kernel's generator decorator has to replay them on a fresh
  database.

### 3.13 Coming from 5.x

- **Readers, forever:** every 5.x annotation and historical JSON form, resolved by the 5.x rules
  frozen in a `Legacy` namespace that is never edited again (rendering versions 1 to 3).
- **~~Handover matcher, one way~~** (decided against by the maintainer on 2026-12-21, on #18,
  Q11 of the plan for `preview.7`): a 5.x object moved to EF Core's or Npgsql's own API costs one
  documented migration, a drop and a create under the same name, and nothing takes an operation of
  EF Core's out of a diff. The reader reads the 5.x object out of the snapshot; no model declares
  it, so the migration drops it ahead of EF Core's operations, and EF Core creates its own. For an
  index moved to `HasIndex` that is #346 (`NativeIndexHandoverTests`). For a temporal constraint
  moved to `WithoutOverlaps()` it is #18: SchemaKit has no temporal declaration, so the PostgreSQL
  package reads `CustomTemporal:Constraints` into an internal declaration with an owner of its
  own (`Pg.ComplexIndexes5x.Temporal`) that only the reader makes. Its contributor drops the
  constraint and, for Down, creates it as 5.x wrote it. No model can declare it, so its owner and
  stored form are never written into a snapshot (`TemporalHandoverTests`, and
  `TemporalHandoverLiveTests` on PostgreSQL 18). The migration has a third statement, EF Core's
  `CREATE EXTENSION IF NOT EXISTS btree_gist CASCADE`: Npgsql adds the extension to the model for
  the key, and 5.x's snapshot does not hold it.
- **A mismatch never discards** (#479, decided by the maintainer on 2026-12-22). The migration
  drops 5.x's constraint and creates what the model declares; with nothing of its name on its
  table the planner refuses the drop, of every object of 5.x's alike, until the model says
  `AcknowledgeLegacyDrop("…")`. A table that is excluded from migrations and leaves the model is
  not dropped, so its objects are refused like any other's. "A mutable period" is
  not in 5.x's format (`keys`, `period`, `name`): it is what the native key costs the
  application, since EF Core refuses to change a key property of a tracked entity. The way for
  such a period, and for a multirange, which Npgsql's key refuses, is a `PgExclusion`. A temporal
  foreign key, which the published 5.6.0 has, is still refused (#478).
- **Replay:** the generator decorators of [3.3](#33-the-seam) and [3.12](#312-other-providers-and-sqlite).

**2026-11-12, from the exclusion reader (#92), not yet confirmed by the maintainer:** the reader
does not resolve by 5.x's rules. It reads the annotation into the declaration that says the same
object (`PgExclusion`, epoch 1), and the kernel resolves that like any other. 5.x's descriptor
quotes every name and SchemaKit's writes a name as the provider does, so two descriptors of one
constraint would never be equal as text; read into one declaration type they are. What makes that
safe is measured, not argued: a snapshot scaffolded by the published 5.6.0 diffs to nothing
against the same model declared with SchemaKit, and the database 5.x's migration builds has the
catalog `EnsureCreated()` builds. Where the two sets of rules do not describe one object the
reader refuses: a constraint on a TPC type with derived types in a snapshot from before 5.5.0 (from then on 5.x made a copy per
table, as a declaration here does; #118), an access method `PgExclusion` does
not have, a constraint of equality elements only. A filter over a member of a JSON document, which
5.x pinned to its first rendering, is refused by the resolver until #43; it will need 5.x's
rendering there, in the `Legacy` namespace as this section says.

## 4. Verification

| Oracle | Statement | Catches |
|---|---|---|
| **Catalog equivalence** | For generated model pairs (A, B) on PostgreSQL 16 and 18 and SQL Server 2022: the catalog after migrating A to B equals the catalog of `EnsureCreated(B)`; a second diff is empty after a compiled snapshot round trip; `Down` returns to A's catalog for reversible changes | Ordering, impact, rename and rebuild mistakes; snapshot churn |
| **Behaviour** | Per kind, writes that must fail do fail and writes that must pass do pass: duplicates under a partial unique index with null keys, overlapping ranges, a deferred constraint at commit | A renderer that is wrong the same way on both paths, which catalog equality cannot see |
| **Golden corpus** | [3.5](#35-resolution-and-renderer-epochs) | A rendering change that reaches no database |
| **Translator parity** | The 5.x sweep and answers-alike test | An index no query uses; a predicate that answers differently |
| **Compile probes** | The draft's 30, moved onto the real assemblies and the GA compiler | A forbidden declaration that compiles |
| **Wiring removal** | Each registration removed in turn, from a packed consumer outside the repository: `migrations add`, `has-pending-model-changes`, `EnsureCreated`, script, idempotent script, bundle, `dbcontext optimize` must each fail or agree. A generated script is **applied** to an empty database, the idempotent one twice; its text proves nothing (spike B) | Silent degradation of delivery; a script that does not run |
| **Guard mutation** | Each guard is shown to fail without what it guards (`verify-the-guard`): a dependency edge, an epoch bump, a contributor registration | A test that asserts nothing |
| **Newest EF patch lane** | As in 5.x, plus the operation-type table of [3.7](#37-dependencies-and-impact) | A patch that adds or changes an operation |

GPT's condition for shipping 11.0.0 was the behaviour oracle. It is the second row, and it is an
exit criterion.

## 5. The draft, section by section

| Draft | Verdict | Change |
|---|---|---|
| 1 to 8, surface and principles | **Keep** | P8's "values" gains the no-replace rule of [3.4](#34-declarations-identity-storage) |
| 9.1 Services | **Change** | Decorators, no `.targets`, the stamp, the resolve-time check |
| 9.2 Type mapping | **Change one line** | The declared property's mapping, not `PropertyMappings[0]` |
| 9.3 Translation | **Keep**, criteria added | Full null compensation and the sweep before any preview with typed predicates |
| 9.4 Resolution | **Change** | Impact and dependencies replace the optional rebuild hook |
| 9.5 Diffing | **Change** | A decorator; `SchemaChange` planning; the order of [3.6](#36-change-planning) |
| 9.6 SQL generation | **Keep**, plus | `QualifiedName`; no `IF EXISTS`; the legacy generator is a rewriting decorator |
| 9.7 Annotations | **Change the key rule** | Identity and no-replace; epochs with a corpus; snapshot fixtures |
| 9.8 Diagnostics | **Keep** | |
| 9.9 Ownership check | **Replace** | Three guards and the stated residuals; the design-time half is dropped as unprovable |
| 9.10 Contract | **Change** | `Plan`, `Impact`, `Scope`, `Dependencies`; frozen after an outside contributor |
| 10 to 11 Extension, TypeKit | **Keep** | The ltree walkthrough is rewritten against the new contract |
| 12 to 13 Left out, the mapping table | **Keep**, plus | The temporal handover's refusal path |
| 14 First slice | **Keep** | Both designs put exclusion constraints first |

## 6. Sequence

**Gate 0, before anything.**

- The new repository exists, with CI, the convention tests, the release workflow and a nuget.org
  trusted-publishing policy for its name.
- SDK 11.0.100 is installed and pinned in `global.json`; the 30 probes pass on the GA compiler.
- Every EF reference is on rc.3 (Npgsql's pin).

**Spikes.** A and B decide whether the host and its delivery work at all; both designs put them
first. No public API is written before they pass. **Both passed on 2026-11-11.**

| | Spike | It fails when | Then |
|---|---|---|---|
| **A** | Decorator plus resolve-time ownership check on Npgsql, SQL Server and SQLite; pooled contexts, `AddDbContextFactory`, `UseInternalServiceProvider`, a model-cache hit | Resolving the differ during model building cycles or the check is skipped on a cache hit | **Passed 2026-11-11** (#16): no cycle, and the outcome is in [3.2](#32-wiring-one-registration-three-guards). Runtime paths only; design time is spike B |
| **B** | No `.targets`: a packed consumer outside the repository runs every path of the wiring-removal row | Any design-time path does not get the context's differ | **Passed 2026-11-11** (#17): every path gets it, in all three ways `dotnet ef` builds a context. No `.targets`, no fallback attribute. It also found the terminator rule of [3.8](#38-sql-vocabulary) and corrected the compiled-model residual in [3.2](#32-wiring-one-registration-three-guards) |
| **C** | A real 5.x snapshot with exclusion constraints, and one temporal constraint moved to `WithoutOverlaps()`, diff to zero operations | The handover needs facts the snapshot does not hold | The guide documents one migration for that case (#10 allows exactly that) |
| **D** | `CREATE INDEX CONCURRENTLY` and a trigger as `SqlOperation`s in an idempotent script, applied twice, and in a bundle, on PostgreSQL and SQL Server | The provider cannot wrap the statement | That combination is refused with the declaration named. **Measured 2026-11-16** (#19, `spikes/D.ScriptsAndBundles`), on PostgreSQL 16 and 18 and SQL Server 2022: a bundle carries all of them, a script does not. `CREATE INDEX CONCURRENTLY` fails inside the idempotent script's `DO` block (25001), and psql goes on and records the migration without its index; a bare `CREATE TRIGGER` fails in both scripts on SQL Server, where a migration is one batch, and survives every path inside `EXEC(N'…')`. Scaffold does not know which path applies a migration; the generator is told (`MigrationsSqlGenerationOptions.Idempotent`). The refusal is not built: #155 for PostgreSQL, #156 for the trigger's form on SQL Server |
| **E** | The impact answers for index, exclusion constraint and trigger against column rename, alter, drop, table rename and schema move, on live servers | A measured answer differs from the assumed one | The table is corrected; this spike is how it gets written |

**Slices.**

| Release | Contents | Exit |
|---|---|---|
| `11.0.0-preview.1` | Kernel host, the three guards, exclusion constraints on PostgreSQL, their 5.x reader, spike C's exclusion half | Catalog and behaviour oracles green for exclusion constraints on 16 and 18 |
| `preview.2` | `PgIndex` of every access method, with expression and JSON-member keys and typed filters; the translator and its sweep; the binder at model finalization; the 5.x index readers | A 5.x project's snapshot diffs to nothing against the same model declared here. The replay of its migrations did not ship with it (#28) |
| `preview.3` | What a PostgreSQL project on 5.x needs to move: legacy replay on PostgreSQL (#28); the cross-tests with CodoMetis.ValueRanges and the first contributor outside the repository (`CodoMetis.ValueRanges.EFCore.PostgreSQL.SchemaKit`, #4); the catalog verifier for PostgreSQL (#30) | A 5.x project's migrations replay on a fresh database; the contract is compiled against from outside. The analyzer (#31) and the golden corpus (#33) did not ship with it |
| `preview.4` | What the reviews before `preview.3` found (#296): a condition that said something other than its lambda (#287, #299, #272), the verifier's reading of the catalog (#291, #292, #295), a name PostgreSQL reserves (#284, #304), two refusals that named each other's form (#286); the cross-tests on CodoMetis.ValueRanges `11.0.0-preview.2` (#260) | Published 2026-11-30 |
| `preview.5` | What the review before `rc.1` found, which hangs under #296 too: a declaration typed by its entity type (#316), `SchemaDiagnostic` as an open type (#317), conditions through a value converter (#315, #333, #335, #338, #340), the contract's refusals of what no package ships yet (#312, #318, #319, #341); the analyzer (#31), the golden corpus (#33) and the compile probes against the shipped assembly (#348) | Published 2026-11-30 |
| `preview.6` | SQL Server package (#29), with what the contract needs from it before it freezes (#200, the rest of #116, SQL Server's scopes of #44), and SQL Server's part of the move from 5.x (#10) and of the oracles (#32). With #200: how SQL Server and SQLite compare names, and an explicit answer where the database's collation is not known. The two places where the documentation contradicts the code (#389, #390). A pgvector `hnsw` index contributed from an assembly of its own, to find what a package beside `PgIndex` lacks (#391) | The SQL Server package is written against the contract, with no `Audit:` comment on what #200 names; the oracles are green on SQL Server 2022; analyzer and translator agree on every construct, for SQL Server's spelling as for PostgreSQL's; each `Audit:` comment of #391 has a decision |
| `preview.7` | What `11.0.0` makes permanent and is not settled. The contract's shape first: declarations on the model, with a resolver that has no table and one real kind of object (#382), and with it a moment at which a package is asked about the context's own model and what landed on a table, which SQL Server's filter (#411) and the refusal of a second clustered index (#400) need; a dependency on EF Core's own objects, sequences and schemas first and every other kind refused (#383), and in the same pass over `BaseChange` what an altered column says: which way its nullability went (#402), and that more changed than the list knows (#408); the refusal of a diff that leaves an object stale while what it needs is rebuilt (#384); a condition typed by its entity type and its provider (#385), with the way a bare `Predicate` is joined on what a factory hands out (#457) and the binding's refusal of a lambda written for another entity type (#452); a statement written as one string constant by the dialect, which a trigger on SQL Server needs and which the contract cannot write today (#156). Then the row guard on PostgreSQL (#47), its function declared on the model through #382, with the plan as one ordered list (#115, slice C), a contributor's order for its own objects of one table (#406) and the annotations a rewriter names (#311), with an answer that carries an annotation another rewriter names (#453); a declaration for another provider, with owners that have no prefix kept for declarations every provider renders (#22); a path to a column only a derived type has (#85, with the stored path of #43); the handover of temporal constraints to the native ones (#18); the translator's open points (#266, #279, #228, #294, and #412: whether a `NOT` over a comparison that cannot be null is the spelling's to keep) and the PostgreSQL package's (#347, #212, #285, #387, #388, and #424: a declaration of another package made over an interface is checked or refused); a 64-bit integer in a stored declaration (#386), with the range and the form in the reader's refusals (#448); ids for the kernel's refusals (#44), with the names a provider's model takes beyond the kernel's list (#392), the analyzer's marker for another package's lambdas (#426) and its rules for what the SQL Server package refuses (#409) | Every stored format, annotation name and id that `11.0.0` fixes is held verbatim by a test: a declaration on the model by its key and value, with every key of a declaration on an entity type unchanged. #383's and #384's refusals are held both ways of a diff, and the row guard and its function on a live server |
| `rc.1` | The contract has its guide (#120, #36), after the SQL Server package and the row guard have been written against it, and stays experimental (#495); the migration guide is complete (#73, #153); the probes run on the released compiler (#15), and the guards of 5.x that are due are here (#152), with the one that holds every piped step of a workflow to `pipefail` (#160); the consumer smoke test runs on the newest Npgsql EF the PostgreSQL package takes (#276); a string key without a length is refused by the SQL Server package or said on its page (#405); an operation nested in another is held to 5.x's list (#454), the rule for an optional writer method is held by reflection (#455), and the refusal of a format version says what is wrong with it (#456). The floors moved to `[11.0.0, 12.0.0)` when Npgsql shipped 11.0.0 (#174) | Every row of section 4 green, and a new kind of object written against the public contract in an assembly of its own: #382's kind or #391's index |
| `11.0.0` | | Package validation gets its first baseline (#6) |
| 11.x | Rebuilding what stays around what it needs, where #384 refuses (its second half); the pgvector package itself; declarations every provider renders (#22); a composite key written as an anonymous object; the testing package (#120); the verifier as a tool for CI; the row guard on SQL Server and on SQLite (#47, with slice D of #115); what a contributor of another assembly asks of the PostgreSQL package: a shadow (#425), how the server reads a storage parameter (#433), a safe reading of the catalog (#434), the index's rows of the impact table (#435) and the check of a JSON member's cast (#436); `UseSchemaKit()` on the builders of `UseAzureSql` and `UseAzureSynapse`, once a lane measures the dialect's answers on that service (#393) | Each with its own provider's evidence |

Not placed in a release: SQLite's part of the legacy replay (#350), which waits for slice D of
#115, the refactorings #344 and #368, which are 11.x's, and the selection of CI's lanes by what a
pull request changed (#12), which saves runner minutes and ships nothing; none of the four carries
a milestone. The temporal operations 5.0.1 and earlier scaffolded are refused and not replayed
(#110, #28).

Two rows of `preview.7` go to 11.x if it does not reach them: the `NOT` a spelling keeps (#412)
and a contributor's order for its own objects (#406). For each the contract's part is a member with
a default, which can be added after the freeze, and neither leaves a database that differs from its
model.

`11.0.0` ships with `SK9001` still on the contract (#495, decided 2026-12-21). Where this page says
"before the freeze", read "before `11.0.0`": a change of the contract is still cheaper there, since
each contributor's package has to follow it.

## 7. Decisions

Taken by the maintainer on 2026-11-11. "As recommended" means the plan above already says it.

**Repository**

| Question | Decision |
|---|---|
| Where SchemaKit lives | Its own repository, `CaffeinatedCoder/CodoMetis.EFCore.SchemaKit`. `EFCore.ComplexIndexes` is not renamed |
| The 5.x line in `EFCore.ComplexIndexes` | `main` carries it again: `release/5.x` is merged into `main` and retired |
| The SchemaKit issues filed there | Transferred here, with their history |
| The design and the probes of its draft PR CaffeinatedCoder/EFCore.ComplexIndexes#63 | Moved here as the first content; that PR is closed unmerged |

**Core**

| Question | Decision |
|---|---|
| Failure policy: the three guards and their stated residuals ([3.2](#32-wiring-one-registration-three-guards)) | As recommended |
| A declaration for a provider that is not the active one ([3.12](#312-other-providers-and-sqlite)) | An error. The option that would have ignored a provider was dropped on 2026-12-22 (#22): the model checks the provider itself |
| How a rendering change reaches existing databases ([3.5](#35-resolution-and-renderer-epochs)) | Epochs with a golden corpus. The snapshot lock stays possible for an 11.x minor |
| Column-only indexes (#3) | Kept in SchemaKit's typed index. Nothing is lowered into EF's metadata; the guide points simple cases at native `HasIndex` |
| The catalog verifier ([3.11](#311-the-catalog-verifier)) | In 11.0.0, for the PostgreSQL kinds |
| Identity: no silent replacement ([3.4](#34-declarations-identity-storage)) | Adopted. It repairs a confirmed defect, so it was not put as a choice |
| The contract: `Plan` and `ImpactOf` mandatory, frozen after an outside contributor ([3.10](#310-the-contributor-contract)) | Adopted, with the freeze at `rc.1`. **Amended 2026-12-21 (#495):** `11.0.0` ships with the contract experimental, and no release is named for the freeze |
| The name of the kernel's own `UseSchemaKit()` on `DbContextOptionsBuilder`, beside a provider package's (#141, decided 2026-11-14) | It keeps its name, and is neither renamed nor hidden. The guard is the refusal where an object is declared without its package's registration (#113) |
| When a lambda becomes SQL, and how it is stored (#114, #112; decided 2026-11-24, after spike F) | **Bound when the model is finalized, stored as segments.** The provider's factory checks the lambda at the call and makes its captured values constants; a finalizing convention binds null compensation and literals from the model, and binds a second time on the finalized model as a guard. Stored: translator text, a column by its path, raw SQL, as `v` 3. The stored key is computed after binding; a repeated declaration is still refused at the call. `Predicate` and `KeyTarget.Template` show no SQL string. A `preview.1` snapshot (`v` 2) is refused and scaffolded again. This replaces the moment and the stored form of [3.5](#35-resolution-and-renderer-epochs)'s first point, not its principle: what is stored is rendered text, never a tree rendered on both sides. Built in three slices: the stored form (#178), the binding at finalization (#179), and nullability and literals from the model with the second binding (#180). The spelling is the provider's package's since #184: `SqlSpelling` is abstract, the kernel holds none, and PostgreSQL's tables are in its package |
| The order of the previews after `preview.2` (#250, decided 2026-11-28) | **`preview.3` is what a PostgreSQL project on 5.x needs to move, and the SQL Server package moves to `preview.4`.** `preview.2` shipped without the replay of 5.x's migrations (#28), and that is what stands between a 5.x project and a trial: a real application's snapshots were read by the published `preview.2` and moved with no operations, and its migrations with an index on an expression were refused on a fresh database. The contract still freezes only after the SQL Server package has been written against it ([section 6](#6-sequence)) |
| The order of the releases after `preview.5` (#373, decided 2026-12-03) | **`preview.6` is the SQL Server package, `preview.7` settles what `11.0.0` makes permanent, then `rc.1` and `11.0.0`.** `preview.4` and `preview.5` went to what two reviews found (#296), so the SQL Server package, which this plan had as `preview.4`, is not started, and the freeze and the third package both wait for it. `preview.7` is there because a stored format, an annotation's name and a diagnostic's id are permanent from `11.0.0`, and several are not settled; most of it touches no file of the SQL Server package and can be built beside `preview.6`. Not decided with it: which providers the row guard has in `11.0.0` (#47), and whether `rc.1` waits for a contributor written by someone else and `11.0.0` for the testing package (#120) |
| The releases after `preview.5`, amended after a review of the feature set, the contract and the API (#373, decided 2026-12-03) | **`preview.7` makes the contract's shape fit objects that are not on a table before it freezes:** declarations on the model (#382), dependencies on EF Core's own objects (#383), the refusal of an object left stale (#384), conditions typed by entity type and provider (#385). #382, #383 and #385 change a type of the contract or a stored format, which `rc.1` freezes; #384 refuses a diff that today applies in silence. The outcome unions stay closed: an unknown answer is refused, since `Lost`, `Follows` and `RebuildAround` lead to different migrations; the unions of facts (`Dependency`, `BaseChange`, `NameClaim`) get one extensible case each with #200, so a provider can name what it has without a new case in 11.x. **Amended for `NameClaim` on 2026-12-04, with #200's decision and built with #396:** it is one record of a kind, a `SchemaScope` and a name, and no union. Its four cases were all namespaces, so nothing provider-neutral would have stood beside a fifth, and kept they would have been a second way to claim a namespace, one that never collides with the first. A kind is a value the provider's package hands out, the dialect says whether two names are one (one name, two names, or not decided without the database, which is refused as `SK1002`), and `Dependency` and `BaseChange` keep their cases and get one each with #383. Decided with it on 2026-12-04: the id is `SK1002`; the kernel's own dialect does not decide a trailing blank, which SQL Server alone passes over; the table of the strictest reading covers the Latin, Greek, Cyrillic and Armenian letters, the two kana and the width forms, and a character outside it is compared as it is; and the verifier refuses a model with such a pair as the planner does. `PgIndex` gets no case for any other access method: a package beside it is measured first (#391). The three questions the first decision left open: **the row guard is PostgreSQL's alone in `11.0.0`** (#47), its function declared on the model as #382's kind; **`rc.1` does not wait for a contributor someone else writes**, the testing package goes to 11.1, and the gate gets a new kind written in an assembly of its own instead (#120); **if #200 does not converge, the contract ships with `SK9001`**, and the refusals of unsafe diffs ship regardless |
| Where the issues filed since those rows were written go (#431, decided 2026-12-21) | **What changes the contract or a permanent id comes before the freeze, in `preview.7`; what changes neither can wait for `rc.1`; what can be added after `11.0.0` without breaking anyone leaves the milestone.** Sixteen issues carried the milestone and stood in no row of [section 6](#6-sequence): ten from the slices of the SQL Server package (#29), three from the pgvector satellite (#391), three from the workflows. `preview.7` takes ten, each beside the issue it is decided with: #402 and #408 with #383, #411 and #400 with #382, #392 with #44, #424 with #387 and #385, #426 and #409 with the ids, #412 with the translator's points, #406 with slice C of #115. `rc.1` takes #405, #160 and #276. #425 and #12 leave the milestone. **`UseSchemaKit()` stays on the builder of `UseSqlServer` alone in `11.0.0`** (#393): the package's page says what was measured where, and the builders of `UseAzureSql` and `UseAzureSynapse` are 11.x's, once a lane measures the dialect's answers on that service. **Decided the same day: the PostgreSQL package makes public what the pgvector satellite had to copy or go without, in 11.1** (items 2, 4, 5 and 6 of #391's list): how the server reads a storage parameter (#433), a safe reading of the catalog (#434), the index's rows of the impact table (#435) and the check of a JSON member's cast (#436). Each adds a member and changes none, so none waits for the freeze. With that every item of the list has a decision, which is the last of `preview.6`'s exit |
| Where the issues filed from the review of `preview.7`'s first four pull requests go (#458, decided 2026-12-21) | **By the rule of #431.** `preview.7` takes what touches the contract: the binding's refusal of a lambda written for another entity type (#452), beside #385, since a refusal added after `11.0.0` refuses a model that built before; a rewriter's answer that carries an annotation another rewriter names (#453), beside #311; and the reader's refusals with their range and form (#448), beside #386. `rc.1` takes what changes neither the contract nor an id: an operation nested in another held to 5.x's list (#454), the rule for an optional writer method held by reflection (#455), the message for a format version (#456). **Decided the same day: `AndWhereUnchecked` goes onto what the factories hand out** (#457), so that a bare `Predicate` is joined without a cast, where the form that compiles without one, `with { Where = … }`, replaces the declaration's condition. It adds members and changes none; it is in `preview.7` beside #385 because the advice it replaces is the changelog's for the step from `preview.6` |
| When the contract freezes (#495, decided 2026-12-21) | **Not at `rc.1`: `11.0.0` ships with it marked experimental (`SK9001`).** It is what #373 had as the fallback. The contract still moves: #402, #408 and #383 changed a type of it on the day of the decision, and #115 adds a member. What a package of another assembly needs is known and not public (#425, #433 to #436), and nobody outside the repository has written a contributor. A consumer's API carries no mark, so an application is not affected, and every stored format, annotation name and diagnostic id is final from `11.0.0` as before. No release is named for the freeze |
| Which annotations of the model are declarations ([3.4](#34-declarations-identity-storage); #443, decided 2026-12-21 from the review of its pull request) | **Every one named `CodoMetis:{X}:{Y}`, three parts.** The name is reserved on the model as it is on an entity type, where the store has read it that way since it exists: an annotation of that form whose owner has no contributor refuses the diff, whoever wrote it. Not taken: counting only an annotation whose owner is registered or whose value parses as a declaration, which would pass over a damaged declaration, and one whose owner's package was taken off the context, in silence. No behaviour changed with the decision; the contract's remarks say it |
| The ids of the kernel's refusals (#44, confirmed 2026-12-22 on the list there) | **What `RequireSound` and the planner refuse of the context's own model is a `SchemaDiagnostic`, all of it at once in the one `SchemaValidationException`, seven kinds beside the two there were:** `SK1003` an object declared twice, `SK1004` two objects of the model under one name, `SK1005` something needed that the model does not have, `SK1006` objects no order creates, `SK1007` a declaration that belongs on a base type, `SK1008` a declaration without one table, `SK1009` an annotation of an earlier package. One id for one thing a consumer does about it. No finding is a consequence of another. The wiring's checks, a dialect's and the resolver's, what is refused where a declaration is written, a stored value edited by hand, what a snapshot holds and cannot be read, and the refusals of a migration stay exceptions without an id. The delete guard's own exception for a missing function goes: the guard hands the kernel the line to write, and `SK1005` prints it. Not built: warnings through EF Core's logger, since there is no warning yet, and a `DeclarationRef` in a finding, which holds text |
| The names a provider's model takes beyond the kernel's list (#392, decided 2026-12-21) | **The dialect says them,** `ISchemaDialect.ProviderClaims`, as claims of the package's own kinds; no kind `DefaultConstraint` in `SchemaModelObject`. SQL Server's answers named default constraints. Issues of their own: the sequence of an identity column on PostgreSQL (#501), a name shortened twice (#502), the history table of a temporal table (#503) |

**Surface** (the open questions of `design/schemakit-api.md`, section 16)

| Draft question | Decision |
|---|---|
| Q1 Names | As drafted: `DeclarePostgres` / `DeclareSqlServer`, `PgSchema<T>` / `SqlServerSchema<T>`, `Sql.Raw<T>`, owners `Pg.Index`, `Pg.Exclusion`, `SqlServer.Index`. Previews may still rename; the owners are permanent from 11.0.0 |
| Q2 Column-only indexes | Kept, as above |
| Q3 Exclusion element syntax | The staged chain stays |
| Q4 Analyzer | **In 11.0.0**, against the recommendation to wait for a minor ([3.9](#39-expression-translation)) |
| Q5 Indexes rendered at design time | Yes: both designs chose it ([3.3](#33-the-seam)) |
| Q6 Expression translation | A dedicated translator with EF's pipeline as the oracle, stored as templates ([3.5](#35-resolution-and-renderer-epochs)) |
| Q9 Design-time ownership check | Dropped as unprovable; the verifier answers it ([3.2](#32-wiring-one-registration-three-guards)) |
| Q12 ValueRanges' vocabulary | A small satellite, `CodoMetis.ValueRanges.EFCore.PostgreSQL.SchemaKit`, in the ValueRanges repository. It is the outside contributor of `preview.3` |
| Q14 First slice | Exclusion constraints |

**Still open,** none of them blocking `preview.1`: Q8 (server-version gates as errors once a version is set; the failure policy suggests
yes), Q10 and Q11 (TypeKit on .NET 11), Q13 (operator classes typed by CLR type).

## 8. What stays uncertain

- Spikes A and B passed, on EF Core `11.0.0-rc.3`, and again on 11.0.0 on 2026-11-24, when Npgsql
  shipped 11.0.0 and the floors moved (#174): A's 69 conditions, and every path of B, those on
  PostgreSQL 18 included. Both rest on EF's composition order, which no API promises, so a later EF Core
  can still move it.
- Spike B's SQL Server consumer ran the paths that need no database only.
- Everything here is compiled against the GA SDK, `11.0.100`, which `global.json` pins.
- Npgsql's rc.3 facts come from its source and tests, not from a run on this machine.
- The impact table was a hypothesis until spike E measured it; each package's table is held to its server since (#117).
- GPT held one objection to the end: no simulation proves who owns the design-time differ. This
  plan agrees and answers with the verifier, not with a stronger claim.
