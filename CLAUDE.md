# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is, and where it stands

`CodoMetis.EFCore.SchemaKit` 11.x is the successor of `EFCore.ComplexIndexes` 5.x for EF Core 11:
a new package with a new API and an entirely new core, in its own repository. The EF Core 10 line
stays in CaffeinatedCoder/EFCore.ComplexIndexes and shares no code and no branch with this one.

**The kernel has its host, its SQL vocabulary, the contributor contract, the declaration store, the
resolver, the planner and the lambda translator, and the PostgreSQL package has the first real
contributor: an exclusion constraint declared with `DeclarePostgres` reaches the database through
every path, on PostgreSQL 16 and 18. An index is the second object: all five slices of
`PgIndex` are in (#27 has the slices and what was decided for them), every access method,
`concurrently:`, members of a JSON document, and the readers for 5.x's indexes. A snapshot
scaffolded by 5.x with exclusion constraints and indexes moves to the same model declared here
with no operations, and a migration 5.x scaffolded with an index on an expression is replayed
as the statement 5.x wrote (#28, the PostgreSQL slice). The catalog verifier has its first
three slices (#256, #259 and #268 of #30): `VerifySchemaKitAsync` reports each declared object from
the catalog, an expression and a condition through a shadow the server writes, and the live
tests and the consumer smoke test ask it of every database they leave. The SQL Server package
has all five of its slices (#377, #378, #379, #380 and #381 of #29): the registration, SQL Server's
dialect, `SqlServerIndex`, clustered and nonclustered, which reaches the database through every
path on SQL Server 2022, a condition on a nonclustered index, spelled as the provider's
queries spell it and held to the forms SQL Server takes in a filter, the readers for 5.x's
indexes, whose snapshot moves to the same model declared here with no operations, and a
consumer smoke test of its own, which the release runs on the folder it pushes. A declaration of
the model, an object of a schema or of the database, has its stored form and its store (#443, the
first of four slices of #382) and a contributor's base class of its own, with a resolver that
has no table (#444, the second), and is landed as one object in no table, planned and
verified (#445, the third). The first real kind of the model is the PostgreSQL package's
row guard function, `PgRowConstraintFunction` (#446, the fourth), and the first object that
depends on another declared one is the guard that calls it, `pg.DeleteGuard(…)` (#47).
`preview.7` is published and
`preview.8` is what is being prepared** (what is left of
the resolver is #43, of the planner #24, of the translator #26, of exclusion constraints #25:
the compile probes). The repository holds:

| Path | What |
|---|---|
| `src/CodoMetis.EFCore.SchemaKit` | The kernel. So far the host (`UseSchemaKit()`, the differ and generator decorators, the wiring guards), the SQL vocabulary statements are built from, the contributor contract and the declaration store. Public are the registration methods and the contract, which is marked experimental (`SK9001`), in `11.0.0` too (#495); the rest is internal |
| `src/CodoMetis.EFCore.SchemaKit.PostgreSQL` | The PostgreSQL package: `UseSchemaKit()` on Npgsql's builder, the dialect that counts bytes, `PgExclusion` and `PgIndex` with their factory `PgSchema<T>` and `DeclarePostgres`, the row guard `PgRowConstraint` with its one kind `DeleteGuard`, its function `PgRowConstraintFunction` with the model's factory `PgModelSchema` and `DeclarePostgres` on `ModelBuilder`, and a contributor for each. Written against the kernel's public contract alone: the kernel grants it no `InternalsVisibleTo` |
| `test/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests` | Its tests: the stored form, the wiring, the statements of each diff, and the same diffs applied on a live server (`Integration/PgExclusionLiveTests.cs`) |
| `src/CodoMetis.EFCore.SchemaKit.SqlServer` | The SQL Server package, all five of its slices (#377, #378, #379, #380, #381): `UseSchemaKit()` on SQL Server's builder, `SqlServerSchemaDialect`, `SqlServerIndex` with its factory `SqlServerSchema<T>`, `DeclareSqlServer`, its contributor and the package's impact table, and `where:` on a nonclustered index with `SqlServerSpelling` and `SqlServerFilters`, which says what a filter of SQL Server takes, and the readers for 5.x's indexes (`Legacy/Internal`), and its findings of the model as a whole at the diff, `SK3001`, `SK3002` and `SK3003` (#400, #411, #405). Written against the kernel's public contract alone, as the PostgreSQL package is |
| `test/CodoMetis.EFCore.SchemaKit.SqlServer.Tests` | Its tests: the wiring, what the dialect says, each rule of `EffectOf` against SQL Server's generator, the index's stored form, its probes and the statements of each diff, the spelling's sweep against EF Core's queries (`SqlServerSpellingParityTests`), the filter's forms and its migrations, and on a live SQL Server 2022 the dialect's answers (`Integration/SqlServerDialectLiveTests.cs`), the same diffs applied (`Integration/SqlServerIndexLiveTests.cs`), the server's word for each row of the impact table (`Integration/SqlServerImpactLiveTests.cs`), the filter (`Integration/SqlServerFilterLiveTests.cs`), the sweep's rows (`Integration/SqlServerSpellingLiveTests.cs`) and the database 5.x's script builds (`Integration/LegacyIndexHandoverLiveTests.cs`); the golden corpus (`GoldenCorpus/`); the readers' rows and the handover offline under `Legacy/` |
| `test/Fixtures/ComplexIndexes5x` | What the **published** 5.6.0 scaffolded on `net10.0`: `Generator/` is the consumer, `generate.sh` builds it outside the repository, `Scaffolded/` is the snapshot and migration of a model with exclusion constraints, `ScaffoldedTpc/` of two TPC hierarchies with a constraint on a root, `ScaffoldedOtherKinds/` of one with an index on a property, one on an entity type and a temporal constraint (#18), `ScaffoldedIndexes/` of one with 32 indexes of every kind 5.x stored, beside the script 5.x's own generator wrote for them (`Initial.sql`), `ScaffoldedConvention/` of one whose unique indexes and exclusion constraints got one more condition from a loop over the entity types, beside a condition of their own, with its script, `ScaffoldedReplay/` of two migrations whose indexes carry `CustomIndex:IndexParts` with every option 5.x's generator wrote beside the parts, and the scripts it wrote for them from nothing to the second and back (`Up.sql`, `Down.sql`), `ScaffoldedLeaving/` of what a declaration here is refused for (#545), an entity type for each shape, with its script; the types are `Generator/LeavingTypes.cs`, which the tests compile too, `ScaffoldedCopyNames/` the names it gave the copies in a hundred seeded TPC hierarchies and in twelve whose copies only their order tells apart (`Generator/CopyNamesModels.cs`, compiled by the tests too), from its own script for each, `ScaffoldedForeignKey/` two migrations, one with a temporal foreign key and one that takes it out (#478; `Generator/ForeignKeyTypes.cs` is compiled by the tests too). Checked in and never edited: the tests compile those files as they are, and a second run of the script changes nothing |
| `test/Fixtures/ComplexIndexes5xSqlServer` | What the **published** `EFCore.ComplexIndexes.SqlServer` 5.6.0 scaffolded on `net10.0` (#380), built the same way: `ScaffoldedIndexes/` is the snapshot, migration and script of a model with 29 indexes, with every option of SQL Server's, both annotations, the filter `IS NOT NULL` of the third rendering version, a convention's condition and a TPC hierarchy. `ScaffoldedLeaving/` is the same for five filters a declaration here is or was refused for (#545, #540). Checked in and never edited |
| `test/Fixtures/Previews` | What each **published** preview of SchemaKit scaffolded for one model with every kind of declaration and its options (#545), a snapshot per version and package, written by that version's own package from nuget.org: `generate.sh` with a `Generator/` per package, whose `Model.cs` the tests compile too. Checked in and never edited. The version just published gets its file with the pull request that opens the next one |
| `test/CodoMetis.EFCore.SchemaKit.Tests` | The kernel's tests, on Npgsql, SQL Server and SQLite. `Harness/TestKit.cs` is the stand-in planner the host's own tests still use; `Harness/SampleContract.cs` is a contributor written against the public contract alone. `Conventions/` holds the repository itself: the workflows, the changelog, the packages, SECURITY.md |
| `test/CodoMetis.EFCore.SchemaKit.SecondProvider.Tests` | The second provider (#119): two contributors nobody ships, written against the kernel's public contract alone, since the kernel grants the assembly no `InternalsVisibleTo`. A filtered nonclustered index with included columns on SQL Server and an index on an expression on SQLite, each with a dialect, a trigger on SQL Server written inside `EXEC` (#156), and their tests: the SQL Server one on a live SQL Server 2022 (`Integration/`), the SQLite one on a database file. A comment that begins `Audit:` marks what the contract could not say |
| `test/CodoMetis.EFCore.SchemaKit.ValueRanges.Tests` | The cross-tests with CodoMetis.ValueRanges (#4): the only project that references both libraries, ValueRanges at `11.0.0`, written against the PostgreSQL package's public surface alone. Exclusion constraints and a GiST index over a `DateRange`, a `DateRangeSet`, a `TimeRange` and a `LocalDateRange`, each beside its twin over Npgsql's own range, without a server and on a live one (`Integration/`) |
| `test/CodoMetis.EFCore.SchemaKit.Pgvector.Tests` | A satellite of the PostgreSQL package (#391): a contributor for pgvector's `hnsw` index written against the public surface alone, with a declaration, a factory method on `PgSchema<TEntity>`, `Plan`, `ImpactOf` and a catalog probe. A comment that begins `Audit:` marks what it could not have without the package's internals; the list is on #391. Without a server and on PostgreSQL with pgvector (`Integration/`) |
| `spikes/` | The two spikes the host was built on (A: decorators and ownership, B: design time from a packed consumer), D, which applies `SqlOperation`s through scripts and bundles on live servers and says which statements a script does not carry (`CREATE INDEX CONCURRENTLY` in an idempotent script on PostgreSQL, a bare `CREATE TRIGGER` in any script on SQL Server) and what EF Core does with an annotation on a `SqlOperation`, E, the impact table of the plan's section 3.7 measured on live servers, and F, which binds a declaration when the model is finalized and says what a convention sees there (no type mapping on a property yet: the mapping source is asked), for #114, and G, which lets PostgreSQL say what a declared index or exclusion constraint is by creating it on a temporary table that is rolled back, and says what that needs (`TEMP`, a server that takes writes) and leaves, for #30. B is the consumer smoke test until the real one replaces it |
| `design/schemakit-api.md` | The public surface, the type model and the engines. Sections 9 and 10 were rewritten to what was built (#36); `WalkthroughProbeTests` compiles the ltree walkthrough of 10.1 out of the page |
| `design/row-guard.md` | The design of the row guard on PostgreSQL (#47): what is permanent, what a migration does, what a guard does not hold |
| `design/schemakit-core-plan.md` | The plan for the core after EF Core 11 GA, with the maintainer's decisions (section 7). **Where the two disagree, the plan holds** |
| `test/ConsumerSmokeTest` | The consumer smoke test (#34): `run.sh` packs both packages, restores them into consumers outside the repository and drives every path a consumer has (`dotnet ef`, the runtime, a compiled model, a factory with a migrations assembly of its own, a project that comes from 5.x, and one that comes from 5.x with indexes on expressions, whose migration the packed package has to replay) on a live server, judged by `Judge/` from the catalog and a row that must be refused. `Refused/` declares a lambda the translator refuses, and its build must fail with the analyzer's `SK2001`. `SMOKE_BREAK` takes a registration away to show it failing. `Mixed/` references the kernel at another version than the PostgreSQL package's, which NuGet builds with NU1608, and must be refused (#113). `MixedCentral/` is a record of the same pair under central package management with transitive pinning, where NuGet drops the kernel without a warning and the README says so (#598): it fails when NuGet warns there. `SqlServer/` is the same for the SQL Server package (#381), with a `run.sh` and consumers of its own on SQL Server 2022, judged from `sys.*`, a project that comes from 5.x among them (#419); the PostgreSQL script does not copy it |
| `docs/moving-from-complexindexes-5x.md` | The guide for a project coming from 5.x, which covers every public entry point of 5.6.0 (#73) |
| `analyzers/CodoMetis.EFCore.SchemaKit.Analyzers` | The analyzer (#31), packed into the kernel's package: what the translator refuses where a lambda is written, reported as `SK2001` to `SK2011` and `SK2017` to `SK2019` where it is compiled |
| `test/SchemaKit.ApiProbes` | The compile probes, with the SDK's own compiler: each forbidden declaration is compiled and its diagnostic asserted, beside an allowed twin. Against the shipped kernel and packages, and for the P probes against the prototype too |

The prototype is not the implementation. It has defects the plan lists on purpose (sections 3.4,
3.8 and 3.9): an identity rule that loses a declaration, an unqualified `DROP INDEX`, and a
predicate translator without null compensation. Do not copy from it without reading those.

## Commands

```bash
# Build everything that ships, and its tests
dotnet build CodoMetis.EFCore.SchemaKit.slnx

# The kernel's tests, and the PostgreSQL package's (the filters below work for both)
dotnet test test/CodoMetis.EFCore.SchemaKit.Tests/CodoMetis.EFCore.SchemaKit.Tests.csproj
dotnet test test/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.csproj

# The pack checks alone (they pack both projects into a temporary folder)
dotnet test test/CodoMetis.EFCore.SchemaKit.Tests/CodoMetis.EFCore.SchemaKit.Tests.csproj --filter "ClassName~PackagingConventionTests"

# The analyzer against the translator, and its tables against the runtime tables
dotnet test test/CodoMetis.EFCore.SchemaKit.Tests/CodoMetis.EFCore.SchemaKit.Tests.csproj --filter "FullyQualifiedName~Analyzers"

# Without the tests that need a server, and those alone (SCHEMAKIT_TEST_PG is an Npgsql connection string)
dotnet test test/CodoMetis.EFCore.SchemaKit.Tests/CodoMetis.EFCore.SchemaKit.Tests.csproj --filter "TestCategory!=Integration"
SCHEMAKIT_TEST_PG="Host=localhost;Username=postgres;Password=…;Database=postgres" dotnet test test/CodoMetis.EFCore.SchemaKit.Tests/CodoMetis.EFCore.SchemaKit.Tests.csproj --filter "TestCategory=Integration"

# What a pull request leaves out: the generated families, those that need no server and those that do. After a change to the translator or the analyzer, run the first
dotnet test test/CodoMetis.EFCore.SchemaKit.Tests/CodoMetis.EFCore.SchemaKit.Tests.csproj --filter "TestCategory=Nightly&TestCategory!=Integration"
SCHEMAKIT_TEST_PG="Host=localhost;Username=postgres;Password=…;Database=postgres" dotnet test test/CodoMetis.EFCore.SchemaKit.Tests/CodoMetis.EFCore.SchemaKit.Tests.csproj --filter "TestCategory=Nightly&TestCategory=Integration"

# The impact grid of a package: what needs no server, and every cell on one (add &TestCategory!=Nightly for what a pull request runs)
dotnet test test/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.csproj --filter "FullyQualifiedName~ImpactGridTests"
SCHEMAKIT_TEST_PG="Host=localhost;Username=postgres;Password=…;Database=postgres" dotnet test test/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.csproj --filter "FullyQualifiedName~ImpactGridLiveTests"

# What a value beside a column of every store type means: without a server, and on one (the same names in the SQL Server package's tests)
dotnet test test/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.csproj --filter "FullyQualifiedName~ValueGridTests"
SCHEMAKIT_WRITE_VALUE_GRID=1 SCHEMAKIT_TEST_PG="Host=localhost;Username=postgres;Password=…;Database=postgres" dotnet test test/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.csproj --filter "FullyQualifiedName~ValueGridLiveTests"

# One class, one method
dotnet test test/CodoMetis.EFCore.SchemaKit.Tests/CodoMetis.EFCore.SchemaKit.Tests.csproj --filter "ClassName~WiringConditionTests"
dotnet test test/CodoMetis.EFCore.SchemaKit.Tests/CodoMetis.EFCore.SchemaKit.Tests.csproj --filter "FullyQualifiedName~C05_replace_service_before"

# The SQL Server package's tests; the live ones when SCHEMAKIT_TEST_MSSQL is a SqlClient connection string
dotnet test test/CodoMetis.EFCore.SchemaKit.SqlServer.Tests/CodoMetis.EFCore.SchemaKit.SqlServer.Tests.csproj

# The second provider's contributors: SQLite always, SQL Server when SCHEMAKIT_TEST_MSSQL is a SqlClient connection string
dotnet test test/CodoMetis.EFCore.SchemaKit.SecondProvider.Tests/CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.csproj
SCHEMAKIT_TEST_MSSQL="Server=localhost,1433;User Id=sa;Password=…;TrustServerCertificate=True" dotnet test test/CodoMetis.EFCore.SchemaKit.SecondProvider.Tests/CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.csproj --filter "TestCategory=Integration"

# The cross-tests with CodoMetis.ValueRanges, whose packages come from nuget.org; the live ones when SCHEMAKIT_TEST_PG is set
dotnet test test/CodoMetis.EFCore.SchemaKit.ValueRanges.Tests/CodoMetis.EFCore.SchemaKit.ValueRanges.Tests.csproj

# The pgvector satellite; the live ones when SCHEMAKIT_TEST_PG is a server with pgvector (the image pgvector/pgvector)
dotnet test test/CodoMetis.EFCore.SchemaKit.Pgvector.Tests/CodoMetis.EFCore.SchemaKit.Pgvector.Tests.csproj

# The probes and the prototype's behaviour tests (outside the solution: they compile with the SDK's own compiler, #15)
dotnet test test/SchemaKit.ApiProbes/SchemaKit.ApiProbes.csproj

# The consumer smoke test, on the server SCHEMAKIT_TEST_PG names; a folder of .nupkg as the argument tests those
SCHEMAKIT_TEST_PG="Host=localhost;Username=postgres;Password=…;Database=postgres" test/ConsumerSmokeTest/run.sh

# The same with the consumer on a later EF Core, a later Npgsql EF or both than the packages' floor
SMOKE_EF_VERSION=<version> SMOKE_NPGSQL_EF_VERSION=<version> SCHEMAKIT_TEST_PG="…" test/ConsumerSmokeTest/run.sh

# A test project on a later EF Core, a later Npgsql EF or both than the floor its file states; without the variables it is on the floor
SCHEMAKIT_TEST_EF_VERSION=<version> SCHEMAKIT_TEST_NPGSQL_EF_VERSION=<version> dotnet test test/CodoMetis.EFCore.SchemaKit.Tests/CodoMetis.EFCore.SchemaKit.Tests.csproj --filter "TestCategory!=Integration"

# The SQL Server package's consumer smoke test, on the server SCHEMAKIT_TEST_MSSQL names; SMOKE_BREAK and a folder as above
SCHEMAKIT_TEST_MSSQL="Server=localhost,1433;User Id=sa;Password=…;TrustServerCertificate=True" test/ConsumerSmokeTest/SqlServer/run.sh

# Spike B, the first version of the consumer smoke test; SPIKE_PG turns on the PostgreSQL paths
spikes/B.DesignTime/run.sh

# Spike D, SqlOperations in scripts and bundles; SPIKE_D_PG16, SPIKE_D_PG18 and SPIKE_D_MSSQL are connection
# strings, and spike E's are read where one is not set. A server without one is reported as not measured
spikes/D.ScriptsAndBundles/run.sh

# Spike E, the impact table; SPIKE_E_PG16, SPIKE_E_PG18 and SPIKE_E_MSSQL are connection strings (its README)
dotnet test spikes/E.ImpactTable/E.ImpactTable.csproj

# Spike F, binding at model finalization; no server
dotnet test spikes/F.Binder/F.Binder.csproj

# Spike G, the server's own text for a declared object; SPIKE_G_PG16 and SPIKE_G_PG18 are connection strings,
# and spike E's are read where one is not set (its README)
dotnet test spikes/G.CatalogText/G.CatalogText.csproj
```

`global.json` pins SDK `11.0.100` with `rollForward: latestPatch`. A machine with only a prerelease
SDK cannot build here; do not loosen the pin to make it.

## The decided core, in ten lines

Read `design/schemakit-core-plan.md` before writing code. What must not be re-decided by accident:

1. **Decorators, never subclasses.** SchemaKit wraps `IMigrationsModelDiffer` and
   `IMigrationsSqlGenerator`. No EF-internal type is derived from; `EF1001` is an error with an
   allowlist.
2. **One wiring point, `UseSchemaKit()`. No `.targets`, no `DesignTimeServicesReferenceAttribute`.**
   EF hands the context's own differ to design time.
3. **A missing wiring fails at the declaration:** a model-initialized convention stamps the model,
   and `DeclarePostgres` throws without the stamp.
4. **Only `SqlOperation`s, rendered at design time,** for every new object, indexes included.
5. **Nothing is lowered into EF's native index metadata.** EF builds a native JSON-member index at
   apply time from the model present then.
6. **A declaration never replaces another silently.** `Declare` throws on a repeated key;
   `Redeclare` is the only replacing path.
7. **Checked at declaration, bound at finalization, epochs for resolution** (#114, decided
   2026-11-24). A lambda is checked where it is written and becomes provider-specific SQL when
   its model is finalized, from the model's facts, stored as segments and never rendered again
   from a tree. Changing how a path resolves needs a new epoch, and the golden corpus fails the
   build without one.
8. **Contributors answer `Plan` and `ImpactOf`,** both mandatory, both closed unions.
9. **No `IF EXISTS` on a drop, no `DROP … IF EXISTS` before an `ADD`.** A collision fails.
10. **A declaration for a provider that is not the active one is an error.** The way out is EF
    Core's own check of the provider around it, `if (Database.IsNpgsql())`, and no option.

## The host

`UseSchemaKit()` is the whole registration. What it sets up, and why each part is there
(`design/schemakit-core-plan.md`, section 3.2; every part has tests that fail without it):

- **Three parts keep SchemaKit outermost.** `UseSchemaKit()` takes over the `ReplaceService` entry of
  `IMigrationsModelDiffer` and `IMigrationsSqlGenerator`, keeping an earlier replacement as the
  inner; `SchemaKitOptionsExtension.ApplyServices` adds registrations of its own, so a replacement
  keyed on EF's type cannot remove it; and the ownership checks refuse what is left.
- **`InnerServices` finds what to wrap** by replaying every other extension's `ApplyServices` into a
  scratch collection. That is why no EF-internal type is named anywhere under `src/`.
- **`WiringCheck` is asked of every context that reads a model, its own or one it is handed**
  (#599): it resolves both services, throws unless the outermost is SchemaKit's, and refuses an
  assembly that still carries the 5.x design-time reference. It is asked in the constructor of
  `SchemaKitConventionSetPlugin`, since EF Core makes the convention plugins for every context that
  reads its model, before it looks at `UseModel` or at its cache. Until #599 it was asked where a
  model is created, so a context that creates none had nobody ask, and a differ registered behind
  SchemaKit's, or a replacement keyed on SchemaKit's type, scaffolded without the declared objects.
  It asks the services and never the collection they come from: a provider may be built from a copy
  of it, or before the collection got more (`C27_a_registration_added_after_a_provider_was_built_is_not_that_providers`).
- **Both decorators make their inner service on first use.** The check resolves them while the
  context's convention set is being made, and another package's differ may need that set: made
  there, the container fails on it
  (`C26_a_differ_that_needs_the_convention_set_is_kept_before_and_refused_after`). It is also what
  keeps the check two small objects for each context
  (`C24_a_context_that_builds_no_model_does_not_make_the_inner_services`). For each model that is
  built, `ModifyConventions` makes the inner ones, so that options with nothing to wrap are refused
  there. A wrapped differ may make a convention set in its own constructor, which asks
  `ModifyConventions` again: `WiringCheck` answers nothing while it is running, or that is a stack
  overflow at the first query
  (`C26_a_differ_that_makes_a_convention_set_in_its_constructor_is_kept_before_and_refused_after`).
- **A decorator without a context is refused** (#611, `IDecorator.HasContext`). EF Core rewrites every
  registration of a service that has a `ReplaceService` entry and keeps its lifetime, so a singleton
  of another package behind SchemaKit's makes SchemaKit's decorator one. It drops the key too, so a
  keyed singleton there is the same. Otherwise a keyed registration is none of the service, and
  `InnerServices` passes over it; ahead of the provider it keeps EF Core's provider from adding its own
  (`C28_a_keyed_registration_ahead_of_the_provider_leaves_EF_Core_without_a_differ`, a record). In a
  collection of the caller's own that is refused where SchemaKit is added to it, before there is a
  context (#617).
- **`Validate` looks for SchemaKit's convention plugin in a provider of the caller's own,** since that
  plugin is what asks everything else: taken away, a context that is handed its model had nobody ask
  (`C29_a_provider_whose_convention_plugin_was_taken_away_is_refused`).
- **A convention takes what it needs as a value, never the context's service provider** (#601). It
  outlives the context whose convention set it is in: a model built with
  `ConventionSet.CreateConventionSet(context)` is finalized, or checked by the next context, after
  that one is disposed. So the type mapping source, a singleton, and the registered owners are
  resolved in `ModifyConventions`.
- **`SchemaKitWiringConvention`** runs when a model is created and stamps it
  (`CodoMetis:SchemaKit`). A declaration API calls `SchemaKitModelStamp.Require` first. The stamp
  lands in snapshots, so its name and value are permanent from 11.0.0.
- **The stamp says the model is wired; which owners can be declared is kept beside the model**
  (#113). The kernel's `UseSchemaKit()` alone stamps a model and renders nothing, so `Declare` and
  `Redeclare` also ask for a contributor of the declaration's owner and name the package to
  register. `AddSchemaContributor` adds a `SchemaContributorRegistration`, a plain value, since no
  contributor may be resolved while a model is built; the convention puts the owners into a
  `ConditionalWeakTable` keyed by the model. Not an annotation: it would land in the snapshot and
  move with the packages a context registers. A snapshot's own declarations are still the
  planner's to refuse, at diff. A contributor put into the collection without
  `AddSchemaContributor` cannot be declared for.
- **`SchemaKitPackages.RequireKernel(assembly)` is the version check** (#113): a package of this
  repository calls it first in each registration, from a method that calls nothing else of the
  kernel (the rest is in a `NoInlining` method), since the runtime binds a method's calls when it
  compiles it. It compares informational versions without the commit; the assembly version is
  `11.0.0.0` for every preview. Its signature never changes: a version that changed it would fail
  as the `MissingMethodException` it is there to replace.
- **A second `AddEntityFrameworkSchemaKit()` changes nothing** (#234): it would capture
  SchemaKit's own decorators as the inner services, and the differ built itself until the
  process ended with a stack overflow. The guard is the decorator's registration, so a differ
  another package adds after the first call is still refused where a context reads its model
  (`C22_internal_service_provider_with_schemakit_added_twice`).
- **`SchemaKitModelDiffer`** asks an internal `ISchemaOperationPlanner` for operations before and
  after the inner differ's and splices them; `HasDifferences` runs the same plan. The host knows
  nothing of declarations or contributors: they arrive behind that planner.
- **`SchemaKitSqlGenerator`** runs `IMigrationOperationRewriter`s (for operations 5.x scaffolded) and
  hands the inner generator the whole list in one call. That interface is the host's own and
  takes the whole list, which a rewriter that moves an operation needs (SQLite's, still owed).
  A package's rewriter is a `LegacyOperationRewriter`, below, and reaches the host through
  `LegacyOperationRewriters`, which is one such rewriter.
- **After the rewriters, an operation that still carries an annotation only a 5.x generator
  rendered is refused** (`LegacyFormats.RequireRewritten`, #110). The provider's generator writes
  such an operation as if the annotation were not there: an `AddUniqueConstraint` stamped
  `CustomTemporal:WithoutOverlaps` becomes a plain unique constraint under the temporal one's name.
  The list is 5.x's and is finished, taken from its two generators over every published version:
  that annotation and the temporal foreign key's two (to 5.0.1), `CustomIndex:IndexParts` and
  `CustomIndex:AfterTableRebuild` on a `CreateIndex`. It is the generator's side of the snapshot's
  guard (#93) and the same on every provider. A rewriter leaves it by taking the annotation off the
  operation or replacing the operation (#28); the check reads the operations alone, never the model.
  A replaced operation takes its other annotations with it, so those are held to the list before
  it is replaced (#288).
  The PostgreSQL package replays `CustomIndex:IndexParts`. The other four are still refused
  everywhere, and that one on a context without the package.

- **A statement of SchemaKit's that runs outside a transaction is refused where the way the
  migration is applied does not carry one** (`StatementStamp.RequireCarried`, #155, #206). The
  generator is the one place that is told the way (`MigrationsSqlGenerationOptions`): the same
  migration is applied by a bundle and written into a script, so nothing can be refused at
  scaffold. `SchemaSql` puts the annotation `CodoMetis:SchemaKit:Object` on the operation of a
  statement written with `suppressTransaction: true`, with what the planner says the statement
  is for; `migrations add` writes it into the migration, so its name is permanent from 11.0.0.
  Its value is text for a person, and nothing parses it; U+0085, U+2028 and U+2029 in it are
  written as C# escapes them, or the migration does not compile (#541). The generator asks
  `ISchemaDialect.WhyNotOutsideTransaction` for such an operation alone. PostgreSQL's dialect
  says an idempotent script does not carry it. The kernel's own dialect says the same of a
  provider without a package (#214): what nobody measured is not written, as an operation
  nobody describes is refused. SQL Server carries the statement (spike D), and its package's
  dialect says so (#377). A consumer's own `migrationBuilder.Sql(…)` carries no annotation and is not judged.
  A statement in a transaction carries none either: what every statement says of itself is
  #115's to decide. `OutsideTransactionTests` holds it on the three providers.

**`WiringGridTests` is the permanent guard of the wiring** (#599, #600, #601): every way of building a
context, by what another package does to either service and on which side of SchemaKit's call, by
where the model comes from and by where the declaration is written, on Npgsql and SQL Server with
their packages and on SQLite with the sample contract. A cell ends in the declared object, in the
diff and in the create script with the other package's service kept inside, or in a refusal whose
message is held against what the context has. `WiringGrid.Expected` says which of the two, so a
guard that refuses what works fails too, and each cell makes two contexts, the second from the
caches. A new way of building a context, a new source of a model or a new kind of displacement is a
value of one of its enums. What no plugin can guard is `C18` and `C23` of `WiringConditionTests`: options
without SchemaKit that get a wired context's model.

A test suite that varies the wiring creates many internal service providers; EF Core raises the
twenty-first as an error, which `Harness/Setup.cs` switches off.

**Nothing the differ or the generator is built from may need the model.** `WiringCheck`
resolves both while a model is being built. That is why the planner and the rewriters are resolved
on first use and not injected, and why `ISchemaDialect`, which reads the design-time model's
identifier limit, must never be a constructor parameter of either decorator.

## The SQL vocabulary

`src/CodoMetis.EFCore.SchemaKit/Sql`. A statement is `sql.Statement($"…")`: the literal parts are the
contributor's code, and a hole takes only `Identifier`, `TableRef`, `QualifiedName`, `SqlName`,
`SqlOperator`, `SqlFragment`, `int` or `long`.

- **There is no hole for a string, an object or a format, and none may be added.** That absence is
  what makes "nothing reaches the DDL unquoted" a property of the types. `KernelProbeTests` compiles
  each forbidden form against the shipping assembly; `PublicSurfaceTests` holds the handler's
  overloads to the list.
- **The guarantee is the holes', not the handler's** (#109). `SqlHandler` is public because the
  compiler builds it in the contributor's assembly, so `AppendLiteral` can be called by hand with
  any string, and nothing can stop that call. Its parameter is `[ConstantExpected]`: a value that
  is not a constant is CA1857, a warning in a contributor's build and an error here. The kernel
  probes run the SDK's .NET analyzers for it (`E11`).
- **Values come from the dialect:** `ISchemaDialect.Identifier` checks the length, `Operator` the
  operator grammar. PostgreSQL's dialect holds `Name` to the server's 63 bytes as well (#210):
  the server shortens a collation of 64 bytes without an error and takes the collation of the
  shortened name where there is one
  (`A_collation_longer_than_PostgreSQL_keeps_would_be_another_one`). The limit is the
  server's and not the model's, which may state a shorter one for its own names. None of the value types has a public constructor taking text.
- **A `SqlName` says how it is written, and the dialect that makes it decides that** (#397,
  decided with #200 on 2026-12-04). `SchemaDialect` has two protected ways to make one:
  `DelimitedName`, written as the provider delimits an identifier, whatever it holds, and
  `BareName`, written as it is and held to ASCII letters, digits and underscores, the first no
  digit, so that it carries nothing but one word into a statement. `Delimit(SqlName)` writes
  what `SqlName.IsBare` says. Only a dialect makes a bare name, and what a name says cannot be
  changed afterwards: `KernelProbeTests` compiles each forbidden form (`E12` to `E14`), and
  `PublicSurfaceTests` lists what returns a `SqlName`
  (`A_name_the_database_defines_is_made_by_a_dialect_alone`). The pattern ends with `\z`: a
  dollar sign matches ahead of a line break that ends the text.
- **`ISchemaDialect.Collation` is asked for a collation, and `Name` for every other name the
  database defines** (#397). No one rule serves both on SQL Server: a filegroup bare is refused
  (Msg 156) and a collation in brackets is refused (Msg 102). The kernel's own dialect makes a
  collation what `Name` makes of it, a delimited name, which is EF Core Relational's rule:
  its generator writes a column's collation as an identifier, and so do SQLite's and Npgsql's
  (`The_kernels_collation_is_written_as_EF_Core_Relationals_generator_writes_one`; SQLite
  takes it, `SQLite_takes_a_collation_as_the_kernels_dialect_writes_it`). A provider whose
  generator writes it otherwise overrides the member and holds the rule against the generator,
  as SQL Server's package does. A bare collation as the kernel's default was the first cut,
  taken from memory, and the test of the premise refused it; that the default stays delimited
  was decided by the maintainer on 2026-12-04, with #397. A contributor asks `Collation`
  for a collation and never `Name`: with PostgreSQL's dialect the two are alike, so
  `A_keys_collation_is_asked_of_the_dialect_as_a_collation` holds it with a dialect whose
  collation is bare.
- **The kernel's dialect knows no database's reserved words, and needs none** (#284, #397). It
  hands every name that is not bare to the provider's helper, so a word a database reserves is
  delimited like any other on a provider whose helper delimits everything, SQL Server's and
  SQLite's. Until #397 it wrote a lower-case name bare, PostgreSQL's rule, and `primary` on SQL
  Server was the keyword. A provider whose helper leaves a name bare overrides
  `Delimit(SqlName)` for its own server's words, as PostgreSQL's does: Npgsql's helper writes
  three words bare that PostgreSQL reserves. On SQL Server
  `A_name_the_database_defines_is_taken_as_a_dialect_can_say_it` holds both forms on the
  server, for the kernel's dialect and for one written against the public contract.
- **A store type becomes SQL through `ISchemaDialect.TypeName`, which checks its form** (#208):
  words, one list of numbers or `max` in parentheses, brackets for an array. It is how a cast
  to a member's type is written, and it is no hole for a string: a name may have its
  schema in front and may stand in double quotes, each quote in it doubled, since 5.x's snapshots
  and the provider's queries hold such types (#545), and anything else is refused, with the
  expression written by hand as the way out.
- **`SqlFragment.IsColumn` says whether a fragment is one column by itself.** The resolver sets
  it, `As` keeps it, and anything composed is not one. A contributor asks it, and never what
  the declaration held, where the database tells a column from an expression: a key in
  parentheses of its own, a column and nothing else in `INCLUDE`.
- **`SchemaSql` appends the provider's statement terminator** and refuses a statement that brings
  one, an empty one, and a `DROP … IF EXISTS`. The drop is looked for in the statement without
  its string literals and delimited names (#211): a value that holds the words is no drop.
  Nor in SQL written by hand (#545): it is asked of `SqlFragment.Own`, what a contributor or a
  package wrote, with a question mark for every value and every piece by hand.
- **SQL written by hand never shares its last line with what is written behind it when that line
  holds `--`** (#546, decided by the maintainer on 2026-12-22, one rule in place of a fix per
  slot). `SqlText` is the one composer behind the handler, `List`, a statement's terminator and
  the resolver's `Template`: a blank and a line break are written before the next part, whatever
  it is, so every contributor has it, a third party's too, and none writes a break of its own. The
  terminator's is written behind the trim, which takes a contributor's break off. A fragment
  carries where its last `--` by hand stands (`SqlFragment.Comment`), is not compared by it, and
  has nothing written into its own text: descriptors compare by text, and a 5.x condition has to
  stay equal to the lambda that says the same. There is no lexer: a `--` in a literal by hand
  counts, and a break behind a closed literal is blank space; one in a package's text or a
  lambda's literal does not count, so no such statement moved
  (`Nothing_is_written_on_the_line_of_a_comment_that_SQL_written_by_hand_ends_with`,
  `No_other_statement_has_a_line_break_written_into_it`). A constant is closed
  (`A_comment_ends_with_the_constant_it_is_in`). The blank is for SQL that ends with a
  backslash, which a constant of SQL Server's takes out with the break. **`HostileTextTests` of
  each provider package holds it:** every text of `HostileText.All` in every slot of
  `HostileSlots`, on every way a migration is applied, and back. A cell leaves the control's
  catalog, or is refused before a migration exists while a snapshot that holds it can be left;
  what is the server's to refuse is on a list with the server's codes, one of which every way has
  to be refused with, and off it when it no longer is. A
  new parameter that takes a lambda needs a slot (`Every_parameter_that_takes_a_lambda_has_a_slot`
  reads the slots' own trees), and a new way for text to be misread gets a row in `HostileText`.
  The texts go through the slots as a lambda's value too (`IsValue`), and one of the ways is EF
  Core's generated code, compiled. What that code does not carry is three characters,
  U+0085, U+2028 and U+2029 (`The_code_of_a_migration_carries_every_character_but_three`).
- **The dialect has the last word on a statement, `ISchemaDialect.Carried`** (#541, decided by the
  maintainer on 2026-12-22): a text that EF Core's code for a migration or a provider's script
  changes, written so that every way carries it. `SchemaSql.Statement` asks it of the statement with
  its terminator. It has a default, the statement as it is
  (`A_dialect_that_does_not_say_how_a_statement_is_carried_writes_it_as_it_is`), by the test of
  `OrderOf` (#406): a dialect that never heard of it writes what it wrote. PostgreSQL's answers; a
  literal of SQL Server's has no escapes, so its package refuses the three characters at the diff.
- **A statement becomes one string constant by `sql.StatementConstant(fragment)`, written by the
  dialect** (#156, decided by the maintainer on 2026-12-21): for a database that runs a
  statement it is handed as a string, as SQL Server's `EXEC(N'…')` does, which is how a
  `CREATE TRIGGER`, which has to begin its batch, stands anywhere in a migration. It takes a
  fragment and never text, and `ISchemaDialect.StatementConstant` takes text and hands back
  text, which no hole takes, so a quote of a name or a literal is escaped by the dialect inside
  the constant too (`A_fragment_is_made_from_text_by_the_dialect_alone`, `KernelProbeTests`
  `E15` and `E16`). The constant reads what its statement reads, and the statement is held to
  what `Statement` holds one to before the dialect sees it: inside a constant the outer
  statement could not see a terminator or a drop
  (`The_statement_inside_a_constant_is_held_to_what_a_statement_is_held_to`). The kernel's own
  dialect refuses, as it does an idempotent script for a statement outside a transaction (#214):
  how a database reads a constant nobody said of a provider without a package. SQL Server's
  dialect answers; PostgreSQL's keeps the refusal (no statement there has to begin its batch,
  and a function's body is a dollar-quoted constant of its own statement), and so does the
  second provider's SQLite dialect, since SQLite runs no statement from a string. The kernel has
  no rule for which statements have to begin a batch: that is a package's to say. Not
  `Literal`, which writes a value as the provider's queries do: SQL Server's for a text with a
  line break is a `CONCAT`, which `EXEC` refuses (Msg 102).
- **A schema-scoped object is dropped by `table.Qualify(name)`.** Whether a kind takes a qualified
  name is the database's rule (a PostgreSQL index does; a constraint and a trigger are named within
  their table), so the contributor calls it. `PostgresStatementTests` holds the reason as a fact
  about the server: the unqualified form removes another schema's index.
- **`SchemaDialect`** is the dialect of a provider without a SchemaKit package and the base of the
  others. It delimits and terminates through the provider's `ISqlGenerationHelper` and writes
  literals through its type mapping. It counts characters; PostgreSQL counts bytes, so its package
  overrides `Measure`.

## Declarations and the contributor contract

`src/CodoMetis.EFCore.SchemaKit/Declarations` and `Contributors`
(`design/schemakit-core-plan.md`, sections 3.4, 3.6, 3.7 and 3.10).

- **A declaration is one annotation, `CodoMetis:{Owner}:{hash}`, and its key and value are a file
  format.** They sit in consumers' snapshots. `DeclarationStoreTests` holds one key and one value
  verbatim; a change that moves either is a format change, not a refactoring.
- **A declaration of the model is stored on the model, under a key of its own form** (#443,
  slice A of #382): an object of a schema or of the database that is on no table. Its type says
  so by implementing `IModelSchemaObject`, with `Schema` and `Signature`, both as written and
  null where there is none; `Declare`, `GetDeclarations`, `FindDeclaration` (by schema and name)
  and `Redeclare` are on the model with the rules they have on an entity type. The kernel writes
  `schema` before the name and `signature` behind it into the value, each when there is one, and
  a declaration of the model cannot write either name itself; on an entity type both stay a
  declaration's own. `v` is still 3. The key is over three lines and one object written by
  `CanonicalJson`: `model`, then `name` or `content`, then the kind, then
  `{"schema":…,"name":…,"signature":[…]}`, or the schema, the signature and every property that
  is not operational. An object and not lines, since a schema and a name may each hold a line
  break. `ModelDeclarationStoreTests` holds three keys and two values verbatim, each key also
  against the text it is a hash of, and `ModelDeclarationCodecTests` the header and its reader.
- **No key and no value on an entity type moved with it.** `DeclarationStoreTests` and the
  packages' verbatim tests are unchanged, and
  `Declarations_of_the_model_read_from_a_compiled_snapshot_are_the_values_that_were_declared`
  holds an entity type's key beside the model's in one snapshot, on the three providers.
- **Where a declaration belongs is its type's to say, and the store refuses the wrong place.**
  `Declare` on the model takes an `IModelSchemaObject` alone, and `Declare` on an entity type
  refuses one: stored there its key would lack its schema, and it would land once per table.
- **Where an owner's declarations are resolved is its contributor's to say** (#444, slice B of
  #382). A contributor of a table's objects derives from `SchemaContributor<,>` and its
  `Resolve` takes a `TableResolver`; one of the model's derives from `ModelSchemaContributor<,>`,
  whose declaration union implements `IModelSchemaObject`, and its `Resolve` takes a
  `SchemaResolver`, which has no table. The base class of the model's refuses a descriptor in a
  table's scope, and the table's a resolver without a table
  (`A_contributor_of_the_model_that_answers_an_object_in_a_table_is_refused`,
  `A_contributor_of_a_tables_objects_handed_a_resolver_without_a_table_refuses_it`). The two
  share their checks (`ContributorAnswers`), so what an answer is held to is one rule. The
  probes `R1` to `R4` of `KernelProbeTests` hold that neither `Resolve` compiles against the
  other's resolver, and that a declaration of a table's does not compile as the model's.
- **`AddSchemaContributor` records which of the two a contributor is,** beside its owner, in
  `SchemaContributorRegistration` (read from its type, as the owner is), and the model's stamp
  carries both. `Declare` refuses an owner in the place its contributor does not resolve, where it
  is written, both ways
  (`An_owner_declared_where_its_contributor_does_not_resolve_is_refused_where_it_is_written`).
  The declaration's type and the contributor's are two types that may share an owner, so the
  type alone could not say it: a declaration of the model whose owner's contributor is a
  table's, and one of an entity type whose owner's contributor is the model's. `Redeclare` does
  not ask it: it amends what `Declare` stored.
- **A declaration with a lambda that is not bound is refused on the model,** by `Declare` and by
  `Redeclare`: a lambda is bound from an entity type's facts, and the binding convention reads
  the entity types alone.
- **SQL that names a column by a property path is refused on the model too,** by `Declare` and
  by `Redeclare`, whichever call made the segment: `SqlTemplate.FromPlaceholders` or
  `SqlTemplate.Raw` with a `{Path}`, or a `SqlSegment.Column`. A path is resolved in the table a
  declaration lands on, and a declaration of the model lands on none. SQL written by hand and a
  package's own text are taken as they are, and SQL whose braces are no placeholder goes in as
  a `SqlSegment.Raw` through `SqlTemplate.Of`, which the message names
  (`A_declaration_whose_SQL_names_a_column_by_a_path_is_refused_on_the_model`,
  `SQL_without_a_column_path_is_taken_on_the_model_also_with_braces_handed_over_as_a_segment`).
  A column is looked for in everything a declaration writes, an operational property included
  (`DeclarationCodec.ColumnOf`). A stored value of the model that holds one, which only an
  edit by hand makes, is refused at the diff before anything resolves it, on either side and in
  a snapshot (#445, `A_stored_value_of_the_model_that_names_a_column_is_refused_at_the_diff`):
  nothing could write the statement its contributor is handed it for.
- **A declaration of the model is one object in no table** (#445, slice C of #382).
  `DeclaredObjects.Of` reads the model's own annotations first, in the order of their owners and
  of their keys, as on an entity type, and resolves each once through
  `SchemaResolverFactory.Create(IReadOnlyModel, …)`: a `DeclaredObject` whose `EntityType` and
  `Table` are null. So beside a TPC hierarchy it is one object where an index of a schema hung
  on the root is one per table
  (`With_TPC_a_declaration_of_the_model_is_one_object_where_one_on_the_root_is_one_in_each_table`).
  Every rule of the planner holds for it as it is: pairing, `Plan`, `ImpactOf` for what it says
  it reads, the order by what it needs, #318, `RequireSound`. It is not resolved again under EF
  Core's renames, since nothing it is resolved from has a table. A message that names an entity
  type says `of the model` for it (`DeclaredObject.Place`), the `Details` of a diagnostic keep
  their names, and `VerifiedObject.EntityType` is null (a breaking change for a consumer, from
  `string` to `string?`). `ModelDeclarationTests` holds it on the three providers with the sample
  contract, whose domain, routine and type are the model's now; a trigger needs a routine
  through `TestGuard.Trigger.Calls` (`DependencyOrderTests`).
- **Two declarations of the model that are one object are refused as one object declared
  twice, in the context's own model, and read as that object in a snapshot** (decided by the
  maintainer on 2026-12-21 with #445). The store keeps a schema as written, so one that leaves
  its schema unsaid and one that names the schema it is then in, the model's default or the
  dialect's, are two keys; the resolver puts both in that schema, and the descriptors are equal.
  The pair is `SK1003` (#44) and not `NameClaims`' `SK1001`: the way out is to take one
  out (`A_schema_left_unsaid_and_the_same_schema_named_are_one_object_declared_twice`). In any
  other model `DeclaredObjects.EachOnce` passes over the second, so a merged snapshot that holds
  both is no migration against the model that keeps one, and one drop without it
  (`A_snapshot_that_holds_one_object_of_the_model_twice_is_read_as_that_object`); read as two,
  the one left over was dropped while the model declared it. A pair on a table is still refused
  in a snapshot (#337).
- **Two declarations of the model of one contributor under one scope and name that are not one
  object are refused in the context's own model** (`SK1004`, `OneNameForTwo`, decided by the
  maintainer on 2026-12-21 with #445). Two overloads of a function are that: the planner pairs
  by scope and name and a dependency names an object by the two, and no descriptor carries a
  signature, which the contract does not get. The pair is not compared by its name again, so a
  contributor that claims the name does not report it as `SK1001` too
  (`Two_overloads_of_a_function_are_refused_in_the_contexts_own_model`); a snapshot that holds
  two is read (`A_snapshot_that_holds_two_overloads_is_read`). Two spellings of one type in a
  signature are the contributor's to make one (#446), and two of a schema that the dialect does
  not decide are `SK1002`, as for any name
  (`Two_schemas_that_differ_in_case_alone_are_SK1002_on_a_dialect_that_does_not_decide`).
  `FindDeclaration` on the model finds by the schema as written, and says so.
- **The annotation's name is reserved on the model, as it is on an entity type** (decided
  2026-12-21 with #443). Every annotation of the model named `CodoMetis:{X}:{Y}`, three parts,
  is a declaration, whoever wrote it and whatever it holds: counted only when its owner is
  registered or its value parses, a damaged declaration, and one whose owner's package was
  taken off the context, would be passed over. `DeclarationCodec.OwnerOf` reads the name alone.
  `An_annotation_of_the_model_named_like_a_declaration_is_one_whoever_wrote_it` holds it, with
  names that are near the form (two parts, as the stamp has, four, an empty third, another
  prefix) and the form itself on a property, which nothing reads, as the control.
- **`Declare` never replaces.** A key that is taken, on the entity type or earlier in the same call,
  throws before anything is stored. `Redeclare` is the only replacing path. Do not add an
  "or update" overload: the draft's identity lost a unique index that way without an error.
- **The kernel computes the key.** A declaration writes its properties through `SchemaJsonWriter`
  and marks what does not change the object with `writer.Operational`; the identity is the same
  call without that part. A named declaration's key is over its kind and its name as written:
  nothing folds a name, for any provider (#395, decided 2026-12-04 with #200), and
  `FindDeclaration` and the refusal of a repeated name compare by code point. No database is
  known where a declaration is written, so "the same declaration" is decided there and "the
  same name in the database" at the diff, by the dialect (#396). No declaration says how its
  names compare, and none may again: `Names_are_compared_as_they_are_written`.
- **A string is written by `CanonicalJson`, never by a runtime encoder.** The encoders of
  `System.Text.Encodings.Web` escape what their runtime's Unicode tables do not know, so their text,
  and a key hashed over it, moves with the runtime (22 characters between .NET 9 and 10). The rule
  escapes `"`, `\`, everything below U+0020, and U+0085, U+2028 and U+2029, which EF Core writes
  unescaped into the snapshot's string literal, where they end the line. Property names are ASCII
  letters, digits and `_`, since a name cannot be written raw.
- **Nothing is omitted but a null, and the reader has no default.** There is no writer method that
  drops a `false` or a zero and none may be added; a reader method either requires its property or
  returns null. `DeclarationCodecTests` holds it for every writer method by reflection, so it stays
  true of one added later.
- **A property nothing read, a property stored twice, an unknown `v`, a reader that loses the name
  or the epoch: each is refused.** They are all the same failure, a declaration that comes out of a snapshot as another one.
- **Features ship without the experimental mark** (decided 2026-11-12). What a consumer calls to
  declare, read and amend carries no `SK9001`: a provider's entry points, `GetDeclarations`,
  `FindDeclaration`, `Redeclare`. The contract other packages implement keeps it, in
  `11.0.0` too (#495, decided 2026-12-21 in place of a freeze at `rc.1`; no release is named for
  the freeze), and so does `Declare`, which only a contributor's package calls. What is stored,
  an annotation's name and a diagnostic's id are final from `11.0.0` all the same. `ConsumerCompileTests` compiles
  a consumer's code against the shipped assemblies with nothing suppressed; every other test
  project opts in and would not notice. **A mark on a static class does not reach its extension
  methods called as extensions:** the compiler reports a marked type where it is written, and
  `entity.Declare(…)` does not write the class. Mark the method.
- **`SchemaDiagnostic` and `SchemaValidationException` carry no mark either:** a consumer catches
  and reads them. A diagnostic's id is permanent once it ships; `SK1001` is a name collision,
  and `SK1002` two names that may be one (#396, below). A package's own findings have a range
  of the package's own, `SK3xxx` for SQL Server's and `SK4xxx` for PostgreSQL's (#44, with
  `Check` below).
- **What the kernel refuses of the context's own model is a finding with an id, and every one
  arrives at once** (#44, the list confirmed by the maintainer on 2026-12-22;
  `Diagnostics/ModelFindings.cs`). One id for one thing a consumer does about it, not one for
  each message: `SK1003` `DeclaredTwice` (take one out), `SK1004` `OneNameForTwoObjects` (rename
  one), `SK1005` `MissingDependency` (add what is needed to the model, a declared object and one
  of EF Core's alike, one finding for each missing thing), `SK1006` `NoCreationOrder` (a circle,
  or a need of what is created later), `SK1007` `BelongsToBaseType` (declare it on the base
  type, for #82 and #191 alike), `SK1008` `NoSingleTable` (the mapping: no table, or none of a
  split entity's), `SK1009` `LegacyAnnotation` (5.x's format in the model). The ids, the kinds'
  names and the names of the `Details` are permanent once shipped, and `ModelFindingTests`
  writes them out. SchemaKit alone makes these kinds, through an internal constructor, since a
  message says more than the properties do; a detail with several values joins them with `; `.
  They have no `wayOut` (#653): it is in the message.
- **One thing has one name and one format in the details of every kind** (#653, decided by the
  maintainer on 2026-12-25; the list is in `SchemaDiagnostic`'s documentation and in
  CONTRIBUTING.md): `object` is always the kernel's `Description`, `Pg.Index btree 's.ix' on Shop.Cust`,
  and never `index`; `table` has the schema the model states; `property` is a path of the model,
  `column` and `member` a column's name and the JSON names below it; `storeType` is a type and
  nothing else; `entityType` and `baseType` are an entity type's full name, below; `reason` says
  nothing to do, which is `wayOut`'s. A package's kind about one object
  has `table object … wayOut`, as parameters and as details. `FindingWordsTests` of the kernel and
  both packages holds a real finding of every kind to it, from the rows of the tables of refusals
  and of ways out, as they are and in a default schema: a kind without a row fails there. That a
  `reason` names no way out is held twice: by the list of verbs of `WaysOut`, and by the findings
  themselves, none of whose reasons holds a `wayOut` of any kind, a sentence of one or the beginning
  of one, since a verb the list lacks (`Filter`) passed the first. A `wayOut` tells its reader to do
  something, by the same list, but for one a package's test names with its text: the forms a filter
  of SQL Server takes (`WhatAFilterTakes`), which is all there is to say where a form is the reason;
  an exception no finding needs any more fails. What a finding lists or shows, its `usedBy` and its
  `statement`, is in its message too.
- **`SK1007`, `SK1008`, `SK1009` and `SK1011` name an entity type by `IReadOnlyTypeBase.Name`** (#675,
  decided by the maintainer on 2026-12-25), in `entityType`, in `SK1007`'s `baseType` and in the
  message, never by `ShortName()`: two entity types can share that. It is EF Core's own text for
  every shape, taken from the context's own model
  (`The_full_name_is_EF_Cores_for_every_shape_of_an_entity_type`): the compiled snapshot has the same
  for each but an owned type, `Depot.Home#Address`, whose class it writes out in full. And
  `A_finding_names_an_entity_type_by_its_full_name` has every way to one of the four on two entity
  types of one short name: a new way gets its row there. A refusal of the four that a snapshot meets
  has no finding and is thrown with the same text.
- **A description names its entity type by that name too** (#676, decided by the maintainer the same
  day), `DeclaredObject.Place`: `Pg.Exclusion gist 'ex' on Shop.Account`, so it is under `object`,
  `first`, `second`, `usedBy`, `neededBy` and `objects` of every package's kinds and in
  `CheckedObject.Description`. A list is distinct by that text (`Descriptions`): two objects of one
  name on two entity types of one short name are two entries
  (`Two_entity_types_of_one_short_name_are_two_in_every_list_of_objects`), and a declaration that
  lands in several tables is one (`A_declaration_in_several_tables_is_one_in_a_list_of_objects`).
  **The stamp of a statement outside a transaction is no description** and keeps the short name
  (`SchemaOperationPlanner.Subject`): it is written into consumers' migrations. So do the messages
  that name an entity type in words of their own, by `ShortName()`.
- **What stays an exception without an id** (the same list, on #44): the wiring's checks, an owner
  without a contributor among them; what is refused where a declaration is written; a stored
  value edited by hand; the resolver's, a dialect's and a contributor's checks in `Resolve`,
  which are thrown one at a time and ahead of the findings, since such a declaration has no
  object to compare; what a snapshot holds and cannot be read; and every refusal of a migration,
  which is about the way and not the model. `SchemaValidationException` derives from
  `InvalidOperationException`, so a `catch` of that goes on working; a test that asks for the
  exact type tells a finding from the rest.
- **No finding is a consequence of another** (`DeclaredObjects.RequireSound`). The second of an
  `SK1003` pair is left out of everything after it
  (`One_object_declared_twice_is_one_finding`). An `SK1004` pair is not compared by its name
  again, and neither of the two stands for what the other needs, or a function that calls itself
  and has an overload would be a circle (`Two_of_one_name_that_call_themselves_are_no_circle`). A
  declaration refused in reading (`SK1007` to `SK1009`) is no object, and `DeclaredModel.LeftOut`
  has its owner: what needs an object of that owner is not said to miss it, a needed schema is
  not asked for, and that owner's `Check` is not asked, being promised every object
  (`What_was_refused_in_reading_is_not_missed_a_second_time`). `SK1006` names a circle's members
  alone and not what waits for one (`Each_circle_is_a_finding_with_its_members_alone`). A new
  refusal of the own model is added to `RequireSound` as a finding, with what it makes
  meaningless left out.
  `SchemaDiagnostic` is an open base type, not a closed union (#317, decided 2026-11-30): a kind
  added after 11.0.0 must not break a consumer's switch, so every kind has `Id`, `Message` and
  `Details` (its values by name, permanent like the id) on the base, and derives through the
  protected constructor that takes its id. The kinds hold text only, so they expose nothing of
  the marked contract (`SchemaDiagnosticTests`).
- **`KeyTarget`, `Predicate` and `ValueList<T>` are what a declaration is made of, and carry no
  experimental mark:** a consumer writes them and reads them back. `KeyTarget.Of` and
  `Predicate.Of` are the translator's only public entry points, **and they are the contract's,
  marked on the method** (#132): a lambda becomes one provider's SQL, so they take that provider's
  `SqlSpelling`, which its package passes. A consumer writes a lambda into the provider's factory
  (`pg.Equal(…)`, `where:`, `PgSchema.Where<T>(…)` for a condition several types share) and never
  names a spelling. The kernel holds no spelling (#184): `SqlSpelling` is abstract, and a
  package derives its own. `PublicSurfaceTests` holds that nothing public in the kernel takes a
  lambda without a spelling, that the kernel has no spelling of its own, and that no public
  name of it names a provider. A lambda that is one property is a
  `Column`, anything else a `Template`; the two are rendered and named differently.
  `Predicate.And` takes for a conjunct only what it wrote itself, `(…) AND (other)` with the
  first parenthesis closing right before the `AND`: `{A} OR {B} AND ({C})` ends the same way and
  is no conjunction (#83). SQL written by hand is never taken for it, being another kind of segment.
- **SQL in a declaration is a `SqlTemplate`: segments, stored as they are** (#178, the first slice
  of #114). A string in the stored list is text a package wrote, which names no column;
  `{"col":…}` is a column by its property path; `{"raw":…}` is SQL written by hand, which makes
  the object read the whole table, also beside a column. A literal is package text.
  `DeclarationCodecTests` holds the form verbatim, and every other shape is refused. The template
  is unmarked and shows no SQL string; what makes one (`SqlTemplate.FromPlaceholders`, `Raw`, `Of`)
  and its `Segments` are the contract's, marked on the member. `{Path}` is looked for once, where
  a package turns its own text or a 5.x filter into segments, never in what is stored.
- **`v` is 3.** A `v` of 2 is `11.0.0-preview.1`'s, SQL as one string, and is refused with a
  message that says to scaffold again: what a string leaves out cannot be read back (#9).
- **A declaration with a lambda is held as it was written until its model is finalized** (#179,
  the second slice of #114; measured first in spike F). `SqlTemplate.IsBound` says which state a
  template is in; unbound it compares by its lambda's tree, is added to with `And`, shows the
  lambda in `ToString()` and refuses `Segments`. `UnboundLambda.Of` makes every value the lambda
  reads from outside a constant, at the call: left in the tree, a local would be read when the
  model is finalized. An object of a class is copied field by field there (#231): the constant
  held its reference, and a value object changed in place before the model was finalized was
  written as it was then
  (`A_captured_object_changed_in_place_is_read_where_the_declaration_is_written`). The entity type holds the declaration itself as the annotation's value:
  under its final key when it has a name, and otherwise under `CodoMetis:{Owner}:~{number}`,
  numbered in the order written, which no stored key can be.
- **`SchemaKitBindingConvention` binds, last among the finalizing conventions.** It writes each
  held declaration with a writer that makes segments of its lambdas, and stores key and value as
  for any other. The contributor's `Write` is all it needs, so the contract has no member for
  binding. A finalized model, its runtime model, a snapshot and a compiled model hold text
  alone, and a snapshot's model is finalized without the convention.
- **What a convention behind the binding declares or changes with a lambda is refused, at its own
  call** (#600, decided by the maintainer on 2026-12-23). A finalizing convention added in
  `ConfigureConventions` runs behind SchemaKit's. `Declare` refuses a declaration with a lambda
  there (`DeclaredAfterBinding`), and `Redeclare` one that gets a lambda or was bound from one,
  whatever is changed of it (`RedeclaredAfterBinding`); until then the first failed every diff and
  the second was blamed on a column nobody changed. What has no lambda may be declared and changed
  there, and a loop that hands a declaration back as it is changes nothing. Both messages name
  the loop at the end of `OnModelCreating` and no convention that runs when an entity type is added:
  that one can declare with a lambda, but only through an `EntityTypeBuilder` it has to make, which is
  EF1001, not for an entity type a late convention adds, and it finds nothing to change
  (`LateConventionTests`, `Where_an_entity_type_is_added_there_is_nothing_to_change_yet`). Binding what such a convention
  leaves is not built and can be added in 11.x.
- **A lambda is bound only on an entity type that is what its parameter is** (#452,
  `LambdaParameters`, decided by the maintainer on 2026-12-21). Every member a lambda reads
  is resolved on the entity type the declaration is on, by its name, so a condition written
  for `Journal` and put on `Ledger` was bound to `Ledger`'s property of the same name. The
  parameter has to be the entity type, a base type, an interface it implements or `object`
  (a convention's condition of #249), and anything else is refused with the lambda and both
  types named. It is asked in `DeclarationBinder.Bind`, for a condition and for a key that is
  an expression, on every provider and every route, the unchecked ones included: those leave
  a path's names unchecked, not whose lambda it is. The second binding of
  `SchemaKitBindingCheckConvention` goes through the same method. A key or a column that is
  one property is a path from where it is written and has no lambda left to ask. A snapshot
  holds no lambda. `LambdaParameterTests` of the second provider holds the rule on SQL Server
  and SQLite through the public contract, beside each package's route-by-route test.
- **The refusal of a repeated declaration has two moments.** At the call: a name that is taken,
  bound or not, and a declaration without a name that equals one already held, lambda trees
  included. When the model is finalized: two that were written differently and are one key once
  they are SQL, named in the order written, against each other or against one stored already.
- **`GetDeclarations`, `FindDeclaration` and `Redeclare` work in both states.** Before the model
  is finalized they hand out the declarations as written; `Redeclare` keeps a held declaration's
  place. `DeclarationCodec.Key` and `Value` take what binds a lambda, and without it refuse a
  declaration that is not bound.
- **Nothing in the contract binds a lambda without a model.** A package's test of what a lambda
  is spelled as declares it on a model and reads it from the finalized one, as
  `Harness/Bound.cs` of the second provider's tests does.
- **A contributor checks the context's own model as a whole, through `Check`** (#400, #411,
  decided by the maintainer on 2026-12-21). Abstract on both base classes, like `Plan` and
  `ImpactOf`: a contributor with nothing to check answers an empty list and says so. It is
  handed a `SchemaCheck<TDeclaration, TDescriptor>`, a value the kernel makes: every object of
  its owner the model lands (`CheckedObject`: the declaration as stored, the descriptor, the
  relational `ITable` it landed on or none for an object of the model, and the words a
  finding names it by), and the relational model, which has EF Core's own keys, indexes and
  columns with the provider's annotations. Asked once for each contributor that has an object,
  inside `DeclaredObjects.RequireSound`: so by the planner of the
  context's own model on either side of a diff, and by the verifier, never of a snapshot
  (`ModelCheckTests`, on the three providers with the sample contract). Its findings arrive
  in the one `SchemaValidationException` behind the kernel's `SK1001` and `SK1002`. It is not
  asked when a declaration of its owner was refused in reading (#44). There is no
  member at finalization; one can be added later. The second provider's SQL Server
  contributor uses it for a filter on a computed column, through the public contract alone
  (`A_filter_on_a_computed_column_is_refused_by_the_contributors_own_check`).
- **A package's finding is a kind of `SchemaDiagnostic` of its own, with an id of the
  package's own block** (#44, decided by the maintainer on 2026-12-21). A thousand for each
  package of this repository: `SK1xxx` the kernel's findings, `SK2xxx` the analyzer's,
  `SK3xxx` the SQL Server package's (`SK3001` a second clustered index, `SK3002` a filter the
  server takes in no form, `SK3003` a key of a type it takes for none, `SK3007` a carried column
  of such a type, `SK3006` a character no migration of EF Core's carries, `SK3008` an option a column of the table rules out, `SecondClusteredIndex`, `FilterNotTaken`,
  `KeyNotTaken`, `CarriedColumnNotTaken`, `CharacterNotCarried` and `OptionNotTaken`, public and unmarked),
  `SK4xxx` the PostgreSQL package's (`SK4001` a line break inside a quote
  nothing writes otherwise, `LineBreakInQuotes`, #514, `SK4006` a key of a type the server does not take there, `ColumnTypeNotTaken`, and `SK4007` a
  virtual column under an index, `VirtualColumnNotTaken`, #560), `SK5xxx` to `SK8xxx` for later packages here, and
  `SK9001` the contract's experimental mark. A package outside the repository uses a prefix of
  its own and never `SK`. Which package has which block is a convention the kernel cannot
  check without naming a provider, so it is written in `SchemaDiagnostic`'s documentation and
  here, and each package holds its own kinds to its block in its tests
  (`Each_finding_of_the_package_has_an_id_of_its_own_block`). Each package's kinds, their
  properties and the names of their `Details` are written out as text in one table of its wiring
  tests (`Every_kind_of_finding_is_the_one_written_out`): a name changes there or nowhere. The
  base class refuses a null
  answer, a null finding and an id in the kernel's blocks, in any case, with the contributor
  named (`A_finding_under_an_id_of_SchemaKits_own_is_refused`); an empty or blank id cannot be
  made, since the base type's constructor refuses it.
- **`Plan` and `ImpactOf` are abstract on the base class.** No optional hook, no default answer.
  Two members have a default, `MayNeedItself` and `OrderOf` (#406, decided by the maintainer on
  2026-12-21), and the test for a third is theirs: the contributor that never heard of it writes
  a migration that is as right as before. `ImpactOf` left out is an object lost without a word;
  `OrderOf` left out is an index the database builds twice, and `MayNeedItself` left out a
  refusal.
  The base class refuses an `InPlace` with no statement and statements beside another answer.
  A table of measured answers is a provider package's own, read by its contributors' `ImpactOf`
  (decided 2026-11-25 with #117); the kernel has none and no default for a cell.
- **A column dependency says how the column is read, and an altered column what was altered**
  (#117). `Dependency.Column` has a `ColumnRole`: the resolver says `Key` for a column by itself
  and `Expression` for one in a template, and `SqlFragment.As` says `Condition` and `Included`
  where a contributor puts a fragment. Read in two ways, a column is two dependencies.
  `BaseChange.ColumnAltered` has a `ColumnAlteration`, read from the operation's two sides: the
  type (a length is part of it), a column that takes NULL from now on (`BecomesNullable`) or has
  to have a value from now on (`BecomesRequired`), the default, the collation, and `Other`. A
  fragment still compares by its text alone.
- **The nullability says which way it went, and `Other` stands beside the other flags** (#402,
  #408, decided by the maintainer on 2026-12-21). SQL Server takes the one way under an index and
  refuses the other. And whatever the list has no flag for (an annotation, the comment, a row
  version, a computation) sets `Other` also where a listed flag is set: said as a default alone,
  a change of SQL Server's `SPARSE` with a default was answered by the default's row, and the
  server refused the migration. One rule for every provider, whose cost is a rebuild for a
  default beside a comment. The name of a default's constraint is `Other` too, on purpose: SQL
  Server's generator writes an `ALTER COLUMN` for it, which a filter does not stand. EF Core
  gives a column that becomes required a default for its rows, so that change mostly says
  `Default` as well. `Nothing_an_operation_says_of_a_column_is_passed_over` reads the
  properties from EF Core's type and fails for one `BaseChanges.Altered` does not compare; an
  array, as a default of `byte[]` is, is compared by what it holds. Not taken: both sides of the
  column on the change, and a rule per annotation in a dialect's `EffectOf`.
- **A descriptor that names itself among its dependencies is refused by the base class** (#319),
  where `Resolve` answers, unless the contributor overrides `MayNeedItself`, as one for a
  recursive function does. The kernel's order and its check that a dependency is declared pass
  over an object's own name; which kinds may need themselves is the contributor's to say, not
  the kernel's (`A_descriptor_that_needs_itself_is_refused_unless_the_contributor_allows_it`).
- **A descriptor's scope and name agree on the schema, or the base class refuses it** (#312),
  where `Resolve` answers, with the contributor named: the name carries the scope's schema for
  `SchemaScope.Schema`, none or the table's for `SchemaScope.Table`, none for
  `SchemaScope.Database`. The kernel names an object by its name alone (the verifier's report,
  the stamp of a statement outside a transaction) and matches a dependency by scope and name
  together (`A_descriptor_whose_scope_and_name_disagree_on_the_schema_is_refused`).
- **A contributor derives from `SchemaContributor<,>` or `ModelSchemaContributor<,>`.** The
  interface is what the kernel calls, not what a package implements: `AddSchemaContributor` and
  the registry both refuse a class that implements it directly, since the base class is where an
  answer is checked.
- **The unions are closed for the major.** `ContractValueTests` lists every case; adding one is a
  decision to take with the maintainer, since it breaks every exhaustive switch of a contributor.
- **A `LegacyDeclarationReader<TDeclaration>` reads an earlier package's annotation into
  declarations** (`AddLegacyDeclarationReader`, marked like the rest of the contract). It
  translates and decides nothing: what the old format could say and the declaration cannot is
  thrown, never left out. It takes no dialect, since it runs before anything is resolved.
- **A `LegacyPropertyDeclarationReader<TDeclaration>` reads an annotation that sits on a
  property** (#218), as 5.x's marker of an index on a property does. It is asked for every
  property that is declared on the entity type and carries the annotation, the properties of
  its complex types included, and is handed the property's path. Declared on it: a property a
  derived type inherits is read at its base type, or one object would be two
  (`A_property_is_read_where_it_is_declared`). An annotation of a property and one of an
  entity type are two annotations, whatever their names.
- **A `LegacyOperationRewriter` replays an operation of a migration an earlier package
  scaffolded** (`AddLegacyOperationRewriter`, marked like the rest of the contract; #28). It
  names every annotation it replays (`Annotations`, #311), is asked for an operation that
  carries one of them, and what it returns is generated in that operation's place. The base
  class refuses an answer that is empty or still carries one of the rewriter's annotations,
  since either is an object the database does not get
  (`An_answer_that_still_carries_the_annotation_is_refused`, also where the operation that
  carries it stands behind a statement in the answer). A statement it writes with the
  transaction suppressed is stamped as SchemaKit's own are, so `StatementStamp.RequireCarried`
  asks the dialect about it. It takes no model and no dialect. `LegacyOperationRewriterTests`
  holds the rules of #288 and #311 and an answer that still carries an annotation on the
  three providers; `An_answer_that_is_nothing_is_refused` and
  `The_same_rewriter_added_twice_is_one` run on Npgsql alone.
- **A rewriter leaves the operation's annotations as they came, every one and not its own
  alone** (#288, #311). A migration's operations are compiled code, generated from again each
  time. With an annotation of the rewriter's taken off, the next `Generate` of the same
  operation was the provider's alone
  (`An_operation_whose_annotation_a_rewriter_took_off_is_refused_the_second_time_too`, and for
  the second of two
  `A_rewriter_that_takes_its_second_annotation_off_the_operation_is_refused_and_the_annotation_is_put_back`);
  with any other taken off, given another value or added, the operation was read the next
  time as the rewriter left it. The base class takes the annotations as names and values
  before the rewriter is asked, and afterwards puts back each one that is missing, has
  another value or was added, also when the rewriter threw, and refuses the rewriter
  (`A_rewriter_that_changes_an_annotation_of_the_operation_is_refused_and_the_annotations_are_put_back`).
  Not held: a value changed in place, an array or a list, which is the object it was to
  `Equals`, and anything of the operation that is no annotation, its name or its columns
  (`A_property_of_the_operation_a_rewriter_changes_is_not_put_back`, a record). The
  provider's generators set no annotation on an operation while they generate, measured once
  for eight kinds of operation on the three providers, and the check is around the rewriter
  alone.
- **A rewriter names every annotation it replays, and an operation has one rewriter** (#311,
  decided 2026-12-21). `Annotations` is the one member that says it, a list, abstract like
  `Rewrite`: the contract has no optional hook, and a member for one annotation beside the
  list could disagree with it. A rewriter for one annotation is as long as it was,
  `=> [IndexParts]`. The list is asked once for a rewriter
  (`A_rewriters_annotations_are_asked_once`), and one that names nothing is refused
  (`A_rewriter_that_names_no_annotation_is_refused`). Two rewriter classes that name one
  annotation are refused when the first migration is generated, also where one of them names
  more (`Two_rewriters_that_name_one_annotation_among_others_are_refused`). An operation that
  carries annotations of two registered rewriters is refused where it is met, with both
  named, whether the kernel knows the annotations or not. The first annotation the operation
  holds decided until then, which is the one whose name sorts first: which package wrote the
  database was the spelling of two names, and the other package's rewriter was passed over
  without a word
  (`Two_rewriters_that_each_name_one_annotation_of_a_temporal_foreign_key_are_refused_with_both_named`,
  whose rows have each package's annotation the first by name and each package registered
  first, and `An_operation_with_annotations_of_two_rewriters_is_refused_with_both_named`).
  So the operation of 5.x with two annotations has one rewriter that names both
  (`One_rewriter_that_names_both_annotations_of_a_temporal_foreign_key_replays_it`). It is
  asked for an operation that carries one of them alone too, and which of them make the
  object the earlier package wrote is the rewriter's to say
  (`A_rewriter_that_names_two_annotations_is_asked_for_an_operation_with_one_of_them`).
- **An annotation of 5.x's list that the answering rewriter does not name is refused before
  the operation is replaced** (`LegacyFormats.RequireReplayable`, #288, #311): the guard after
  the rewriters reads the list they hand back and never met it
  (`A_rewriter_for_one_annotation_of_a_temporal_foreign_key_has_not_replayed_the_other`,
  `An_annotation_of_5x_beside_the_two_a_rewriter_names_is_refused_before_the_operation_is_replaced`).
  One that another rewriter names is the refusal above; what is met there nobody names.
- **An answer is generated as it is, and never handed to the rewriters again** (#453): an
  operation of the answer that carries an annotation another registered rewriter names is
  refused, with both rewriters named
  (`An_answer_that_carries_an_annotation_another_rewriter_names_is_refused_with_both_named`).
  Passed on, the provider wrote a plain `CREATE INDEX` and the other rewriter was never asked;
  replayed a second time, the answer would be an order of rewriters nobody declared. The
  rewriter's own annotations on its answer are its base class's to refuse, and are refused
  first. Both read the operations the answer's operations hold too, below.
- **An operation inside another is asked as one in the migration's list is** (#454). A
  `CreateTableOperation` holds its key, its columns and its constraints, and an alter its old
  state; read off the list alone, a foreign key inside a created table that carried
  `CustomTemporal:ForeignKeyDependentPeriod` was written inside `CREATE TABLE` as a plain one.
  `HeldOperations` is the one walk, and every check that reads an operation's annotations asks
  it: `RequireRewritten`, `RequireReplayable`, the base class's refusal of an answer that still
  carries the rewriter's own annotation, and the refusal of #453. `HeldOperationsTests` reads
  the operation types out of EF Core Relational's, Npgsql's, SQL Server's and SQLite's
  assemblies and fails on a property that holds an operation and is not walked; only
  Relational's create of a table and its four alters have one. A rewriter is not asked for an
  operation inside another, which has no place for several operations: one there that carries
  an annotation a registered rewriter names is refused with the rewriter and the place named,
  the rewriter of the operation that holds it included
  (`An_operation_inside_another_with_a_rewriters_annotation_is_refused_and_the_rewriter_is_not_asked`),
  and one that carries an annotation of 5.x's list is refused before the operation that holds
  it is replaced, whoever names it
  (`An_annotation_of_5x_inside_an_operation_a_rewriter_replaces_is_refused_before_it_is_replaced`).
  5.x put what it stamped in the migration's list, so no migration of the fixtures is refused
  (`Every_migration_5x_scaffolded_holds_what_it_stamped_in_its_list_and_is_generated`). The
  base class's putting back of the asked operation's annotations reads that operation alone.
- **One annotation has one reader, as one owner has one contributor** (#108). Two reader classes
  for one annotation each read the same objects out of a snapshot: one copy pairs with the model's
  declaration and the other is dropped by the migration, while the model still declares it. The
  planner refuses the pair at the first diff, naming both. Not the registration: a reader says
  its annotation only once it is made.
- **`SchemaContributorRegistry` is a diff-time service.** A contributor may take the dialect, which
  reads the design-time model, so the registry must never be a constructor parameter of the differ
  or the generator.

## The planner

`src/CodoMetis.EFCore.SchemaKit/Migrations/Internal/SchemaOperationPlanner.cs`
(`design/schemakit-core-plan.md`, sections 3.6 and 3.7; #24 lists what is still missing).

- **Both models are read the same way,** each declaration through its contributor and the
  kernel's resolver. Equal descriptors of one contributor are one object and produce nothing; that
  is what makes a model against its own snapshot an empty diff. Nothing compares SQL text.
- **Matching is exact, then by kind, scope and name, then by equality but for the name.** A pair
  is the contributor's to plan; what is left is drops and creates.
- **One migration is one list** (#115, slice C, decided by the maintainer on 2026-12-21): EF
  Core's operations, each the object it was and in its order
  (`EF_Cores_operations_are_the_same_objects_in_the_same_order`), with SchemaKit's among them. A
  plan that adds nothing is EF Core's own list (`A_plan_that_adds_nothing_is_the_inner_list_itself`).
  What is attached to a table is dropped ahead of them all, and changed in place and then created
  behind them all, by placement.
- **What tables are made of (`BeforeTables`) is created, and then changed, at one point:** ahead of
  the first table EF Core creates and the first column it adds or alters, and behind them all
  where it does none of that. EF Core's differ has everything such an object can need ahead of
  that point: the schemas, the moved and the new sequences, and the change of the database, which
  creates the extensions a model declares
  (`EF_Cores_differ_puts_what_a_type_can_need_ahead_of_what_uses_it`, measured on Npgsql and SQL
  Server; it fails when EF Core sorts otherwise). A differ of another package's that leaves no
  such point is refused by name. #318's refusal went with it. It is never rebuilt.
- **It is dropped last, and ahead of a sequence it needs where EF Core drops that**
  (`One_that_needs_a_sequence_is_dropped_ahead_of_it`), with what needs it ahead of it. EF Core
  drops a sequence behind the tables and columns it drops and alters, so nothing uses the object
  there. **A refusal of a Down is a refusal of its Up:** EF Core scaffolds both together. The
  design had this one refused by name, and with that a migration that brings an object and its
  sequence together could not be scaffolded.
- **The schema of a declared object is ensured by the migration, with EF Core's own operation**
  (`EnsureSchemaOperation`), at the same point: a schema of the target that the source has nothing
  in, no table, no sequence and no declared object, and that EF Core ensures not itself
  (`The_schema_of_a_declared_object_is_ensured_where_nothing_was_in_it`,
  `No_schema_is_ensured_that_is_there`). None for the dialect's `DefaultSchema`, and none is ever
  dropped. It is EF Core's rule for a table applied to what is declared. An object that needs the
  schema (#383) has it.
- **A contributor orders its own objects, by `OrderOf`** (#406): behind the placement and what an
  object needs, and ahead of the model's order. `PlanOrder` puts them in the places the
  contributor's objects have, so no other contributor's object moves for a number that says
  nothing about it (`A_contributor_orders_its_own_objects_and_no_others`).
- **Within a phase, what an object needs decides** (#195, slice B of #115): a create comes after
  the creates of what its `Dependency.SchemaObject`s name, and a drop before their drops, whatever
  the placement and the model's order say. The model's order is the order of the stored keys, not
  the one written. A circle is refused with its members named, and so is an object created
  before the tables that needs one created after them (`SK1006` in the context's own model). Which object is needed is its owner, its
  scope and its name together, as its descriptor says them.
- **A dependency on an object the model does not declare is refused, in the context's own model
  only, on either side of the diff.** A snapshot that holds one is read: it describes a database
  that exists. The planner asks `DeclaredObjects.RequireSound` of the context's own model
  wherever it stands (#289): the names, the dependencies (`SK1005`), and that the whole model can
  be created in an order, by the phases and the needs the creates are ordered by. Asked of
  the target alone, Down dropped an object whose model Up refused
  (`A_dependency_on_an_object_the_model_does_not_declare_is_refused_whichever_side_the_model_is_on`,
  `A_type_that_needs_a_routine_is_refused_as_the_source_of_a_diff_too`).
- **One order, one answer to which tables an object is on** (#341): `PlanOrder` splits and sorts
  the creates and the drops for the planner, `DeclaredObjects.RequireSound` asks the context's
  own model for the same two phases and needs, and
  `BaseChanges.TablesOf` (the table scope and every table read) answers for `Touching`, the
  refusal of an operation the provider does not write and SQLite's rebuild refusal
  (`An_object_is_on_the_table_it_is_scoped_to_and_on_every_table_it_reads`). A claim or an object that
  names no schema is in `NameClaims.DefaultSchemaOf`: the model's default schema, then the
  dialect's, for the claims and for the schemas a migration ensures alike, as decided by the maintainer
  (`A_claim_without_a_schema_is_in_the_models_default_schema`).
- **What this does not do:** an object of EF Core's that needs a declared one, a check constraint
  or a default that calls a declared function, has no place of its own: what is attached to
  tables is created behind every operation of EF Core's.
- **An object that stays while a declared object it needs does not is refused** (#384,
  `StaleDependentTests`; the rebuild of such an object is 11.x's). An object stays when it is
  on both sides and neither dropped nor created, a change in place included: nothing orders it
  around what it needs. Asked after `KeepInPlace`, of both sides' edges, by
  `DeclaredObjects.Is`: what it needs as the database has it (`Before`) must not be dropped,
  whether created again or not, nor `Lost`; what it needs afterwards must not be created after
  the tables, since a change in place runs ahead of those creates. One created before the
  tables is there when the change runs, and is not refused
  (`A_need_that_appears_is_refused_only_on_what_is_created_after_the_tables`), and the mirror:
  one dropped after the tables, and not lost, that the object no longer needs afterwards is
  given up by the change before the drop runs
  (`A_need_given_up_on_what_is_dropped_after_the_tables_is_refused_only_where_the_target_still_names_it`). A change in
  place of what is needed, a rename included, keeps it: an object that names it differs with
  the name, and its own contributor is asked
  (`A_rename_in_place_of_what_is_needed_is_not_refused`). What needs an object refused here is
  refused with it, to any depth, every one in one message
  (`What_needs_an_object_that_stays_over_one_that_is_rebuilt_is_refused_with_it`). Both ways of
  a diff and in a snapshot alike: it is about the plan, not one model. The way out is two
  migrations, the objects that stay taken out with the change and then declared again
  (`The_way_out_is_two_migrations`). An `InvalidOperationException` without an id, as every
  refusal of a migration is (#44).
- **A rename in place whose name is held when it runs is a rebuild** (`KeepInPlace`, #99). A
  change in place runs after EF Core's operations: an index EF Core creates under the name a
  constraint gives up fails with 42P07. Both names are compared, through `NameClaims`, with what
  holds a name at that moment: EF Core's objects as the target has them, the declared objects as
  EF Core's operations leave them but for those dropped before or lost, and the earlier changes in
  place under their new names. A name EF Core gives up is free by then, and the server agrees. The
  contributor's statements go into a builder of their own and reach the migration only if the
  change stays in place. It is a point fix, and it stays one: the ledger of names over the one
  list was left out of #115 on purpose (decided by the maintainer on 2026-12-21, against
  2026-11-25). Its answers are the ones given here but for one, a rename of what tables are made
  of whose old name EF Core takes behind it, which is refused by name though it could run. It
  comes with the first object that needs it.
- **One object declared twice on a side of a diff is refused** (#337,
  `DeclaredObjects.EachOnce`): two declarations of one contributor with equal
  descriptors in one table. In the context's own model, which two without a name can bring, it is
  `SK1003`; a snapshot can hold it after a
  merge that kept two branches' declarations of one index under two keys, and the planner
  paired one copy and dropped the other (`A_snapshot_that_holds_one_object_twice_is_refused_both_ways`).
  Of the model the context's own model can hold the pair, and a snapshot's is read as the one
  object (#445, with the declarations above).
- **What an earlier package declared is not dropped with nothing in its place until the model says
  so** (#479, `LegacyDrops`, decided by the maintainer on 2026-12-22). The consumer has to delete
  5.x's call with 5.x, so a replacement that was forgotten and an object that is meant to go are
  one diff. In its place is something of its name on its table: declared here, whatever its owner,
  or an index or a key of EF Core's, compared by code point. Not over its columns: a forgotten
  unique index beside a native index that was there all along would pass
  (`One_forgotten_beside_a_native_index_over_its_columns_is_refused`). The way out is
  `entityTypeBuilder.AcknowledgeLegacyDrop("name", …)`, the kernel's and unmarked, and the message
  prints the line for every such object at once. An `InvalidOperationException` without an id: the
  model is one the database can hold (#44).
- **That line names the class by its full name as C# writes it, always** (#680, decided by the
  coordinating session on 2026-12-26), `modelBuilder.Entity<global::Shop.Outer.Nested>()`: by its
  short name two entity types of one short name had one line twice, and it compiled for neither
  (`Two_entity_types_of_one_short_name_have_a_line_each`). It is written from the CLR type
  (`CSharpTypeName`) and not from EF Core's `Name`, which begins with a dot for a generic class in no
  namespace. `global::` is in front of it and of every named type argument: without it a namespace or
  a class nearer to the paste answers for the first part of the name, once for another class
  (`The_line_names_its_class_wherever_it_is_pasted`). A reserved word has an `@`. A shared type, and
  an entity type only the snapshot has, is `modelBuilder.Entity("…")` by its name as it is.
- **It is asked when the target is the context's own model alone,** of the objects a legacy reader
  read (`DeclaredObject.OfAnEarlierPackage`) that are left over after the three matchings: Down
  creates them, and between two snapshots nobody can confirm
  (`Between_two_snapshots_nothing_is_refused`). `HasPendingModelChanges()` and `Migrate()` ask the
  same diff and throw it. A dropped table takes what is on it along; a dropped column does not
  answer for an object, whose table stays. The table is followed through EF Core's renames by
  itself (`BaseChanges.Forward`), since an object that does not follow a rename keeps the old
  name in its descriptor and its table would look dropped
  (`A_renamed_table_keeps_what_is_on_it`).
- **A table is dropped when an operation drops it, and never because the own model lacks it.** EF
  Core writes nothing for a table that is excluded from migrations in one of the two models, so
  the drop of the object would be the whole migration and the table would stay
  (`A_table_excluded_from_migrations_stays_when_the_model_leaves_it`, and on the servers
  `An_index_on_a_table_excluded_from_migrations_is_not_lost_with_its_entity_type`; the published
  5.6.0 scaffolds an index on such a table). No entity type of the model has the table then, so
  the message names it and says to map it again for one migration. For the same reason an index
  or a key of EF Core's is in an object's place only where neither model excludes the table; what
  is declared here is created there and counts
  (`On_a_table_excluded_from_migrations_only_a_declaration_is_in_its_place`).
- **The acknowledgement is beside the model and never on it,** in a `ConditionalWeakTable` keyed by
  the model being configured, as the owners of the stamp are: no annotation, so nothing of it is in
  a snapshot and nothing of it is a stored form. It is read for an earlier package's object alone,
  so left in the code it lets nothing else go. An entity type speaks for every table a
  declaration on it can land on (`Landings`), both kinds, and for those of the types it owns,
  which have no `EntityTypeBuilder`.
- **The guard is a grid over the fixtures** (`Harness/LegacyDropGrid.cs`, `LegacyDropGridTests` in
  both packages): the `Scaffolded…` folders are read from the disk, and each annotation that
  declares objects is a row, asked Up, Down and as `migrations remove` asks, with nothing in its
  place, confirmed, and with each name left out in turn. Beyond that migration nothing is refused:
  the next one is empty, and an object declared here and taken out later is an ordinary drop. A folder without a model of its tables
  fails, and so does a reader no folder has an annotation for. A test that leaves a 5.x object out
  on purpose confirms the drop: `ConfirmedDrops` follows the lines the message prints. It compiles
  them, with the one `using` the message names, so a shape whose line does not compile fails wherever
  a test meets it (`The_line_names_a_class_of_every_shape_as_CSharp_writes_its_full_name`).
- **A declaration whose owner has no contributor is refused,** on either side, and there is no
  option that ignores one (#22, decided by the maintainer on 2026-12-22 against 2026-11-11). A
  model used on two databases declares inside `if (Database.IsNpgsql())`, which both messages
  say without naming a provider
  (`One_model_with_a_check_of_the_provider_works_on_both`,
  `Without_the_check_the_model_fails_and_the_message_says_it`). An option would add a builder, a
  provider value, an event id and overloads for the same, and can be added later. PostgreSQL's
  snapshot on another provider stays refused, or its declarations would leave it with no drop
  (`The_other_providers_snapshot_is_refused`). That needs `UseSchemaKit()` on the other
  provider's options: without it nothing of SchemaKit's is asked and they do leave it, which the
  README says
  (`Without_SchemaKit_on_the_other_provider_its_snapshot_is_diffed_and_the_declarations_leave_it`).
- **An owner is a prefix and a name, and one without a prefix is reserved** for a declaration
  every provider's package can render (#22, decided 2026-12-03; `DeclarationCodec.IsReserved`).
  It is refused where it declares and at the first diff
  (`An_owner_without_a_prefix_is_reserved`), so that no package has its keys in snapshots when
  the kernel gets such a declaration.
- **A declaration in the place its contributor does not resolve is refused before anything
  resolves it,** on either side, the snapshot too (#444). `Declare` refuses it where it is
  written, so only an edit by hand puts one there: an owner of a `ModelSchemaContributor<,>` on
  an entity type, which read there was resolved in the entity type's table and planned as an
  object of it
  (`A_snapshot_with_a_declaration_of_the_model_on_an_entity_type_is_refused_and_not_resolved`),
  and an owner of a `SchemaContributor<,>` on the model, which has no table
  (`A_snapshot_with_a_declaration_of_a_table_on_the_model_is_refused`). The second is asked
  before the model's declarations are read, and so is an owner without a contributor.
- **Which model is the consumer's is told by reference, never by where it stands in a diff**
  (#98). It is the context's own design-time model (`IsOwn`). EF Core's scaffolder asks for Down
  as `GetDifferences(model, snapshot)` whenever Up is not empty, and `migrations remove` asks
  `HasDifferences` of two snapshots, so "the second argument" is a snapshot as often as not. A
  rule for the consumer's model is asked of that one model on either side; every other model, a
  snapshot or a migration's target model, is only read. A test of such a rule diffs both ways: a
  handover that diffs to nothing never asks for Down, which is how this was missed.
- **An earlier package's annotation is read in every model but the context's own, and refused in
  that one.** Every legacy reader is asked for the entity type's annotation, and what it returns
  is resolved like any declaration; that is how a 5.x snapshot and the model that declares the
  same objects differ in nothing, whichever of the two the diff starts from. In the context's
  own model the annotation is an error, with a reader for it or without one: nothing renders it
  from a model, and beside a declaration of the same object it would be a second one. In a
  snapshot, an annotation of 5.x that declares an object and has no reader (its temporal
  foreign keys, #478, and its indexes, exclusion constraints and temporal constraints on a
  context without the package that reads them) is refused (`LegacyFormats`, #93): passed over, its objects would be created a second
  time or never dropped. This applies to a context that declares nothing as well, since the
  snapshot alone says the objects exist. A reader leaves the guard by being registered.
- **What a declared object needs of EF Core's or the provider's is one case,
  `Dependency.OnBaseObject`** (#383, the shape decided by the maintainer on 2026-12-21): a
  `BaseObject` of a kind, a `SchemaScope` and a name. It is a sequence, a schema or an extension,
  which had a case of its own until then. A kind is a value a package hands out and never text at a call,
  as a `NameClaimKind` is (`A_kind_is_the_value_it_was_made_as`): `BaseObjectKinds` in the
  kernel, `PgBaseObjectKinds` in the PostgreSQL package. A package adds a kind with its dialect's
  answer for it, and no case. **No object that ships needs a sequence or a schema:** the rows are
  measured with objects of the tests' own.
- **The dialect says where it comes from, with three answers** (`ISchemaDialect.SourceOf`): the
  model has it, the dialect ensures it, or nothing brings it. The last is refused in the
  context's own model, on either side of a diff, and by the verifier, since
  `DeclaredObjects.RequireSound` asks it
  (`What_nothing_brings_is_refused_in_the_contexts_own_model_on_either_side`,
  `The_verifier_refuses_such_a_model_as_the_planner_does`); any other model is read
  (`A_snapshot_that_needs_what_nothing_brings_is_read`). A kind the dialect does not know is
  "nothing", never a guess. A schema comes from the model when a table, a view or a sequence is
  in it, or when it is the dialect's `DefaultSchema`.
- **What the dialect ensures is written once and first** (`ISchemaDialect.Ensure`, with the
  target model, ahead of every other statement): what a created object needs, and what an object
  that stays needs now and its source did not, since a column's type change makes the database
  rebuild an index under the new type (#81).
- **EF Core's operations on a sequence are changes, `BaseChange.BaseObjectChanged`,** with the
  object before and after: no after is a drop, another schema a move, the same an alteration or a
  restart. What was altered is not said, so a contributor's cautious answer can be a rebuild that
  was not needed. Measured on EF Core 11.0.0: it renames no sequence and changes no sequence's
  type, but drops one and creates the other, in the second case under one name, and what needs it
  hears of the drop
  (`A_sequence_that_is_dropped_and_created_under_its_name_is_a_dropped_one`). It moves a sequence
  first and names it as the target has it in what follows; the change names it as the source
  has it, as every change names what it is about (#552)
  (`A_sequence_moved_and_altered_reaches_the_object_that_names_it_where_it_was`). It neither
  renames nor drops a schema: one that changes in the model is a new schema and the moves out of
  the old one. A schema left unsaid by an operation is the dialect's `DefaultSchema`, by a
  descriptor its own model's default one.
- **An object that follows a moved sequence is still planned as a changed one** (#493): its
  descriptor names the sequence where the model has it, nothing resolves the source's under EF
  Core's move as a column is, and the contributor's `Plan` sees two sequences. A rebuild there is
  right and was not needed.
- **A declaration on a derived type that shares its table with a base type is refused, in the
  context's own model only** (#82). An object is the table's: declared on a derived type it would
  hold among the sibling types' rows too. A snapshot is read as it is, since one that holds such a
  declaration describes an object that exists; moved to the base type it is the same object and
  the migration is empty, Up and Down. A column only the derived type has is named from the base
  type through the derived type in the path (#85, below with the resolver).
- **A declaration lands on every table `Landings.Of` names** (#118, #187; it replaced the refusal
  of #101). A type has one table, its own, unless it is mapped with TPC: then the declaration is
  one object in its own table and in the table of every type derived from it that has one, as
  an index of EF Core's declared there is. A root without a table has the derived types' alone.
  The function is asked for both sides of a diff and nothing of the copies is stored, so a
  derived type that gets a table gets its copy by the next migration.
- **A copy's name is made by the resolver's `Name`.** A default name has its table in it. A
  stated name stays as it is in the declaring type's own table; in a derived type's table it
  gets `_{table}` behind it when one of the object's claims has a scope wider than the table, a
  schema or the database (#396;
  `A_name_that_is_taken_in_the_whole_database_gets_its_table_behind_it_in_a_copy`), and stays
  as it is otherwise. That is 5.x's rule for a copy. The planner
  resolves a copy once to read its claims and a second time for the name. A contributor that
  names an object without `Name` gives every copy one name, which is refused as `SK1001`. A
  name that is too long is `SK1010`; 5.x's shortening is not ported, and is read out of a snapshot
  alone (`LegacyCopyNames`).
- **A declaration on a split entity lands on the one table that has its columns** (#191). The
  planner resolves it in each of `Landings.Fragments` and takes the table where no path lacks a
  column. The resolver's refusal of such a path carries the path (`MissingColumn`), and only
  that refusal is caught, so a path that names no property still fails as itself. No table: refused, the columns
  are in more than one. More than one table: the declaration reads the key's columns alone, and
  is in the first; with SQL written by hand it is refused, since nothing says which table the
  SQL means. That refusal is of the own model alone (#545): 5.x built such an index in the main
  table, which is the first of `Landings.Fragments`, and its snapshot is read so
  (`What_5x_built_is_dropped_and_built_again`).
- **A member of a JSON document is in the tables its document is mapped to** (#243,
  `GetMappedStoreObjects`): asked of the container column alone, a member had a column in
  every table of a split entity, and an index that also read the second table landed there
  (`A_member_on_a_split_entity_is_in_the_table_of_its_document`).
- **A derived type with a table of its own that reads an inherited column is refused with the
  base type named** (#191). The column is in the base type's table; the refusal was there
  before, as a path without a column.
- **A copy in a derived type's table is that table's alone:** a row of one table and a row of
  another are not compared, on any database. `PgExclusionLiveTests` holds each table's refusal.
- **On EF Core 11 a complex property's column is in a TPC derived table too** (measured;
  5.x found the opposite on EF Core 10). A path with no column in a landing's table is still
  refused, by the resolver.
- **A name the model takes twice is refused, every collision at once** (`NameClaims`, #96). Each
  contributor says which namespaces its object's name is in (`Claims`), the dialect says it for
  EF Core's own tables, indexes, keys, foreign keys, check constraints and sequences
  (`ISchemaDialect.Claims`), and two claims that are one name in one namespace are a
  `SchemaDiagnostic.NameCollision` (`SK1001`) when at least one party is SchemaKit's. All of
  them arrive in one `SchemaValidationException`. Only the context's own model is held to it,
  wherever it stands: a snapshot that holds a collision stays diffable, both ways. A table
  without a schema of its own carries the model's default schema in the
  relational model already; where the model sets none, the claims are compared under the
  dialect's `DefaultSchema`, the schema the database puts it in (#100). The kernel's dialect says
  null and does not guess: a table without a schema then shares a namespace only with another. The kernel's default
  scopes (an index within its table, a constraint within its table) are a guess for a provider
  without a package; SQL Server's, where a constraint is an object of the schema, are its
  package's dialect's (#377).
- **A claim is one record: a kind, a `SchemaScope` and a name** (#396; decided with #200 on
  2026-12-04, past the plan's "one extensible case each"). `NameClaim` had four cases named
  after PostgreSQL's objects, and SQL Server's object of a schema and SQLite's namespace of the
  whole database were written in its words. Two claims are in one namespace when their kinds
  are the same value and their scopes are the same table, the same schema, or both the
  database. **A kind is a value a package hands out, never text written at a claim:**
  `NameClaimKind` compares by reference, so a kind made anew where a claim is written is a
  namespace of its own, which nothing else is in
  (`A_kind_of_name_is_the_value_it_was_made_as`). `DefaultNameKinds` has the kernel's own
  dialect's three, `PgNameKinds` and `SqlServerNameKinds` the packages', public and marked
  like the rest of the contract, for a package that adds objects for that database. The
  dialect says the words a finding describes a namespace with (`ISchemaDialect.Describe`), and
  a kind it does not know is described by its own. `ContractValueTests` holds the record's
  shape.
- **What a provider's model names beyond the kernel's list is the dialect's to say** (#392,
  decided by the maintainer on 2026-12-21): `ISchemaDialect.ProviderClaims` is handed the
  relational model and answers a `ProviderNameClaim` for each, the claim under a kind of the
  package's own and the words a finding calls its holder by. `SchemaModelObject` gets no kind for
  it. The kernel's own dialect answers none, and so does PostgreSQL's, where a default is no
  constraint (`A_default_takes_no_name`); the sequence of an identity column is #501. SQL
  Server's answers named default constraints; the history table of a temporal table is #503. The
  second provider's dialect answers one through the public contract alone
  (`A_dialect_of_ones_own_says_the_name_of_a_default`).
- **Whether two names are one is the dialect's to say, with three answers** (#396):
  `ISchemaDialect.Compare` answers `NameComparison.OneName`, `TwoNames` or `NotDecided`, and
  `NameClaims` asks it for the names of every two claims of one kind, EF Core's own included,
  and for the schemas and tables of their scopes. PostgreSQL's dialect decides every pair by
  code point, since every name is written delimited. SQL Server's answers one name for two
  that are equal once trailing blanks are off, and otherwise as the kernel's own dialect does
  for a provider nobody measured: two names when they still differ under the strictest reading,
  not decided for the rest, since the database's collation decides and the model does not say
  it. The second provider's SQLite dialect folds the letters of ASCII and decides every pair.
  A trailing blank is SQL Server's rule alone (decided 2026-12-04 with #396): the kernel's own
  dialect does not decide it, since SQLite keeps `IX_a` and `IX_a ` as two indexes
  (`A_trailing_blank_makes_another_name_to_the_database_and_to_the_dialect`). Said of every
  provider, "one name" would be a collision reported as certain for a model SQLite holds.
- **Two names that are not decided are refused at the diff as `SK1002`,**
  `SchemaDiagnostic.PossibleNameCollision`, beside `SK1001`, which stays a collision that is
  certain. It is held to what `SK1001` is held to: at least one declared object in the pair,
  the context's own model, on either side of a diff
  (`Two_names_that_may_be_one_are_refused_in_the_contexts_own_model_on_either_side_of_a_diff`);
  a snapshot that holds such a pair is read both ways
  (`A_snapshot_that_holds_two_names_that_may_be_one_is_read_on_either_side_of_a_diff`), and two
  of EF Core's own objects are not reported. Two objects that meet in two namespaces are one
  finding, and the certain one where they are one name in the one and may be in the other.
  The id is the next free one of #44's scheme, confirmed by the maintainer on 2026-12-04
  after a check that no tag, branch, pull request or design page uses it, and is permanent
  since `preview.6` shipped it. A rename in place takes a name that may be held for held, and is a rebuild
  (`A_rename_whose_old_name_EF_Core_may_take_is_a_drop_before_and_a_create_after`). The
  verifier refuses such a model too, since it asks `RequireSound`
  (`A_model_with_two_names_that_may_be_one_is_refused_as_the_planner_refuses_it`): it reports
  on the objects a migration of the model leaves, and no migration can be made of this one.
  Decided 2026-12-04 with #396: the verifier does not ask the database to decide the pair.
- **The strictest reading is a table of the kernel's own, never a culture's comparison**
  (`NameFold`, `Sql/Tables/NameFold.txt`): trailing blanks, case, accents, the width of a
  character and the kana type are passed over, for the Latin, Greek, Cyrillic and Armenian
  letters, the two kana and the half-width and full-width forms. .NET's culture comparison is
  ICU's and moves with the runtime and the machine, and `dotnet ef migrations add` opens no
  connection and runs under invariant globalization, where that comparison passes over case
  alone (measured for #396 with dotnet-ef 11.0.0 on SQL Server: the migration is scaffolded
  with the server unreachable, and an accent and a sharp s are two names to the culture
  comparison there; SqlClient refuses only to open a connection). The lines are Unicode's
  compatibility decompositions without their marks, in lower case, and a few letters written
  by hand; `The_table_is_Unicodes_decompositions_and_the_lines_written_by_hand` writes the
  file again from the runtime's data and fails on a difference, and nothing reads that data
  when two names are compared. A character the table does not have is compared as it is
  (`A_character_the_table_does_not_have_is_compared_as_it_is`, a record): two names that
  differ only in such a character are two, and a database that takes them for one refuses the
  migration at apply, where nothing is replaced. **The coverage is decided** (2026-12-04, with
  #396): 911 cased characters of the Basic Multilingual Plane are outside it (Georgian,
  Cherokee, Coptic, Glagolitic, the later Latin and Cyrillic extensions, Roman numerals and
  circled letters), none of them asked of a server, and they stay out. Not taken: a character
  the table lacks as "not decided", which refuses every model with two names in such a script
  in one namespace. Nothing of an answer is stored, so a range can be added without touching a
  snapshot, but after `11.0.0` it refuses a model that passed before: a range is added before
  `rc.1` or as a decision, with the range in the test's list.
- **Two characters nobody sees have a line, as SQL Server was measured to take them, and two
  have none** (decided 2026-12-04 with #396, from
  `What_the_server_takes_for_one_name_by_a_character_nobody_sees_or_a_sequence_of_letters`). A
  soft hyphen (U+00AD) is written as nothing: the three collations of version 100 that are not
  binary pass it over. An ideographic space (U+3000) is written as a blank, the one line that
  writes one, so it compares as a blank inside a name and is taken off as a trailing one at
  its end: `NameFold.Fold` takes the blanks off after the table was read. Both pairs are not
  decided, so `SK1002`, also under the binary collation and, for the soft hyphen, the server's
  own, where the server keeps the two apart: a pair any collation could take for one is not
  called two. A zero-width space and a no-break space made another name under all five
  collations and have no line (`A_zero_width_space_and_a_no_break_space_make_another_name`);
  a no-break space is a blank to Unicode's decomposition, which is why the rule that writes
  the table leaves out what it would write as a blank, and the two lines are written by hand.
- **The fold's limit is a sequence of letters a collation reads as another, and nothing is
  built for it** (decided 2026-12-04 with #396). A fold that goes a character at a time
  cannot see a collation's contractions and expansions: `IX_ccs` and `IX_cscs` are one name
  to SQL Server under `Hungarian_CI_AS`, and `IX_Baer` and `IX_Bär` under
  `German_PhoneBook_CI_AS`. Such a pair is called two names, passes the diff, and the server
  refuses the second when the migration is applied (Msg 1913), with an error and with nothing
  replaced. The live test above holds both as records, the kernel's
  `A_sequence_of_letters_a_collation_reads_as_another_is_two_names` without a server, and the
  remarks of `NameComparison.TwoNames` and of `SchemaDialect.Compare` say it.
- **Nothing is resolved until a declaration is met.** A context that declares nothing never builds
  the dialect.
- **EF Core's operations are read, never changed, and what each does is the dialect's to say**
  (#116, #198). `ISchemaDialect.EffectOf` answers an operation with an `OperationEffect`: the
  `BaseChange`s it stands for (none for one that touches nothing an object depends on), that the
  provider writes nothing for it, or that nobody knows it. The kernel's `SchemaDialect` answers
  EF Core Relational's operations and no provider's; `SchemaImpactTests` fails when EF Core
  Relational's assembly or SQLite's has a type the table lacks. A provider's dialect overrides it
  for what its generator does otherwise and for its own operation types, and holds each such
  rule against the generator in a test: `NpgsqlOperationEffectTests`,
  `SqlServerOperationEffectTests`. An operation nobody describes is refused when a model
  declares an object.
- **The kernel names no operation type of a provider that has a package** (#377, the rest of
  #116 for SQL Server; `ProviderOperationConventionTests`, which reads the types from Npgsql's
  and SQL Server's assemblies). What is left of a provider in the kernel is SQLite's: the
  rebuild of a table and the provider's name it is told by, until SQLite has a dialect to move
  to. The test that the kernel names no provider at all comes with that.
- **An operation the provider writes nothing for is refused under an object of its table**
  (`OperationEffect.NotWritten`, #105). The database would stay as it was while the model and
  the migration say otherwise. The effect carries the way out as a sentence of the provider's
  package, since only that package knows it. A context that declares nothing on the table is
  not touched. The effect names other objects beside tables, and an object that needs one is
  refused the same way (#383). No dialect here answers it since #544: it is for an operation
  whose statement a package cannot write.
- **What a provider leaves out of an operation under a declared object, the dialect writes, right
  behind it** (`ISchemaDialect.Complete`, #544, decided by the maintainer on 2026-12-22). Npgsql
  writes no move back to the default schema, and refused, that was the Down of every move into a
  schema, which EF Core scaffolds with it: `migrations add` failed for each of them, while every
  test asked for Up alone. `SchemaMoveScaffoldingTests` asks EF Core's own scaffolder. The
  planner asks for the statement where an object of either model is on one of the operation's
  tables or needs one of its objects (`BaseChanges.IsUnder`), and nowhere else: a table nothing is
  declared on stays the provider's
  (`A_move_back_is_written_under_an_object_of_the_table_and_no_other`). It stands behind the
  operation and not at the end, so EF Core's own statements after it find the table. The kernel's
  dialect writes nothing.
- **`ImpactOf` is asked for each change that touches what an object depends on,** and the answer
  that asks most decides: `RebuildAround` drops before and creates after even when both sides are
  equal, `Lost` creates again without a drop. Either decides before `Plan` is asked.
- **Every `BaseChange` names its table and its column as the source has them** (#552, decided by
  the maintainer on 2026-12-22), which is how a descriptor names them, so whoever reads a change
  compares it as it is and nobody translates a name after `BaseChanges.Of`. An operation names
  what it touches as the database has it when it runs: EF Core drops a column ahead of the
  renames, under the source's names, and alters one behind them, under the target's
  (`EF_Cores_differ_drops_a_column_ahead_of_its_tables_rename_and_changes_the_others_behind_it`).
  `Of` walks the operations in their order with what each name stands for at that moment (its
  `Names`), and does not rest on EF Core's order
  (`A_name_stands_for_what_is_under_it_when_the_operation_runs`,
  `Every_change_of_a_column_is_told_in_the_sources_names`). A change of something that is new
  under a name the source's gave up is handed to nobody. EF Core writes no two renames that
  collide: it pairs tables and columns by name first
  (`EF_Cores_differ_gives_no_table_a_name_another_table_gives_up`, and the same of a column).
  `OperationEffect.Changes` is what a dialect answers and names things as the operation does.
  Until then each reader carried names forward, and where two operations touched one thing some
  reader compared a name of one side with a name of the other: an object was not asked (#193,
  #516), an impact table found no role for a column (#533), and a condition over a column that
  was renamed and got another type was left over the old type, in a unique index that then took
  the row it had to refuse. What the target has is asked with `Forward`, or `Rebuilt` for the
  tables SQLite rebuilds.
- **The guard of it is a grid, and no chosen case** (`ImpactGrid` in each package's `Harness/`): the
  objects a table can have, each with what it reads, and the changes EF Core makes. Every change
  alone and every pair that fits in one migration, there and back, is a cell for each object that
  reads something of each. A new kind of object, a new way to read a column or a new change is
  one line, and a kind without one fails
  (`Every_kind_of_object_the_package_declares_stands_in_the_grid`). `ImpactGridLiveTests` applies
  each cell on a server and compares the catalog, the rows that are refused and, on PostgreSQL,
  the verifier's word with what a new database has. `ImpactGridTests` needs no server and says
  more than it looks like: a migration of two changes creates an object again exactly where one
  of the two does (`Two_changes_in_one_migration_rebuild_what_the_two_of_them_in_turn_do`), which
  fails for a change nobody heard of and for a rebuild without need, which no server shows. It
  passes over a pair for which EF Core itself does something else than for the two. And each
  impact table has a row for each kind, role and change of a column, and none for any role
  that answers an altered or a dropped one. Each model of the grid's single changes is held to its
  own compiled snapshot as well
  (`Each_model_of_the_grid_is_no_migration_against_its_own_compiled_snapshot`).
- **A pull request runs each change alone on a server,** and `ImpactGridTests` judges every pair
  without one. The pairs on a server are of the category `Nightly` (#814). Each worker of the
  grid keeps two databases and one connection to each: a connection for each statement used up
  the machine's ports, and sixteen workers the server's memory for locks (53200).
- **An object that follows EF Core's renames is compared under the new names.** `ImpactOf` is
  asked with the object as it is. When every rename that touches it is answered `Follows`, its
  declaration is resolved again with the table and the columns as the target names them, and that
  is what is matched. So a renamed table or column leaves what reads it alone. A default name is
  still built from the source's own table and columns, which makes it a name-only change: one
  `InPlace` rename. A drop names the object as it is before EF Core's operations (`Before`).
- **An `AlterColumnOperation` the provider writes as drop and add is a `ColumnDropped`, and
  the provider's dialect says so** (#80, #377). Npgsql and SQL Server both write it that way
  when a column's computation changes. PostgreSQL drops an index and an exclusion constraint
  with the column in silence, so as an alteration the migration applied and the object was gone
  for good. `NpgsqlSchemaDialect` and `SqlServerSchemaDialect` each say their generator's whole
  rule, held against the generator. What the provider writes decides, not what the operation is
  called.
- **The kernel's own dialect reads a changed computation as a dropped column too, and that is
  a default and no provider's rule** (`BaseChanges.ComputationChanged`; decided 2026-12-04 with
  #377). It is the cautious reading for a provider nobody measured: said as dropped where the
  provider alters in place, a migration fails or rebuilds an object that did not need it; said
  as altered where the provider drops, a contributor that takes an alteration as harmless
  leaves a migration that applies and no object. It is measured against Npgsql's and SQL
  Server's generators on a context wired with the kernel alone
  (`The_kernels_reading_of_a_changed_computation_is_what_the_measured_generators_write`,
  `An_alter_written_as_drop_and_add_is_a_dropped_column_to_what_reads_it`), and it is not
  their whole rule: a generated `tsvector` and a `json` column that becomes another type are
  altered columns to it.
- **A package's rule for an alter does not rest on that default.** With it in the kernel, a
  dialect that lost its own clause for a computation would answer the same, so each package's
  rule is a function its test asks by itself, before the generator has seen the operation:
  `NpgsqlSchemaDialect.DroppedAndAdded`, `SqlServerSchemaDialect.DroppedAndAdded`. A rule
  added to either goes into that function.
- **A `TableRebuilt` names its table as the source has it,** like every other change (#193, #552),
  wherever its operation stands: EF Core drops keys and constraints ahead of the table's rename.
  A create is compared with `BaseChanges.Rebuilt`, the same tables under the target's names.
- **Which operations SQLite rebuilds a table for is the provider's rule,** and
  `BaseChanges.RebuiltOnSqlite` is a copy of it, held against the provider's generator by a test.
- **On SQLite a create on a table the same migration rebuilds is refused at the diff** (#145,
  decided with #115 on 2026-11-25). SQLite's generator moves the rebuild to the end of the
  migration, so the planner's create would run first: on the object that is still there, which
  fails at apply, or, under a name that is free then (an object declared in the same migration,
  a renamed one, one answered `RebuildAround`), on the old table, which the rebuild drops with
  the object, in silence. The refusal names the declaration and the table, and the way round it:
  take the declaration out, change the table, declare it again, a migration each
  (`In_three_migrations_the_table_is_changed_and_the_index_is_there`). Only creates are
  refused: an object whose contributor answers that the rebuild leaves it alone is the
  contributor's word. The refusal goes when the generator decorator places the create behind
  the rebuild (#115, slice D), and that comes with the first object SchemaKit creates on SQLite.

## The verifier

`src/CodoMetis.EFCore.SchemaKit/Verification` (`design/schemakit-core-plan.md`, section 3.11; #30
has the slices and what was decided for them, on 2026-11-28 from spike G).

- **`context.Database.VerifySchemaKitAsync()` reads the database and not the pipeline.** It is
  the one guard that does not depend on which differ scaffolded a migration, so nothing in it
  asks the migrations history.
- **The model it reads is the planner's, through the planner's own reading.** `DeclaredObjects`
  turns a model's declarations into the objects the database holds, one for each table a
  declaration lands on and one for a declaration of the model, a row with no entity type; the planner asks it for both sides of a diff and `SchemaVerifier` for the
  context's own design-time model. Read by a second implementation, a model would be one set of
  objects to a migration and another to what checks the database. So a TPC copy is a row of its
  own, and a model no migration could be made of is refused with the planner's words.
- **The planner's refusals for the consumer's own model are the verifier's too**
  (`DeclaredObjects.RequireSound`), the same findings in the same exception: what was refused in
  reading the model, one object declared twice and two objects of the model
  under one name (#445), a name taken twice (`SK1001`), what a contributor's `Check` finds
  (#400, #411), something needed that
  the model does not have, and objects no order creates: a circle, and an object created
  before the tables that needs one created after them (#289), so the refusal is the planner's in
  its words
  (`A_model_whose_objects_need_each_other_in_a_circle_is_refused_as_the_planner_refuses_it`).
  The planner asks the same method of that model, so the two cannot drift apart. The first
  cut read the model and skipped the first two, which the review
  of #265 found: a declared index under the name of one of EF Core's own was found in that
  index, on a database EF Core had built alone, and the report was clean
  (`A_declaration_under_the_name_of_an_index_of_EF_Cores_own_is_refused_and_not_found_in_it`).
  A refusal the planner gains for that model belongs in that method, or the verifier lacks it.
- **The design-time model, also beside a compiled model:** EF Core builds it from
  `OnModelCreating` there (`Beside_a_runtime_model_the_design_time_model_is_read`, a record:
  it passes on the runtime model too). The runtime model holds the declarations, but the
  resolver's rules are measured on a design-time model and a snapshot, and what holds the
  consumer's own model (`IsOwn`) is asked of that one: read from the runtime model, a
  declaration on a derived type of a shared table is not refused
  (`A_model_no_migration_could_be_made_of_is_refused_as_the_planner_refuses_it`).
- **Only `Present` is clean.** `SchemaVerificationReport.IsClean` is false for one `Missing`,
  one `Different` and one `Unverifiable`. A contributor without an `ICatalogProbe` is
  `Unverifiable` for each of its objects, and with no probe to ask no connection is opened.
- **`ICatalogProbe` is the one optional part of the contract,** on the contributor's own class,
  and its absence is never "nothing to do". The kernel hands it its own descriptors, in the
  model's order, with the context's connection and the transaction it is in, and refuses an
  answer that is not one finding for each: with any other an object would take its neighbour's.
- **A probe answers `Present` only for what it compared in full.** A part it does not compare is
  `Unverifiable` with the part named. That is the rule a new probe is reviewed by.
- **A probe may write what it rolls back, unless the caller forbids it** (#259).
  `SchemaVerificationOptions.ReadOnly` reaches the probe as `CatalogProbeContext.MayWrite`; what
  the probe could have said only by writing is then `Unverifiable`. The kernel writes nothing
  itself and does not know what a provider writes.
- **`CatalogProbeContext.Statements` hands a probe the text of what a contributor's `Create`
  writes,** for a descriptor the probe moved to another place. A contributor can make no
  `SchemaSql` and read none; this is the one way from a descriptor to a statement's text
  outside a migration, and it runs nothing.
- **What a consumer reads carries no mark and holds text alone:** `CatalogFinding`,
  `CatalogDifference`, `VerifiedObject`, the report. `PublicSurfaceTests` holds that none of
  their members shows a type of the marked contract. `CatalogFinding` is a closed union of four
  for the major.
- **The kernel's tests read SQLite's catalog through a sample probe** (`SchemaVerifierTests`),
  written against the public contract: the kernel names no catalog, and a provider that is not
  PostgreSQL is what shows it.
- **The verifier is one oracle with the tests** (#268). `LiveDatabase` asks it after every
  migration a live test applies, and fails the test when the report is not clean: whatever a
  live test covers has to verify clean, so a kind or a shape of object the probe misreads
  shows in the test of that shape. And the reader is held to the server:
  `What_the_reader_says_of_an_index_is_the_statement_the_server_writes_for_it` writes
  `pg_get_indexdef`'s statement from `PgCatalog`'s answer for every index whose keys are
  columns, in a database 5.x's script built among others, and compares the two character for
  character. The tests' own judge stays the server's text, which is the stronger one.
- **The consumer smoke test asks it from the packed packages** (`App verify`): clean after
  every path that builds the shop's database, the compiled model's among them, and six
  `Missing` in the control, the row guard (#47) and its function (#446) among them, where the consumer's own design-time differ scaffolded the
  migration. That control is the case the plan's section 3.2 says no plugin can guard.

## The lambda translator

`src/CodoMetis.EFCore.SchemaKit/Translation` (`design/schemakit-core-plan.md`, section 3.9; #26 lists
what is still missing: `[SchemaFunction]`).

- **It is 5.x's translator, ported with its rules unchanged.** Each comment in it that names a
  failure records one that happened. Do not simplify a rule because it looks redundant: a stored
  template must come out the same, and `LambdaTranslatorTests` holds each one.
- **The rules for a conversion are in one class, `Conversions`** (#342), with no model in it:
  which conversions are left out (`SilentConversions`, `IsSilentConversion`), keep an enum's
  value (`KeepsEnum`, `EnumHolds`), keep a converter's member (`KeepsTheMember`) or the value
  and its order (`StoresTheValue`), and how a node is taken out of them (`Converted`,
  `Unconverted`, `Around`, and `Peel`, which goes through `Nullable<T>.Value` too, told by
  `IsValueOfNullable`). The translator, the model's facts and the resolver's walk ask it, and
  the analyzer (#31) reads its rules there. A rule about a conversion goes into that class,
  not beside the code that needs it.
- **A lambda is checked where it is written and becomes SQL when its model is finalized** (#179).
  The factory translates it once and throws the result away, so a refusal is still on the
  consumer's line. No service is needed at either moment, which is what lets a declaration be a
  value in `OnModelCreating`.
- **The two translations differ in their facts** (`TranslationFacts`, #180). At the call they are
  the C# types': nullability from the annotations, and a value only the model can write (an enum,
  a `DateTime`, a `Guid`, a value object) as the mark `LambdaTranslator.BoundLater`, which is
  never stored. At finalization they are `ModelFacts`: a column can be null when the property
  or a complex property on its path is nullable in the model, and a value compared with a
  property is written by that property's mapping, through its converter.
- **No property holds its mapping while a model is finalized** (spike F), so the binding asks
  `IRelationalTypeMappingSource`, a singleton that needs no model. `HasConversion<string>()`
  leaves no converter on the property either: ask the mapping, never the property's converter
  alone. `PropertyPaths.Find` is the one walk from a path to a property, for the resolver and
  for the facts.
- **`ModelFactsBindingTests` is the oracle for what the model's facts write:** each condition is
  compared with EF Core's `ToQueryString()` for the same lambda on the same model. A new kind of
  value gets its row there. The sweep translates with the model's facts as well.
- **`Value` of a `Nullable<T>` is no segment of a path** (#261, #270). It is C#'s way to the
  value and no property of a model: `PathTo` is the one place that makes a path of a member
  chain, and leaves it out. As a segment, `x.Nick.Value.Value` over a struct that can be null
  was `Nick.Value.Value`, which nothing resolves; and over a struct mapped as a complex
  property, `x.Crate.Value.Code` was read as the struct's own member `Value` where it has one,
  and resolved to that member's column without a refusal
  (`A_lambda_through_a_nullables_value_resolves_on_the_model_and_on_its_snapshot`). The member
  is null when the property is, whatever the member's own type says, and a comparison has the
  null test EF Core's query has for the property; C# itself throws for such a row. The sweep
  has an operand for it, `x.Place!.Value.City`, since EF Core has a query for a member of a
  complex property. One stored path moved with it and is the same object: over a complex
  property that can be null whose struct has a value object as its own member `Value`,
  `Wrap.Value.Value` is `Wrap.Value` now, and an unnamed declaration's key with it
  (`A_path_stored_with_the_nullables_value_in_it_is_the_same_object`).
- **A member that is its property's whole column answers for itself** (#262, #271). The walk
  hands on the converter's own access to the member (`StoredMember`), and `ModelFacts` asks it:
  a value compared with the member is made the member's type, the conversions the converter
  has around the member are done to it (an enum to its number, which EF Core adds), and the
  mapping writes the result as what the column holds (`StoredLiteral`); the order is kept when
  member and column are both numbers, or when the converter stores the member as its own type
  with no conversion around it but to and from `Nullable<T>`, whatever the type
  (`Conversions.StoresTheMemberAsItIs`, #294); and a boolean member is a boolean column, a
  condition by itself. Asked as the property, whose type is the value object, an enum was
  refused when the model was finalized, and a boolean member by itself was stored as
  `{Active.Value} = ` with nothing behind the sign.
- **An order through a date or a time member is bound** (#294): the rule asked for two numbers,
  and `x.Starts.Value >= day` over a `DateOnly` stored as itself was refused where
  `x.Starts.Value == day` was bound. `DateOnly`, `TimeOnly`, `DateTime`, `DateTimeOffset` and
  `TimeSpan` are rows of
  `An_order_through_a_member_stored_as_its_own_type_is_bound_whatever_the_type`, each held to
  EF Core's query for the comparison on the property, through the value object's own operator
  (`Each_order_is_what_EF_Core_writes_for_the_comparison_on_the_property`). A member its
  converter makes another type, a `DateTime` stored as a `DateTimeOffset`, is still the walk's
  refusal of #272 (`An_order_through_a_member_its_converter_makes_another_type_is_refused`).
  That the conversions around the member are to and from `Nullable<T>` alone is held by no
  test: the walk refuses every other conversion that is not between two numbers first.
- **A value the translator has a literal of its own for is still the spelling's to write
  beside a member** (`ValueOfTheModelAlone`), and the spelling is told the column's store type since #690
  (`ColumnLiteral`, below): `x.Price.Value == 5m` is `5` beside a `numeric`, where the mapping
  writes `5.0` for the same comparison on the property, and inside an expression (#548, below). Handing every value to the mapping
  moves a condition that is stored, so the difference stays, as intended (#272): the two
  texts are one number, since the resolver's walk refuses a member whose converter changes
  its value on the way to the column.
  `A_value_the_translator_writes_is_written_through_a_member_as_before` holds the stored text
  for a string, a boolean, a decimal, a double and a float, beside what EF Core writes on the
  property: it fails when either moves.
- **A value beside a column is written as a value of the column's type, on every route** (#690, #697, #701, decided
  by the maintainer on 2026-12-26, rule 2 of #691). `SqlSpelling.ColumnLiteral` has the last word on the
  mapping's literal and on the spelling's own: beside a member (`BesideTheColumn`), in a `??` and beside one, where
  its columns have one store type and the value is of their C# type (`BesideTheColumns`), and for a finite float (#127). A `??` is looked
  for with `Conversions.Peel`, under a nullable's `Value` too, by it, `ColumnOf`, `StoreType` and `MemberStoreType`: with
  `Unconverted` every rule about a column was passed by `(x.A ?? x.B)!.Value == 0.1` (#754). A
  spelling that says nothing keeps its text, which `ColumnLiteralTests` of the second provider holds. It is not asked inside a
  concatenation of a key (`Scope.OfAJoinedKey`), whose text is the query's (#518). `ColumnLiteralRouteTests` holds that, the
  finite `float`, the `char` and the check of the value's C# type.
- **PostgreSQL's has three such types** (`InTheColumnsType`). An amount is `5.5::money`; a number beside an `xid8` and a `cid` is
  `'5'::xid8`; and beside an `xid` only what no integer holds is `'4294967295'::xid`, since `"Version" = 5` applied
  before and serves EF Core's query, which a cast would not
  (`An_index_over_a_transactions_id_holds_the_rows_its_lambda_is_true_of`). In a `??` over an xid every number is cast,
  by `Coalesce`: the two types have an operator and no common type. A `cid` has an `=` and no `<>`, so `!=` over one
  stays the server's to reject, as an order over either is
  (`An_operator_an_xid_or_a_cid_does_not_have_is_the_servers_to_reject`, #560). An array is written by its elements
  (`EachInTheColumnsType`), those of a `numeric[]` too. A domain is known by its own name alone and stays the server's.
- **A `double` or a `float` beside a `numeric` is refused where no literal is right for every row** (#697, decided by the maintainer on
  2026-12-27; `PgNumericLiterals`). `HasData`, a default and Npgsql before .NET 11 save 0.1 as
  `0.1`, Npgsql on .NET 11 as `0.1000000000000000055511151231` (`decimal.CreateChecked` changed), and C# reads both as 0.1
  (`Rows_hold_two_numbers_for_one_and_the_comparison_by_hand_finds_both`). A value the two are one number for keeps its text. One whose
  short digits are another value to C#, 1.0 / 3 or 2^53, is written as the exact number, which is right for every row
  (`A_row_with_fifteen_digits_of_another_number_is_no_row_of_the_lambda`). Both forms are
  worked out in whole numbers and never by `decimal.CreateChecked`, whose answer is the runtime's. Refused too is what no row holds: NaN, the
  infinities, what a `decimal` has no room for, and `5E-324`, saved as 0.
- **Under a scale the question is which numbers the column has for the value.** One, 0.10 for 0.1: that is the literal, and a `float`'s
  digits as a `double`, which are another number, go. None, 2.675 under `numeric(10,2)`: any literal between the same two numbers of the
  column is right, so the text stays where it is one and is the shortest digits otherwise. Several, since the scale keeps more digits than the value
  has: refused where the two forms differ and C# reads both as the value. `Every_literal_compares_as_CSharp_does_with_the_numbers_a_column_holds` asks it of 60,000 values.
- **SQL Server's writes a text of ASCII beside a `varchar` or a `char` without its `N`** (#690): a filter takes no
  constant that ranks above the column (Msg 10611). Any other text keeps it and is rejected, since without it a letter is what the
  database's code page has for it, and a rejected statement would be a silent one (`Any_other_text_keeps_the_N`).
- **EF Core has no query for a member of a converted property,** so the oracle for such a row
  is the query for the same comparison on the property, `x.Rank == new VoucherRank(…)`, which
  is the query a consumer writes. `Each_is_what_EF_Core_writes_for_the_comparison_on_the_property`
  holds first that the member's own lambda is not translated: when it is, that is the oracle.
  An order through a member, and a boolean member by itself, have no query on the property
  either, and are held as text.
- **A refusal that says what to write makes a claim about the API, and `RefusalAdviceTests`
  follows it** (#286). For a converter written as the member, a generated one and one that
  changes the member, and for `==`, `!=`, an order and the member by itself, the lambda a
  consumer starts with is bound; where it is refused, every form the message names for that
  comparison is compiled and bound on the same model, has to be taken, and has to be the
  statement that was meant. Two messages sent an order comparison to each other: the path
  past a converter that names no member said "compared with a value of the property's own
  type", which is refused for an order, and that refusal said to compare with `==` or `!=`,
  which is another comparison. The three messages now say one thing: the property by itself,
  `==` or `!=` on the property, SQL with the property's path for anything else; and the
  refusal of an order names the SQL. A message that is changed is run against that test, and
  a new message that names a form gets its cases there.
- **An order comparison through a converter is taken only where the converter's own expression
  keeps the order,** and refused at finalization otherwise, as is a value the mapping refuses,
  with the property named (`Conversions.StoresTheValue`, #315). The expression has to be
  the property under conversions that keep every value: those `KeepsTheMember` takes, a
  `float` to a `double`, and an enum to its own number or a wider one (EF Core's converter of
  an enum, and Npgsql's of an `sbyte` to a `smallint`). Any two numbers was the rule, and
  `HasConversion(v => -v, v => -v)` stored `x.Low > 5` as `{Low} > -5`
  (`An_order_through_a_converter_not_known_to_keep_it_is_refused`). One to text does not keep
  it either. For the order alone, an integer to a floating-point type that holds all its values
  keeps it too: 16 bits to a `float`, 32 to a `double`, so `HasConversion<double>()` on an
  `int` is bound as `preview.4` bound it (#333,
  `An_order_through_an_integer_a_floating_point_type_holds_exactly_is_bound_as_in_preview_4`).
  The widening of #125 does not ask that rule. A member that is its property's whole column is asked as the member.
- **A finite `float` compared with a column that holds it without a converter is the spelling's
  to write, not the mapping's** (#127): the mapping writes `0.1f` as `0.1`, a `numeric` that
  PostgreSQL compares with a `real` as double precision, true of no row holding `0.1f`.
  `NpgsqlSpelling` writes it as the double it is, `0.10000000149011612`, and `5.5f` as `5.5`
  as before. EF Core's query writes `0.1`, so it is no oracle for such a row: the rows a unique
  index refuses are (`FloatLiteralTests`). **Where C# reads the float back as another value, the mapping writes it**
  (#761, `ReadsBackAsAnother`): a `double` of 0.1 in a `real` comes back as 0.10000000149011612, which is not 0.1, and with
  the float's digits the condition was true of that row, where C# and the query say it is not
  (`A_condition_over_a_column_of_floats_is_true_of_the_rows_that_read_back_as_the_value`).
- **A literal of the mapping's that the server reads as another value is the spelling's to put right,
  `SqlSpelling.ColumnLiteral`** (#665). Npgsql writes minus (one day, 02:03:04) with the sign on the days
  alone, `INTERVAL '-1 02:03:04'`, 79016 seconds back and not 93784, and `NpgsqlSpelling` writes
  `INTERVAL '-1 days -02:03:04'`, the value a parameter sends under each of the four `IntervalStyle`s
  (`Each_literal_is_the_interval_a_parameter_is_whatever_the_server_is_set_to`). It is handed
  the value as the column stores it, behind the converter, with the column's store type and the
  mapping's literal, since the text may lack what is wrong with it, as the days of a `TimeSpan` in a
  `time` column (#686). `NpgsqlSpelling` goes by the literal's own
  keyword, `INTERVAL '`, which no text can hold with its quotes doubled: over a domain the store type is
  the domain's name, and NodaTime's `Duration` is a type the package does not know. The bounds of a
  range over `interval` have no keyword, and the value's type says what they are.
  Every literal it has no word on is the mapping's, character for character. A spelling refuses a value the
  column cannot hold with a `NotSupportedException` that says why, and the kernel puts the entity type and
  the property ahead of it (`A_spelling_refuses_a_value_the_column_cannot_hold`).
  The member has a default, the literal as it is
  (`A_spelling_that_says_nothing_has_the_literal_of_the_mapping`). **It is not asked for a member of a
  JSON document:** Npgsql writes the same text into the document, so the server reads both sides
  alike, and with the right literal an equality would find no row that holds the value. It finds one
  that holds minus 21:56:56 as well, and an order is another one
  (`A_member_of_a_document_is_the_interval_the_server_reads_in_its_text`, a record). EF Core's query with the
  constant asks for another interval and is served by no such index; `IntervalLiteralTests` holds
  Npgsql's text as a record, and the member's work goes when it fails.
  The other literal it writes is a negative amount beside a `money` column, `(-5.5)::money` (#687): the
  mapping's `-5.5::money` is the negation of an amount, which PostgreSQL does not have (42883). No
  other literal of Npgsql's has a sign ahead of a cast. It is told by the literal too, which has no
  quote where it is no text: by the store type, a text in a domain named `money_note` was changed.
  A row guard takes the amount, and an index and an exclusion constraint take none, whatever its sign,
  since the cast is not immutable (42P17, `An_index_takes_no_amount_in_its_condition`).
- **A `TimeSpan` beside a `time` column is written as the column holds it, or refused** (#686, decided by
  the maintainer on 2026-12-26). The mapping writes hours, minutes and seconds alone, so 24:00, which the
  column tells from 00:00, was `TIME '00:00:00'`, and minus one day 02:03:04 was a time of the day. The
  spelling writes `TIME '24:00:00'` and refuses what is negative or above it, each element of an array
  included. **A spelling refuses with a `NotSupportedException` whose message is the reason and the way
  out,** a member of the package's own strings (`PgStrings.NoTimeOfDay`), and the kernel puts the entity
  type and the property ahead of it (`LiteralRefusedByMapping`). It is thrown where a lambda is
  bound, so of the own model alone: a snapshot holds the text, is read and can be left
  (`The_objects_a_preview_stored_with_the_other_time_are_rebuilt_once`).
- **A value the column's type cuts, cannot hold or has no literal for is refused, for every operator**
  (#696, #703, #704, #711, decided by the maintainer on 2026-12-26 in the write-up on #691). The mapping
  writes what is left of the value, or the server cuts the literal, and the condition was true of the
  rows that hold the rest. Each provider's spelling says it in `ColumnLiteral`
  (`NpgsqlSpelling.Refusals.cs`, `SqlServerSpelling.Refusals.cs`), as a list for each store type and by no
  test whether the value comes back: a `numeric(10,2)` beside `1.234567m` and a `varchar(5)` beside a
  longer text do not come back either, and are C#'s condition, since the literal is the whole value. A
  new type or a new way to cut gets its line in the list, its values in `ValueGrid`, and a row in
  `Hold` of `CutValueTests` or `SqlServerCutValueTests`, which ask the server that the value a message names
  is the one the column holds and that the operator it names keeps the rows. On SQL Server that is what
  SqlClient saves, which cuts a `datetime2(3)` where the server rounds, and leaves a `datetime2(0)` to the server
  (`The_server_rounds_and_SqlClient_cuts_but_for_a_column_without_a_fraction`), and on PostgreSQL what Npgsql
  sends, which cuts a moment toward 2000, so that one of 1999 becomes a later one. **The operator is not told
  to the spelling,** so `>` is refused where it was right, and the message names two operators for each side
  the value left is on, since `>=` followed as it is takes a row more than the lambda. A `timestamp(0)`, a
  `time(0)` and an `interval(0)` of PostgreSQL are refused a tenth of a microsecond too, and the message names
  what the literal has, not what the column rounds to: `12:00:00.0000001` was the whole second. **The price** is `TimeOnly.MaxValue` beside PostgreSQL's `time` and
  `DateTime.MaxValue` beside SQL Server's `date`; PostgreSQL's infinity keeps `DateTime.MaxValue`, by the
  literal's word, since Npgsql has a switch for it. A letter a `varchar`'s code page lacks is the
  database's and on the page. Not judged: a type under a name EF Core or Npgsql does not map, a domain and an
  alias type among them, NodaTime's types (#712), and a member of a JSON document (#726): `ColumnLiteral` is
  not asked for one.
- **A value beside a `circle`, a `box` or a `path` is refused by the same method** (#700): PostgreSQL's
  `=` compares their size, and `~=` is the operator for the first two. Two such columns compared with each
  other are not covered.
- **A property stored through a converter stands by itself in a condition, or is refused** (#338,
  #549, `RequireReadAsStored`, `ModelFacts.StoresAsIs`), when the model is finalized, since only
  the model knows a converter. Another column beside it is read in C#'s terms and it is not:
  `x.Paid == (x.Price ?? x.Amount)` over cents compared cents with units. What it may be is
  compared with a value or with a property stored alike, one of a `??` whose operands are all
  stored alike, compared by `==` or `!=`, or tested for null, as a value too (`x.Part.HasValue ==
  x.Open`). Beside SQL written by hand it is taken, since nothing judges that SQL. Two converters
  that differ in the `Nullable<T>` alone are one (`Conversions.Unlifted`)
  (`A_property_stored_through_a_converter_inside_an_expression_is_refused_when_the_model_is_built`).
  Of a value beside one: only a value compared with the
  property itself is written by the mapping, and a `??` fallback, a method's argument or a value
  compared with a call or a concatenation was written as the C# value against the stored column,
  `coalesce("Tens", 5) = 7` over a number stored as ten times itself. EF Core's query is no
  oracle there, so nothing is copied from it. A converter that keeps every value, and the member
  a converter stores, hold the value as it is
  (`A_value_beside_a_property_stored_through_a_converter_is_refused`). A key is held to the same
  (`RequireKeyReadAsStored`, decided by the maintainer on 2026-12-22): it is the property by
  itself, or a `??` of properties all stored alike. A unique key over cents and units took two
  rows the lambda gives one value, and refused two it gives different ones, in silence
  (`A_key_over_a_converted_property_is_refused_when_the_model_is_built_unless_it_is_one_kind_of_value`,
  `A_refused_key_would_have_compared_what_is_stored`).
- **A value the mapping has not written stands beside no converted property** (#626, asked in
  `VisitOperands`, where the spelling would write it). `ModelFacts.Held` makes a value of the property's
  type for the mapping, and answers null for one it cannot make; the spelling wrote that one as it is, and
  the database read it as what the converter had written: `'65'` as the code of a `char`, and 5000000000
  as the 500000000 an `int` stored as ten times itself can be, which needs no `object`. A `float` is made of
  a number that is one alone: 0.1 and 1e300 came out as `0.1f` and as an infinity, which a plain `float`
  column was compared with too. A converter that keeps every value and a stored member are as they were
  (`StoresAsIs`), but for an integer stored as a floating-point number, whose value is refused where it is
  too large for the property. A finite `float` in a column of floats is the spelling's to write whatever put
  it there (#127, #664, `FloatOf`). **The converter may be
  the provider's** (`StatesAConverter`), SQL Server's of a `char`, and the message says so.
  `ConvertedPropertyTests` is the guard: 32 properties beside 69 values, each condition
  that is taken held to C#'s rows on SQLite and on PostgreSQL, and what is refused to be one that tells no
  row from another. A new kind of property, converter or value is one line there. Nothing of it is the
  analyzer's: only the model knows a converter, and without one the same comparison is right.
- **A value object's own `==` beside a value of another type is refused at the call, `SK2006`** (#649,
  `RequireAnObjectOfItsOwn`, `Conversions.IsOwnOperator`, decided by the maintainer on 2026-12-27). What such an operator calls equal
  only its code says, one value cannot show it, and EF Core has no query for it, but for a `BigInteger` beside a `long` property, where the operator is
  the value's type's and the message does not say so. Until then it was run once,
  for the lambda's one value, and one that passes over case passed. Nothing runs the consumer's code any
  more, and nothing reads a text as a value of the stored type (#648). It is told by the operator's parameter, which takes
  the property as it is, so a conversion ahead of an operator keeps its own refusal; by `==` and `!=` alone, since
  an order through a converter is refused with a way out of its own. Taken: an object of the type, also one C#
  makes by the type's conversion, a null, which is a null test, and a `BigInteger` beside a `long`, whose
  operator is exact and which the query has (`A_BigInteger_beside_a_long_is_the_number`). `OwnEqualityTests` has the shapes on the three
  providers.
- **A text under `object` beside a type that is no text is refused at the call, `SK2001`** (#636,
  `RequireNoTextBesideAnotherType`, decided the same day). `Conversions.Kind` says nothing of a `byte[]`, an address, an array or an
  enum, so the two were not judged, and PostgreSQL reads the literal as the column's type. Every type without a
  kind but `object` itself, compared or in a `??`, behind a `??` too, unless one of its operands is a text: C# may make an interface of
  two texts, `((IEnumerable<char>)x.Nick ?? x.Code) == "a"`, which is right and has a query
  (`A_text_behind_an_interface_is_a_text`). EF Core has a query for some of what is refused, a `BigInteger`, a `JsonDocument`, an address, a
  `byte[]` where the text alone is cast, and it finds the rows the database does where C# finds none; they stay refused. A number there is the
  server's to reject (42883), and so are two columns. `KindsTests` has the types, and `KindsFamily` the places over a `byte[]`.
- **Two columns PostgreSQL compares by the session's time zone are refused by the model** (#731,
  `SqlSpelling.WhyNotCompared`, decided the same day). Only the store types say it, so the provider's spelling is asked, with the two
  sides of a comparison and each two operands of a `??`, in a condition and in a key, where both read the
  entity; it answers the reason and the way out, or null, which is the default and SQL Server's, whose
  filter takes no two columns. PostgreSQL's
  answers for a `timestamp with time zone` beside one without and beside a `date` (#742, decided by the maintainer the same day), by any
  name of the types, a schema or quotes included, a member of a document by its stated type, a `DateOnly` under `object` too. **A `??` over several
  store types, two names of one among them, has none of its own and is asked about by each of its columns** (#758): its first alone, whose type
  EF Core gives the whole, may be a domain or SQL written by hand, which say nothing. That refuses no `??` whose known columns are all on one
  side, since its operands were asked about beside each other before (`A_coalesce_is_asked_about_by_each_of_its_columns`). **An interface and
  `ValueType` around either side are looked through as `object` is** (`Conversions.Unboxed`), for this question alone
  (`Under_an_interface_or_ValueType_two_columns_are_what_they_are_under_object`): every other rule that asks for the store type of a `??` still finds none under
  an interface (`IsCast`, #763). A domain by itself is taken, inside `Sql.Unchecked` alone
  since #715: nothing in a model says what it is over, and EF Core's query goes by the session's zone as the guard does. It is a point of the
  page (`A_domain_over_a_moment_is_compared_by_the_sessions_time_zone`). EF Core's query is the oracle of the first pair: it has none, without
  Npgsql's legacy switch for timestamps. For a `date` it has one, which answers by the session's zone as the guard does, so by the rule
  of #715 the pair would be a point on the page; it is refused since a guard lets rows through and who deletes decides which, and its
  message does not say that there is no query. The two grids hold both statements
  (`Two_columns_are_refused_exactly_where_one_has_a_time_zone`,
  `A_coalesce_of_two_columns_is_refused_exactly_where_one_of_the_three_has_a_time_zone`). The way out casts the date to a `timestamp`: `date AT TIME ZONE`
  makes a `timestamp with time zone` of it first, by the session's. **It is said of every column that stands there and has no zone, and of what nobody can judge
  with a condition** (`PgStrings.WayOutOfTheSessionsTimeZone`): of two columns alone, the advice led to a model that builds and still goes by the session. So the
  spelling is told the `others` with each two, and the outermost node asks, a comparison about the columns of each `??` in it
  (`Scope.AskedAround`). `Both_ways_out_keep_the_rows_CSharp_says_whatever_else_stands_beside_the_two` follows both ways as the message has them, for each `??` of one to
  three columns in three zones; a model that builds shows nothing of that. A null test of a `??` of the two is written over each and is taken, `== null`,
  and `HasValue` over it is refused.
- **An operand of `+` in a condition is a string, an integer, a `Guid` or a `char`** (#518,
  `TextCheck`, decided by the maintainer on 2026-12-22 for every provider): the text a database
  makes of any other type is not C#'s, and a delete guard over one let the delete through. Refused
  where the lambda is written, by the operand's type, a value's own where it is one. A key is not
  asked, since an index over it serves EF Core's query. A `Guid`'s text is in capitals on SQL
  Server (#573). An integer whose column has decimal places is
  refused by the model (`StoreTypeWithAnotherText`): 5 is `5.00` in a `numeric(18,2)`. One stored
  as a floating-point number has a converter, and is refused for that.
- **EF Core is no oracle for what a condition holds for; C# over the row is.**
  `LambdaOverARowLiveTests`, in both packages' tests, run one table of lambdas (`LedgerLines`)
  over rows that tell the two readings apart, and hold as records the places where a database
  answers otherwise than C# whatever is written (#551).
  `Every_lambda_of_the_sweep_answers_over_a_row_as_its_text_does_on_the_server` does it for every
  row of the depth-two sweep over a hundred rows.
- **NaN and the infinities are written quoted, as EF Core's query writes them** (#339,
  `NpgsqlSpelling.Literal`): `'NaN'`, `'Infinity'`, `'-Infinity'`, for a `double` and a `float`.
  Bare, the parser read `Infinity` as a column (42703 at apply, or that column where the table
  has one). A value compared with a property directly was always the mapping's, and quoted
  (`A_value_that_is_not_finite_is_written_as_EF_Core_writes_it`).
- **The negated Value of a `bool?` stored as something else keeps its null rows** (#340): it is
  the comparison with true under EF Core's null test, `({Archived} <> '1' OR {Archived} IS NULL)`,
  and a negation over `&&` or `||` that holds one is pushed down to it (`ComparesNullable`).
  Compared with what false is stored as, the condition was NULL for such a row. A flag that
  cannot be null is compared with false as before
  (`The_negated_value_of_a_nullable_flag_keeps_the_null_rows`).
- **Two properties ordered by each other are asked the same,** each one that is a property
  path (#242): `x.A > x.B` over two ints stored as text compared `'10'` with `'2'`. An operand
  that is an expression over such a property is not asked.
- **Two properties compared by `==` or `!=` are held to be stored alike** (#335,
  `ModelFacts.StoredAlike`): both as they are (no converter, one that keeps every value, or the
  member a converter stores), or both through one converter expression to one type. Through two
  converters that store one value two ways, `{Low} = {High}` was false of a row holding 7 in
  both, and EF Core's query writes the same text, so the sweep cannot see it
  (`Two_properties_stored_differently_are_not_compared_by_equality`).
- **A boolean stored as something else is compared with what true is stored as,** and a negation
  with what false is stored as, not wrapped in `NOT`: that is how EF Core writes both. **Of a
  member of a JSON document the negation is `<>` what true is stored as,** `{Doc.Flag} <> 1` where a
  column is `= 0` (#586, decided by the maintainer on 2026-12-23): the queries of all three
  providers write it so, and PostgreSQL's planner takes neither for the other. The rows are the
  same, a missing key NULL under both. A comparison that was written, `x.Doc.Flag == false`, stays
  one. The text moved after `preview.7`, whose own snapshot is in
  `The_objects_a_preview_stored_with_the_other_text_are_rebuilt_once`; `PgJsonFlagTests` has each
  form with the planner's word and the rows, and the sweeps at depth two have such a member.
- **`SchemaKitBindingCheckConvention` binds a second time, first on the finalized model,** and
  refuses a different result: a convention of another package that runs after the binding can
  change a column's nullability or a property's conversion, and the stored condition would say
  what the lambda does not.
- **Spelled as the provider's queries spell it,** character for character: an index serves only a
  query whose expression matches it. The kernel walks the lambda and keeps what is C#'s and what
  is the same SQL everywhere: the conversions that keep a value, null compensation, the
  comparison and boolean operators, `NULL`. Everything else it asks of the provider's
  `SqlSpelling` (#184): the methods and members it accepts and what each is written as, the
  literals it writes without a column, concatenation and its operands, `??`, a boolean where a
  condition stands, the negation of a comparison that can be null, and whether a negation stays
  around what cannot be null (`KeepsNegation`, below). PostgreSQL's is
  `NpgsqlSpelling` in its package, handed out as `PgSchema.Spelling` for a package that adds
  PostgreSQL declarations of its own; SQL Server's comes with #29.
- **A spelling is one object,** and what its methods and members write is null exactly when an
  input is: the null compensation tests the inputs' columns. Both are said on `SqlSpelling`.
- **The translator's tests and the sweep translate with the PostgreSQL package's spelling,** as
  it ships (`Harness/Shipped.cs` in the kernel's tests, which reference the package for it). A copy
  of the tables in the tests would be what they hold instead.
- **A comparison that can be NULL is written as EF Core writes it.** `x.Tag != "blocked"` keeps the
  rows whose tag is null, as C# does; a negation over such a comparison is pushed down to it.
- **A `??` inside a `??` is one list of operands, and a concatenation is joined from left to
  right, whatever groups the lambda has** (#519; measured on EF Core 11.0.0 and 11.0.1 with
  Npgsql, SQL Server and SQLite). `x.Nick ?? x.First ?? x.Last` was written operand by operand,
  `coalesce(a, coalesce(b, c))`, and `a + (b + c)` as it was grouped, `(a || (b || c))`, where
  the queries are `COALESCE(a, b, c)` and `a || b || c`: two expressions to PostgreSQL's
  planner, so the index served no query written with the same lambda. The kernel flattens
  (`Coalesced`, `Concatenated`) and hands `SqlSpelling.Coalesce` the whole list, which is why
  that member takes a list: PostgreSQL's and SQLite's queries have one function of all
  operands, SQL Server's `ISNULL` around the operands before, and a fold of a method of two
  could write only one of them. `Concatenation` keeps two parameters and is asked from the
  left, which every measured provider's text is. **With the groups goes what C#
  promises of each, that one side of a `+` is a text** (#656): of `x.TenantId + (x.Year + x.Number)` the first two
  operands are numbers, and `(("TenantId" || "Year") || "Number")` was 42883 where `preview.7`'s grouped text
  worked. So the kernel hands the whole list with its types to an overload of `Concatenation`, whose default
  joins it as before, and PostgreSQL's makes a text of the first operand where the second is none either.
  That is the whole rule: behind it every `||` has a text on its left. A sweep of 4,200 concatenations on 16
  and 18 has it exactly, the 1,318 that were rejected being the ones whose text moved. An operand that is
  told as `object` is a text with a store type of its own that the lambda casts (#537); what a value or a `??`
  of numbers is, `NoTextBehind` says. No other operand is cast (decided by
  the maintainer on 2026-12-25; a cast of each, as EF Core's query has, was not taken, since it moves nearly every
  stored concatenation and serves no query more): PostgreSQL's planner takes the two forms for one expression, `"TenantId" || "Number"` and the query's
  `"TenantId"::text || "Number"`, as a key and in a condition. **A string is a text only where its column is one**
  (#673): the C# type does not say that a `jsonb` or an `xml` is none to the server, so the operand says its
  store type, and the first is cast by the same rule where the server has no `||` for the two by their types
  (42883). What can be null is cast where `''` is no value of its type (22P02). **Only what the server rejects for its
  types moves, and only to C#'s value**: `ConcatenationGridLiveTests` of the kernel's tests holds both on 16 and 18, for
  some 33,000 concatenations of two and three operands, each against the text of a spelling that is told no store type.
  So nothing is cast where an `ltree`, or a type `PgKeyTypes` does not know, stands further back: a text in front of one
  is joined with a dot, `5.a.b`, and the server's rejection is better; nor behind what may be two `jsonb`, by the store
  type and not by C#'s, since a `JsonElement` is one too. A member of a JSON document has no store type: its type is that
  of the SQL the dialect reads it by, a text for one stated `xml`. What the model states for one is beside it, `MemberStoreType` (#693, below). **What the server
  takes and joins otherwise than C# is written in a key as it is, and refused in a condition** (#688, decided by the
  maintainer on 2026-12-26): two `jsonb`, which it merges, a literal beside a `jsonb`, which it reads as JSON, the
  dot of an `ltree`, and pgvector's `vector` and `halfvec`, which are joined as a `jsonb` is. A domain over one is joined so too
  and its store type does not say it, a record (`A_domain_over_such_a_type_is_joined_as_the_type_is_and_no_model_says_so`). A key is there for EF Core's query, which has the same text and is served by it
  (`A_key_is_what_EF_Cores_query_has`); a condition answers as C# does, as #518 has it. Which operands those are is
  `SqlSpelling.JoinedAsNoText`, the provider's word, by default none; the kernel asks it where it writes the
  concatenation of a condition from the model's facts, and names every operand stored as such a type, one that is written
  as a text here too, or the way out led to the next refusal, or to a nullable `jsonb` left without a cast (22P02). It is thrown when the lambda is bound, no finding with an id, so a snapshot is never asked.
  `A_condition_is_refused_exactly_where_the_server_joins_otherwise` holds the list to the server: every operand beside
  every other, two and three in a row, over nine store types, refused exactly where the value is not C#'s. `JoinedConditionGridLiveTests` of
  the kernel's tests asks the same of some 30,000 over a mixed table, each type under every name a model may state, beside a
  number and a character, and follows the way out the message names for each that is refused. Two records there: a `??` over
  two store types, two names of one type included, is told none and is taken and merged, and a `json` that can be null
  behind the way out is rejected. A type that
  gets a `||` of its own goes into those tests first. A number in front of an `ltree` is no refusal: the server has no
  operator for it. A chain is flattened under a conversion
  between a type and its `Nullable<T>` too, and under C#'s promotion of a narrow integer to
  `int` (`Conversions.WithoutPromotion`, #548), for which a query writes nothing, and not under
  a widening, where the query has a cast around the inner `COALESCE`.
  **What is no string and has a `||` of its own is cast in a key where the server would join it by that one** (#705,
  rule 4, decided by the maintainer on 2026-12-26, `CastWhatIsJoinedByItsOwn`): a `bytea`, a bit string, a `tsvector`, a
  `tsquery`, an `hstore`, a `JsonDocument` and a `JsonElement` among the first two operands, beside a literal, which took its type. A
  member of a document too, by `MemberStoreType`, and one stated `json` as a `jsonb`, since `->` makes one of it. Beside a string
  stored as `jsonb`, or a member read as one, a `JsonElement` alone is cast, as the query casts it; a `JsonDocument` is not, and the
  key is the query's (#688, `A_JsonDocument_beside_a_jsonb_is_what_the_query_has`). So is a `Vector` or a `HalfVector` beside a
  string stored as one: the query merges the two, and a cast there served no query (#740, decided by the maintainer on 2026-12-27,
  `Beside_a_string_of_its_type_the_index_serves_the_query_EF_Core_writes` of the pgvector satellite). In a condition they are refused (#518).
  **Only a key that did not hold its lambda's text, or was rejected, may move, and none from rejected to silent.** So three things are left:
  what stands beside a text column, a `byte[]`'s four forms among them; bits beside a literal of their two digits, and a `bytea`, an
  `hstore`, a `tsvector` or a `tsquery` beside the empty text, with a text column behind them (`HoldsTheTextAsItIs`: such a key was
  right, and where a query runs it serves it; the value grid's `bit(4)` found the first on the server alone); and what stands in
  front of a string in an `ltree`, where the server rejected the operand and would take a text with a dot. `OwnOperatorKeyGridLiveTests` holds
  it for every operand beside every other, two and three in a row, and asks what each key was without the rule's casts: it is the text
  of each joined, or rejected, or joined by another operand's operator as it was, and no cast is one the key did not need. **A key in which `+` joins
  an array is refused when the model is built, and no rule asks what stands where in the chain** (#756, decided by the maintainer on 2026-12-27; it took out the clauses of
  #705 and #727 and settled #746). A text beside an array is one element more of it, and C# has `System.String[]` there, so nothing says what such a key should be, and each clause left keys no query of
  EF Core's has, applied without an error. The provider's spelling says so through `SqlSpelling.WhyNotJoined`, by the column's store type (`IsAnArray`: a `byte[]` in a `bytea` is none, #705) and never by the C# type, since a `List<Point>` is in a `jsonb` as well: a `??` without a store type of its own is asked about by each of its columns (`ToldByAColumn`). And the kernel
  refuses, with the lambda, and takes the array that stands in `Sql.Unchecked` (`RequireJoinable`, `LambdaTranslator.Joined.cs`). There the key is **EF Core's own text and no rule of the package's**
  (`ConcatenationWithAnArray`): `IsCastInTheQuery` writes the cast and `IsCoalescedInTheQuery` the empty text, which the query has where the lambda joins the operand to a text and not where it joins it to a
  class, `"Tags" || "Nick"`. Do not give it a cast the server would like better: what the server rejects then, it rejects in the query too. **Where the groups show no query the marker takes none** (`HasAQuery`): a
  value beside a class, which EF Core throws for; two classes in one join, whose operator only their provider picks, `+` for most, and `||` in its place was taken for some 350 chains whose
  query is rejected; a part that is a class and can be null, coalesced as a whole; and a group the lambda converts to `object` as a whole, `(object)(x.Tags + x.Code) + x.Code`, whose cast no operand says: flattened, it was a longer array than the query's text, applied without an error; and a value that is null, a `NULL` in some queries. That refuses 657 chains of 39,040 whose query does run on PostgreSQL 18, 651 on 16, 415 with a null and 188 with two arrays, by name in `RefusedThoughItRuns`. The judge is the query that orders
  by the key: one by a variable is rejected for every array (42883, `The_query_by_a_variable_is_rejected_whatever_the_key_is`). `ArrayKeyTextTests` holds the texts to each other offline, `ArrayKeyGridLiveTests` asks the
  server: the index serves the query, or the key is rejected with the code an index over the query's own expression is. SQL written by hand is no array, whichever type the lambda gives it. A new kind of operand gets its property there. **A `string` member stated `json` or `jsonb` is read
  with `->`, so with its quotes** (#693, rule 5): it is refused in a condition beside everything, a text column in front included,
  by `JoinedAsNoText` from `MemberStoreType`, and left in a key. A message of its own names the way out, since #688's cast keeps the
  quotes (`Read_as_a_text_by_SQL_a_condition_over_a_member_is_true_of_the_rows_its_lambda_is`). Of a `??` the first
  member's type is told, so one over two spellings of JSON is refused, where one over two columns is told none.
  **What EF Core's query casts to a text has the cast in a key where the server makes something else without it** (#747 and #757, `CastWhatTheQueryCasts`): what the lambda converts to `object` itself,
  `(object)x.Doc` and `(object)"1"`, a value in an `object` too, wherever it stands in the chain, and what C# boxes beside a string the older rules are not told of, a member read as JSON and one stored as a
  `vector`. Beside a text the server makes the same of it, and nothing moves (`Where_the_server_makes_the_same_of_it_there_is_no_cast`); an `ltree` it joins with a dot beside a
  text too, so that one always has it. Which operands the query casts is the kernel's to say, `SpelledOperand.IsCastInTheQuery`, since only the lambda's groups show it:
  what is boxed or converted by hand has no type mapping and takes that of what it is joined to, a text beside a string and that one's type beside a class the lambda does
  not convert, `"Total"::bytea`, or no cast where the two are stored alike, `x.Sheet + x.Doc + (object)x.Doc`; a type of a stated length, a `varchar(20)` or a `bit(4)`, gives way to
  the one beside it, and a string joined to a literal is a text behind a class too (`What_the_query_casts_to_a_text_is_told_so_in_every_group` asks EF Core's own text for every group of two to four). The compiler writes no conversion of a class that the lambda does not state, so
  `x.Doc + x.Sheet` stays merged (#688). It is false in a condition, whose text no rule of this moved. A key that moves for one of the two has every cast it needs to be the query's, of a
  `JsonElement` behind two merged `jsonb` and of a domain as well, whose type nobody knows and which stands in `Sql.Unchecked` alone (#715), and what stands beside one. A domain the lambda converts moves a key by itself, whatever it is over (#769, decided by the maintainer on 2026-12-28, `A_domain_the_lambda_converts_is_the_text_the_query_joins`); an enum, unknown too and taken outside the marker, does not (`An_enum_beside_a_text_is_written_as_it_was`). A `jsonb` column
  is such a string too, beside a character and in front of a value where two are merged (#768, `A_value_beside_merged_jsonb_has_the_cast_of_the_query`), in a key without an `ltree` or a type nobody knows.
  `CastInTheQueryKeyGridLiveTests` holds it for
  every operand beside every other, two and three in a row: a key moved only where the server rejected it or its index served no query, by the planner's word, and holds what the query has, or C#'s text where that is what #706 keeps.
  One that did not move, is taken and holds another value than a query that runs has its reason there by name, and a key that moved has none: a cast of one operand alone made a silently wrong index of a
  loud rejection, `x.Doc + (object)"1" + x.Total` as `[1, 1]5` for `1` and for `[1]`. For the same reason a key that converts two joined as one, `(object)(x.Doc + x.Doc) + "1"`, is told of no cast at all
  (`HoldsTwoCastAsOne`, #781): the query casts the two as one, where the spelling has them in one row, and beside a text the key holds C#'s value today and the query's is another.
  **A `null` written into the lambda is the one it captured,** a constant (`A_null_written_into_the_lambda_is_the_one_it_captured`, a record): the query casts what stands beside the second alone, so
  `(object)x.Path + null` served its query until this and holds the same texts now. Accepted by the maintainer on 2026-12-28, with nothing built to tell the two apart. No other key that served a query moved.
  A concatenation is flattened under a conversion to `object`. An operand that reads nothing
  from the entity is a value and stays the operand it was. The null test of a chain is one
  group over every input, under any conversion, `(a IS NULL AND b IS NULL AND c IS NULL)`,
  as the query writes it. The coalesce a concatenation puts around an operand stays around a
  chain, `coalesce(coalesce(a, b, c), '')`, in the query too. What is stored for two operands
  and for `a + b + c` did not move; no line of the golden corpus moved, and its model
  `ChainModels.Unnamed` holds the new forms. `Every_value_operator_is_swept_inside_itself`
  holds the sweep's rows, `SpellingSweep` and the second provider's `SpellingParityTests`
  theirs, `The_planner_takes_the_index_on_a_chain_for_the_query_EF_Core_writes` and its twin
  for a condition the planner's word on 16 and 18, beside the forms of two operands and the
  expressions as they were written, and `ChainRebuildTests` that a snapshot of `preview.7`
  with such an index is a drop and a create, once.
- **An operand of a `??` and of a concatenation is a `SpelledOperand`** (#535, decided by the
  maintainer on 2026-12-22): its SQL, the C# type of what that SQL is, whether it can be null, and
  whether it is stored as the provider stores its C# type (`ModelFacts.HasDefaultStoreType`, by the
  store type and no converter). SQL Server's `ISNULL` has the type of its first operand: it cuts a
  longer text off, rounds a decimal and overflows
  (`ISNULL_makes_every_operand_what_the_first_is_and_COALESCE_does_not`), so its spelling writes
  it where every operand has one type stored by default, which is when EF Core's query has it, and
  `COALESCE` otherwise. `StoreType` is the column's own, or that of a `??` whose columns all have one, and null
  for anything else, a member of a document among it, whose stated type is `MemberStoreType` (#693), and `IsValue` says that the SQL is a literal, which has no type of its own (#673,
  `SpelledOperandTests` of the second provider). The three are optional, so that a spelling that makes an operand need
  not say them. The type is the SQL's and not the lambda's: `(long?)x.Count ?? x.Total` is
  written without a cast, and its first operand is an `int`. PostgreSQL's and SQLite's spellings
  read neither for a `??`. A string converted to `object` is a string (#537), but in a column with a store
  type of its own, which both providers' queries cast.
- **A null test where a value stands is the spelling's to write** (`SqlSpelling.Value`, #565, decided
  with #535): `x.Open == x.Score.HasValue` is `CASE WHEN … THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END`
  on SQL Server, which has no boolean, and the condition in parentheses where a spelling says
  nothing, which is what PostgreSQL's stored conditions have.
- **What EF Core does to a lambda between its tree and its SQL is mirrored in one file,
  `LambdaTranslator.Normalizing.cs`** (#548, decided by the maintainer on 2026-12-22; read from
  EF Core 11.0.0 and 11.0.1, whose `SqlExpressionFactory`, `SqlNullabilityProcessor` and
  `SqlExpressionSimplifyingExpressionVisitor` are alike). An index serves a query only when the
  two are one expression, and EF Core's query is not the lambda as it stands. Each step is named
  there with the method it mirrors, and a step EF Core gains goes there and not beside the code
  that writes a node:
  - A `??` ends at its first operand that cannot be null, a computed one included, and has none
    twice; one operand stands alone (`Alternatives`, #536). A captured null in front is dropped and
    one at the end is kept, `COALESCE(a, NULL)`, as the query has each.
  - A null test on the left of an `&&`, or `== null` on the left of an `||`, settles its column
    for the right side (`Behind`, `Learned`): a comparison there is written without its null
    compensation, a `??` ends at the column, a concatenation has no `COALESCE` around it. Of a
    group is known what both sides of an OR say, and what either side of an AND does.
  - Two comparisons of one column with values are one list to EF Core, a null among them, and
    settle nothing (`AsOneList`): behind `x.Count != null && x.Count != 0` the query keeps the
    `CASE`, and so does the text. `HasValue` is no comparison with a value and settles its column.
    A member of a JSON document is no column to EF Core and is never settled.
  - In that list itself every value is without its null rows, on whichever side of the null test it
    stands (`InTheList`), as the query's `NOT IN ('a', 'b') AND "Nick" IS NOT NULL` is. With
    another condition between two of the values they are no list, and the second keeps its null rows
    in the query and here (`A_null_test_settles_every_value_of_its_list`).
  - A null test of what cannot be null is dropped from an AND or an OR where another part is left
    (`Decided`). Where it decides the whole it stays: SQL Server takes `[Code] IS NOT NULL` as a
    filter and no constant.
  - What is computed from columns has a cast where it is compared with a wider integer, by the
    store types of the two C# types (`TranslationFacts.Widened(Type, Type)`), and none beside a
    `??` that the query reads as the narrower type (`ReadAs`). A column cast in the lambda has its
    cast in a `??` too where nothing else there says the wider type, beside others as narrow
    included, and beside a wider one where the wider type has facets, `numeric(20,0)`.
  - A `decimal` inside an expression is written by its mapping (`TranslationFacts.LiteralOf`),
    `5.0`, and so is a `ulong`, which PostgreSQL keeps as a `numeric` too. Beside a column through a member it stays the spelling's `5` (#272, above), and in a
    concatenation it is the text C# makes of it, in a condition as the
    fallback inside an operand too, since a condition answers as C# does: `x.Code + (x.Big ?? 5ul)`
    compared `5.0`. In a key that fallback is the query's `5.0` (`Scope.OfACondition`).
- **A key that names the entity and reads nothing of it is refused, where it is written** (#662,
  `ReadsTheRow`, chosen by the coordinating session on 2026-12-27). A `??` ends at its first operand
  that is not null, so `name ?? x.Nick` with a captured text is `'s'` for every row: rejected by
  PostgreSQL by itself (42704), and created as an index over one value when it is a number or anything
  is made of it, `"a" + (name ?? x.Nick)`. EF Core's query leaves such an `ORDER BY` out on the three
  servers. Only a value ends a `??` without a column being read, and `UnboundLambda` has read every
  value, so the model has nothing to add and the binding asks the same function. The message names the
  value that ended the `??`. A key that names no entity is a value on purpose and is taken:
  `pg.Unique(x => 1, where: …)` lets one active row in
  (`A_unique_index_over_one_value_lets_one_row_of_its_condition_in`). A condition is not asked either,
  `where: x => true` is `WHERE TRUE`. The analyzer says `SK2019`, by `ReadsTheRow` of its own, for
  what the code decides: a variable in front of a `??` that can hold null is the factory's to judge.
  `coalesce('s', "Nick")`, which `preview.7` stored, is a row of the PostgreSQL package's table of
  refusals.
- **What the steps do to each other is asked of C#** (`RandomConditionTests`): 4,000 random
  conditions up to four levels deep, from a fixed seed, each true of those of 864 rows its
  compiled lambda is true of. The sweep stops at two constructs and compares texts.
- **What a value or a second operand beside a column means is a grid over every store type, and C#
  over the row its oracle** (#691, `ValueGrid`, with `PgValueGrid` and `SqlServerValueGrid`). Seven
  defects were found in a day, each beside a column whose store type is not its C# type's default,
  and the sweeps saw none: EF Core's query has the same literal. The axes are data: the store types
  of `TakenGrid` under each C# type the provider maps to them, which is read from its mapping source
  (`Every_type_the_provider_maps_is_in_the_grid_or_left_out_with_a_reason`), the values of each type,
  and the places: compared, through a value object's member, behind a `??`, beside a `??` of two columns, which is under a nullable's `Value` (#754), and joined to a text, a
  literal and a number. Each cell is created by the migration's statement over rows that hold the
  values, and its rows are the compiled lambda's over the rows read back. **A cell that is not right
  is a line of the server's file, `ValueGrid.16.txt`, `ValueGrid.18.txt` or `ValueGrid.2022.txt`, and has one
  entry of `Known` in `ValueGridTests`, with its issue** or the page that says it. A type whose `=` passes over two ways to write
  one value, `citext`, a `jsonb`'s blanks, a range's two forms, `binary`, is on the page and refused by nothing (#702, rule 3), and so is
  SQL Server's order of a `uniqueidentifier` (#708). A fix takes its lines
  out, and the entry with the last. `ValueGrid.txt` has the text of every cell, so a run without a server
  fails when a text moves that the server was not asked about; `SCHEMAKIT_WRITE_VALUE_GRID` writes the
  files, and on a runner the new lines are in the failed test's output, behind the file's name. A new
  value, type or place is one line. Each file is held by itself: a column without its line, a cell
  the package does not write and one that is there twice fail. **An entry names the error and not the
  column:** the test invents an error in every right cell, some 20,000 on PostgreSQL, and no entry may take
  one, or a file that is written again hides a new defect under an old issue
  (`Every_cell_that_is_not_right_is_on_the_list_with_its_issue`). `TakesMore`, `DiffersIn` and `IsComparedWith` say
  which rows an entry is about. A store type without its facets is one column, and three that hold no fraction of a
  second stand beside it: EF Core cuts SQL Server's literal to the column's precision, and Npgsql cuts none. Not in it: a property the consumer gives a converter, which is
  `ConvertedPropertyTests`' subject, and the text of a date in a concatenation that is compared, which is refused.
- **A value or a second operand beside a column is taken only for a pair of store type and C# type that grid has measured** (#715,
  decided by the maintainer on 2026-12-27). Any other is refused when the lambda is bound (`RequireMeasured`,
  `LambdaTranslator.Measured.cs`), behind every other rule for the node, so a snapshot is never asked. What the marker lifts is asked there of
  `OutsideTheMarker` and nowhere else. Asked are the
  columns that are compared, stand in a `??` or are joined, and a flag by itself where a value is written beside it; not a null test, a key that is one property, a column
  inside a function, and no member of a JSON document (#726, #732). A `??` of which one operand is written is that operand, `(x.Zone ?? "") == home`. SQL
  by hand takes the question from the one operand beside it, and never from two others in the same chain
  (`A_spelling_is_asked_about_each_column_that_stands_beside_something`). The provider's spelling holds the list,
  `SqlSpelling.IsMeasured`, which says "taken" by default (`A_spelling_that_says_nothing_takes_every_column`). It is handed the
  type of what the column holds, `ModelFacts.StoredAs`: a stated converter's, an enum's and one the type has wherever it stands are
  looked through, and of one the provider chose for the store type alone, a `double`'s in a `real`, the property's type is asked, since that one may cut (#713). The same of an array's elements, but for the converter a type has by itself: a `ulong[]` is in a
  `numeric(20,0)[]`, where a `decimal[]` is cut.
- **A value that does not come back through its property's converter is refused, and no pair of types for being one** (#766, decided by the maintainer on 2026-12-28 in place of
  a refusal of the pair, `ModelFacts.CutOf`). With `HasConversion<short>()` 70000 is 4464, and the condition was true of the rows that hold that. Asked are EF Core's converters and the
  provider's between two numbers, behind a value object too, and any cast of an enum to a number; both ways are the converter's own, and what the consumer's code throws on
  the way back is the reason. What a converter somebody wrote makes of a number is its author's word, and a `char`, a moment and a `Guid` are no numbers. **A decimal in a column of
  floats comes back by its digits or by the conversion, either is enough:** .NET 11 reads 0.1m back from a `double` as 0.1000000000000000055511151231, where .NET 10 read 0.1, and by the conversion back 96 of 100 amounts of
  money were refused. The database and EF Core's query find that row and C# does not, which is a point of the page. No spelling is asked, `Sql.Unchecked` lifts it, and older rules come
  first: an order, a `??` and an expression over such a property are refused by #315, #338 and #549, so all that is left are `==` and `!=` with a value, and an order over an enum that is a
  value object's member. `Every_value_is_refused_exactly_where_it_does_not_come_back` has every pair of number types with arithmetic as its judge, and `UncheckedPairsLiveTests` the rows:
  what is taken is true of C#'s, but for the page's points. The analyzer has no rule, since only the model knows a converter. A member of a JSON document is not asked (#726,
  `A_member_of_a_document_is_not_asked`).
- **What a provider maps with no store type stated is asked as a list of its own** (`MappedByDefault`,
  `Every_type_the_provider_maps_by_itself_is_measured_or_is_on_a_list_with_its_reason` in both packages): every C# type, its array, one with nulls and each collection
  type of the base library, which reflection finds and nobody has written down: a list of six was `ArrayOf`'s own held to itself, and an
  `ObservableCollection<T>` was refused. The store types the grid is made from have no array among them, so a `List<string>` with nothing configured was refused.
  PostgreSQL's package reads what is an `IList<T>` and no set as its array (`ArrayOf`), whose text Npgsql wrote in every cell asked, and so does `StoredAs` for an
  enum's elements. A path and a polygon are lists of points and stay themselves. Any other collection is refused, and EF Core is asked that it throws when it tracks one (`IsTracked`). What is refused there is on a written list, on the page and in
  the changelog, and goes with a column of the grid (#767). An `ImmutableDictionary` stays: it hands out its pairs in another order in each process, below.
- **The list is the grid's columns, and nobody edits it without them.**
  `Each_pair_on_the_list_is_a_column_of_the_grid_and_each_column_is_on_it` holds the two both ways in each package, and that no cell of a
  listed pair is wrong in silence but for what a page says. So a pair is added as a column first, with every server's file, and the list last. **Each cell is
  declared inside `Sql.Unchecked`,** or a pair could not be measured before it is on the list; `HoldUnmarked` asks each column once more without it.
  A pair is on the list exactly where it is a column and no cell of it is wrong in silence but for what a page says; **an open issue excuses none.** So the
  grid has columns that are on no list, `IsCut`: a pair the provider converts though the column does not hold every value, an `int` in a `smallint`, where 65536 is
  0. They are refused by default, stay in the grid to show why, and get no issue (decided by the maintainer on 2026-12-27; #715 has them all). A `uint` in an `integer`
  is on the list: as many numbers as the column has, and no order is taken through that converter.
  A length, a precision and a scale are a family, for a scalar: the grid has each such type with one. An array has none, since Npgsql's literal
  of a `numeric(10,2)[]` is cast to that and cut, but for the two a `ulong[]` and a `char[]` have by themselves. The grid's own types (`mood`, `note`, `pair`) are on
  none, since a consumer's `mood` is another type. An enum without a converter is a family by its C# type.
- **What type a store type is, is asked in one place in each package** (#715, point 8, decided by the maintainer on 2026-12-27): `PgKeyTypes.BareNameOf`, which takes
  off the schema, whatever it is, the quotes and the facets, and `SqlServerStoreTypes.Read`, which takes off brackets, quotes and `sys` alone, since `dbo.Code` is an
  alias type. A rule that compares a store type's text by itself is the defect: `ext.ltree` was no `ltree` to most of them. So a type of one's own named like a
  built-in is read as that on PostgreSQL, which the page says. Two rules ask more: whether it is an enum of the model's, whose schema counts (`IsAnEnum`), and how a
  member of a document is read, which goes by the name Npgsql knows (`NpgsqlSchemaDialect.IsReadAsJson`). **The provider knows a type by its bare name alone**
  and takes the C# type's own mapping under any other: a `TIMESTAMPTZ` beside a `pg_catalog.timestamp`. Where that is another text, the pair is on
  `UnderTheBareNameAlone` and refused. EF Core compares three names by their very text: `DATETIME` in capitals is such another name on SQL Server. **A bare name's
  text stays as the model has it**, `CAST(0 AS BIGINT)`: rewritten, every filter that was stored was dropped and created
  (`A_filter_over_a_type_in_capitals_is_the_one_that_was_stored`). `A_type_under_another_name_is_written_as_under_its_own_or_is_on_no_list` writes every column of the grid under another name and
  holds both ways; the grid's columns `UnderAnotherName` have the servers say of an object what they say of its twin.
- **`Sql.Unchecked(…)` lifts that refusal, the one of an order over an enum type (#720), the one of a value that does not come back (#766) and the one of a key that joins an array (#756), and no other.** Of the last alone the text may be another than what was stored. `UncheckedParts` takes it out of
  the tree ahead of every rule and remembers the members inside by their nodes, so nothing else can read a lambda otherwise for it, and nothing stored moves:
  `Inside_the_marker_each_declaration_is_the_one_preview_7_stored_without_it` holds keys and values verbatim. A package that reads
  a lambda's tree itself takes it out too, as `SqlServerFilters` does, and so does each check of the kernel that compares a node with the parameter:
  `InterfaceMembers` was handed the marker, and `Sql.Unchecked(x).Tag` read another property's column
  (`The_marker_does_not_hide_a_member_the_entity_type_implements_explicitly`). A member read of what is inside is inside, `Sql.Unchecked(x.Tag).Value`. It is generic in what it wraps, `T` to `T`, so one method stands around a comparison, a
  key and a property alike, and the C# type and its nullability stay what they were. Around a value alone it lifts nothing.
- **A value whose parts are in the order of hash codes is refused beside a column unless that order is known to be the same in every process, inside the marker too** (#771,
  `HashOrder`, asked in `ModelFacts` where a mapping writes a value, so for every provider). The marker says what a pair of types means, and this is about what is stored: the
  text was another at each build, `migrations add` dropped and created an index nobody changed, and `Migrate()` threw in four starts of six. It needs no marker to be met: an
  `ImmutableHashSet<string>` beside an `ICollection<string>` is a measured pair on PostgreSQL, and a JSON text on SQL Server. Refused are `ImmutableHashSet`, `ImmutableDictionary`
  and `FrozenSet`, what is nested in one (a builder, the `Keys` and `Values` of an `ImmutableDictionary`), a `ReadOnlySet` around one, and one that is an element written by a
  mapping of its own (`ElementTypeMapping`). **Taken is what was measured to have one order**: numbers, dates, a `Guid` and an enum under the default comparer, one part or none, and a
  `FrozenSet<string>` under an ordinal comparer without a null, of ASCII alone where it ignores case. A type's own hash code cannot be judged, so any other element is refused. Behind a
  converter the model states, what that one made is asked, never what the provider makes of it: `HasConversion<string>()` states none, and SQL Server's JSON converter stands behind
  the model's. No snapshot is asked, since it holds the text. One process has one seed, so `HashOrderTests` has comparers of its own stand in for the others, and
  `What_is_taken_is_one_text_in_real_processes_and_what_is_refused_moves` starts the test assembly six times (`Program`): a new kind of value is a row in its list. **Not seen**
  are a copy, a query over such a set, what a stated converter writes, which may order the parts and is right then, and a class or a dictionary in a `jsonb` inside the marker (#773).
- **Inside it a declaration means what EF Core's query means, and the query is the judge, by its rows** (`UncheckedPairsLiveTests` in both
  packages). A type is one line there and nothing is known of it. A cell that differs from the query and from C# is a defect and gets an issue
  (there is none); one that is C#'s is right, whatever the query's constant is.
- **A key over a concatenation is the one cell of that grid whose oracle is EF Core's query** (#688,
  decided by the maintainer on 2026-12-26, #518's line): it has to hold what the query's expression has over the
  rows, and `EXPLAIN` has to take it for the query. Every key over a `string` that the server takes is.
  Over a type that is no string Npgsql often has no query that runs, `"Address" + INET 'a'`, and the
  server's file has a line for each column that says for which operands; there a key is asked whether it is
  a text at all, which one with a `||` of its own was not (#705), and where the query is another one the key is
  C#'s, on purpose (#706, decided by the maintainer on 2026-12-26): the query is the one that differs, and copied it would put another
  value into a unique index. The package's page says that such an index serves no query, and
  `A_key_that_holds_the_text_of_CSharp_serves_no_query_EF_Core_writes_otherwise` holds the `ltree` in front of a number and the `xml` that can be null. The line `joined as` says for each column with what its `||` makes something else than a
  text. Of the types a `string` can be in those are `jsonb` and `ltree`, and pgvector's `vector` and `halfvec`
  beside itself and a literal, which the grid does not have, and a domain over one of them, which no store type says.
- **Nothing is left out of the SQL but by the model's word, and by the table's** (#548). Where the
  lambda is written the C# types could say it too, but the one thing kept of that translation is
  whether a key is a property (`KeyTarget.Of`), and `x.Code ?? "none"` is none
  (`A_pointless_coalesce_is_no_property_where_it_is_written`). And a required property's column
  is NULL in a row that holds none of its entity type, the optional end of a shared table:
  `CanBeNullInTheTable` asks the table, since a dropped null test would let those rows into the
  index (`A_required_column_that_a_row_of_the_table_may_lack_is_not_taken_for_one_that_cannot_be_null`).
  What is left out is translated all the same, so an unsupported call is refused wherever it
  stands (`What_is_left_out_of_the_SQL_is_refused_all_the_same`).
- **Nothing is left out for a member of a JSON document, or beside `Sql.Raw<T>`** (decided by the
  maintainer on 2026-12-22, with the review of #548's pull request). No table promises that a
  document has a required member's key, so its null test and its `??` stay
  (`A_required_member_of_a_document_may_be_missing_from_it`), and `T` decides the null compensation
  alone (`Nothing_is_left_out_beside_SQL_written_by_hand`). The cost for the member is that EF Core's
  query, which drops both, is not served by such an index.
- **Three steps of EF Core's are not copied, each by decision** (#548,
  `The_narrowing_a_floats_literal_and_the_folding_of_a_constant_are_not_copied`): the narrowing of
  a computed operand by the other side's mapping (`x.Short > x.Text.Length` casts the length to
  `smallint`, which fails for a longer text), the literal of a finite float (#127), and the
  folding of a constant (`f && x.Open`), whose group a stored condition keeps and PostgreSQL
  folds itself.
- **The parity sweep at depth two is what holds all of it** (`DepthTwoCatalogue`,
  `TranslatorDepthTwoTests`, and `SqlServerDepthTwoTests` in the SQL Server package's tests, which
  link the catalogue): every construct of the spelling's tables in every operand slot of every
  construct, some 16,000 lambdas, so that a construct added to a table is crossed with every other
  unasked. A difference is excused by what it is and never by its row: a rewrite of PostgreSQL's
  planner (`PostgresCanonicalForm.DepthTwoRules`), or an accepted difference with its reason
  (`DepthTwo.Accepted`), and one that no row needs fails. The live twins ask the servers:
  `TranslatorDepthTwoLiveTests` builds an index on the translator's text and wants it in the plan of
  EF Core's query, `SqlServerDepthTwoLiveTests` creates every filter the package takes and forces
  it on the query by a hint. Without the steps above 2,492 pairs of texts were served by no index
  on PostgreSQL 18; with them every pair is, but the accepted ones. It was the server that found
  two of the gaps: the offline rules call `COALESCE(a::bigint, 5)` and `coalesce(a, 5)` one
  expression, and the planner does not.
- **Whether `NOT (…)` stays around what cannot be null is the spelling's to say**
  (`SqlSpelling.KeepsNegation`, #412). True unless a spelling says otherwise, which is
  PostgreSQL's and moves nothing it stored: `!(x.Rank > 5)` stays `NOT ({Rank} > 5)`, as 5.x wrote
  it before 5.5.0, and PostgreSQL's planner reads the two as one (`waivers.txt`, `negator`;
  `A_negation_is_pushed_down_to_a_comparison_that_can_be_null` holds the kept forms). False on
  SQL Server: every negation of a lambda is pushed down to what it negates, and the kernel
  writes the complement, with the null rules it has for one that can be null, asked of the model
  when it is finalized (`The_models_facts_decide_and_not_the_annotations`): a derived type's
  column is NULL in its siblings' rows and is negated as one that can be null
  (`A_negation_over_a_derived_types_property_keeps_the_siblings_rows_and_is_no_filter`). SQL
  written by hand keeps its `NOT`, since nothing knows its complement. The member is a yes or no and hands a
  spelling no text (decided by the maintainer on 2026-12-21): with a method that is handed the
  condition and its complement, a spelling could return what is no negation, and each negation
  inside another would double what the kernel translates. It has a default, so a spelling
  written before it writes what it wrote
  (`A_spelling_that_does_not_say_keeps_the_negation_of_what_cannot_be_null`).
- **The accepted constructs are data:** the spelling's `Methods`, `Members` and `LiteralTypes`,
  and the kernel's `NullableMembers`, operator sets and `SilentConversions`. Add a construct to
  a table, not only to the dispatch: the sweep and the analyzer read the tables.
- **A conversion is left out of a template only when it keeps every value on every database**
  (#103): to and from `Nullable<T>`, to a type the source already is, and the pairs of
  `SilentConversions`, which are the widenings between integer types and `char` to `int` (C#
  compares chars as ints). Every other conversion of what the lambda reads from the entity is
  refused, the ones the compiler adds unasked included (`x.Count > 2.5` converts an `int` to a
  `double`): `(int)x.Amount == 2` was stored as `{Amount} = 2`. One pass over the whole lambda
  asks, ahead of the dispatch, because the dispatch takes a conversion off in eight places. A
  conversion of a captured value is C#'s to do, and its result is written. A row added to the
  table is a claim about every provider.
- **A `??` that widens its left side is taken for the pairs of `Conversions.ExactWidenings` alone**
  (#603, decided by the maintainer on 2026-12-23): an integer of up to 32 bits beside a `double`,
  one of up to 16 bits beside a `float`. The compiler writes such a widening into no node of the
  tree, only into the types, so the check of the conversions never met it and `x.Total ?? 0.5`
  over a `long?` was `coalesce("Total", 0.5)`, a `numeric` that keeps what C# rounds. EF Core's
  query writes the same, so the oracle is the rows: `ExactWideningLiveTests` asks the server
  about every pair of the table in every shape, and holds as records what a pair outside it
  would do. A `float?` beside a `double` keeps its value and is outside: PostgreSQL makes a
  `real` of the constant.
- **A `char` beside a number in a `??` is refused, on either side and under a cast to the number,**
  and so is a NaN or an infinity for an integer that is null (#603): the server takes neither
  (42804, 22P02;
  `What_the_server_puts_beside_no_number_is_refused_where_the_lambda_is_written`). The pair `char` to
  `int` stays in `SilentConversions` for a comparison with a value, whose number becomes the character.
  The analyzer says `SK2001` and `SK2010`. Of a value in front of a `??` nothing is asked: C#
  converts it before the database sees it, unless the conversion is a method's, a `decimal`'s or an
  operator of the consumer's, which the tree holds.
- **A `char` compared with a number is refused where both sides read the entity** (#619,
  `Conversions.ComparesACharWithANumber`), computed or not, and is `SK2001` in the build, also where every cast around it
  is left out by itself, `(int)x.Grade == x.Total` over a `long`. No database
  answers as C# does: PostgreSQL has no operator for the two (42883), SQLite compares the character
  and is true of other rows (`SQLite_compares_the_character_and_CSharp_the_code`), and on SQL
  Server a `char` is stored through a converter, so the model refused it already. A value beside a
  `char` is written as the character, and SQL written by hand on one side is not judged. The sweep has
  the pairs as rows that have to be refused (`No_char_is_compared_with_a_number`), since EF Core's query
  has the same text.
- **The code of a `char` is refused wherever it is not compared,** and two kinds of value under `object`
  (#623). `ConversionCheck` refuses a conversion of a `char` to a number by default, and
  `VisitCompared` lets it through beside a value, which is written as the character, beside another
  `char`, beside SQL written by hand and in a null test; a place nobody thought of is refused.
  `x.Str + (int)x.Chr` joined the character in a migration that applied. A conversion around the
  whole key is no part of it: `(int)x.Grade` is the column, and so is `((int?)x.Grade)!.Value`, which
  is why `Conversions.ReadsAChar` peels. SQL written by hand is no `char` whatever its type says.
  `Conversions.Kind` says which types a database keeps apart, and what it says nothing of, an enum or
  a value object, is not judged.
- **Two of one kind under `object` are compared as values,** which is what the database and EF Core's
  query do, where C# compares two references. So a number that is not whole is refused beside an integer
  property, 65.5, which was written as 66 (#625, `Conversions.IsWhole`). It is asked of the number
  alone: to convert it to the property's type and back has another answer on .NET 10 than on 11, and
  the analyzer runs on the build's runtime. One the type has no room for is written as it is and is
  true of no row; a `double` and a `decimal` property take any number. A value of an enum is its number.
- **A type that is `object` says nothing, and what is behind it does** (#643). A `??` under `object` is an
  `object` to C#, so a rule that asks a side's type passes over it: the code of a `char` beside
  `((object?)x.Count ?? x.Small)` was `"Grade" = coalesce("Count", "Small")` (42883), and a NaN beside the same
  `??` was read as an integer (22P02). `KindOf` says the kind and `IntegerOf` the integer, each through the
  operands; the analyzer has the two under the same names. A `??` is an integer to PostgreSQL when every
  operand is, a fallback of 5.0 among them, since it is written `5`; one of 5m, of 5.5 or of a `double` property
  makes it another number, and a NaN is taken there. `KindsFamily.BehindObject` has them all.
- **`KindsFamily` is the guard of both,** 23 properties and expressions under 8 casts and through a
  nullable's `Value` and `HasValue`, beside each other and beside 34 values, in each place a value
  stands. What is taken of it runs on SQLite without a server and on PostgreSQL, and has to be true of
  the rows C# says, or under `object` of the rows whose values are equal (`KindsTests`). It goes the
  way of a declaration, `UnboundLambda` first: asked with the tree as written, a value of an enum was
  refused and the exception it threw was not seen. The analyzer is held to it too, 32,348 rows with the
  keys and with SQL written by hand (`ByHand`), which no database is asked about. A kind of value or a place added there is
  asked everywhere, and `Two_types_stand_beside_each_other_under_object_when_they_are_of_one_kind`
  has the table of kinds.
- **A null test of an enum is taken, however the enum is stored** (#605, decided by the maintainer
  on 2026-12-23): `x.Kind == null` is `IS NULL`, as `HasValue` is. The refusal of a compared enum is
  asked behind it, and a cast around the enum still has to keep its value. The parity sweep has
  the enum columns among its operands.
- **A widening of a compared column is written as EF Core's query writes it** (#125): where the
  column's store type and the wider type's differ, `CAST({Count} AS bigint) = 5`, which
  PostgreSQL parses to the tree of `"Count"::bigint = 5`, and the value by the wider type's
  mapping (`5.0` for `numeric(20,0)`). Without the cast a partial index served no query written
  with the same lambda. `ModelFacts.Widened` asks the store types, for integer types alone and a
  column whose converter keeps every value; `WidenedTo` leaves out C#'s promotion of a narrow
  integer to `int`, as EF Core's `TryRemoveImplicitConvert` does. Where the two store types are
  one (SQLite's `INTEGER`, `byte` and `short` on PostgreSQL) nothing is cast. The sweep's 432
  rows agree with no waiver (`WidenedComparisonTests` asks the planner for one).
- **On the enum's side of a comparison with a value, only a conversion that keeps the enum's
  value is left out** (#287, `KeepsEnum`): to the enum's own number, from there one of
  `SilentConversions`, and to and from `Nullable<T>`. The pass did not visit that side at all,
  since the compiler's conversion of an enum to its number is no conversion of a column, and a
  cast written by hand went unasked with it: `unchecked((byte)x.Status) == 1` was stored as
  `{Status} = 1`. To another enum and to `object` are refused with the rest.
  `A_cast_around_an_enum_that_can_change_its_value_is_refused` has the rows, for an enum over
  `int`, `long` and `byte`, on a property and through the member of a value object, and
  `A_conversion_that_keeps_an_enums_value_is_left_out_as_before` what stays taken.
- **A number an enum is compared with has to be one its underlying type holds** (#299,
  `EnumHolds`). A cast that keeps the enum's value widens it, and the value is then one of
  the wider type: `(long)x.State == 4294967297L`. C# answers such a comparison alike for
  every row. The model made the enum of the number's low bits, since `Enum.ToObject` takes
  any integer: `{State} = 1` was stored, `{Stage} = 'Closed'` for an enum stored as its name,
  and `{Size} > 255` for `(int)x.Size > -1` over a byte. It is refused where the lambda is
  written, for `==`, `!=` and an order alike: a condition that is the same for every row is
  nothing a consumer writes on purpose, and nothing could write one against an enum stored
  as its name. `Held` in the model's facts makes an enum of a
  number of its own type alone, as the second line
  (`A_number_the_enums_type_cannot_hold_has_no_literal`).
  `An_enum_compared_with_a_number_its_type_cannot_hold_is_refused` holds each row's premise
  first, by running the lambda over a row of every enum value, and
  `A_number_at_the_end_of_the_enums_type_is_bound_as_before_and_as_EF_Core_writes_the_enum`
  that the value at each end of the type stays taken, with the text EF Core's query has for
  the enum's own value.
- **The parity sweep is what says a template is right** (`test/…/TranslatorParity`, ported from
  5.x). It reads the tables, crosses every construct with every operand shape, compiles the rows
  with Roslyn and compares the translator and the resolver with EF Core's `ToQueryString()`, both
  parsed with PostgreSQL's precedence. A disagreement is fixed or listed in `waivers.txt` with its
  reason, and a waiver nothing needs any more fails. `TranslatorParityLiveTests` runs the same
  rows on PostgreSQL 18. Members of a JSON document are swept since the
  PostgreSQL package's dialect writes them (#208): the sweep's context is wired through that
  package, and its rows over a document fall under the blocks that waive the same row over a
  column.
- **A literal is written as it is.** 5.x doubled a brace inside a literal for a second template
  grammar it had; the resolver has one grammar and takes nothing inside quotes for a placeholder.
- **`ConvertChecked` is `Convert` wherever a conversion is taken off** (#126). A project compiled
  with `CheckForOverflowUnderflow` has every numeric conversion of a tree as that node, the ones
  the compiler adds unasked included, so `x.Small == 5` was refused there. Every place asks one
  helper (`Conversions.Converted` and what is built on it): match a conversion through it,
  never by its node type.
  The sweep compiles its rows a second time with overflow checks and holds each template, and
  each refusal, to the unchecked one (`A_checked_context_changes_no_row`).
- **`Sql.Raw<T>("…")` in a lambda is SQL written by hand** (#220): a marker in the kernel, unmarked,
  that throws when called. Alone in a lambda it is the SQL as written, which is what a 5.x
  filter is read into, so the two are one object; as a part it stands in parentheses. The
  translator never looks inside: `T` is all that says whether it can be null, a value type not,
  its `Nullable<T>` and a reference type yes. To the translator it reads the entity like a
  parameter (`DependsOnParameter`), so nothing evaluates it as a value, and `UnboundLambda`'s
  visitor of captured values passes over the call and reads its argument. `SqlRawTests` holds
  each rule.
- **Its SQL travels through the translator's one string between two noncharacters** (`RawSql`,
  U+FDD0 and U+FDD1), since the spelling composes text. `RawSql.Template` is the one place that
  makes segments of a translated lambda: what stands between the marks becomes `raw` segments,
  the rest text, a `{Path}` of either a column. A mark is looked for outside single-quoted
  literals only, and SQL that holds one is refused. `KeyTarget.Of` asks the same function, so a
  placeholder alone is the column.
- **The scan of `Sql.Raw` passes over comments** (#547, decided by the maintainer on 2026-12-22):
  an apostrophe in one opened a literal, and behind it a path stayed text and a literal's braces
  became a column. `SqlComments` reads `--` and `/* … */`, outside literals and delimited names,
  nested as PostgreSQL and SQL Server nest them, and where that leaves a block open, not nested,
  which is every text with an inner `/*` that SQLite takes. What a quote in a comment opens ends
  with the comment, and within it a `{Path}` is found as before, so only text that was read
  wrongly is stored otherwise (`A_quote_in_a_comment_opens_no_literal`). The analyzer compiles the
  same file, so that `SK2008` is reported for what the translator refuses. `SqlTemplate.Raw`, which
  the 5.x readers call, reads no comment, as 5.x read none
  (`The_scan_of_a_5x_filter_is_the_one_it_was`).
- **An apostrophe in a delimited name opens no literal either** (#558). `SqlComments` reads the
  text into its comments, literals and names, and the scan asks where a literal is. A name in
  double quotes is one on every database. What the databases do not agree on it reads in each way:
  brackets and backticks as a name (SQL Server, SQLite) or not (PostgreSQL), a comment in another
  (not SQLite). A reading in which something does not end, or a comment ends twice, is none, and
  the first that is left is taken (`An_apostrophe_in_a_delimited_name_opens_no_literal`). Where two
  are left and a brace is in a literal by one alone, `[it's] <> '{Code}' OR [it's] IS NULL`, the text
  is refused at the call and by the analyzer as `SK2008`
  (`Brackets_that_can_be_read_in_two_ways_are_refused_beside_braces`). A brace in a delimited name
  is text, `"a{Q}b"`, and in brackets where it stands beside a letter and the brackets can be no
  subscript, `[a{Q}b]`, since `ARRAY[{P}, 1]` holds a path (#580). A subscript can stand behind a
  word, a name, a path or another bracket, past blanks and comments, `ARRAY [NOT{P}]`, and behind a
  comma within open brackets; not behind `AND` and its like, unless that is a name behind a dot. So
  no path that was read right for PostgreSQL is text, and SQL Server's name behind any other word is
  read as the path it was before. **A path alone between the
  delimiters is the column,** `"{Note}"`: over a column PostgreSQL writes bare that is right SQL, 5.x
  read it so and every published version stored it so. Read as text, a snapshot's working index was
  dropped and one over no column created (`A_placeholder_in_double_quotes_is_the_column`).
- **The reader is held by texts made of pieces whose kind is known** (`SqlCommentsTests`): for each
  database every one, two and three of its pieces in a row, and longer ones at random. Nothing is
  taken out of a value or a name, and a brace is what its piece says or the text is refused. A new
  way to write a quote, a name or a comment gets its piece there.
- **SQL with braces and a literal the scan does not read is refused at the call** (#224), a
  comment left out (#547): a
  backslash before a quote, which in PostgreSQL's escape string does not end the literal, and a
  dollar quote. The kernel's grammar for a placeholder is single quotes, one for every
  provider; it does not learn a provider's literals, it refuses text it would misread. Only
  `Sql.Raw` refuses: a 5.x snapshot's filter is read as 5.x read it.
- **A path in SQL written by hand is asked of the model when it is finalized,** by the
  resolver's own walk (`ModelFacts.Require`): it is the one path of a lambda no compiler saw. So
  the application's own model is refused too, not only `migrations add`.
- **The class is named `Sql`, and a namespace `Sql` nearer to the caller hides it.** The kernel's
  tests have one, which is why `SqlRawTests` has an alias inside its namespace. Decided as
  drafted (plan, Q1); a rename is the maintainer's.
- **A null handed to a function of the spelling is refused where the lambda is written** (#228,
  `NullInputCheck`). The function is NULL when an input is, which the null compensation rests
  on, so `x.Name.Replace("x", null)` was `replace("Name", 'x', NULL)`, NULL for every row; C#
  takes a null newValue for an empty string and throws for a null oldValue. EF Core's query
  writes the same SQL, so the sweep cannot see it. Asked are the inputs of a method of the
  spelling's `Methods` that read nothing from the entity and whose type holds null: each
  argument, and the value the method is called on where that is one. One pass over the whole
  lambda ahead of the dispatch, since a null test of the call, which was `NULL IS NULL`, never
  reaches the dispatch of the call. A value is a constant from the call on (`UnboundLambda`), so
  none becomes null only when the model is finalized
  (`A_null_handed_to_a_function_is_refused_at_the_call_and_none_becomes_null_when_the_model_is_finalized`).
  Not refused, since they answer as C# does: a null in a concatenation, which is the empty
  string, and in a `??`, which is NULL where C#'s is null. A column that can be null is a null for
  some rows and is refused as an argument too (#550, `RequireNeverNull`): the null compensation
  says where the function is NULL, not what the method answers. At the call it is asked what the
  C# types say, and code without annotations says nothing; the model decides the rest. A null
  test in front settles the column here wherever C# says so, a member of a JSON document and a
  list of values included (`Scope.AsCSharp`), since a refusal asks what the lambda means and not
  how a query writes it. What is settled of a document is the document: a member is asked for
  itself, unless it is the one its property's converter stores (`Scope.IsNotNull`,
  `A_null_test_of_a_document_says_nothing_of_its_members`). Of the shipped spellings' methods only `Replace`'s two
  arguments take a type that holds null (`The_inputs_a_null_can_reach_are_Replaces_two`, which
  fails for a method added with such a parameter).
- **Refused where the lambda is written:** a comparison of two enum properties, a `DateTime` or
  `Guid` anywhere but in a comparison with a property, a member of a scalar, a method outside
  the tables.

## The analyzer

`analyzers/CodoMetis.EFCore.SchemaKit.Analyzers` (#31): what the translator refuses where a lambda
is written, reported where it is compiled, as `SK2001` to `SK2011` and `SK2017` to `SK2019`, errors. The translator's
refusal stays, for a compiler that runs no analyzer.

- **It is packed into the kernel's package as its C# analyzer, and is no package of its
  own.** The kernel's project references it with `ReferenceOutputAssembly="false"` and a pack
  target asks its project for the assembly, so the pack checks' artifacts path is taken. It sits
  outside `src/`, where every project is a package. `PackagingConventionTests` holds it in the
  kernel's package alone and no dependency on it.
- **A consumer of the PostgreSQL package alone gets it, with the default reference.** NuGet hands
  a consumer the analyzers of a transitive package although the nuspec's dependency says
  `exclude="Build,Analyzers"` (measured on SDK 11.0.100). Nothing in the nuspec says so, which is
  why the consumer smoke test's `Refused/` holds it: its build has to fail with `SK2001` on the
  refused line and on no other.
- **`netstandard2.0`, Roslyn 4.14.0 as the floor** (SDK 9.0.300, Visual Studio 17.14): Visual
  Studio runs an analyzer on .NET Framework. No list pattern and no index from the end: they
  need `System.Index`. Dependabot leaves the floor alone: every NuGet entry whose projects
  reach the analyzer ignores `Microsoft.CodeAnalysis*` (`DependabotConventionTests`), and the
  packed analyzer's references are held at 4.14.0.0
  (`The_packed_analyzer_references_Roslyn_at_its_floor`, #481).
- **A lambda is a declaration's when its parameter carries an attribute named
  `DeclarationLambdaAttribute`, in any namespace,** with the spelling's provider as its
  argument (#426, decided by the maintainer on 2026-12-21: by name, and no public attribute in
  the kernel). Each package's is internal and its own, the PostgreSQL package's and the SQL
  Server package's (#379), and a package outside the repository writes one in a namespace of
  its own, as the pgvector satellite does, so the public surface gains nothing, and the
  analyzer reads it from the compiled assembly. `ShippedMarkerTests` holds for each package
  that every lambda parameter of the shipped assembly has it, a key's and a carried column's
  too, and compiles a consumer against the shipped assemblies with the analyzer through each
  entry point. A parameter over `Expression<Func<…, bool>>` in its declared form is a
  condition; one over a type parameter is a key, also when it is `bool`.
- **The marker's shape is one constructor argument, a string, and nothing else is a marker**
  (#426). An attribute of the name without an argument, with one that is no string (a number,
  a type, an array of strings) or with more than one, a second left to its default included,
  is passed over as a lambda nobody declared, and the analyzer does not throw: the value of an
  array's constant throws, and did, as `AD0001`
  (`An_attribute_named_like_the_marker_in_another_shape_is_no_marker`). A null string is a
  marker of a provider without a table. What the parameter takes is a named argument, below
  (#409), which leaves the shape as it is. `DeclarationLambdaAnalyzerTests` holds the agreement with the
  translator under a marker in a namespace that is not SchemaKit's too
  (`Under_a_marker_in_another_packages_namespace_a_row_is_reported_exactly_when_the_translator_refuses_it`),
  and the satellite's `HnswAnalyzerTests` over a consumer of `pg.Hnsw(…)`.
- **The tables are text the kernel's tests write from the runtime tables:**
  `Tables/SilentConversions.txt` (`Conversions.SilentConversions`), `Tables/ExactWidenings.txt`
  (`Conversions.ExactWidenings`), `Tables/NullableMembers.txt`
  (`LambdaTranslator.NullableMembers`), and `Tables/Spelling.{Provider}.txt`, the spelling's
  `Methods`, `Members` and `LiteralTypes` by documentation-comment id, and the types of which only
  a finite number has a literal (`F:`), SQL Server's floating-point types. `AnalyzerTablesTests`
  fails on a difference and prints the file. A spelling the analyzer has no table of passes over
  the rules that read one. A construct added to a spelling's table goes into the text with it.
  A provider's name is for a message and a file's has no blank: `SQL Server` is
  `Tables/Spelling.SqlServer.txt`, matched without blanks and case. The two tables are two:
  SQL Server's spelling writes no literal of the unsigned types and the signed byte, so a
  `ushort` that is the fallback of a `??` is `SK2010` under its marker and nothing under
  PostgreSQL's (`Under_SQL_Servers_spelling_a_row_is_reported_exactly_when_the_translator_refuses_it`).
- **Exact agreement with the shipped route at the call is the test** (`DeclarationLambdaAnalyzerTests`):
  over every row of the parity sweep and over rows of conversions, enums and the other shapes,
  with and without overflow checks, a row is reported exactly when `UnboundLambda.Of` refuses it,
  which is what every factory asks. It reads what the lambda captured first; `LambdaTranslator`
  asked with the tree as written agreed with the analyzer's defect of #602. A refusal the
  translator gains at the call fails there until the analyzer has its rule. What only the model
  refuses, when it is finalized, is no rule of the analyzer's.
- **Two generated grids hold the same under every marker and role** (#602, `AnalyzerGridTests`,
  `AnalyzerGrid`): every form of a value, a constant, a variable, one that can hold null, each
  under every cast and boxed, in every place a value stands (7,916 rows), and a property of
  every type under a plus, in a text, under every cast and beside every other, a `char` under two casts too (5,040 rows). A
  type or a cast is a word in a list there, and what does not compile is no row. The catalogue of
  the sweep at depth two (#548) is run the same way, 18,937 rows, and so are the shapes it does not
  nest (`A_shape_is_reported_exactly_when_the_factory_refuses_it`).
- **What reads the entity and has no translation is `SK2019`** (#604, decided by the maintainer on
  2026-12-23; the id has a second descriptor for a key that reads nothing of the row, #662), by `Translated`, which is the translator's dispatch as a closed list: a case added
  to `Visit` or `VisitPredicate` is added there, and a node nobody thought of is reported. It has
  the two positions those two are, a condition and a value: `x.Paid == (x.Kind > 1)` has a
  condition where a value stands, and `(bool)x.Sent` a value where a condition does. A node
  another rule names keeps that rule's id, `SK2005` for a method and `SK2006` for an operator, and
  under the role `Path` a lambda that is more than one property is `SK2012` alone. Under a marker
  whose spelling the analyzer has no table of, an indexer and a member of what it returns are
  passed over, as a method is: the spelling may have them (`AnalyzerGrid.WithoutATable`, whose
  verdicts are held one way, that nothing taken is reported).
- **What reads the entity is one answer, `Operations.Reads`, and a constant reads nothing**
  (#602, from the review of #607): `nameof(x.Code)` has `x.Code` under it in the operations and is the
  text in the lambda the compiler makes. Three copies of the walk each reported it.
  `Operations.AsCompiled` is what the compiler leaves out of a tree: C#'s own plus, and a `?:` whose
  condition is a constant. It keeps an `&&` and an `||` with a constant, unless the whole is one.
  A walk from a member to what it is read of goes through `Operations.Target`, never through the
  operation's instance: `(true ? x : null!).Code` is `x.Code` (#620), and
  `The_entity_behind_a_constant_choice_is_the_entity` asks every shape once more with the entity
  behind such a choice.
- **A rule reports only what is decided by the code, and the grid says what that is:** a row with a
  variable is asked with several values of its type, a null among them, and is to be reported
  exactly when the factory refuses it with every one. Code over a type parameter is held the
  same way, over the types it is called with
  (`Under_a_type_parameter_a_lambda_is_reported_exactly_when_the_factory_refuses_it_for_every_type`).
  Each gap is a refusal the translator still makes when the model is built.
- **A value is judged as it is written, by `ValueRules` alone** (#602): `(int)Kind.Final` is a
  number and no enum, since the compiler folds a constant and `UnboundLambda` evaluates a
  variable before the translator sees either. Only what leaves the object the same is looked
  through: a box, a cast to an interface or a base class, and the way into a `Nullable<T>`. What
  a variable of `object`, an interface or a type parameter holds is not said, and neither is
  whether one that can hold null does. `Operations.Unconverted` is for what reads the entity,
  where the conversion around a column is the question; asked of a value, it was the defect.
- **A form whose type and value the code decides is said, whatever C# calls it** (#644): `string.Empty`, a text
  joined to anything, an interpolated string, an `as` that is always taken, `new decimal(65.5)`, and a `??` or
  a `?:` of values, whose sides are asked one by one (`Choices`). `AnalyzerGridTests.DecidedForms` has each in
  every slot; a new form is one line there. What a method or a property of a library returns is not decided,
  whatever its annotation promises, and stays the factory's
  (`What_a_method_returns_is_the_factorys_to_judge`).
- **A value under a conversion of the consumer's own is what the operator makes** (#743): `UnboundLambda`
  has run it, so `(x.Made ?? x.Made) == "a"` compares a `Made`. The code decides the type; whether it is a
  null, the operator's signature says (`ValueRules.MakesANull`), the one signature trusted here: a
  return type annotated as no null, `[return: …]` attributes included, and for a value that can be null
  only when the parameter takes one. `[return: NotNullIfNotNull]` says what becomes of a null also on a
  type that promises a value. `Made(string s)` handed a variable, `Made?` and code without
  annotations are passed over, and so is a text or an object an operator makes of a struct that is no
  constant: every struct has a default no constructor made, and `string(Slug s) => s._v` hands out a
  null for it. The type is the one the operator says, and what it hands out may be a derived one, so
  `SK2006` passes over `x.Round == "a"` under `Shape(string)` (`ValueRules.IsMadeByAnOperator`) and
  reports `new Shape()` there. Each operator of `AnalyzerGridTests.OwnModel` hands out a null wherever
  its signature leaves room for one, so a false report fails there. A null under such an operator is no
  null the code decides (`IsDecidedNull`). SQL Server's filter asks the same value (#764), and `RoleRules`
  with it.
- **What a value made of constants is, `Folding` says, also where the compiler calls it none** (#772): with
  `Sql.Unchecked` anywhere in it, a call the compiler folds nothing around, and behind a box or a
  `Nullable<T>`. `x.Small ?? (double)Sql.Unchecked(float.PositiveInfinity)` was refused by the factory and not
  reported, and so were a sign, an operator, a `?:` whose condition holds the marker, and the text of
  `Sql.Raw(Sql.Unchecked("…"))`. Numbers are evaluated a node at a time as an expression tree, as the factory
  does, so there is no second table of C#'s arithmetic. Every rule asks it (`ValueRules.Constant`,
  `IsDecidedNull`), and none reads `ConstantValue` of a value by itself.
- **It keeps the type of the object beside the value, since an enum is its number there** (`Folded`): an `as` and
  a comparison under `object` ask the type. Read by the number alone, `5.5 as int?` was 5.5, which is a null, and
  `(object)5 == (object)5` true, which is two boxes and false: two errors in the build for lambdas the factory
  takes. A false report is a blocker and a miss is the factory's to refuse, so what is not known is not decided:
  what C# throws for; an integer made of a number it cannot hold; two texts compared under `object`, which are
  one object or not; an `as` to a type with a type parameter in it; the text of a number, the culture's; and what
  is computed with a decimal made of a `double`, whose last digits are the runtime's (#625): 65.00000000000001 is
  65 on .NET 10 and none on .NET 11. Of such a decimal it is said that it is no whole number, where it is none on
  both, and it is a constant like any other where it has no more digits than both keep, 65.5. One thing C# throws
  for is folded all the same: Roslyn says of no conversion to or from an enum or a `Nullable<T>` that it is checked,
  so `checked((byte)(int?)Sql.Unchecked(300))` is 44 here. The factory throws too, so no verdict is wrong for it
  (`A_checked_conversion_of_an_enum_or_a_nullable_is_folded_as_an_unchecked_one`, a record).
- **`FoldingTests` holds the value and the type of each folded form to what C# makes of it,** every constant
  under everything written around one and beside every other, and at random three deep; what is not decided there
  has a reason in `IsLeftOpen`. A verdict mostly reads a type, so an operator folded as another passed the grids
  of verdicts alone. A constant, a form or an operator is one line in its lists.
  `A_constant_with_the_marker_in_it_is_reported_exactly_when_the_factory_refuses_it` puts the marker around each
  part of a form in turn and around all of them (`AtEveryDepth`), with slots whose verdict a bool decides; there a
  constant or a form is one line in `Constants`, `Around`, `AroundAlone` or `AroundInFull`.
- **The left side of a `+` is walked in a loop** (`Folding.Fold`). Descended, a text of three thousand parts with the
  marker in it ended the compiler with its stack, which is no `AD0001`
  (`A_long_text_is_walked_and_not_descended`, on a stack of 1 MB). That is `Folding` alone: `Operations.Reads`
  descends, once for each operand, and a text of some three thousand ends a compiler there, as it did before
  (#789).
- **A key that is a value alone is asked the literal rule as a value beside a property is** (#752, `Check.Literal`):
  `x => Guid.Empty` is `SK2010`, `x => 1` is taken, and under the role `Path` either is `SK2012` alone.
  The slot `V` of `AnalyzerGridTests.KeySlots` has every form of a value there.
- **A comparison with a variable that can hold null counts as a null test** for `SK2017`:
  `x.Nick != none && x.Code.Replace("a", x.Nick) == "b"` is taken where `none` is null. And
  `[NotNull]` and `[MaybeNull]` go before the annotation, as `NullabilityInfoContext` reads them,
  and what a generic base type declares as `T` can be null unless its constraint says otherwise,
  whatever a derived type closes it with.
- **`Sql.Unchecked` is nothing to it either** (#715, `Operations.AsCompiled`): what is inside
  is reported as without it, at whatever depth of a value it stands (#772, `Folding`). `A_shape_inside_the_marker_is_reported_exactly_when_the_factory_refuses_it` and its twin for a value hold it, and found that
  a cast around a value in the marker was read otherwise by both. Whether a pair is measured only the model knows, so there is no rule for that.
- **A plus in front of a number is nothing** (`Operations.AsCompiled`): the compiler writes none into
  the tree, so a path under one is a path. An operator + of the consumer's own is `SK2006`.
- **An id is permanent once it ships,** as `SK1001` is. `AnalyzerReleases.Unshipped.md` lists
  them until the release that ships them moves them to `Shipped`. Id, category and severity of
  each are held by `Every_rule_of_the_analyzer_has_the_id_the_category_and_the_severity_written_out`.
- **A null handed to a method of the spelling's table is `SK2017`** (#228), on the null, for what
  the code decides: the null literal, a constant that is null, and `default` of a reference type
  or a `Nullable<T>`, under any conversion. A variable that holds null is the translator's to
  refuse where the lambda is written, and the agreement test holds those rows apart on purpose
  (`A_null_handed_to_a_method_is_reported_exactly_when_the_code_decides_it_and_the_translator_refuses_it`).
  The translator's own refusal, under no role.
- **A type's own `==` beside another type is `SK2006`, and a text under `object` beside a type that is
  none `SK2001`** (#649, #636), each under a descriptor of its own, as the three of `SK2001` had. A value that can
  be null may be a null test and is the translator's
  (`An_own_operator_and_a_text_beside_another_type_are_reported_exactly_when_the_factory_refuses_them`).
- **A property that can be null is `SK2017` too, and the text of a value is `SK2018`** (#550, #518):
  `Nullability` is the translator's `CanBeNull` and `Learned` over operations, by what the C#
  types say, and `Texts` its `TextCheck`, in a condition alone. Held row by row, in each shape
  that settles a property and each that does not
  (`What_answers_otherwise_than_CSharp_is_reported_exactly_when_the_translator_refuses_it`). A
  captured variable of type `object` is not judged.
- **Waiting for its subject:** a function not marked immutable (`[SchemaFunction]`, #349)
  gets its rule with it.
- **A marker states a role where its parameter takes fewer lambdas than the translator takes**
  (#409, decided by the maintainer on 2026-12-21: the rules key on a role the marker states,
  not on its provider). The role is the named argument `Role`, a string, which the package's
  attribute has as a property: `[DeclarationLambda("SQL Server", Role = "Path")]`. Named and
  not a second positional argument, so the constructor keeps #426's shape and every marker
  written for it, a third party's included, means what it meant; a string and not an enum, so
  it is read from a compiled assembly without a shared type. A role that is no string, or one
  the analyzer does not know, has no rule and takes no other rule away
  (`An_attribute_named_like_the_marker_in_another_shape_is_no_marker`). The rules are in
  `RoleRules`.
- **Two roles, each a refusal of a factory at the call:** `Path`, one property and nothing
  else, what `KeyTarget.Of` makes a `Column` of (`SK2012`): SQL Server's key and carried
  column (`SqlServerPaths`), PostgreSQL's `include:` (`Indexes.Paths`) and the pgvector
  satellite's key. Conversions and a nullable's `Value` are passed over, `Sql.Raw` is a path
  when its constant is a placeholder alone, and SQL that is no constant is not judged.
  `SqlServerFilter`, the forms of `SqlServerFilters.RequireForm`, which are SQL Server's
  grammar and no other database's, which is why the name says so: an OR (`SK2013`),
  something computed from a property (`SK2014`), two properties (`SK2015`), a value first
  (`SK2016`), ids in the order #409 lists them. A comparison with a value that may be null is
  not judged, since the package passes a null over and only a constant, a value type or what an
  operator's signature promises is known at compile time (`ValueRules.Of`); neither is SQL written by hand. What `RequireTaken` refuses at the
  diff is no rule.
- **The agreement is with the package's factory, in both directions:** `SqlServerAnalyzerTests`
  reads the rows of `SqlServerFilterForms` and the refused declarations of
  `SqlServerIndexDeclarationTests` from their source and runs each through the shipped
  factory; `Under_a_role_a_row_is_reported_exactly_when_the_package_refuses_it_at_the_call`
  holds both roles under a third party's marker, with `KeyTarget.Of` and
  `SqlServerSchema.Where` as the oracle; `HnswAnalyzerTests` the satellite's key. Each with
  and without overflow checks. `ShippedMarkerTests` holds that every lambda parameter of the
  SQL Server package states the role its factory enforces, a condition `SqlServerFilter` and
  any other `Path`, and that PostgreSQL's `include:` states `Path` and nothing else of it a
  role. Under SQL Server's markers a `??` compared is `SK2014` beside `SK2010`, since the
  package refuses it at the call for its form.
- **A cast of the entity to a derived class that a member is read on is a step of a path,**
  `((Stay)x).GuestId` and `(x as Stay)!.GuestId` (#85, `Operations.IsDerivedStep`), as the
  translator takes it, and no `SK2002`; one that is not read for a member is a conversion as
  before. A type parameter is a class its constraint names or one derived from it, so
  `(x as Rush)!.Hours` with `T : Order` is the step (#602). Under the role `Path` such a lambda is
  one property, so `SK2012` passes it. The SQL
  Server package's `SqlServerFilters` takes the `as` form for a property beside the cast.
- **A value beside no column is judged as the translator writes it** (#410): a struct the
  compiler boxed, as into a concatenation (`x.Str + c` with a `Guid`, or a `ushort` under SQL
  Server's spelling), as the struct, since the translator evaluates the box; and an enum like
  any struct, since no spelling has a literal of one. An enum compared with a property is the
  mapping's to write and is passed over. Both rows are in `DeclarationLambdaAnalyzerTests`'
  rows of a value beside no column, under each spelling.

## The resolver

`src/CodoMetis.EFCore.SchemaKit/Resolution` (`design/schemakit-core-plan.md`, section 3.5; #43 lists
what is still missing: a member of a collection's element, an owned type mapped to JSON).

- **The resolver is two** (#444). `SchemaResolver` has what needs no table: `Dialect`, `Sql`,
  and `DefaultSchema`, the schema an object without one is in, which is the model's default
  schema and failing that the dialect's (`DefaultSchemas.Of`, the rule of
  `NameClaims.DefaultSchemaOf`), each side of a diff from its own model. `TableResolver` derives
  from it with `Table`, `Column`, `Template`, `StoreType` and `Name`. `SchemaResolverFactory`
  makes a `ModelSchemaResolver` for a declaration of an entity type and a
  `ModelDeclarationResolver` for one of the model, which the planner hands its contributor (#445,
  `A_contributor_of_the_model_is_handed_a_resolver_without_a_table`). `ContractValueTests` holds
  which member is on which.
- **It reads metadata only,** which is what a configured model and a snapshot have in common. Every
  rule is tested on both (`SchemaResolverTests`, through `Harness/Snapshots.cs`): an answer that
  differs between them is a migration nobody asked for, or one that is missing.
- **A snapshot is a property bag without converters.** `Email.Value` resolves to the column on a
  model only when the converter stores exactly that member: its `ConvertToProviderExpression` is
  `e => e.Value`. The member's type alone was the rule, 5.x's, and a second string member of the value object, its domain,
  named the whole column (#222). On a snapshot the member is taken as it is.
  Refusing it there lets the first `migrations add` pass and fails every diff after it.
- **A converter that names no member is refused with what to write instead** (#248). A library
  writes the converter of its value objects as a method call, on the type mapping and with
  nothing on the property (CodoMetis.TypeKit, measured on EF Core 11), and no metadata of EF
  Core's says which member such a converter stores. `PropertyPaths.Walk` tells that refusal
  from the other two, a property without a converter and a converter written as another
  member, which must not say to name the property: that would be the index on the whole
  column of #222. What the refusal names is held as the object 5.x stored by
  `LegacyValueObjectHandoverTests`: the property for the member by itself and where it is
  compared with a value, `Sql.Raw<T>` with the property's path for an expression over it.
  A converter does not get to say which member it stores (decided 2026-11-28 with #248, which
  has the measurements): an annotation for it would be in every snapshot and read from none,
  and the kernel could not check it. A marker that keeps an expression over such a property a
  lambda is #266, to decide before `rc.1`; nothing of it is built.
- **A converter written on a property that can be null names its member through the
  nullable's value** (#261): `HasConversion(v => v!.Value.Value, …)` on a `Handle?` takes the
  `Nullable<T>`, and its expression is `v => v.Value.Value`. That is the member, as
  `v => v.Value` is for a converter over the struct. It was refused as a converter that names
  none, with the advice to write the one form such a property has no lambda for. The resolver
  itself takes no `Value` of a nullable in a path: the translator hands it none, and a
  snapshot has no nullable (`A_path_below_a_struct_that_can_be_null_resolves_on_the_model_and_on_its_snapshot`).
  Only a `Nullable<T>`'s value is looked through, told by its declaring type and not by its
  name: a struct's own member `Value` is a member, and `d => d.Value.Text` stores a member of a
  member and names none of the value object's. By the name alone it was a converter that
  stores `Dial.Text`, another string
  (`A_structs_own_member_named_Value_is_not_looked_through_in_a_converter`).
- **A converter that changes the member on its way to the column is one that is written
  otherwise** (#272). `r => (int)r.Value` over a decimal counted as a converter written as
  `Value`, and a value compared with a member is the spelling's to write, as it is:
  `x.Rating.Value == 2.5m` was `{Rating.Value} = 2.5` against a column that holds 2, true of
  no row, where the same comparison on the property is `{Rating} = 2`, by the mapping. The
  walk asks every conversion around the member (`KeepsTheMember`): to and from `Nullable<T>`
  it is the member, under a widening of `SilentConversions` but `char` to `int`, and from an
  integer to a `decimal`, which is how Npgsql and SQL Server store a `ulong` behind
  `v => v.Value` with no cast written
  (`A_provider_puts_a_conversion_of_its_own_around_a_member_it_has_no_type_for`). Anything
  else is refused with the conversion named, and with what to write: the property by itself,
  `==` or `!=` on the property with a value of its own type, SQL for the rest. An operator of
  the consumer's own is among the refused, and so is a `char` stored as its number, where the
  value was written as the character.
- **An enum member is not asked about its conversion.** EF Core puts the conversion to the
  column's number around the member itself, a narrowing for a `smallint` column, in the node
  a cast by hand is; and the model writes a value compared with an enum through the same
  conversion (#262), so the condition is the one EF Core's query has on the property
  (`A_member_stored_under_a_conversion_that_keeps_it_is_bound_as_before`).
- **Nothing a model that still builds stores moved with #272, and a snapshot from before is
  read.** A snapshot has no converter and takes the member.
  `A_snapshot_of_preview_3_through_such_a_member_is_read_and_is_the_model_on_the_property_but_for_the_wrong_condition`
  compiles the snapshot `preview.3` scaffolded for a model through such a member, and holds
  what the model on the property scaffolds against it, up and down: nothing for the key, for
  a condition whose value the conversion does not change and for a condition kept as SQL, and
  a drop and a create for the condition that compared 2.5 with a column of integers. A key
  that is such a member by itself is refused at the diff, a condition when the model is built.
- **A path names a derived type that shares the table by its full name in parentheses,**
  `(Shop.Stay).GuestId` (#85, decided by the maintainer on 2026-12-21 with #43). A declaration
  sits on the type that owns the table (#82), and two siblings may each have a property of one
  name, which EF Core maps to two columns. The name is the entity type's `Name`, the same text in
  a configured model and in its compiled snapshot on the three providers (measured: a nested
  class `Shop.Outer+Nested`, a generic `Shop.Gen<int>`, a tuple argument
  `System.ValueTuple<int, string>`); a short name can be two types of one hierarchy. No name EF
  Core gives holds a parenthesis, and no property name does, so the type ends at the last `).`
  (`DerivedType.Split`), and `ModelSchemaResolver.IsPropertyPath` refuses a parenthesis, a brace,
  a quote and a line break in it. No path of before began with `(`, so no stored path, key or
  corpus line moved, and it stays in epoch 1: nothing that was taken resolves otherwise. The walk
  matches the name whole against the declaring type's derived types (`DerivedType.Find`) and
  starts there, and refuses with both types named the declaring type itself, a type that is not
  derived from it and a derived type with a table of its own (TPT, TPC)
  (`DerivedTypePathTests` of the kernel, on the three providers, on the model and its snapshot).
  The column is NULL in the rows of every other type whatever the property says, so
  `ModelFacts.CanBeNull` answers true for such a path, and `!=` gets EF Core's null test.
  In a lambda `((Stay)x).GuestId` and `(x as Stay)!.GuestId` are that path, as EF Core's query
  writes them alike (`Conversions.DerivedStep`, `PathTo`, and the conversion check skips the cast
  where a member is read on it); `DerivedType.NameOf` asks a `ModelBuilder` with no conventions for
  the name, since a key becomes a path where it is written, before any model exists. A 5.x
  snapshot with the object on the derived type is read and is the model on the base type, no
  operations both ways (`A_5x_snapshot_with_the_objects_on_the_derived_type_is_the_model_on_the_base_type_both_ways`).
  5.x took `{…}` for a placeholder only around dotted identifiers, and a filter of 5.x with
  `{(Ns.Type).Name}` in it is a column to `SqlTemplate.Raw` now, held as a record
  (`A_5x_filter_with_a_type_in_braces_is_a_column_now_where_5x_took_it_for_text`).
- **The column is asked of the declared property** (`GetColumnName(storeObject)`), never looked up
  by name in the table.
- **A path into a JSON document is the provider's to write** (#208). `PropertyPaths.Walk` is
  the one walk: a complex property mapped to a JSON column starts a document, and what is
  below it is named as the JSON names it (`HasJsonPropertyName`). A path that ends at the
  document, or at a top-level complex collection, is the column that holds it, a plain column
  on every provider. Anything inside is what `ISchemaDialect.JsonMember` answers for a
  `JsonMember` (the container, the names, a kind, the store type, the mapping), and
  `resolver.Column` hands it on as an expression that reads the container as an `Expression`.
  The kernel's own dialect refuses: a member written otherwise than the provider's queries
  write it is an index no query uses. In a template a member stands in parentheses.
- **A member's type is its mapping's, a column type stated for it included** (#553, decided by the
  maintainer on 2026-12-22 against #208, whose measurement does not hold on EF Core 11.0.0: the
  snapshot keeps `HasColumnType` of a member, on the three providers). The query casts to the
  stated type, and so does the index. `PgJsonMemberStatedTypeTests` has the pairs of a C# type and
  a stated one, each held to the query, on the model and on its snapshot, and
  `PgJsonMemberStatedTypeLiveTests` asks the planner; it is no new epoch, since what is taken now
  was refused. A model that was never initialized holds no mapping on a member: the resolver then
  asks the provider's mapping source, as the binder does.
- **A member whose type the snapshot does not keep is refused of the own model, `SK1011`,
  `JsonMemberTypeNotKept`** (#553). A snapshot holds a converted member in the type its converter
  writes, with the type that was stated and without the facets the converter's mapping adds: a
  `long` under `HasColumnType("numeric")` is `numeric(20,0)` to the query and `numeric` to the
  snapshot, and each migration dropped the index and created it again. And EF Core writes no scale of
  0 into a snapshot, for a member with a converter or without: `HasPrecision(12, 0)` is
  `HasPrecision(12)` there, which SQL Server's dialect casts to `decimal(12,2)`. The resolver asks for the
  snapshot's mapping beside the model's and compares what the dialect writes for the two, on every
  provider. The way out is the type the message names, stated. `PgJsonMemberTypeGridTests` is the
  guard: every kind of member by every stated type, held to the query and to its own snapshot, Up,
  Down and as `migrations remove` asks, and a refusal has to be of two objects that differ: what is
  compared is the SQL and not the type, or every number, date and `Guid` stored as text is refused. A primitive collection has no mapping of its own here: its
  stated type never reaches the SQL, and asking for it threw out of Npgsql's mapping source.
- **A path through a collection is refused, and read in a snapshot** (#545): the published 5.6.0
  wrote one in a filter as any member, `"Doc" #>> '{Pages,No}'`, which PostgreSQL takes and which is
  NULL in every row (`What_5x_built_is_dropped_and_written_again_as_5x_wrote_it`). And a path into an owned type mapped with
  `ToJson()` names no property: that one is a navigation, and stays out until its snapshot's
  paths are measured.
- **A path that ends on a complex property spread over columns is refused, and where the
  property can be null the refusal names the null test to write** (#279, decided by the
  maintainer on 2026-12-21: parity with EF Core's query for `x.Place.HasValue` and
  `x.Place != null` is 11.x's). EF Core's query tests the complex type's discriminator where
  it has one, and otherwise the first of its scalar properties that has to have a value, in
  the model's order, which is by name: struct `{string? Aa; int Zeta; string Beta}` is
  `"Place_Beta" IS NOT NULL`, and a required complex property among the members is passed
  over (measured on the three providers). EF Core refuses an optional complex property that
  has neither. `PropertyPaths.NullTest` names it from the model: the member as C# reaches it
  (`x.Place!.Value.Beta`, `x.Note!.Text`, `x.Leg.To!.Value.Beta`), or the discriminator by
  its path in `Sql.Raw<bool>("{Open.Discriminator} IS NOT NULL")`, which no lambda names. A
  member that can itself be null selects other rows, and another required one the same rows
  under a condition no query has. `RefusalAdviceTests`'
  `A_null_test_on_a_complex_property_is_refused_with_the_member_EF_Core_tests_named` binds
  each form the message names and holds its statement to EF Core's `ToQueryString()` for the
  lambda that was written, with a struct whose members are declared out of the model's order
  and one where a renamed member sorts first. The refusal stays where the model is finalized:
  the C# types do not tell a complex property from a converted scalar one, so the analyzer
  has no rule for it.
- **A null test on a document mapped with `ToJson()` is its column's** (#279, decided by the
  maintainer on 2026-12-21 to take in preview.7). The resolver took the path that ends at a
  document as a column already (#208); `ModelFacts.CanBeNull` asks the walk, so `x.Extra != null`,
  `x.Extra == null` and `x.Card.HasValue` over a struct are `"Extra" IS NOT NULL` and the rest,
  read as any column is, a condition's where the contributor puts it
  (`DocumentNullTestTests`, on the three providers, on the model and on its snapshot, against
  `ToQueryString()`). An object or a collection inside a document is refused with its reason:
  the dialect writes it as JSON (`->` on PostgreSQL) where EF Core's query reads it as text
  (`->>`), and a member that holds JSON null is no SQL NULL as JSON. A document compared with
  anything but null is refused by `PropertyPaths.Find` as a document. Nothing that was taken
  before moved, so no epoch: both forms were refused until then. The parity sweep does not
  carry it: its operands are scalars crossed with constructs, and a null test of a document is
  neither.
- **A default name takes the container and the JSON names,** `IX_people_prefsRank`, 5.x's rule,
  never the SQL. Under a rename of the container column the SQL takes the new name and the
  name does not: a rename of the index in place
  (`Renaming_the_documents_column`).
- **The end of SQL written by hand is the resolver's to write,** in one place for every provider
  (#546): a line comment is ended ahead of a package's text behind it, a parenthesis or the next
  condition, and a terminator is taken off, wherever in the template the SQL stands (#511's rule,
  which was SQL Server's; #545). A column right behind SQL by hand is a part of it, in its
  comment too, so nothing is broken ahead of it. What stands before a terminator stays, the line
  break that ends a comment too. One with only blanks and comments behind it is at the end as
  well (#557): on the comment's line the statement's own terminator was in the comment and nothing
  was wrong, and behind the line break it was a second one, which no idempotent script of
  PostgreSQL's takes, so the line break alone broke a condition that applied on every way. One
  ahead of a comment goes only where every reading of the text says it is one
  (`SqlComments.Terminators`): brackets and backticks as names or not, a comment in another or
  not, a dollar quote or not, a backslash that escapes or not, each reading in which everything
  ends. `$$a; -- c$$` is a value, and `[it's] IS NOT NULL AND [Note] <> N'a; -- b'` has one behind a
  name: read one way alone, each lost a character without a word. Where the readings do not agree the
  `;` stays, and each provider package takes it out by its server's own reading (#657, below with
  `PgCarried`; #670, with `SqlServerText`). SQL that is nothing else is left, for `SchemaSql` or the
  server to refuse, since a condition without it would be none
  (`A_terminator_at_the_end_of_SQL_by_hand_is_taken_off`,
  `A_comment_at_the_end_of_SQL_by_hand_ends_before_what_the_kernel_writes_behind_it`).
- **The resolver scans nothing.** A template arrives as segments: text is written as it is, a
  column segment is resolved by its path.
- **A fragment records what it reads,** and composition keeps it. SQL written by hand depends on
  the whole table, beside the columns it names by a path; a package's own text on nothing.
  `SqlFragment` still compares by its text alone.
- **`StoreType(path)` is the column's type as the model states it,** asked of the declared
  property in the table like its column. A snapshot records it, so both sides answer alike.
- **`TableResolver.Collation(path)` is the collation the column states, and null where it states none**
  (#285): the property's own `UseCollation`, asked of the declared property in the table,
  never the model's collation for the database, which a column without its own does not name.
  A snapshot records the property's collation, so both sides answer alike, on the three
  providers (`A_paths_collation_is_the_one_its_column_states_on_the_model_and_on_its_snapshot`,
  with a model that states a collation for the database), and under a diff's renames, which
  move the column and not what it states
  (`Under_renames_a_columns_collation_is_the_one_the_source_states`). A path with no column in
  the table is refused with `MissingColumn`, as for its column and its type
  (`A_collation_of_a_property_with_no_column_in_the_table_is_refused_as_its_column_is`). A
  member of a JSON document and the document itself have no column: null, and a member the
  model gives a collation anyway is refused, since a snapshot keeps the annotation and the
  database holds no such collation
  (`A_member_of_a_document_that_states_a_collation_is_refused_on_the_model_and_on_its_snapshot`).
  Null is not a name: which collation a column that states none has is the database's to
  say, by its type.
- **A default name is built from tokens, not from SQL:** a column's name, a template's letters and
  digits. Rendering a part differently must not rename the object.
- **Under EF Core's renames (`ISchemaRenames`) the SQL takes the new names and a default name does
  not.** Only the planner hands a resolver renames, for the source side of a diff.
- **What a method returns for an input it accepted is epoch 1.** Changing it is a new epoch
  (`ResolutionEpoch`), and a declaration of an epoch the version does not know is refused.
- **The golden corpus holds the epoch** (#33, `GoldenCorpusTests`, `GoldenCorpus/epoch-1.txt`):
  the create statement of every declaration of seventeen PostgreSQL models (every kind of JSON member,
  the 32 indexes 5.x built, two exclusion constraints, the row guard's function in two schemas,
  whose body is permanent, delete guards over every kind of JSON member, a `??` inside a
  `??` and a concatenation inside a concatenation, #519, one with no text in front, #656, one of a
  string that is no text to the server, #673, one lambda of each shape EF Core shortens or casts,
  #548, a negative interval, #665, a key over what is no string beside a literal, #705, and one with a cast of the query, #747 and #757), from the configured model and from its
  snapshot, which must agree. A change that moves a line fails until it is taken back or made a
  new epoch with a file of its own; before 11.0.0 a fix meant to move one rewrites the file and
  says so in the changelog.

## The PostgreSQL package

`src/CodoMetis.EFCore.SchemaKit.PostgreSQL` (`design/schemakit-api.md`, sections 5 and 14; #25 lists
what is still missing).

- **`o.UseSchemaKit()` inside `UseNpgsql` is the whole registration:** the kernel's, then an options
  extension of its own that puts `NpgsqlSchemaDialect` in place of the kernel's dialect and adds the
  contributor. The dialect is registered with `Replace`, since EF Core does not promise which of
  the two extensions is applied first. `AddEntityFrameworkSchemaKitNpgsql()` is the same for a
  caller-owned provider.
- **A table without a schema is in `public`** (`NpgsqlSchemaDialect.DefaultSchema`, #100), as on a
  stock database: claims are compared under it, and `NameClaimLiveTests` holds it. A `search_path`
  that points elsewhere is a database the model does not describe.
- **The dialect counts an identifier's bytes.** PostgreSQL keeps 63 bytes and cuts the rest off
  without an error. A model may state a shorter limit and not a longer one: one above 63 is
  held to 63 (#223). It still delimits through Npgsql's helper, which writes a lower-case name bare:
  `ALTER TABLE role_grants`, not `"role_grants"`.
- **A name the database defines is delimited when it is a word PostgreSQL reserves, and written
  as before otherwise** (#284). `COLLATE default` was a syntax error (42601), and an operator
  class named `asc` or `desc` was the key's order to the server: the migration applied and
  left an index the model does not declare
  (`An_operator_class_named_like_an_order_is_refused_and_is_no_order`). `PgReservedWords` is
  the server's list, the keywords `pg_get_keywords()` gives the category `R` or `T`, 101 on 16
  and on 18, and `NpgsqlSchemaDialect` writes the quotes itself: Npgsql's helper (11.0.0)
  writes `collation`, `system_user` and `tablesample` bare. Every other name is the text it
  was, so no statement a test held moved and no stored declaration did
  (`A_collation_that_is_a_reserved_word_is_stored_as_it_was_written`).
  `The_words_the_dialect_delimits_are_the_ones_the_server_reserves` holds the list to the
  server both ways, and writes every keyword the server has where a collation, an operator
  class, an access method and an extension stand: none is a syntax error, and none is read as
  anything but a class behind a key. A word is added with the server's word.
- **PostgreSQL's dialect makes a collation the name it makes of any other, and writes a name
  by a rule that is all its own** (#397): a word the server reserves in quotes, lower-case
  letters, digits and underscores bare, everything else through Npgsql's helper. The kernel's
  dialect wrote the lower-case names bare until then; left to the helper, a lower-case word
  of the helper's own list that the server does not reserve (`over`) is delimited, and a
  statement written before is another text (`A_name_that_is_a_reserved_word_is_delimited_and_no_other_name_is`). The limit
  of 63 bytes and the reserved words hold for `Collation` as for `Name`, and the text is what
  Npgsql's generator writes for a column's collation but for the helper's three words
  (`A_collation_is_written_as_Npgsqls_generator_writes_one`). The golden corpus did not move.
- **A bare name is written bare by PostgreSQL's dialect too, a word the server reserves
  included** (decided by the maintainer on 2026-12-04, with #397). Bare is the word of the
  dialect that made the name that it must not be delimited, and the rule for the reserved
  words is for a name made with `Name`. PostgreSQL's dialect makes no bare name, so nothing
  the package writes is one: the test hands it a `C` and a `desc` another dialect made bare,
  beside the same two made with `Name`
  (`A_bare_name_is_written_as_it_says_also_when_the_server_reserves_the_word`).
- **An identifier that is one of those words is delimited by the dialect too** (#304). An
  identifier goes through Npgsql's helper, whose own list lacks the three, so an index named
  `collation` was `CREATE INDEX collation ON …`, a syntax error. `Delimit(Identifier)` writes
  a word of `PgReservedWords` in the form the helper writes the other ninety-eight in, and
  every other identifier is the helper's text
  (`An_identifier_that_is_a_reserved_word_is_delimited_also_where_Npgsqls_helper_does_not`,
  which also records the helper's three and fails when Npgsql changes them). A lower-case
  name delimited is the name it was, so nothing names another object than before. What the
  provider's own generator writes for such a name is not SchemaKit's and is not changed: its
  `CREATE TABLE` for a column named `collation` names it bare and is refused by the server
  (`A_column_named_like_such_a_word_is_the_providers_to_create_and_an_index_on_it_is_created`,
  a record). 5.x's replayed statement goes through the helper alone and stays 5.x's text.
  `Every_keyword_of_the_server_is_a_name_as_the_dialect_writes_an_identifier` writes each
  keyword the server has as an index's, a table's and a column's name.
- **`PgExclusion`'s stored form is a file format:** owner `Pg.Exclusion`, kinds `gist` and
  `spgist`, an element's `column` or `sql` (exactly one, `sql` as segments) with its `op`,
  `where` as segments, `deferral`.
  `PgExclusionDeclarationTests` holds two keys and two values verbatim.
- **The stage types are the first guard, the `init` accessors the second.** `pg.Equal(…)` is an
  `ExclusionDraft<T>` that no factory takes; `with` and a snapshot go around the factory, so every
  record checks in `init` what its constructor checks.
- **The factory starts the elements with `Equal`, a typed `Overlaps`, or
  `WithUncheckedOperator(key, operator)`** (#257, decided 2026-11-29), which is what a range of
  another library begins a constraint with. It returns `ExclusionElements<TEntity>` in one
  call, so its refusal of `=` is all that keeps the stage honest there: it goes through
  `Exclusions.Unchecked`, as the chained form does, and
  `Started_with_equality_the_unchecked_operator_is_refused_as_the_chained_form_refuses_it`
  holds the two to one message. It adds a way to write a declaration and no declaration:
  `Started_by_the_factory_a_constraint_is_stored_as_the_records_are`. A way for another package
  to make an `ExclusionElements<TEntity>` was not taken: it would let a package pass the
  stages. `PgExclusionProbeTests` compiles each starting form against the shipped assembly
  beside the draft that must not compile.
- **`SpGistExclusion` makes the one constraint SP-GiST backs** (#347): one range compared by
  `&&`, typed like `Overlaps` and with `where:`, `deferral:` and `name:`, returning a
  `PgDeclaration<TEntity, PgExclusion.SpGist>`, so `AndWhere` is offered as for GiST. It takes
  the lambda and no stage type: a second element, an element compared by `=`, a multirange
  (SP-GiST has no operator class for one) and a range of another library do not compile
  (`An_SP_GiST_constraint_has_one_range_and_nothing_else_compiles`). It is the record a consumer
  wrote before, key and value (`The_SP_GiST_factory_stores_the_constraint_the_records_say`), and
  the 5.x fixture's SP-GiST constraint is declared with it
  (`The_SP_GiST_constraint_of_5x_declared_with_the_factory_is_no_operations_both_ways`). A range
  of another library has no unchecked form here (decided 2026-12-21 with #347, one public
  method and not two): its package builds the same declaration from
  the public surface, as `TypedOverlaps` of the ValueRanges tests does
  (`An_SP_GiST_constraint_over_another_librarys_range_is_built_from_the_public_surface`), and a
  consumer without one writes the record.
- **A plain `ADD CONSTRAINT`, a drop without `IF EXISTS`.** A name that is taken fails (42P07, the
  constraint's index) and replaces nothing; 5.x's `DROP CONSTRAINT IF EXISTS` in front is gone.
- **An operator is held as PostgreSQL names it** (#291). The lexer reads `!=` as `<>`, and the
  catalog has no operator `!=`, so `NpgsqlSchemaDialect.Operator` makes `<>` of it: the
  descriptor, the statement and the verifier's comparison have the server's name, and the two
  spellings are one constraint, which diffs to nothing both ways, with a name and without
  (`A_model_that_changes_a_bang_for_the_operators_name_changes_nothing`). Kept as written they
  were a drop and a create of a constraint that stays the same, and the constraint the
  declaration built verified as `Different`. The declaration is not touched: its stored token
  is the one that was written (`An_operator_written_with_a_bang_is_stored_as_it_was_written`).
  Which token the server stores under another name is asked of it, on 16 and 18:
  `The_dialect_names_an_operator_as_the_server_stores_it` makes every token of one to three
  operator characters an operator and holds the catalog's name to the dialect's. `!=` is the
  only one. A change to the rule needs the server's word first.
- **An order over an enum type is refused wherever it stands outside `Sql.Unchecked`** (#720, decided by the maintainer on 2026-12-27, with no
  exception for labels in the order of the values; `PgStrings.OrderOfTheLabels`). The kernel asks `SqlSpelling.WhyNotOrdered` by the store type
  alone. The server orders by the labels as they were created, in EF Core's query too, and `MapEnum` creates them in alphabetical order. A member of a
  document is asked as well: a guard reads one. **No model says which order a database has:** for a type that is there already Npgsql writes nothing for
  labels in another order, so the migration is empty and the model builds
  (`Npgsql_writes_nothing_that_puts_the_labels_of_a_type_in_another_order`). So the message shows how to ask the database and tells nobody to declare
  the labels (`An_order_over_an_enum_type_is_refused_whatever_order_the_model_has_the_labels_in`).
- **A constraint is named within its table,** so its descriptor's name has no schema and its
  statements qualify the table. It claims the name as a constraint of its table and as a
  relation of the schema, under the package's kinds (`PgNameKinds`, #396).
- **The dialect's table of namespaces is held against the server** (`NameClaimLiveTests`): an
  index is a relation of its schema, a primary key and a unique constraint take a constraint name
  and a relation name, a foreign key and a check constraint a constraint name only. Each row of
  `NameClaimTests` has its row there, refused with 42P07 or 42710 or taken. A change to
  `NpgsqlSchemaDialect.Claims` needs the server's word first. Two names are one when they are
  equal code point by code point and two otherwise, for every pair: SchemaKit and EF Core
  write every name delimited (`A_name_that_differs_in_case_is_another_name`, with its row on
  the server).
- **`NpgsqlSchemaDialect.EffectOf` holds Npgsql's own rules** (#198), each against the generator
  in `NpgsqlOperationEffectTests`: a change of a column's computation is a dropped column
  (the package's own rule, though the kernel's default reads it the same way), and so is a
  change of a generated `tsvector`, and its database operations touch nothing. **`Complete` writes
  the one thing Npgsql leaves out** (#105, #544): Npgsql 11.0.0 writes `SET SCHEMA` only for a
  schema the operation names, so `ToTable("x", "grants")` to `ToTable("x")` leaves the table in
  `grants`, and the dialect writes `ALTER TABLE IF EXISTS … SET SCHEMA public` for the name the
  table has by then. The same holds for a sequence under an object that needs it (#383). When the
  provider writes the move, the test of each rule fails and the statement goes
  (`The_dialect_writes_the_move_back_to_the_default_schema_where_the_generator_writes_none`,
  `The_dialect_writes_a_sequences_move_where_the_generator_writes_none`). `IF EXISTS`, since the
  statement stays in migrations that a later Npgsql applies, which has moved the table by then
  (`The_move_back_does_nothing_where_the_table_was_moved_already`). The cost is a table in neither
  place, one somebody moved to a third schema: it is passed over and stays there, the verifier
  reports its objects `Missing`, and the next statement that names it fails (42P01;
  `The_move_back_passes_over_a_table_that_is_in_a_third_schema_and_the_verifier_says_so`). Npgsql
  writes no drop of an extension a model stops declaring, so there is none to hear of
  (`Npgsql_drops_no_extension_the_model_stops_declaring`).
- **`Plan` is a rename or a rebuild.** PostgreSQL alters nothing else about an exclusion constraint.
- **`ImpactOf` is the package's one measured table, `PgImpact`** (#117; plan, section 3.7), keyed
  by the object's kind, the role the column is read in and the change. Renames follow, except
  under an object with SQL written by hand, which is rebuilt around a rename of a column, of
  the table or of its schema (#209): PostgreSQL carries the rename into the object and the
  model's SQL goes on saying the old name, so left to follow the migration applied and the model described what the
  database did not hold. **An altered column is asked how it is read and what was altered**
  (#515, decided by the maintainer on 2026-12-22): read in an expression or in the condition, a
  change of its type, of its collation or of something without a flag (`Other`) is
  `RebuildAround`, for an index and for a constraint alike, and a default alone or the
  nullability alone is `Unaffected`, as every alteration of a column that is a key, an element
  or carried is. PostgreSQL builds the object again from the definition it had, once for each
  `ALTER TABLE`: a condition over `text` that becomes `citext` went on comparing text, in
  silence, and of two columns that change together the first was compared with the second as it
  was (42P17, and 42P22 for two collations). An index built concurrently has no build beside
  the old one there, since the old one is under the change: it is dropped before and built
  after, so the table is without it meanwhile. **SQL written by hand is
  rebuilt around such a change of any column of its table** (#532, decided by the maintainer the
  same day), its own key's and one its text does not read included, since nothing here reads the
  text; a default alone and the nullability alone leave it too. **No row answers an altered or a
  dropped column for any role** (#552): such a row answers a column that was not found among what
  the object reads as well, and `Unaffected` there left a condition over the old type where the
  same migration gave the column another name
  (`A_condition_over_a_column_that_becomes_citext_holds_without_regard_to_case`). `Other` is the cautious
  answer: the one such change measured, a comment, leaves the index where it is. Beyond that, a dropped column that is an element by itself
  takes the constraint with it (`Lost`), whatever else reads it; one that only an element's
  expression or only the condition reads has to have the constraint out of its way
  (`RebuildAround`, #102). The rows of a change are read in order and the first that fits
  answers, since PostgreSQL's answer for a column read in two ways is not the stronger of the
  two. A change no row answers is `RebuildAround`. The server's word for each way of reading a
  column is one test in `PgExclusionLiveTests`, for a dropped column and
  for an altered one (`The_server_builds_a_constraint_again_from_the_definition_it_had_when_a_column_is_altered`):
  a row is added with its test. The index's
  contributor reads the same table under its own kind, with its own rows and its own tests
  (`PgIndexLiveTests`), and writes no answer of its own.
- **`PgIndex` has a case per access method** (#202 and #204, slices A and B of #27): `BTree`,
  `Hash`, `Gist`, `SpGist`, `Gin`, `Brin`, each with the options PostgreSQL has for it and no
  other, and a factory method each. Its stored form is a file format: owner `Pg.Index`, the
  kind is the method, `keys` or `key` (each a `column` or `sql`, then `collationSchema`,
  `collation`, `opsSchema` and `ops` where stated; a B-tree key has `desc` always and `nulls`
  where it was said), `unique` with `nullsDistinct`, `include` always where the method has it,
  each storage parameter where it was given, `where`. `PgIndexDeclarationTests` holds two keys
  and ten values verbatim, and the five of #212 with a schema
  (`A_class_and_a_collation_in_a_schema_are_stored_as_this`).
  `nullsDistinct:` is a parameter of `pg.Unique` alone, and `Uniqueness` holds it, so no index
  that is not unique can say it.
- **A key is typed by its method** (`PgKeys.cs`). `pg.Key` makes a `PgKey<TValue>`, which
  converts to each method's key; `Desc()`, `NullsFirst()` and `NullsLast()` make it a
  `BTreeKey`, and `Ops(…)` the key of the class's method. `Collate` is an extension on
  `PgKey<string>` and `PgKey<char>`. `PgIndexProbeTests` compiles the design's nine P1 probes
  and `P3.collate-on-integer` against the shipped assembly, each beside a twin that compiles,
  and eight more for the options one method has and another lacks.
  `PgDeclarationShapeProbeTests` holds P6, P8 and P9's foreign case for both records, and
  `PostgresProbeTests` in `SchemaKit.ApiProbes` P9's missing arm, since this project's Roslyn
  (5.9) does not see a switch over a closed record's cases as whole (#348).
- **A key is typed by its method and by its entity type** (`PgKeys.cs`, #316). `pg.Key` makes
  a `PgKey<TEntity, TValue>`, which is a key of each method through the contravariant
  interfaces `IBTreeKey<TEntity>` and its five siblings; `Desc()`, `NullsFirst()` and
  `NullsLast()` make it a `BTreeKey<TEntity>`, and `Ops(…)` the typed key of the class's
  method. A factory method takes a `ValueList<IBTreeKey<TEntity>>`, so a key made for another
  entity type does not compile there. The records (`BTreeKey`, …) implement none of the
  interfaces: they are what is stored. `Collate` is an extension on `PgKey<TEntity, string>`
  and `PgKey<TEntity, char>`. `PgIndexProbeTests` compiles the design's nine P1 probes and
  `P3.collate-on-integer` against the shipped assembly, each beside a twin that compiles, and
  eight more for the options one method has and another lacks.
- **What the factory hands out carries its entity type until `DeclarePostgres` takes it**
  (#316). Every method of `PgSchema<TEntity>` that makes a declaration returns a
  `PgDeclaration<TEntity, TDeclaration>`: the record in `Declaration`, and `Map` for a changed
  copy. `DeclarePostgres` takes
  `IPgDeclaration<TEntity>`, contravariant, so a declaration over a base type or an interface
  goes onto a derived or implementing type and one of another entity type does not compile.
  A record goes in by `DeclarePostgresUnchecked`, on the non-generic builder, which is also
  the route of a convention's loop over entity types; there is no unchecked route on the
  factory. Neither route moves what is stored (`TypedDeclarationTests`), and
  `TypedDeclarationProbeTests` compiles each refusal beside its twin. `ExclusionDraft<TEntity>`
  and `ExclusionElements<TEntity>` kept their shapes, which the ValueRanges satellite extends.
- **A condition carries its entity type and its provider on the path a consumer writes**
  (#385). `PgSchema.Where<TEntity>` returns a `PgPredicate<TEntity>`, which is an
  `IPgPredicate<TEntity>`, contravariant as `IPgDeclaration<TEntity>` is: a condition over an
  interface, a base type or `object` serves every entity type that is one. `AndWhere` on what
  the factory hands out takes a lambda over the entity type or such a condition. One made for
  another entity type went onto the index, and was resolved against a column of the same
  name without an error; it does not compile, and neither does a condition of the SQL Server
  package's (`CrossProviderProbeTests`). The typed condition wraps the `Predicate` that is
  stored. It has no public constructor and no conversion either way, so its `Predicate`
  property is the one way to the stored value, and the method that adds that value says so
  in its name: `AndWhereUnchecked` on `PgIndex` and `PgExclusion`, and on what the factory
  hands out (#457), as `DeclarePostgresUnchecked` does for a record. That is the route of a convention's loop
  (#249). Nothing stored moved
  (`A_condition_added_on_the_typed_path_is_the_one_the_record_gets`).
- **What the typed condition closes is `AndWhere`, and the kernel's binding the rest** (from
  the review of #385's pull request, #452). A record's `Where` takes a `Predicate` as before,
  being the stored form, so `Map(d => d with { Where = other.Predicate })` compiles with a
  condition written for another entity type, and so do a type of the consumer's own that
  implements `IPgPredicate<T>` or `ISqlServerPredicate<T>` and `AndWhereUnchecked` on what
  the factory hands out (#457), whose name gives up the compile-time check of the entity type
  and the provider. Such a lambda is refused when the model is built, by the kernel's rule for a lambda's parameter, below with the binding
  (`A_lambda_written_for_another_entity_type_is_refused_on_every_route`, beside
  `JournalsConditionMapped` and the other routes).
- **The typed `AndWhere` joins, and so does what a bare `Predicate` is added with.** A
  condition is joined to the one the declaration has, `(its own) AND (the added)`, for an
  exclusion constraint as for an index. A `Predicate` on what the factory hands out is
  `AndWhereUnchecked` there (#457, decided by the maintainer on 2026-12-21), beside
  `AndWhere` and for the same kinds, which joins as the record's does and returns the
  declaration in its own type; the typed `AndWhere` goes through it. Before it, the form
  that joined was `Map` with the record's method and a cast to the declaration's own case,
  and the form that needed no cast, `d with { Where = … }`, replaces the declaration's
  condition and is another object; the changelog first named that one for a caller coming
  from `preview.6`, whose `AndWhere(Predicate)` joined
  (`A_condition_added_on_the_typed_path_is_joined_to_the_one_the_declaration_has`,
  `A_bare_predicate_added_to_what_the_factory_hands_out_is_joined_as_the_record_joins_it`,
  which holds the keys and values of the three routes as one).
  `TypedDeclarationProbeTests` compiles each refusal beside its twin
  (`A_condition_made_for_another_entity_type_does_not_compile`,
  `A_condition_without_an_entity_type_goes_in_by_the_route_that_says_so`). Not built: a way
  to join two typed conditions before they are added.
- **`AndWhere` is offered where the declaration's type has a condition** (#387, with #385),
  and `AndWhereUnchecked` with it (#457).
  Each is an extension on `PgDeclaration<TEntity, TDeclaration>` for a `TDeclaration` that is a
  `PgIndex` (`PgIndexDeclarationExtensions`) or a `PgExclusion`
  (`PgExclusionDeclarationExtensions`): two classes, since two methods that differ in a
  constraint alone are one signature. On a declaration of another package's kind neither
  compiles, where it compiled and threw `NotSupportedException` when the model was built
  (`AndWhere_is_not_offered_on_a_declaration_of_another_packages_kind`). The shape is SQL
  Server's: a clustered index has no condition, so `AndWhere` is no method of
  `SqlServerDeclaration<TEntity, TDeclaration>`, and the two packages have one shape. An
  interface by which a satellite's declaration says that it has a condition was not built
  (the first way of #387); it can be added beside these as one more extension.
- **A member an entity type implements explicitly is refused through an interface** (#316).
  A path is resolved by its name, so a declaration over `IArchivable` read the entity type's
  public property of the member's name, another column, or none. `DeclarePostgres` asks
  `Type.GetInterfaceMap` for the column paths of a declaration made over an interface, and the
  kernel's binding asks the same of every member a lambda reads through an interface parameter
  (`Translation/Internal/InterfaceMembers.cs`), so a `PgSchema.Where` over an interface is held
  on either route. A base class needs no check.
- **A declaration of another package made over an interface is refused, not passed through**
  (#424). What a declaration was made over is read from the `IPgDeclaration<T>` its type
  implements, whoever's type that is, and the paths are known for `PgIndex` and `PgExclusion`
  alone. So this package's record in another package's type is checked as the factory's own
  result is, and a kind of another package is refused whether the entity type implements the
  member explicitly or not, in the factory's `PgDeclaration<,>` too: nothing says which
  members it reads (`A_declaration_of_another_package_made_over_an_interface_is_refused`,
  `This_packages_declaration_in_another_packages_type_is_checked_as_the_factorys_own`). Made
  for the entity type itself it is not asked. A way for a declaration to say its paths, so
  that it is checked and not refused, would be a member of the contract and is not built.
- **A storage parameter's bounds are the server's,** checked in `init`, and each is held against
  the server at its ends (`A_storage_parameters_bounds_are_the_servers`). B-tree's
  `fillfactor` is 10 to 100 like every other method's: the first cut said 50, from memory, and
  the server took 49. A changed parameter is a rebuild (decided with #27).
- **An operator class and a collation are named with their schema where one is stated**
  (#212, decided by the maintainer on 2026-12-21): `new GinOpClass("gin_trgm_ops") { Schema =
  "extensions" }` and `Collate("note_c", schema: "extensions")`, a second property beside the
  name in the record (`Schema` on each class, `CollationSchema` on each key) and in what is
  stored (`opsSchema`, `collationSchema`, written ahead of the name and left out where none is
  stated, so no key and no value moved). A name with a dot in it stays one name: nothing
  splits text (`A_name_with_a_dot_in_it_is_one_name`). Each schema is asked of the dialect's
  `Name`, the collation of `Collation`, and the two are written `schema.name`. A schema without
  its name is refused by `Write`, where it is declared, and by the reader
  (`A_collations_schema_without_the_collation_is_refused_where_it_is_declared`). A name with
  its schema and the same one without are two descriptors, `pg_catalog` too: which schema the
  search path finds a name in, only a connection says, so the diff between them is a rebuild
  that was not needed, held as a record
  (`The_catalogs_own_named_with_its_schema_and_without_are_still_rebuilt`). The verifier takes
  a name with a schema for the object in that schema and one without for the one the search
  path finds (`PgCatalogKey.IsOpClass`), and calls either `Present` against an index built
  from the other where the two are one object (`PgQualifiedNameLiveTests`). An exclusion
  constraint's element names neither, so nothing changed there. 5.x stored no schema beside a
  class or a collation: its readers take a collation as one name, and a class as the server
  read it (#471, with the reader below).
- **`PgOperatorClasses` refuses at the diff, `SK4004`, one of PostgreSQL's own classes on a column whose
  store type does not take it,** and answers only where it knows both: a class an extension
  brings and a type that is not on its list (a domain, an enum) are the server's to judge, and
  so is a class named in a schema other than `pg_catalog`, whatever its name (#212). It is asked in
  `Check`, by the type the descriptor holds uncompared, and as for `SK4006` and `SK4007` not of a
  column of a table that is excluded from migrations (#660). A member of a document is judged there
  too, since its type is what the statement casts it to
  (`A_class_is_judged_on_a_table_the_model_creates_and_over_a_member_on_any`).
  `The_table_of_operator_classes_agrees_with_the_server` asks the server about every pair of a
  known class and a known type; it found that `bpchar_pattern_ops` takes `text`. A row is
  added with the server's word, never from the documentation.
- **The catalog does not say an operator class that is the default of the key's type,** so a
  key that states one and a key that states none are one index there and two descriptors here:
  the diff between them is a rebuild that was not needed, and no more. Unlike a key's order,
  which class is a type's default is not known where the descriptor is made.
- **SQL written by hand that is the column in parentheses of its own is the same case**
  (decided by the maintainer on 2026-12-21, with #285): `Sql.Raw<int>("(\"GranteeId\")")` is
  an expression to the descriptor and the column to the catalog, which keeps it as
  `("GranteeId")`, so beside the column it is a rebuild that was not needed, and the verifier
  says `Present` for either against a database built from the other. Without the parentheses
  the two are one key (#256, below). Held as a record:
  `SQL_by_hand_that_is_the_column_in_parentheses_of_its_own_is_still_rebuilt` fails when the
  two become one, and `What_is_not_folded_and_the_server_holds_as_one_index_is_present_to_the_verifier`
  holds the verifier's side.
- **A collation a key states that is its column's own is not kept apart from none** (#285,
  decided by the maintainer on 2026-12-21; `PgCollations`). The server gives a key its
  column's collation unasked, and `pg_get_indexdef` writes none for it, so the two are one
  index. The descriptor holds null for it and `Create` writes no `COLLATE`, which builds the
  same index: a model that changes between the two diffs to nothing both ways, from the model
  and from its snapshot (`PgIndexCollationTests`), and a database built from either verifies
  clean against the other (`A_key_in_its_columns_collation_is_one_index_with_a_key_that_states_none`).
  The column's own is what `TableResolver.Collation(path)` says where the column states one,
  compared code point by code point, and `default` where it states none and its store type is
  one the server gives the collation `default`: text, `character varying`, `character` and
  `citext`, each asked of the server
  (`Each_type_a_collation_is_folded_for_has_the_collation_default`). Not folded: `default` on a
  column that states another collation, on a `name` column (its collation is `C`) or a domain,
  the database's collation under its own name (another collation in the catalog than
  `default`), and a key that is an expression or a member of a JSON document, whose collation
  is the server's to work out: `ByLowerNote` beside its twin in `default` stays a rebuild that
  was not needed, as a record. The stated name is asked of the dialect either way, so one the
  server would shorten is still refused. The declaration keeps the collation as written. A
  collation named with a schema is never folded, the column's own included: the model names a
  column's collation without one (`A_collation_named_with_a_schema_is_not_the_columns_own`, #212).
- **A GiST index's key on a scalar column needs `btree_gist`,** by the exclusion constraint's
  rule for a column, unless the key names a class. An expression's type is not known, and an
  index has no operator to judge it by: the model declares the extension for one.
- **An order PostgreSQL has anyway is not in the descriptor.** An ascending key has its nulls
  last and a descending one first, and the catalog says neither: `Desc().NullsFirst()` and
  `Desc()` are one index, and a diff between them is empty
  (`An_order_PostgreSQL_has_anyway_is_the_same_index_in_the_catalog`).
- **An index is a relation of its table's schema.** Its descriptor's name is
  `resolver.Table.Qualify(…)`: the drop and the rename name the schema, the create and the
  rename's new name cannot. It claims a relation of the schema (`PgNameKinds.Relation`), so a native `HasIndex` under
  the same default name, `IX_{table}_{keys}`, is `SK1001`, and a TPC copy of a stated name gets
  its table behind it. Nothing is lowered into EF Core's index metadata.
- **`Plan` for an index is a rename or a rebuild** (decided with #27): `ALTER INDEX … RENAME TO`,
  and a drop and a create for everything else.
- **PostgreSQL drops an index with any column it reads,** a key, a column of an expression, the
  condition's, an included one, and refuses nothing: each is `Lost` in `PgImpact`, where an
  exclusion constraint has `RebuildAround` for two of them
  (`The_server_drops_an_index_with_any_column_it_reads`). A column only SQL written by hand may
  read has no row. Since the four answers are one, nothing yet tells an included column's role
  from a key's in a test: `As(ColumnRole.Included)` and `As(ColumnRole.Condition)` in the
  contributor say what is true and are held by no test until a row differs by them.
- **`NpgsqlSchemaDialect.JsonMember` writes a member as Npgsql's queries write it** (#208), case
  for case and in the order of Npgsql's own generator: `->` for what is JSON itself (a
  collection, a nested document), `->>` for a text, `decode(…, 'base64')` for `bytea`, and a
  `CAST` of the text to the member's store type for everything else; one step is `->>`, more
  are `#>>` with `'{a,b}'`, or `ARRAY[…]::text[]` when a name is not ASCII letters and digits.
  `PgJsonMemberTests` holds each kind against `ToQueryString()` on the model and on its
  snapshot, and `The_planner_takes_a_members_index_for_the_query_EF_Core_writes` asks the
  server. A new kind of member gets its row in both.
- **A name the array literal reads as NULL is a finding the dialect makes, `SK4003`** (#235, #567): `null` in any
  case, or an empty name, in a path of more than one name written `'{a,b}'`. PostgreSQL reads
  it as a NULL element and the member as NULL, so a unique index on it took two equal rows
  (measured on 18). Npgsql's queries write the same text, so another form would serve no
  query; the expression is wrong for every reader, which is why the dialect says it and not a
  contributor (`A_name_the_path_literal_reads_as_null_is_refused`).
- **A member whose cast is not immutable is refused by the index and by the exclusion
  constraint, `SK4002`, not by the dialect** (`PgJsonMembers`, decided with #208). A date, a time, an
  interval, money, a range, a multirange or an enum out of a document is a cast PostgreSQL takes
  neither as a key nor in a condition (42P17), and as text it serves no query EF Core writes. Each
  contributor checks every path it reads, in keys and in conditions. What is judged is the cast the
  dialect wrote and not the store type alone: a member whose stated type is `xml` is read as text
  and is taken, and so is a collection of enums (#588). The server refuses a cast to `xml`, so the
  list has it, and no kind of member is written as one. A `string` stated as a date, an interval or
  money is no model at all (`A_string_stated_as_a_type_an_index_refuses_is_no_model`). The list is asked of the server for every
  type `PgKeyTypes` knows (`The_casts_an_index_refuses_are_the_servers`), and
  `PgJsonMemberTypeGridTests` holds each refusal and each member that is taken to that list. A
  trigger may read such a member, which is why the rule is not the dialect's.
- **An enum is told by the model that declares it** (#588, `PgKeyTypes.IsAnEnum`): its schema and
  its name as the server reads the store type, `ext."Pitch"` too. The two contributors take
  `IDesignTimeModel` for it, a diff-time service as the dialect is. A finding is said of the own model
  alone, so a snapshot's enums are not asked. A domain is in no model and is the server's to judge:
  one over an enum is refused there, one over an integer taken. So is a range type the model declares
  itself. Where an enum's owner made an immutable cast from text, the server takes the index and the
  package refuses it all the same
  (`With_an_immutable_cast_of_ones_own_the_server_takes_an_enum_the_package_refuses`).
- **Npgsql 11.0.0 writes an enum's C# name into a document and casts it to the enum in the query**
  (measured for #588, without SchemaKit too): with labels of another spelling, which are Npgsql's
  default, that query fails (22P02), and so does a delete under a row guard that reads the member.
  So `HasConversion<string>()`, which the message of `SK4002` names, changes no document
  (`An_enum_stored_as_its_name_is_what_the_documents_hold_already`). It saves no range in a document at all.
- **A key stands bare when the resolver says it is a column, and in parentheses otherwise,** in
  both contributors. `include:` takes a column: the document's is one, a member is refused.
- **`concurrently:` is how an index is built, not what it is** (#206, slice C of #27). It is
  stored through `writer.Operational` and sits in the descriptor as an `Operational<bool>`, so
  a declaration that differs only in it has the same key and diffs to nothing, both ways. The
  create is `CREATE INDEX CONCURRENTLY` with the transaction suppressed; a drop and a rename
  are written as for any index (decided with #27). `NpgsqlSchemaDialect` says an idempotent
  script does not carry the statement: Npgsql puts each statement of such a script into a `DO`
  block, where PostgreSQL refuses it (25001) and psql goes on to record the migration.
- **A changed index that is built concurrently is built beside the old one** (#213): `Plan`
  answers `InPlace` with three statements, the create under `{name}_ccnew` outside the
  transaction, then the drop of the old index and the rename in one transaction. `_ccnew` is
  the suffix PostgreSQL's own `REINDEX CONCURRENTLY` uses, and a name too long for it is cut by
  bytes at a character. A drop ahead of the build was committed before the build began: no
  index while it ran, and none that was valid when it failed. The target says how the index is
  built, so a change to an index that is no longer concurrent is a rebuild. Not covered, and
  said in the README: an index that changes its name too is no pair to the planner, and a
  `RebuildAround` drops before EF Core's operations; both leave the table without the index
  during the build. `A_concurrent_rebuild_that_fails_leaves_the_index_the_table_had` and
  `A_unique_index_holds_while_its_replacement_is_built` hold it on the server.
- **A concurrent build that fails is PostgreSQL's and EF Core's to leave as they do,** and a
  test holds what that is
  (`A_concurrent_build_that_fails_leaves_an_invalid_index_and_what_stood_before_it`): what
  stood before the statement is committed, the index is there and invalid, and the statement
  then fails on its own name (42P07) until the index is dropped by hand.
- **The planner's word that an index is used is a test** (`PgIndexLiveTests`): `EXPLAIN` of the
  query EF Core writes for the key's lambda names the index, and of another expression does not.
- **`=` on a scalar column needs `btree_gist`, and the migration brings it.** The descriptor lists
  the extension as a dependency by 5.x's rule (a column by its store type, an expression by its
  operator, GiST only), in an `Operational<>` field: it says how the constraint comes to be, not
  what it is, so a column whose type changes does not rebuild the constraint for it. The dialect
  writes `CREATE EXTENSION IF NOT EXISTS btree_gist`, and nothing when the model declares the
  extension with `HasPostgresExtension` or calls `SuppressExtensionCreation()`, which sets 5.x's
  annotation `CustomTemporal:SuppressAutoExtension`. The test models declare no extension, so
  every live test that creates a constraint measures it.
- **`SuppressExtensionCreation()` turns off every extension, not `btree_gist` alone** (#388,
  decided by the maintainer on 2026-12-21). `Ensure` reads the annotation before each
  extension it would create, whatever its name. `ExtensionSuppressionTests` holds it with a
  second extension, `pg_trgm`, which an index of a contributor written in the tests against the
  public contract needs (`Harness/ExtensionModels.cs`, `TrigramIndexContributor`), and
  `ExtensionSuppressionLiveTests` that the server refuses the index without it.
- **Both contributors are the verifier's probes** (#256). `PgCatalog` reads an index, or a
  constraint with its index, out of `pg_index`, `pg_class` and `pg_constraint` in one query for
  all objects of a kind; `PgCatalogProbe` compares the answer with the descriptor. Compared: the
  table, the access method, uniqueness and `NULLS NOT DISTINCT`, each key that is a column with
  its order, operator class and collation, the included columns, the storage parameters, a
  condition nobody declared, a constraint's operators and deferral, `indisvalid`, and the flags
  below. A row of `PgCatalogProbeLiveTests` is an object altered by hand in one of them; a facet
  is added with its row.
- **Which column of the catalog is compared is a table held to the server's own list** (#593,
  `Harness/CatalogColumns.cs`). Every column of `pg_index`, `pg_constraint`, `pg_trigger`,
  `pg_proc` and `pg_class` has a row: compared, with a change by hand and the finding it gets, or
  without effect, with the reason. `CatalogColumnsLiveTests` reads the columns from
  `pg_attribute`, so one a new major brings fails it, applies each change in a transaction and
  rolls it back; for a column said to be without effect every statement the objects refuse has to
  be refused still. The readers' lists were written from what a declaration says, and three
  facts were read by nobody and said by nobody.
- **The flags are the columns no statement changes by itself, and one finding, `catalog`**
  (`PgCatalogFlag`, #593): `indisready`, `indislive`, `indimmediate`, `indisexclusion`, the
  table's `relhasindex` and `relhastriggers`, and of a deferred constraint's trigger what the
  recheck goes by. The query answers those alone that are not what the server creates, each under
  its column's name. Not said beside `validity`, nor of an object of another kind.
- **A partitioned table's rows are guarded and checked by each partition's own copy, and every
  copy is read, to any depth** (#593). A guard's copy has its parent in `tgparentid`; the trigger
  of a deferred constraint has none, and is found through the partition's index (`pg_inherits`)
  and its constraint. PostgreSQL 18 attaches a partition whose constraint is not deferrable under
  one that is (`A_partition_attached_with_a_constraint_that_is_not_deferred_is_different`); 16 has
  no exclusion constraint on a partitioned table. A guard's copy is looked for on the partition and
  never by `tgparentid` alone, which has no index: each guard read every trigger of the database
  (`No_reading_goes_through_every_trigger_of_the_database`). What the query answers of a flag is an
  array of four texts, since a name can hold any separator.
- **An index the partition had is a copy too, and the server compares its keys, not all of it.** It
  takes a key of the partition's own, so `indisprimary` is asked of the declared index alone, or
  such an index is `Different` for good
  (`A_unique_index_whose_copy_is_a_key_of_the_partitions_own_is_present`). It takes another order,
  other storage parameters and other parameters of a class, so those three are compared
  (`A_copy_that_is_an_index_of_the_partitions_own_is_compared`), the parameters by what the server
  reads them as (#295). Not compared is the class, which can only be another of the same family. A
  flag that is read of a copy has its row in `CatalogColumns.CopiesOfAnIndex` or one of the two
  beside it, which `Every_flag_read_of_a_copy_is_one_a_test_changes_on_a_partition` holds to the
  queries. A table that inherits with `INHERITS` has no copy and is not looked at
  (`The_rows_of_a_table_that_inherits_pass_a_guard`).
- **The verifier, the server and the planner are held to one answer for every two declarations of
  a kind** (`DeclaredPairsLiveTests` over `Harness/DeclaredPairs.cs`, from the sweep of #566): a
  database built from the one is clean for the other exactly where the server writes one text for
  both (`pg_get_indexdef` and its siblings), and an empty diff means one text. The rebuilds that
  were not needed are a list, and the list has no other. A new property is a line there.
- **Three facets live outside those columns, and are read too** (#293). A class, a collation and
  a constraint's operator (#593) are read with their schema and whether the search path finds them
  under their name (`pg_opclass_is_visible`, `pg_collation_is_visible`, `pg_operator_is_visible`):
  one of the declared name in another
  schema is another object, and a class or a collation declared with its schema is the one in that
  schema (#212). A class's parameters (`siglen`) are in `pg_attribute.attoptions` of
  the index, and no declaration states one. A deferrable constraint is checked through its
  triggers, and one that is disabled or fires on a replica alone checks nothing
  (`A_deferred_constraint_whose_trigger_is_not_enabled_is_different`).
- **An expression and a condition are compared through a shadow** (`PgShadow`, #259; decided on
  2026-11-28 from spike G). The catalog holds them as the server's own text (`pg_get_expr`),
  which is not the declaration's: a cast is added, `IN` becomes `= ANY`. So the contributor's
  own `Create` runs for the descriptor on a temporary table that has the real table's name and
  columns, the server writes that object too, and the two are compared key by key and by their
  condition. Only an object that has an expression or a condition and agrees in every column
  of the catalog gets one: a model without either never writes.
- **Where a condition is declared and the catalog holds none, the shadow decides too** (#595):
  PostgreSQL keeps no condition that is the constant true, so an index declared with one was
  `Different` from the day it was created, and no migration cleared it. With the write forbidden
  it is `Unverifiable`, one whose condition was taken off by hand included
  (`An_object_whose_condition_is_always_true_is_present_as_created`,
  `A_condition_that_is_gone_is_different`). A trigger keeps such a condition.
- **A key is held to the collation it has in the model** (#594), the one it states or its
  column's, which sits beside the descriptor as `Operational<>` (`CollationInTheModel` of
  `PgIndexKey` and `PgExclusionElement`): an index takes its column's collation unasked and
  follows the column when that is altered by hand, so compared with the database's column the
  index was always right. Nothing of #285 moved. Where neither the key nor its column states one,
  the index is still compared with the database's column, and what an expression or a condition
  reads is the column as the database has it: the verifier checks no columns
  (`A_key_whose_column_was_given_another_collation_is_different`,
  `An_index_in_the_models_collation_is_present_over_a_column_that_has_another`). A key the columns
  judged is not asked about again on the shadow, whose column has the database's collation
  (`An_index_in_the_models_collation_is_present_also_where_its_text_is_compared`). A model that
  names the database's own collation is `Different` over a column in `default`: two collations to
  the catalog and to the planner, as in #285, and meant
  (`A_key_in_the_default_where_the_model_names_the_databases_own_collation_is_different`).
- **What a probe could not read is said on every way out of it** (#613): the finding becomes
  `Unverifiable` in `Known()`, also where the write another object needs is forbidden
  (`A_parameter_that_is_not_read_is_unverifiable_beside_an_object_that_needs_a_write`).
- **Where no shadow can be made the object is `Unverifiable` with the server's word, never
  `Present`:** the options forbid the write, the server takes none (25006, a standby), the role
  has no `TEMP` (42501), or the server refuses the statement on the shadow, as for SQL written
  by hand that names its table with the schema (42P01), or refuses the read of the tables'
  columns the shadow is written from, as for a role that may not call `format_type` (42501).
  Each has its test in `PgShadowLiveTests`. The advice in the reason asks which step was
  refused (`PgShadowStep`): 42501 is `TEMP` for the temporary table and something else for the
  read of the columns.
- **The shadow table is written out from `pg_attribute`, not made with `LIKE`:** no lock on the
  real table and no right on it. With `LIKE` two tests fail: the shadow is made while another
  session holds the table exclusively
  (`The_shadow_is_made_while_another_session_holds_the_table_exclusively`, with the catalog's
  read of the real index as the control, which does wait there), and a role with nothing on
  the table verifies it
  (`A_role_with_no_right_on_the_table_verifies_what_has_an_expression_and_a_condition`). A
  lock is not looked for in `pg_locks` after the call: the rollback to a savepoint has released
  it by then, whatever was taken.
- **The shadow table has each column in its own type and with its own collation,** which the
  server's text depends on, and the table's name, so SQL that names its table finds one. A
  domain written as its base type is another text and a false `Different`
  (`The_shadow_has_each_column_in_its_own_type`, which also has an enum, an array of a type
  off the search path, modifiers, a generated and an identity column).
- **Every step is a savepoint, in the caller's transaction or in one of the reading's own:** a
  statement the server refuses must take neither the next object nor the caller's work with
  it, and no relation and no savepoint is left. Its first read, of the tables' columns, is in
  a savepoint too.
- **Whether the connection is in a transaction is asked of Npgsql, not of EF Core**
  (`PgSession`, from the review of #269). EF Core hands out the transaction it began or was
  given. Under an ambient `TransactionScope`, after `BeginTransaction()` on the connection or
  a `BEGIN` the caller sent, it hands out none while the connection is in one: taken for no
  transaction, the shadow began one of its own, which Npgsql refuses, and the catalog's read
  took no savepoint. Npgsql keeps the state the server reports and refuses to begin a
  transaction inside one, the same way in all three (measured); that refusal is the answer,
  and the savepoints are plain statements, which need no transaction object. The refusal has
  no type of its own: a closed connection and one busy with a reader refuse with the same
  `InvalidOperationException`, so only a connection that is open and idle is taken to be in a
  transaction, and the other two refusals leave as they are
  (`A_closed_connection_is_not_taken_to_be_in_a_transaction`,
  `A_connection_busy_with_a_reader_is_not_taken_to_be_in_a_transaction`). Outside a
  transaction the whole reading is in one of its own, rolled back
  (`Inside_a_transaction_EF_Core_holds_no_object_for_nothing_is_left_and_the_callers_work_goes_on`,
  and the second row of `A_role_that_may_not_read_the_catalog_is_unverifiable_for_every_object`).
- **PostgreSQL keeps two things of a shadow, and the pages say so.** The session has used its
  buffers for temporary tables where the index's method writes through them (hash, GIN,
  SP-GiST and BRIN on 16 and 18, GiST and an exclusion constraint on 16 alone, B-tree on
  neither; measured in psql), and takes no other `temp_buffers` from then on, which neither a
  rollback nor `DISCARD ALL` undoes
  (`After_a_shadow_of_a_hash_index_the_session_takes_no_other_temp_buffers`). And a
  transaction a shadow was made in cannot be prepared (0A000), which ends it
  (`A_transaction_a_shadow_was_made_in_cannot_be_prepared`). Both tests are records: they
  fail when the server stops refusing, and the sentence goes then. `ReadOnly` is the way
  round both.
- **A shadow costs a transaction id, and a reading alone none**
  (`A_shadow_takes_a_transaction_id_and_a_reading_alone_takes_none`); what it wrote and rolled
  back is dead rows in the catalog's own tables, counted in spike G. So the README says to run
  the check at a start or after a deploy, and to pass `ReadOnly` to one that runs often.
- **What a declared expression is, only the server says.** SQL written by hand that is one
  column in parentheses is a column in the catalog, which is how 5.x's indexes on such SQL are
  held (`SQL_by_hand_that_is_one_column_is_the_column_the_catalog_has`,
  `No_index_of_the_5x_fixture_is_different_or_missing`, whose fixture has such an index). So a
  declared expression is never judged against the catalog's columns: a declared column where
  the catalog has an expression is a difference, the other way round is the shadow's to say,
  and with the write forbidden it is not verified.
- **The oracle for the shadow is 5.x's own SQL:** the databases the fixtures' scripts build, 32
  indexes, five constraints and the objects with a convention's condition, verify clean against
  the models declared here, and without the convention's loop nine of them differ in their
  condition (`The_indexes_5x_built_are_the_ones_the_model_declares` and the two beside it).
- **A descriptor holds its keys as values, not as SQL:** `PgIndexKey` (the column or expression,
  the collation where stated and not the column's own, the operator class where stated, the order;
  the collation it has in the model beside them, which is not compared), `PgExclusionElement`,
  `PgStorageParameter`. `Create` writes the SQL from them, and the probe reads them. An order
  PostgreSQL has anyway is still not kept apart: `NullsFirst` is what was stated or what the
  direction brings.
- **That moved what makes two keys one** (#256). A key is held without the parentheses a
  statement puts around an expression, so a column and SQL written by hand that is that one
  column, `Sql.Raw<int>("\"GranteeId\"")`, are one object under one name: the diff between them
  is empty, where it was a drop and a create. It is what the catalog says, which keeps
  `("GranteeId")` as the column. What they read still differs, and with it what a rename of the
  column does: the column follows, the SQL is rebuilt around it
  (`ColumnByHandIdentityTests`).
- **Whether an operator class is the default is the server's rule, repeated in the reader's
  query,** since no function of the server answers it: the class marked default for the
  column's type, a domain taken for its base type, and failing that the one whose type the
  column's is read as without a conversion. `citext` under `text_ops` is not the default, and
  a `varchar` under it is. `Whether_an_operator_class_is_the_default_is_the_servers_word` makes
  an index for every type the package knows under every class the server takes for it, and
  holds the reader's answer to whether `pg_get_indexdef` writes the class. One clause is held
  by no test: that only an implicit cast counts. No type PostgreSQL brings can show it.
- **The reader's statement runs under four settings of its own, for it alone**
  (`PgCatalog.UnderItsOwnSettings`). Two are how the server writes a constant, where the session's
  way can leave out what tells two apart (#596): `extra_float_digits` at 1, since at 0 `0.1234567`
  and `0.1234568` are one text, and `DateStyle` at ISO, since the others write a zone's
  abbreviation in place of the offset, and Moscow kept the name when it changed the offset in 2014
  (`A_condition_on_another_constant_is_different_whatever_the_session_writes`). A setting is added
  with two constants the server writes one text for. One is `standard_conforming_strings`, on, since
  the server doubles a backslash in its text where it is off, and the shadow is written and read with
  it on (`PgShadow.PlainLiterals`, inside its savepoint): every literal of Npgsql's and of this package's
  means a backslash by itself, and read under the session's own setting a right index was `Different`
  (#659). `PgSettingsLiveTests` asks the verifier about a model of every kind of object under 35
  settings of a session, and a setting that changes what the server writes or reads gets its line
  there (`A_right_object_is_present_whatever_the_session_is_set_to`). The last is JIT compilation, off. The planner prices the query, a row for each object with a handful
  of sub-queries for each key, far above `jit_above_cost`, and a server as it is installed then
  compiles some 260 functions for a query of three milliseconds: 0.7 seconds for every call,
  measured on 16 and 18. Nothing in a statement can say it is not worth compiling, so the
  session's setting is put aside before it with `set_config` and put back after it, in one
  batch. `The_readers_statement_is_not_compiled_by_the_server` holds it on a session that
  would compile anything, with the statement by itself as the control. That each of the
  reader's two statements is wrapped is read from the session, where the setting put aside
  stays to the end of the transaction, and not from a clock: a time limit fails on a loaded
  runner for a reason that is not the rule. A query added to the reader goes through the same
  method, and gets its line in that test.
- **Every table, function and type the verifier's statements name carries `pg_catalog`** (#292):
  the reader's two statements, the settings put aside around them, and the shadow's read of its
  temporary schema's name. PostgreSQL finds a relation and a type in the session's temporary
  schema first, and a function wherever the search path has it first. A temporary table
  named like one of the catalog's thirteen tables was read in its place: `missing` for
  `pg_class` and `pg_constraint`, `different` for four, an exception out of the reader for
  four (`A_temporary_table_named_like_one_of_the_catalogs_is_not_read_in_its_place`). A
  temporary table named `text` was what a cast to `text` went to
  (`A_temporary_table_named_like_a_type_of_the_catalogs_is_not_cast_to`), and a function in
  a schema ahead of the catalog's was called for the catalog's
  (`A_function_ahead_of_the_catalogs_on_the_search_path_is_not_called_in_its_place`). A name
  inside a `regtype` or `regproc` literal carries the schema too, and `unnest` over several
  arrays is written as the `ROWS FROM` it stands for, since that form is syntax of the
  unqualified name alone. Operators are left to the search path. `PgCatalogStatementTests`
  reads each statement for a name without its schema, so one added later fails there: a
  statement added to the reader or the shadow gets its line in that test's list.
- **A storage parameter is compared by what the server reads its text as** (#295): the catalog
  keeps the text as written, and 5.x wrote `deduplicate_items=false` where this package writes
  `off`. `PgStorageParameters` holds the rules, each asked of PostgreSQL 16 and 18. A number
  has its blanks and a plus sign passed over, is octal with a zero in front and hexadecimal
  with `0x`: `fillfactor=070` is 56, and read as a decimal number an index built with it was
  called the declared one (`A_number_with_a_zero_in_front_is_the_octal_number_the_server_reads`,
  with the BRIN index's own first page as the control). A flag is `1`, `0`, or whatever begins
  one of `true`, `false`, `yes`, `no`, `on` and `off` and no other, in any case. The server
  also takes a fraction and an exponent, which it rounds, and what its C library reads beyond
  that (`0b1010`): none is read, and an index that differs in nothing else is `Unverifiable`
  with the parameter named, never `Present`
  (`A_parameter_the_server_took_and_nothing_here_reads_is_unverifiable_and_never_present`).
  `What_is_read_of_a_storage_parameter_is_what_the_server_makes_of_it` holds every rule to the
  server for each parameter the package declares: a number by the parameter's bounds and by
  BRIN's page, a flag by what a B-tree and a GIN index built with it do; `autosummarize` has
  the spellings alone, since nothing shows its effect. A rule is added with the server's word.
  A parameter the model does not state is a difference, as it is a rebuild to the planner.
- **The verifier looks for a table without a schema where the session's search path finds it**
  (`pg_table_is_visible`), not in `DefaultSchema`. Claims are compared with no database to ask;
  the verifier has one, and the statements SchemaKit writes for such a table resolve the same
  way (`A_table_without_a_schema_is_the_one_the_session_finds`).
- **A role the catalog's tables were taken from gets `Unverifiable` for every object** (42501).
  A role with no right on the table reads the catalog like any other.
- **Inside a transaction of the caller's the reading is a savepoint, and every failure is undone
  to it,** not the refusal alone: a lock timeout or a cancelled command the caller catches
  would leave its transaction answering 25P02
  (`A_read_that_fails_inside_a_transaction_leaves_the_callers_transaction_usable`).
- **The caller's token is asked before a savepoint is taken and not handed to it.** A
  cancellation that landed in that statement would fail it inside the caller's transaction
  with nothing to go back to. Held by no test: nothing can land a cancellation inside one
  statement.
- **Every savepoint of the verifier's is `PgSavepoint.UndoneAsync`, and when the way back fails
  too, what failed the work is what the caller catches.** The rollback fails where the
  connection is gone, after a cancelled command or a session that was ended; thrown from
  there, its exception took the place of the reason, and a caller that cancelled caught
  something other than its cancellation. The same holds for the rollback of the transaction a
  reading outside one is in (`PgSession.InAsync`). Each has a test that ends the session while it waits for a lock
  (57P01): `When_the_way_back_fails_too_what_failed_the_reading_is_what_the_caller_catches`
  and `Outside_a_transaction_too_what_failed_the_reading_is_what_the_caller_catches`.
- **`Legacy/Internal/ComplexIndexes5xExclusionReader` reads 5.x's `CustomExclusion:Constraints`**
  into `PgExclusion`, which is then resolved by the rules of a declaration, not by 5.x's. The two
  agree on the object (a path's column, a filter's placeholders, `EX_{table}_{columns}`) and
  differ in how a name is written, which the database does not see. That agreement is not
  argued, it is measured: `LegacyHandoverTests` diffs the fixture's snapshot against the same
  model declared here, and `LegacyHandoverLiveTests` applies 5.x's migration as scaffolded and
  compares the catalog with what `EnsureCreated()` builds. Offline alone proves little: both
  sides go through one resolver, so a default name that drifted from 5.x's would still diff to
  nothing. The live test and the drop statements of `NothingDeclared` are what hold the names.
- **A 5.x operator is made its characters by the reader, never by the dialect** (#545): blanks
  around it go, and `OPERATOR(pg_catalog.&&)` is `&&`, since the server looks in `pg_catalog` first
  unasked. One of another schema, or with anything else beside it, is refused by name with its way
  off on 5.x (`PgStrings.LegacyExclusionOperator`). The dialect's `Operator` keeps its grammar and
  throws in every model: it guards what reaches the DDL undelimited.
- **A 5.x exclusion constraint that reads a member of a JSON document is read only where 5.x
  and a path here agree** (#225, from 5.6.0's source). 5.x pinned a filter to its first
  rendering, the member's text, unless the current rendering casts the member, which it then
  took: a string and a number are the same on both sides. Binary data (`decode` here) and a
  collection (`->` here) are not, and are refused by name. An element followed the snapshot's
  version: before 5.4.0 a member is refused, as for an index. Both sides of a handover go
  through one resolver, so nothing but the reader can tell. Held against models written in the
  test, not against a snapshot 5.x scaffolded: the fixture has no such constraint.
- **A condition 5.x's `AddComplexIndexFilter` and `AddExclusionConstraintFilter` added is
  `Redeclare` with `AndWhereUnchecked` here, and the same object** (#249). 5.x stored the convention's
  condition alone, or `(its own) AND (the convention's)`, as one filter text; the reader takes
  that text as SQL written by hand, and `Predicate.And` writes the same text, for a condition
  of the declaration's own that is SQL or a lambda. The convention's condition is
  `PgSchema.Where<object>(x => Sql.Raw<bool>("{DeletedOn} IS NULL"))`: no entity type is known
  where it is written, and the path is resolved on each type it lands on, a shadow property
  included. The loop hands its `Predicate` to each record (#385). `LegacyConventionHandoverTests` holds the empty diff both ways against
  `ScaffoldedConvention`, that the loop run twice changes nothing, and, as the control, that
  without the loop the nine objects are rebuilt; `LegacyConventionLiveTests` compares the
  catalog with what 5.6.0's script builds.
- **What a statement quotes and not every way of applying carries is written by its code**
  (`PgCarried`, #514 and #541, decided by the maintainer on 2026-12-22, against the refusal #514 had
  first). Three things: a line break, which EF Core's idempotent script indents while PostgreSQL
  keeps a quoted text as it was sent, so that script built another object in silence; U+0085,
  U+2028 and U+2029, which EF Core's code for a migration has as they are, where they end a line of
  C#; and `$EF$`, between which Npgsql writes an idempotent script's block. A literal becomes an
  escape string, all parts of one that goes on behind a line break as one (an escape a part ends
  with is written in full first: `E'\x4'` ⏎ `'1'` is no `\x41`, #580, and a `\x` without a digit is
  the letter), a name one of code
  points, and in a comment a character is a blank. `NpgsqlSchemaDialect.Carried` answers with it,
  which `SchemaSql.Statement` asks last, so every contributor's statement has it, a third party's
  too, and nothing stored and no descriptor moves: a snapshot of `preview.7` with such a text is the
  model (`A_text_of_several_lines_is_written_on_one_line_in_every_kind_of_object`). Every other
  statement is the text it was, but for one thing it takes out.
- **A plain literal with a backslash is an escape string too, `E'c:\\temp'`, by the same pass** (#737,
  decided by the maintainer on 2026-12-27). In a session with `standard_conforming_strings` off the server
  reads a tab in `'c:\temp'`, so a guard kept other rows than its lambda, in a migration that applied. The
  text is read as the default has it, SQL written by hand and a 5.x replay included, and written so that no
  setting reads it otherwise; one behind `N` is `nchar E'…'`, which is what the lexer makes of it. Left as they
  are, since nothing there is read by the setting: an escape string, a dollar quote, a name, a comment, and the
  digits behind `B` and `X`, of which a backslash is none. A literal of code points, `U&'…'`, is refused by the
  server where the setting is off, whatever it holds (0A000). Nothing stored moved and no line of the golden
  corpus: `ValueGrid.txt` has the texts that did
  (`A_text_with_a_backslash_is_an_escape_string_in_every_kind_of_object_and_no_migration`). The server's word,
  with the setting on and off, is `Every_path_builds_the_object_a_backslash_means_also_where_a_session_takes_it_for_an_escape`,
  `A_text_with_a_backslash_guards_after_every_way` and `Every_two_texts_mean_the_same_to_the_server_as_they_are_carried`,
  and `HostileTextTests` applies every text in every slot in a session of the other kind as well
  (`IHostileDatabase.Otherwise`). SQL Server's literals have no escapes and no such setting; what it does with a
  backslash ahead of a line break is `SK3005` (#540).
- **A `;` that only blanks and comments part from the next one, or from a closing parenthesis, is
  taken out by the same pass** (#657). The kernel leaves one of SQL written by hand where its readings do
  not agree, `'c:\'; -- it's the root` or `$$a -- b$$; -- c`, and the statement's own behind the comment's
  line was a second one, which no idempotent script takes (42601). This is the one place that reads
  as the server does, and the replay of a 5.x index goes through it too
  (`A_terminator_that_ends_nothing_is_taken_out`,
  `What_stands_behind_a_filter_or_an_expression_is_in_no_comment_of_it`). Nothing stored and no
  descriptor moves.
- **That it is the same object is the server's word, form by form, on every way**
  (`Every_path_builds_the_object_each_carried_form_means`, `Every_path_carries_a_name_and_a_JSON_name_too`),
  for every two texts in a row, joined in five ways
  (`Every_two_texts_mean_the_same_to_the_server_as_they_are_carried`),
  and that it holds what it was declared for `A_text_of_several_lines_guards_after_every_way`.
  `The_index_serves_the_query_EF_Core_writes_with_the_lambda` holds that the planner takes the
  index. A form is added to `LineBreakModels.Carried` with what it is written as.
- **`SK4001`, `LineBreakInQuotes`, is what is left:** a line break inside a quote nothing here
  writes otherwise, which only SQL written by hand has: a literal behind `N`, `B` or `X` or with
  `UESCAPE`, and a quote that never closes. A backslash ahead of a quote ends no reading: it is read
  as `standard_conforming_strings` has it by default and as every literal of Npgsql's assumes (#737, above).
  `UESCAPE` is looked for past comments, as the server does. U+0085, U+2028 and U+2029 in such a quote
  are the same finding with a reason of their own, that the migration does not compile
  (`A_character_that_no_migration_carries_is_refused_for_that_reason`).
  `Check` of the index, the exclusion constraint and the row guard asks it, piece by piece of the SQL
  as it was written, so a line break of the composer's (#546) is none
  (`The_line_break_the_kernel_writes_is_no_finding`), of the context's own model alone: nothing in
  `Resolve`, `Plan` or `Create` refuses it, or the migration that takes such an object out could not
  be scaffolded, as with #511 (`A_snapshot_that_holds_one_is_read_both_ways`; the premise is
  `The_idempotent_script_builds_another_object_for_each_refused_form`). A part of SQL a later option
  adds to a statement goes into the contributor's `PartsOf`. `$EF$` in such a quote, and in a word
  of SQL by hand, is no finding: that script is refused by the server.
- **A table or a column whose name has a line break is EF Core's to create.** Its own `CREATE TABLE`
  is indented in that script, and SchemaKit's statement then names a table that is not there.
- **A key PostgreSQL does not take for its column's type is refused at the diff, `SK4006`, and an
  index or an exclusion constraint over a virtual column, `SK4007`** (#560, `ColumnTypeNotTaken` and
  `VirtualColumnNotTaken`, decided by the maintainer on 2026-12-22). `PgKeyTypes` has both, asked by
  `Check` of the two contributors, of the context's own model alone. The first is not called
  `KeyNotTaken`: that is the SQL Server package's, and a consumer of both would have two
  (`The_two_packages_share_no_public_type_name`). The type is the column's: an
  expression and a member of a document are not judged, nor a key that names its class, a type the
  table does not know, or a table that is excluded from migrations
  (`What_the_model_does_not_know_is_left_to_the_server`). An enum the model maps under a name of the
  table's, a `seg` of its own, is the enum
  (`An_enum_named_like_an_extensions_type_is_not_judged_as_that`).
- **A type is in the table only when no extension PostgreSQL brings makes it right,** since no
  model has to say that one is installed: a scalar under GIN is `btree_gin`'s, an `integer[]` under
  GiST `intarray`'s, and both stay the server's. So is what one major alone refuses, `ltree` under
  hash on 16.
  `Each_type_the_package_refuses_is_refused_with_every_extension_the_server_brings` asks the server
  about the whole table, both ways, and an entry is added with its word.
- **The rows of #560 are a grid too** (`Harness/TakenGrid.cs`): store types, column options and
  kinds of object, with the server's word in `Harness/TakenGrid.16.txt` and
  `Harness/TakenGrid.18.txt`, held as SQL Server's grid of #559 is. `LeftToTheServer` in
  `TakenGridTests` has each reason the package says nothing.
- **A virtual column is one the model does not say is stored.** Npgsql writes one for a context with
  `SetPostgresVersion(18, 0)` and refuses it for any other. A row guard may read one. Measured on
  18; the source of 19 (`indexcmds.c`) has the same refusal, read on 2026-12-22. When a major takes
  such an index, the 0A000 cells of its file go and the rule needs the version.
- **What `PgExclusion` cannot say is refused by name, with the way off it:** a constraint of
  equality elements only, an access method other than GiST and one-element SP-GiST, a property
  5.x never wrote, and a constraint on a TPC type with derived types in a snapshot from before
  5.5.0 (`CustomIndex:RenderingVersion` under 3), where 5.x had it in that type's table alone.
- **A constraint on a TPC type is read from 5.5.0 on** (#189): 5.x made a copy per table, and a
  declaration lands on the same tables under the same names. The fixture's `ScaffoldedTpc`
  holds a root with a table and an abstract one, with a stated name and a default one; the
  snapshot diffs to nothing against the model declared here, both ways, and 5.x's migration
  leaves the catalog `EnsureCreated()` builds (`A_TPC_hierarchy_built_by_5x_holds_what_the_model_declared_here_creates`).
  The 5.x format is finished, so the reader changes only when a 5.x snapshot is found that it
  reads wrongly. Regenerating the fixture needs the network and the .NET 10 runtime; CI does not
  do it.
- **`Legacy/Internal/ComplexIndexes5xIndexReader` and `ComplexIndexes5xPropertyIndexReader` read
  5.x's indexes into `PgIndex`** (#218, slice E of #27): `CustomIndex:CompositeIndexes` on an
  entity type, and the marker `CustomIndex:IsIndexed` on a property with `IsUnique`, `Filter`,
  `Name` and Npgsql's options beside it. Both build through `ComplexIndexes5xIndexes`. A
  `path` is a column key, an `expr` SQL written by hand, a `tmpl` the package's own text with
  the doubled braces of its literals written once; a `filter` is SQL written by hand, as an
  exclusion constraint's is, since its format does not say whether a lambda wrote it.
- **An operator class of a 5.x index is read as the server read the statement it was built by**
  (#471, decided by the maintainer on 2026-12-21). Two generators wrote that statement, and
  which one did is told by the parts (`ComplexIndexes5xIndexes.WrittenBy5x`): 5.x's own for an
  index with an expression or a null order, the ones it stamped `CustomIndex:IndexParts`, and
  Npgsql's for every other. 5.x's wrote the class raw, as its replay still does, so one plain
  word is the name and two with a dot are the schema and the name, each folded as the server
  folds an identifier without quotes: the ASCII capitals alone, which is the server's rule on
  every encoding. A plain word is ASCII letters, digits, underscores and dollar signs, the first
  a letter or an underscore. Anything else is refused by name, with the way off it (below): a quote,
  a blank, a second dot, a letter outside ASCII, whose folding the database's encoding decides, a
  word of `PgReservedWords`, and a word longer than 63 bytes, which the server shortened.
  Npgsql's generator (6.0 to 10.0, read from its tags)
  parts the text at its first dot and delimits each part with its helper, which keeps both as
  written, so that text is the name, or the schema and the rest, as written. A collation was delimited by both
  generators, and is one name. `ComplexIndexes5xOperatorClassTests` holds each shape, the
  handover with no operations both ways, Npgsql's statement for the same text, and that
  `PgOperatorClasses` judges the folded name; `LegacyOperatorClassLiveTests` builds the index
  each way with `pg_trgm` in `extensions` and compares the catalog. A lower-case word reads as
  before, so nothing stored moved.
- **The way off a refused operator class starts on 5.x** (#512, decided by the maintainer on
  2026-12-22: the refusal stays). The snapshot is read before anything is compared with the model,
  so no declaration here gets a migration past the refusal, and "declare it afresh, one
  migration", the first advice, was refused in the same words
  (`Declared_here_while_the_snapshot_holds_it_the_index_is_still_refused`). The message
  (`PgStrings.LegacyClassWayOff`) says to remove the index on 5.x with a migration there, and then
  what is true of the shape: the class by its name; no class for a bare `asc` or `desc`, which was
  the key's order; the 63 bytes the server kept; and for a class with parameters a statement of
  one's own, since no declaration states them. A statement PostgreSQL rejected built no index, and
  the message says that too. Each refused shape is a row that carries the model its advice leads
  to, and `The_way_off_a_refused_class_scaffolds` follows it to the create and the drop. The
  other refusals of the 5.x readers have no such row: nothing follows their advice.
- **The oracle for the index readers is 5.x's own SQL.** The fixture's `Initial.sql` is the
  script the published 5.6.0 generated for its 32 indexes. `LegacyIndexHandoverLiveTests`
  applies it and compares the catalog with what `EnsureCreated()` builds for the model
  declared here (`Legacy/LegacyIndexFixture.cs`), and `LegacyIndexHandoverTests` holds the
  empty diff both ways and that every index is found under the name the script created it
  by. The script is the source, not what SchemaKit makes of 5.x's migration: an oracle that
  went through the replay would hold the replay against itself. A storage parameter is compared as a set and
  a flag by what it means: 5.x wrote `deduplicate_items=false` where this package writes
  `off`, and the catalog keeps each as written.
- **`Legacy/Internal/ComplexIndexes5xIndexPartsRewriter` replays the index 5.x scaffolded as a
  `CreateIndex` with `CustomIndex:IndexParts`** (#28): one with an expression or a null order,
  which only 5.x's generator wrote. The operation becomes a `SqlOperation` with the statement
  that generator wrote, built clause for clause as 5.6.0's `NpgsqlComplexIndexSqlGenerator`
  built it. It is 5.x's statement and not `PgIndex`'s: every expression in parentheses of its
  own, names through the provider's helper, `deduplicate_items=false`. 5.x rendered when a
  migration was applied, with the version installed then: one text from 5.1.0 to 5.6.0, and
  before 5.0.0 neither `DESC` nor a null order (read from 5.x's tags), so a database applied
  back then holds such an index without the order, and one built from the migration today has it.
  The operation's columns, with their last one `__requires_UseNpgsqlComplexIndexes__`, are not
  read, and nothing is written for an annotation 5.x's generator passed over.
- **The end of a filter and of an expression is the one text of the replay that is not 5.x's**
  (#546), since the rewriter has a builder of its own, which the kernel's rules do not reach: a
  line comment is ended and a terminator is taken off by the same two rules, the second read by the
  kernel's `SqlComments`, which this package compiles in and does not reach into
  (`What_stands_behind_a_filter_or_an_expression_is_in_no_comment_of_it`). On that line 5.x's
  terminator was in the comment and no script ran, and with a second one no idempotent script did.
  And a line break inside something the statement quotes is written on one line, a literal as an
  escape string and a name with its code points (#539, `PgCarried`, as every statement's): an idempotent script
  indents the line, so the index it built was another. It is the same object to the server, form by
  form (`Every_path_builds_the_object_each_carried_form_means`), so nothing is refused of a
  migration that exists.
- **The oracle for the replay is 5.x's own script too.** `LegacyIndexReplayTests` holds the
  index statements of `ScaffoldedReplay`'s two migrations, and of `ScaffoldedIndexes`',
  against the scripts character for character, and the migrator's whole script against
  `Up.sql` and `Down.sql` from the first transaction on, which holds the order and which
  statement runs outside a transaction. `LegacyIndexReplayLiveTests` applies the migrations
  through EF Core's migrator, as an application and a bundle do, and compares the catalog and
  the history with what 5.x's scripts build, up, back to the first migration and to nothing.
  5.x kept one index per list of parts, so the fixture's indexes each have parts of their own:
  a second index over `lower("Code")` replaced the first without a word.
- **Parts in a shape 5.x never wrote are refused by name,** and so is a value beside them in a
  type no migration of 5.x holds: the format is `e` and `v` from 3.0.0, `d` from 3.1.0 and `n`
  as `First` or `Last` from 5.0.0, read from 5.x's tags. Read loosely, the index would be
  built without what was not understood.
- **An index 5.x built with `CONCURRENTLY` is refused in an idempotent script,** where the
  published 5.6.0 wrote the statement into a `DO` block (measured 2026-11-28), in which
  PostgreSQL refuses it (25001): the replayed statement carries the stamp of a statement
  outside a transaction, and the dialect answers for it as for a declared index (#206).
- **A 5.x index moved to EF Core's own `HasIndex` is rebuilt by the first migration** (#346,
  `NativeIndexHandoverTests`): the reader drops it out of the snapshot and EF Core creates its
  own under the same name with the same DDL, a default name included. Nothing pairs the two,
  since EF Core's index is no declaration. The guide says so.
- **A 5.x temporal constraint moves to Npgsql's `WithoutOverlaps()` by one migration, a drop and
  a create** (#18, decided by the maintainer on 2026-12-21: no handover matcher, nothing takes an
  operation of EF Core's out of a diff). SchemaKit has no temporal declaration, so
  `Legacy/Internal/ComplexIndexes5xTemporalReader` reads `CustomTemporal:Constraints` into
  `ComplexIndexes5xTemporalConstraint`, internal, with an owner of its own,
  `Pg.ComplexIndexes5x.Temporal`, which the maintainer allowed on the condition that nothing
  stores it: only the reader makes one, no model can declare it, so no annotation is ever written
  with that owner. Its contributor drops the constraint, and creates it for Down as 5.x's differ
  wrote it, `UNIQUE (…, period WITHOUT OVERLAPS)` under `AK_{table}_{keys}_{period}`, which is
  also EF Core's default name and Npgsql's statement for the key. Up is the drop ahead of EF
  Core's operations, EF Core's `CREATE EXTENSION IF NOT EXISTS btree_gist CASCADE` (Npgsql's
  convention adds it to the model for the key, and 5.x's snapshot lacks it) and its
  `ADD CONSTRAINT`; Down the planner's extension, the drop of EF Core's key and the create
  (`TemporalHandoverTests`, and on PostgreSQL 18 `TemporalHandoverLiveTests`: the catalog
  `EnsureCreated()` builds, and an overlap rejected before, after and back; on 16 it holds that
  the server rejects 5.x's own statement). A `PgExclusion` in its place, for a period that has to
  change (the native key makes it a key property EF Core will not change on a tracked entity) or
  a multirange (which Npgsql's key rejects), is the drop and the `EXCLUDE`. A model with nothing
  in its place is refused until it lets the constraint go (#479, with the planner). Refused by name: what 5.x's `HasTemporalConstraint` did not write (no keys, no period,
  the period among the keys, a property it never wrote), and a constraint on a TPC type with
  derived types in a snapshot from before 5.5.0, as for an exclusion constraint. From 5.5.0 on it
  is read, in every table and under the names the published 5.6.0 gave it (#554). A temporal foreign
  key is in the published 5.6.0 and is still refused (#478, 11.x); it references the constraint, so
  the drop could not run beside it. Its way on begins on 5.6.0, which scaffolds the foreign key's drop, and
  goes on here with `WithPeriod()`: the message and the guide say it, and `TemporalForeignKeyTests`
  follows it from the migrations 5.6.0 scaffolded, on PostgreSQL 18 too.
- **What `PgIndex` cannot say of a 5.x index is refused by name:** a date or a time in a JSON
  document, which 5.x indexed as the member's text; `NULLS NOT DISTINCT` on an index that is
  not unique, which PostgreSQL keeps; an order on a key that is no B-tree's; an option or a
  storage parameter the method does not have; an included entry that is neither a property,
  a column, nor one step past a property of the snapshot; from a snapshot before 5.4.0, a
  member of a JSON document and an expression without a name (decided with #27); from one
  before 5.5.0, an index on a TPC type with derived types. `ComplexIndexes5xIndexReaderTests` has a row for each.
- **An included entry of a 5.x index is a property path first and a column's name otherwise,**
  as 5.x took it, and one step past a property of the snapshot it is that property's column
  (#263): 5.x resolved `IncludeProperties("Email.Value")` by the walk it had for a key. The
  reader only tells a path from a column's name, with a walk of its own, since a reader has no
  resolver; the entry is handed on as the path and the resolver says which column it is. The
  member is taken on a type without a CLR type alone, which is what a snapshot holds, by the
  resolver's rule for one. Both readers build through `ComplexIndexes5xIndexes`, so the index
  of a property has the same rule
  (`An_included_member_on_an_index_of_a_property_is_the_property_too`).
- **SQL that 5.x took as written is `Sql.Raw<T>` in the model** (#220), and the fixture's model
  is declared that way (`MovedIndexes.Declared`): what the reader makes of 5.x's text with
  `SqlTemplate.Raw` and what the binder makes of the marker are one template. A lambda that
  becomes the same SQL is the same index too, since fragments compare by their text
  (`SQL_of_5x_declared_as_the_lambda_that_becomes_it_is_no_operations`).
- **The live tests take a database each** (`LiveDatabase`) and compare what a migration leaves with
  what `EnsureCreated()` builds for the target model, by the catalog's own text.
- **`PgRowConstraintFunction` is the first kind of the model a package ships** (#446, slice D of
  #382, decided by the maintainer on 2026-12-21): the one function every row guard's trigger
  calls, `codometis_row_constraint()`, with its body frozen by the package, not a function of
  any body. Owner `Pg.RowConstraintFunction` (the design's bare owner name, without the prefix, stays free for #22),
  kind `function`, the name stored and any other refused by `Read`, the signature stored as
  `[]`, and nothing of its own written: the declaration says its schema alone. Since the
  signature holds no type, #445's two spellings of a type mean nothing for it. Its contributor
  derives from `ModelSchemaContributor<,>`, written against the public contract alone, and its
  `Audit:` comments say what the contract has no place for: a routine's argument types in a
  descriptor, a dependency or a claim. `PgRowConstraintFunctionTests` holds the key, the value
  and the statements verbatim, and `PgModelDeclarationProbeTests` that an index does not
  compile in `DeclarePostgres` on `ModelBuilder` and the function not on an entity type.
- **The body is one line, and permanent** (`PgRowConstraintFunctionContributor.Body`). EF
  Core's idempotent script indents every line of a statement, and PostgreSQL keeps a body as
  sent, so a body of several lines was one `prosrc` after the plain script and another after the
  idempotent one until the dialect wrote it on one line (#541; spike D holds that it is one now). The statement writes the body as a literal of its own, since
  a statement has no hole for a string, and a test holds the two to one text. It calls
  `pg_catalog.format`, so a function ahead on the search path is never called (#292).
  `Every_path_leaves_the_body_the_package_writes_and_the_verifier_calls_it_present` holds
  `prosrc` on the migrator's commands, the plain script and the idempotent script applied
  twice, through a context with migrations of its own (`Harness/GuardedSteps.cs`).
- **Created by a plain `CREATE FUNCTION`, dropped without `CASCADE`** (decided 2026-12-21, in
  place of #47's "created if missing"). A function of the name without arguments in the schema
  fails the migration (42723), whatever its body, and is kept: two contexts on one database
  each declare it in a schema of their own. `CREATE OR REPLACE` is never written: it fails for a
  second migration role (42501) and would let a later version change every guard's function. A
  drop while a trigger calls it fails (2BP01), a record for #384
  (`A_drop_while_a_trigger_calls_the_function_is_refused_by_the_server`).
- **A schema left unsaid is `SchemaResolver.DefaultSchema`,** and the function is written with
  its schema always. A model whose default schema changes moves it in place with
  `ALTER FUNCTION … SET SCHEMA`, after EF Core's operations, so a schema EF Core ensures in the
  same migration is there; a trigger follows its function by OID on the server
  (`A_trigger_follows_its_function_to_another_schema_on_the_server`), and what a declared
  trigger's descriptor says of the schema is #47's and #384's. Placed `AfterTables(order: 0)`:
  before the tables is for what a column is made of. In a schema no table is in, the migration
  ensures the schema (#115, `A_function_in_a_schema_no_table_is_in_is_created_with_its_schema`);
  until then it failed at apply (3F000).
- **`ImpactOf` answers `Unaffected`, and the planner never asks:** the descriptor has no
  dependency. `Check` answers nothing: two declarations in one schema are the kernel's to
  find. The name is claimed under `PgNameKinds.Routine`, scoped to the schema; a claim
  carries no argument types, so two routines of one name in one schema are one claim, where
  the server takes an overload
  (`A_routine_of_the_name_without_arguments_collides_and_a_table_or_an_overload_does_not`).
- **Its probe reads `pg_proc` (`PgFunctionCatalog`)** and compares the kind, the return type,
  the language, the body, `STRICT`, `SECURITY DEFINER`, the volatility, a set returned and
  the settings, each named where it differs. Not compared, since none changes what the function
  does when a trigger calls it: its owner, its privileges, its cost and rows, leakproof and
  parallel safety. `PgCatalogStatementTests` reads its query for a name without its schema. The
  return type is told by what it is, a `regtype`, and not by the server's text for it, which
  `quote_all_identifiers` puts in quotes (#659).
- **What needs the function is written in the tests against the public contract as well,** a
  trigger (`Harness/RowConstraintModels.cs`, `RowTriggerContributor`), as another package would
  write one: it is
  created after the function and dropped before it, and a model that declares it without the
  function is refused with the kernel's `SK1005`, as the target of Up and as the
  source of Down of the context's own model.
- **`PgRowConstraint` is the row guard, and `DeleteGuard` its one kind** (#47, decided by the
  maintainer on 2026-12-21; `design/row-guard.md`): `BEFORE DELETE … FOR EACH ROW [WHEN (…)]`,
  one trigger for each table a declaration lands on, which calls `codometis_row_constraint()`
  and raises 23514 under the trigger's name. Owner `Pg.RowConstraint`, kind `delete`, stored
  `when` and `functionSchema`, each only where given; `PgDeleteGuardTests` holds two keys and
  three values verbatim. The base record is no closed union, unlike `PgIndex`: update, truncate
  and immutable columns are 11.x's, and a kind added to a closed one breaks a consumer's switch.
- **A guard's name is required, and there is no default,** in the factory, the constructor, a
  `with` and the reader: the application reads it from the error
  (`A_guard_without_a_name_is_refused_where_it_is_written`, and the probe `guard-without-a-name`).
- **A guard brings no function.** The model declares it, once. A guard whose function the model
  does not declare is refused by the kernel, as `SK1005`, with the line to write, which the
  guard hands over with its dependency (`Dependency.SchemaObject.DeclaredWith`, never compared).
  The contributor's `Check` threw it until #44, since the package was to have no id for it, and
  the exception hid the model's other findings
  (`A_guard_whose_function_the_model_does_not_declare_is_refused_with_the_line_to_write`). The
  package has no id for it.
- **The function is the one in the model's default schema, and failing that in `public`,**
  whatever schema the guarded table is in: `SchemaResolver.DefaultSchema`, the rule
  `pg.RowConstraintFunction()` is resolved by, so one declaration serves the copies of a TPC
  hierarchy in other schemas (`On_a_TPC_root_a_guard_is_one_in_each_table_and_all_call_one_function`).
  A function that moves to another schema makes the guard another one, so it is dropped before
  and created after, and never stays while its function goes (#384).
- **Every column of the condition is written as `OLD`'s, by the contributor.** A trigger's
  condition takes no bare column (42702) and none qualified by the table (42P01). The
  resolver answers bare ones and has no way to be told a row, which is the contributor's
  `Audit:`, so `PgRowConstraintContributor` walks the template's segments. A member of a JSON
  document is qualified at its container, in each of the three forms
  `NpgsqlSchemaDialect.JsonMember` begins with (the column, `CAST(`, `decode(`), and a form it
  does not know is refused by name, never written without the row. A form added to that member is
  added there: `A_member_of_a_document_is_read_of_the_old_row_in_every_form_the_dialect_writes`
  compares each with the index's key. `PgJsonMembers` is not asked: a trigger takes the casts an
  index refuses. The segments go to the resolver as one template, a column SQL by hand names as a
  part of that SQL: joined one by one, a column named in a comment had a line break ahead of it
  (#546).
- **The descriptor compares the condition's SQL and not what it reads:** the reads are in an
  `Operational<>`, so a lambda and SQL written by hand that become one statement are one guard.
- **`PgImpact`'s rows for a guard:** the renames and a table's move follow; a column the
  condition reads that is altered or dropped is `RebuildAround`, since the server refuses a
  change of its type, of its length alone too, of its collation (0A000), and its drop (2BP01). It
  takes a change of the default and of the nullability, and the guard is rebuilt around those
  as well: the change says what was altered at most, and the rebuild is two statements over the
  catalog. `The_server_refuses_a_change_of_a_column_the_condition_reads` has the server's word.
  No test holds the rows for a dropped and a rebuilt table, as for an index.
- **A guard claims its name twice,** as a trigger of its table (`PgNameKinds.Trigger`) and as a
  constraint of it. The server takes a CHECK constraint and a trigger of one name; both raise
  23514 under it, and an application could not tell them apart, so the pair is `SK1001` (#47's
  findings). The message says the database keeps a name once there, which is not true of this one
  pair.
- **Its probe reads `pg_trigger` (`PgTriggerCatalog`),** and is `Present` for a trigger enabled as a
  new one is alone: `ENABLE ALWAYS` is a difference too, unlike the triggers of a deferrable
  constraint, and of a partition's copy too (#593). `tgtype`, the function with its schema and the number of arguments are compared
  from the catalog's columns; `pg_get_expr` is asked for a trigger of the guard's own type alone, since it refuses
  a condition that reads `NEW` (22023); two conditions go through the shadow, whose reader is a
  parameter of `PgShadow.ReadAsync` since #47. What the function does is its own probe's to say.
- **What a guard does not hold is said on the page and held as records:** `TRUNCATE`, one that
  cascades among them, and a session with `session_replication_role = replica`
  (`TRUNCATE_and_a_session_that_replicates_pass_a_guard`), and the rows of a table that inherits
  (`The_rows_of_a_table_that_inherits_pass_a_guard`). A cascade does fire it, with the child's
  table and guard.
- **A guard stops EF Core's own delete of a `HasData` row its condition holds for, and the diff
  refuses nothing** (#517, decided by the maintainer on 2026-12-22): whether the condition holds
  for the row, only the server can say, and a refusal would take away a delete the guard lets
  through (`The_delete_of_a_seeded_row_in_a_guarded_table_is_scaffolded_as_it_is`). Up of the
  migration that takes the row out and Down of the one that added it are refused by the server,
  23514, and rolled back
  (`A_migration_that_deletes_a_seeded_row_the_guard_keeps_is_refused_by_the_server`, a record). The
  page has the two ways round it, each with its live test. A guard that the same migration drops
  is out of the way of the delete, since what is attached to a table is dropped ahead of EF Core's
  operations (`A_seeded_row_is_deleted_by_the_migration_that_drops_its_guard`).
- **No `AndWhere` on a guard:** a condition added to a guard would guard fewer rows, which is
  no convention's to do. `Map` changes it.

Locally the integration tests go inconclusive without `SCHEMAKIT_TEST_PG`. When `CI` is set they
fail instead: an unreachable server must not retire them while the build reports green.

## The SQL Server package

`src/CodoMetis.EFCore.SchemaKit.SqlServer` (#29, in five slices, all built: #377, #378, #379,
#380 and #381). It has its registration, its dialect, its one object, `SqlServerIndex`, with a
contributor and an impact table, `where:` on a nonclustered index with the package's
spelling, the readers for 5.x's indexes, a consumer smoke test, and its place in the release.

- **`o.UseSchemaKit()` inside `UseSqlServer` is the whole registration,** and
  `AddEntityFrameworkSchemaKitSqlServer()` the same for a caller-owned provider, each built as
  the PostgreSQL package's: `SchemaKitPackages.RequireKernel` first, the rest in a `NoInlining`
  method, the dialect registered with `Replace`. `SqlServerWiringTests` holds each, with the
  kernel's own call as the control: after `UseSqlServer` instead of inside it, the dialect is
  the kernel's.
- **It is on the builder of `UseSqlServer` alone.** `UseAzureSql` and `UseAzureSynapse` have
  builders of their own, and nothing of the package is measured on either service (#393). It
  stays so in `11.0.0` (decided 2026-12-21 with #431): the other two builders are 11.x's, once
  a lane measures the dialect's answers on that service.
- **`SqlServerSchemaDialect` is what the second provider's probe measured (#119), as the
  package's own, and each answer is asked of SQL Server 2022 again**
  (`Integration/SqlServerDialectLiveTests.cs`).
- **A table without a schema is in `dbo`,** the default schema of a database's owner
  (`What_a_model_without_a_schema_creates_is_in_dbo`). A user with another default schema is a
  database the model does not describe.
- **An index is named within its table, and everything else in its schema** (SQL Server's
  scopes of #44): a table, a sequence and every constraint are objects of the schema, and a
  primary key and a unique constraint take their name among their table's indexes as well.
  `Each_claim_is_refused_or_taken_by_the_server_as_the_dialect_says` creates every kind of
  object EF Core names under a name another kind holds, on the same table, on another table and
  in another schema: 127 cases, each refused (Msg 2714 for an object of the schema, Msg 1913
  for an index of the table) or taken as the claims of the two say. A change to `Claims` needs
  the server's word first.
- **"An object of the schema" is a kind of the package's own,** `SqlServerNameKinds.SchemaObject`,
  beside `SqlServerNameKinds.Index` for an index of a table (#396), and a finding describes it
  in SQL Server's words: `the objects of schema 'dbo' (tables, sequences and constraints)`
  (`The_dialect_describes_a_namespace_in_SQL_Servers_words`). It was written as PostgreSQL's
  relation while the union had that case alone for a schema, and described as holding indexes.
  The two kinds are public and marked, the one marked type of the package
  (`The_public_surface_is_the_two_registrations_unmarked_and_the_kinds_of_name_marked`).
- **A default constraint with a name is an object of the schema too, and the dialect claims it**
  (#392, `SqlServerSchemaDialect.ProviderClaims`): EF Core 11 names every default under
  `UseNamedDefaultConstraints()`, and one whose `HasDefaultValue` states a name. Read from the
  column's annotation, which the generator writes the name from
  (`What_the_dialect_claims_is_what_the_generator_names`), and held against the server's own
  names (`A_named_default_constraint_is_an_object_of_the_schema_under_the_name_the_dialect_claims`).
  A default the model does not name is the server's to name and is not claimed. No object of the
  package takes a name in the schema yet, so the collision is shown with a default declared by
  the tests (`A_declared_object_under_the_name_of_a_default_constraint_is_SK1001_on_either_side`).
- **A name is at most 128 long, counted in UTF-16 code units,** as `sysname` holds it: the
  server takes 128 and refuses 129 (Msg 103), and a character outside the Basic Multilingual
  Plane is two (`The_server_keeps_128_of_a_name_as_the_dialect_counts_them`, on a model that
  states a longer limit: EF Core's convention writes 128 into a model, and with that the test
  would hold the convention's number and not the dialect's). A model may state a shorter limit
  and not a longer one, as on PostgreSQL.
- **A name the database defines is written in brackets, in any case, and a collation bare**
  (#397). Bare, the filegroup `primary` is the keyword (Msg 156); in brackets every name that
  is an identifier is taken, and a collation, which is none, is refused (Msg 102). So
  `SqlServerSchemaDialect.Collation` makes a bare name, held to `sysname`'s 128 like every
  other, and the column it is written for has the collation that was named
  (`A_name_the_database_defines_is_taken_in_brackets_unless_it_is_a_collation`). The rule is
  the provider's own: its generator writes a column's collation bare and refuses one that is
  anything but letters, digits and underscores
  (`A_collation_is_written_as_the_providers_generator_writes_one`). A bare name refuses no
  collation the server has (`Every_collation_of_the_server_is_a_name_the_dialect_writes_bare`),
  and a word that is no collation is refused by the server where one stands, read as no order
  and as no other clause
  (`A_word_that_is_no_collation_is_refused_by_the_server_where_a_collation_stands`). The
  package writes no collation yet.
- **A statement outside a transaction is carried on every path,** so
  `WhyNotOutsideTransaction` answers null: `ALTER DATABASE … SET ALLOW_SNAPSHOT_ISOLATION ON`,
  which the server refuses in a transaction (Msg 226), applies from the migrator's plain
  script, from its idempotent one, twice, and by its commands
  (`A_script_carries_a_statement_outside_a_transaction`, with
  `Inside_the_transaction_the_server_refuses_the_statement` as the control; spike D measured it
  first). A statement that has to begin its batch, such as `CREATE TRIGGER`, is another
  matter: its form and not its transaction, and it goes inside `EXEC` as one constant (#156).
- **`StatementConstant` is `N'…'` with every quote doubled and the line breaks inside**
  (#156): the server runs what `EXEC` is handed as it was written, also past 4000 characters
  (`A_statement_written_as_one_constant_is_the_one_EXEC_runs`; the second provider's trigger
  applies from the migrations script, the idempotent one twice and the migrator's commands
  twice). For a text without a line break it is the provider's literal, character for
  character (`Where_the_literal_is_one_constant_the_constant_is_the_literal`). Three things of a
  text are a finding of the own model, `SK3005`, and are written as they are for a snapshot (#540,
  `AgainstAConstant`, `A_text_the_constant_cannot_carry_on_every_way_has_a_finding_and_is_written`): a backslash before a line break,
  which the server takes out of a constant with the break
  (`A_backslash_at_the_end_of_a_line_is_taken_out_of_a_constant`) and EF Core's generator
  takes out of a migration's text before it runs it, and a line that is `GO`, at which a script
  is cut into batches by its lines. EF Core's generator passes over such a line inside a string
  when it runs commands (`A_line_that_is_GO_inside_a_constant_is_not_cut_by_EF_Cores_commands`), and
  `sqlcmd` did not cut at one inside a constant either, measured by hand with #540 and repeated by no
  test; other tools are not measured: the cautious answer. The finding's reasons say what a test shows
  and no more, so this one names EF Core and not `sqlcmd` (#677). And a line
  break inside a string or a delimited name: EF Core's generator writes every line break of a
  migration's text anew by commands, as the runtime's own, and as it is into a script
  (`A_line_break_is_written_anew_by_EF_Cores_commands`, a record), and an idempotent script
  indents every line, inside the constant too
  (`The_idempotent_script_indents_the_lines_inside_the_constant`), so the value would not be the same
  on every way. The scan reads a comment inside a comment as the server does, so a quote behind
  the inner one's end opens no string (#521). A line break between the words is no
  part of the statement. Spike D
  found that a trigger created through `sqlcmd` without `-I` keeps `QUOTED_IDENTIFIER` off
  with it; nothing is built for that.
- **A name with a line break is that finding on a statement outside `EXEC` too** (#658): the
  contributor asks `AgainstAConstant` of an index without a condition as well. An idempotent script
  indents the line of a name, and the commands write `\r\n` as the machine's own, inside `EXEC` or not
  (`A_line_break_in_a_name_is_another_name_on_another_way`). The way out is a drop and a create and
  no rename, which the provider writes as a `CONCAT` that `sp_rename` rejects, Msg 102
  (`The_way_out_of_a_name_with_a_line_break_applies_and_goes_back`); a table's and a column's rename
  are EF Core's and fail for it
  (`EF_Core_renames_no_table_and_no_column_with_a_line_break_in_its_name`). The grid of
  `HostileTextTests` has every text as a name.
- **`EffectOf` holds SQL Server's own rules** (the rest of #116 for SQL Server), each against
  the generator in `SqlServerOperationEffectTests`: an alter the generator writes as a dropped
  column and an added one is a `ColumnDropped`, and the provider's two operations on a
  database touch nothing. The generator drops the column for a computation that changes, for a
  computed column that becomes persisted or stops being it, and, read from its source at
  11.0.0 and not known to the kernel's default, for a column of the type `json` that becomes
  another type, which it writes as rename, add, copy and drop
  (`The_kernels_own_dialect_says_a_dropped_column_for_a_computation_and_not_for_json`). The server refuses the drop
  under an index that reads the column (Msg 5074,
  `A_column_dropped_for_an_alter_is_refused_under_an_index_that_reads_it`).
- **A computed column whose computation stays is not altered by the generator at all,** and
  the dialect leaves the kernel's answer, an altered column: the stronger one, which costs an
  object a rebuild it did not need and never the object
  (`A_computed_column_whose_computation_stays_is_not_altered_by_the_generator`, a record).
- **A table moved back to the default schema is written by this generator,** with
  `SCHEMA_NAME()`, so the dialect has no rule for it where Npgsql's has one (#105):
  `A_move_back_to_the_default_schema_is_written` fails when the provider stops writing it, and
  `A_move_back_to_the_default_schema_lands_in_dbo` holds where the table lands. That is the
  case of a migration with its designer file, whose target model says which EF Core
  scaffolded it. A sequence's move back is written too
  (`A_sequence_moved_back_to_the_default_schema_is_written`).
- **SQL Server refuses a drop and a move of a sequence under a default that draws from it**
  (Msg 3729, Msg 15348) and takes an alteration and a restart (#383,
  `SequenceDependencyLiveTests`, with a contributor of the tests' own). PostgreSQL refuses the
  drop under a view that reads the sequence (2BP01) and follows the move.
- **Without a target model the move back is not written, and that is a record, not a rule.**
  EF Core's generator reads an operation without a new schema as "the schema stays" unless
  the target model carries a product version (`HasLegacyRenameOperations`), which a migration
  whose designer file was deleted does not have
  (`Without_a_target_model_the_move_back_is_not_written`). On the server the table stays in
  its schema, the next statement that names it in the default schema is refused (Msg 1088),
  and the migration is rolled back
  (`Without_its_designer_a_move_back_leaves_the_table_and_the_migration_fails`, with the
  designer as the control). Nothing is lost and it is EF Core's rule without SchemaKit too,
  so the dialect says a moved table both times.
- **Two names are one, two, or not decided without the database** (#396; decided with #200 on
  2026-12-04). The server compares by the database's collation, which the model states only
  where it says `UseCollation`
  (`A_model_that_states_a_collation_gets_a_database_whose_names_compare_by_it`), and on Azure
  SQL Database by a catalog collation of its own (#393), so the dialect does not read it. It
  answers one name for two that are equal once trailing blanks are off, two for two that
  differ under the kernel's strictest reading, and not decided for the rest
  (`The_dialect_says_whether_two_names_are_one`).
  `What_the_server_takes_for_one_name_under_each_collation_and_what_the_dialect_answers` is
  the oracle: seven pairs of names under five collations, 35 rows, of which the server takes
  19 for one name. The dialect says "one" for 5, the trailing blank under every collation, the
  binary one too; "two" for 5; and does not decide 25, of which the server takes 14 for one
  and keeps 11 apart. No row the server takes for one name is answered "two", which is a
  claim about those rows and five collations. The 25 are refused at the diff as `SK1002`. The
  strictest reading is inherited from the kernel and not repeated: the rows are asked of this
  dialect, so a kernel that changes its reading fails them.
- **A second test asks the server about what a name may differ in beyond those**
  (`What_the_server_takes_for_one_name_by_a_character_nobody_sees_or_a_sequence_of_letters`,
  43 rows): four characters nobody sees under the five collations, and three sequences of
  letters under a collation of their language, each with a control. The characters are a
  rule: none the server takes for one name is answered "two", and none is answered "one". The
  sequences are records of the fold's limit, said with the planner above: 2 rows the server
  takes for one name and the dialect calls two.
- **`SqlServerIndex` has a case for each of the two an index is** (#378): `Clustered` and
  `Nonclustered`, and only the second has `Include`, since SQL Server carries columns in a
  nonclustered index alone. Its stored form is a file format: the owner is SqlServer.Index
  (`SqlServerIndex.OwnerId`), the kind
  is the case, `keys` (each a `column` with `desc`, always), `unique` always, `include` always
  on a nonclustered index and never on a clustered one, `fillFactor` and `compression` where
  they were given, `where` on a nonclustered index that has a condition, then `online` and
  `sortInTempDb`. `SqlServerIndexDeclarationTests` holds five keys and six values verbatim,
  and a row for each property a reader must not default.
- **A key is a property's path and nothing else.** `SqlServerKey` holds a path, so an
  expression has no place in the record; `ss.Key(…)` makes a `SqlServerKey<TEntity>`, which has
  `Desc()` and no order of nulls. A lambda that is more than one property is refused where it
  is written, by `SqlServerPaths`, and the message names a computed column that is persisted,
  as 5.x's did (`A_key_that_is_more_than_one_property_is_refused_where_it_is_written`), and
  where it is compiled as `SK2012`, the analyzer's rule for the role `Path` (#409). The
  path is the kernel's own walk, `KeyTarget.Of`, which takes a spelling also for a declaration
  that keeps no SQL: the package hands it `SqlServerSpelling`, so a lambda that is more than a
  path is spelled like any other and then refused for being more.
- **A member of a JSON document as a key is refused at the diff, by the dialect, as `SK3004`**
  (`A_key_that_is_a_member_of_a_document_is_refused_at_the_diff`): only the model says that a
  path is one. `SqlServerSchemaDialect.JsonMember` says so in the index's words, for whatever
  of an index reads the path. The filter did not change that (#379): SQL Server's queries
  write a member as a function of its column, which a filter takes none of (Msg 10735), so a
  condition on a member is refused too, by the dialect, at the diff
  (`A_computed_column_and_a_member_of_a_document_are_refused_at_the_diff`).
- **What the factory hands out carries its entity type** (#316), as `PgSchema<TEntity>`'s
  does: `SqlServerDeclaration<TEntity, TDeclaration>` with `Map`, taken by `DeclareSqlServer`
  through `ISqlServerDeclaration<TEntity>`, and keys through `ISqlServerKey<TEntity>`. A record
  goes in by `DeclareSqlServerUnchecked`. A member an entity type implements explicitly is
  refused through an interface, for a key and for an included column; a condition's members
  are the kernel's binding to ask. A declaration of another package made over an interface is
  refused, and this package's index in another package's type is checked, as in the PostgreSQL
  package (#441, beside #424: `A_declaration_of_another_package_made_over_an_interface_is_refused`,
  `This_packages_index_in_another_packages_type_is_checked_as_the_factorys_own`). `AndWhere` on what the factory
  hands out is below, with the condition (#385). `SqlServerIndexProbeTests` compiles P4's three probes that need this
  package alone and the shapes of P5, P6, P8, P9 and #316 against the shipped assembly, each
  beside a twin that compiles: `P4.sqlserver-clustered-filter` for the factory's two methods,
  for the record's `Where`, for its `AndWhereUnchecked` and for `AndWhere` on what the factory
  hands out. `P4.postgres-declaration-on-sqlserver` is in
  the PostgreSQL package's tests, the project that references both
  (`CrossProviderProbeTests`).
- **`online:` and `sortInTempDb:` are how an index is built, not what it is** (decided with
  #29). They are stored through `writer.Operational` and sit in the descriptor as
  `Operational<bool>`: a declaration that differs only in them has the same key and diffs to
  nothing, both ways (`How_an_index_is_built_is_no_migration`). A fill factor and a compression
  are in the catalog and are part of the index. SQL Server takes `ONLINE = ON` in a
  transaction, but for a clustered index beside a column of a type no key has once the
  transaction has written anything (Msg 10635,
  `Beside_a_max_column_a_clustered_index_is_built_online_only_ahead_of_everything_else`, #585), so no statement of the package is outside the migration's
  (`Every_statement_is_in_the_migrations_transaction`). Measured on the Developer edition alone.
- **No compression said and `Compression.None` are one descriptor, for both kinds** (the
  maintainer's decision on the review of #407, 2026-12-04). The catalog has a compression for
  every index, so the descriptor holds `NONE` where the declaration states none, and a model
  that changes between the two diffs to nothing, both ways, from the model and from its
  snapshot: with a name the two are one key, without one two keys and one object
  (`No_compression_said_and_none_said_are_no_migration`, and on the server
  `No_compression_said_and_none_said_leave_one_index`). The stored form did not move: it says
  which of the two was written. A fill factor of 100 beside none is still two descriptors, and
  the diff between them a rebuild that was not needed.
- **A clustered index always writes its compression, `DATA_COMPRESSION = NONE` where none is
  stated, and a nonclustered one writes what is not `NONE`**
  (`A_clustered_index_always_says_its_compression_and_a_nonclustered_one_what_is_not_none`). A
  clustered index is the table's rows, and SQL Server keeps their compression where a
  statement names none
  (`A_clustered_index_takes_the_compression_of_the_heap_it_is_made_of_when_none_is_said`):
  written only where the declaration stated one, an index declared with `Compression.Page`
  and then with none was rebuilt and stayed `PAGE`, in a migration that applied. A
  nonclustered index gets none whatever its table has, rebuilt from a compressed one, on
  compressed rows and on a heap compressed by hand
  (`A_nonclustered_index_is_uncompressed_unless_its_statement_says_otherwise`). The cost is
  accepted with the decision: a clustered index declared without a compression on a heap
  somebody compressed by hand takes the compression off
  (`A_clustered_index_that_says_no_compression_takes_off_what_a_heap_was_given_by_hand`).
- **The heap a compressed clustered index leaves behind keeps the compression, and that is a
  record:** replaced by a nonclustered index or no longer declared, the index leaves a `PAGE`
  heap where `EnsureCreated()` builds `NONE`, in a migration that applies (the second half of
  `A_clustered_index_that_stops_saying_its_compression_loses_it_and_the_heap_it_leaves_keeps_it`).
  The package creates nothing on the heap and writes no rebuild of a table; its page names
  `ALTER TABLE … REBUILD` as a statement of the consumer's own, which the test runs.
  `LiveDatabase.Indexes` has no row for a heap, so only `LiveDatabase.Compressions` sees it.
- **A change of `SPARSE` is refused under an index (Msg 5074), and has the index out of its way
  by itself and beside a default** (#408). The kernel says such an alteration is of another kind,
  `Other`, beside the default's flag too, and no row fits
  (`Making_a_column_the_index_reads_sparse`,
  `A_change_of_sparse_beside_a_default_has_the_index_out_of_its_way`). Nothing in this package
  names the annotation.
- **A property named twice in an index is refused where it is written, in `init`** (decided
  with the review of #407): two keys, a key that is also carried, a column carried twice, by
  the factory, a record's constructor, a `with` and the reader of a snapshot
  (`A_property_named_twice_in_an_index_is_refused_where_it_is_written`, and four rows of
  `A_stored_form_this_version_does_not_know_is_refused`). The reason is the server's, Msg 1909,
  held in statements written by hand, since no declaration makes one any more
  (`A_column_named_twice_in_an_index_is_refused_by_the_server`). A path is compared as it is
  written: nothing in a record knows a model, so two paths that are one column are still the
  server's to refuse.
- **A key that is also carried is the one rule that reads two properties of the record, and a
  `with` sets them one after the other.** Each list is checked as it is set, against the other
  as it is then, so a property that moves from `Include` to the keys moves in a `with` that
  gives it up first, and the other order is refused though it ends in an index the server takes
  (`A_property_that_moves_between_the_keys_and_the_carried_columns_is_given_up_first`, a
  record of what `init` costs). The message says so.
- **A plain `CREATE INDEX`, with which of the two it is always written, a drop that names the
  table, a rename through `sp_rename`.** No `IF EXISTS`, no `DROP_EXISTING`: a name that is
  taken fails (Msg 1913) and replaces nothing, and a drop of an index that is gone fails
  (Msg 3701), each with its test in `SqlServerIndexLiveTests`. The procedure's first argument
  is the index with its table, each delimited by the dialect, inside one literal; the second
  is the new name as it is (`Renaming_an_index_whose_name_has_a_bracket_and_a_quote`).
  `Plan` is a rename or a rebuild (decided with #29).
- **An index without a filter needs no `EXEC`, and that was measured, not taken from #119.**
  EF Core writes a migration into a script as one batch, and the server looks up an index's
  key columns when the statement runs: a column renamed and an index created on its new name
  in one migration apply from the migrations script and from the idempotent one
  (`The_migrations_script_leaves_what_EnsureCreated_builds`, on `Harness/Stepped.cs`, a context
  whose three migrations hold what the differ scaffolds for their steps). A filter's columns
  are bound when the batch is compiled, and an index with one is created inside `EXEC`, below.
- **An index is named within its table,** so its descriptor's name has no schema, in whatever
  schema the table is (`An_index_is_named_without_its_tables_schema`), and it claims its name
  as `SqlServerNameKinds.Index` with the table as the scope, the kind the dialect claims a
  native index and a key's index under (#396): a native `HasIndex` under the same default name
  and the primary key's name are `SK1001`, and a name that differs from another declared
  index's, a native one's or the primary key's in its case alone is `SK1002`, on one table and
  not on two (`A_declared_index_whose_name_may_be_another_ones_is_refused_as_SK1002`). A TPC
  copy keeps a stated name in every table, since the claim's scope is a table
  (`An_index_on_a_TPC_root_is_one_in_each_table_under_one_name`).
- **A second clustered index on a table is refused at the diff, `SK3001`** (#400,
  `SecondClusteredIndex`, decided by the maintainer on 2026-12-21 with #411). SQL Server keeps
  one clustered index for a table (Msg 1902), and the primary key is it unless the model says
  `IsClustered(false)`. The contributor's `Check` reads each table its clustered indexes land
  on: what holds the table's clustered index first is EF Core's primary key unless its
  annotation `SqlServer:Clustered` says false, then a unique constraint or an index of EF
  Core's said to be clustered, then the declared ones in the order of the model, and each
  declared one behind the holder is a finding with the way out named
  (`A_second_clustered_index_is_refused_at_the_diff_both_ways`, every finding at once
  `Two_clustered_indexes_beside_a_clustered_key_are_two_findings_at_once`, each table a TPC
  root or a split entity lands on `A_clustered_index_is_checked_in_each_table_it_lands_on`).
  A unique constraint that says nothing is nonclustered and is no holder. The annotation is
  read from the relational model, which is what EF Core's generator writes `CLUSTERED` from.
  The server's word for each holder, the clustered alternate key that #400 had not measured
  among them, is `The_server_keeps_one_clustered_index_beside_each_holder_the_check_names`.
- **On a table excluded from migrations a primary key that says nothing is no holder** (#513,
  decided by the maintainer on 2026-12-22), as `SK3003` exempts such a table: it is clustered
  because EF Core's statement says nothing, and the model writes no statement for that table
  (`A_primary_key_that_says_nothing_holds_no_clustered_index_of_a_table_excluded_from_migrations`).
  What the model does say stays refused there, each with its holder: a key, a unique constraint
  or an index of EF Core's said to be clustered, and a second declared clustered index
  (`A_second_clustered_index_the_model_names_is_refused_on_a_table_excluded_from_migrations_too`).
  It is asked of each table a declaration lands on
  (`Whether_a_table_is_excluded_is_asked_of_each_table_a_clustered_index_lands_on`). The cost is a
  refusal by the server where the key is clustered after all (Msg 1902), a record:
  `A_clustered_index_on_a_table_excluded_from_migrations_is_the_servers_to_judge`.
- **The two orders the server takes are refused too.** The declared clustered index is there
  first, and the table then gets a primary key that says nothing: a key added to a table that
  had none, or `IsClustered(false)` taken away. SQL Server makes such a key nonclustered
  without an error, and the model the migration leads to is one no path builds from nothing.
  The check reads the model and not the migration, so either migration is refused
  (`A_primary_key_that_says_nothing_beside_a_declared_clustered_index_is_refused_whichever_migration_leads_to_it`),
  before anything reaches the server
  (`A_second_clustered_index_is_refused_before_the_server_is_asked`). A snapshot that holds a
  table with two is read both ways (`A_snapshot_with_a_second_clustered_index_is_read_both_ways`).
- **`ImpactOf` is the package's one measured table, `SqlServerImpact`** (#117), keyed by the
  object's kind, the role the column is read in, the change and, for an altered column, what at
  most was altered. A renamed key or included column, a renamed table and a moved one follow;
  a dropped column is `RebuildAround`, since the server refuses the drop under an index
  (Msg 5074, Msg 4922); a dropped table is `Lost`; a column that becomes optional, a default, and
  the two together are `Unaffected`. A change no
  row answers is `RebuildAround`: every other alteration of a column. Each row has the
  server's word in `SqlServerImpactLiveTests`, for a nonclustered key, a column a nonclustered
  index carries and a clustered key, and the migration that rests on it in
  `SqlServerIndexLiveTests`, which tells an index that stayed from one that was built again by
  its storage (`hobt_id`). No test can hold the rows for a dropped and a rebuilt table: an
  index of a table that goes is dropped as no longer declared, and the provider rebuilds no
  table (#119 found the same). And since the server answers a key and a carried column alike
  in every row, nothing yet tells the two roles apart in a test: `As(ColumnRole.Included)` in
  the contributor says what is true and is held by no test until a row differs by it, as in
  the PostgreSQL package. `As(ColumnRole.Condition)` is held: the filter's rows differ by it.
- **A column a filter reads is the filter's to answer for, and its rows come first** (#379):
  the rows of a change are read in order, and a column that is a key and is read by the filter
  has both roles. The rename of such a column is `RebuildAround`, since `sp_rename` is refused
  while the index is there (Msg 5074, Msg 4922;
  `A_renamed_column_is_refused_while_a_filter_reads_it`), and so is every alteration but a
  default: the server refuses each `ALTER COLUMN` of it, to required, to optional, which it
  takes under a key, and to the definition the column has
  (`Every_alteration_of_a_column_is_refused_while_a_filter_reads_it`). That has a row of its own
  in front of the key's (#402): without it a key the filter reads too, or a key beside a filter
  that is SQL by hand, would be answered as the key when it becomes optional
  (`An_altered_column_the_filter_reads_is_a_rebuild_around_it`). A default alone is
  `Unaffected`: the server takes one on a column a filter reads, and the index is the one it
  was (`A_default_is_taken_on_a_column_a_filter_reads`). #379 expected a rebuild there; the
  row is the server's word. A filter with SQL written by hand depends on the whole table, so
  it is taken to read whichever column changes: rebuilt around every rename and alteration,
  also of its own key (`A_condition_by_hand_is_rebuilt_around_a_change_of_any_column`).
  `A_migration_over_what_a_filter_reads_leaves_what_EnsureCreated_builds` applies each, and
  tells by the index's storage whether it stayed.
- **A column that becomes optional leaves the index where it is, and one that becomes
  required is a rebuild** (#402). The server takes `ALTER COLUMN … NULL` under an index and
  refuses `… NOT NULL` (Msg 5074), for a key, a carried column and a clustered key alike
  (`A_column_that_may_be_null_from_now_on_is_taken_and_one_that_has_to_be_there_is_refused`,
  and the migrations, `Changing_whether_a_column_the_index_reads_may_be_null`). The storage
  (`hobt_id`) does not say it: the server builds a nonclustered index again by itself when no
  column of it could be null before, and keeps the storage of one that had such a column
  (`The_first_column_that_may_be_null_in_an_index_has_the_server_build_its_storage_again`), so
  these tests put an extended property on the index, which goes with a drop
  (`LiveDatabase.Mark`). A wider `nvarchar` is the one
  change of type the server takes under an index, and the change does not say that it is one
  (`A_wider_nvarchar_is_taken_under_an_index_and_the_change_does_not_say_that_it_is_one`).
- **A key of a type the server takes for none is refused at the diff, `SK3003`** (#405,
  `KeyNotTaken`, decided by the maintainer on 2026-12-22, the id and the name with it, and the
  six keys of its `Details` with #653). EF Core makes the column of its own index `nvarchar(450)`; a declared
  index is none of EF Core's, so the column stays `nvarchar(max)`, and the migration always
  failed at the server (Msg 1919). The contributor's `Check` asks each key's column in the table
  the index landed on (`SqlServerKeyTypes`), so a length from a convention, a converter and a
  TPC copy are answered from the column
  (`A_string_key_without_a_length_is_refused_at_the_diff_both_ways`,
  `The_type_is_the_columns_and_not_the_propertys`). A snapshot is read
  (`A_snapshot_with_a_key_the_server_does_not_take_is_read_both_ways`).
- **The list is the server's, type by type** (`Harness/SqlServerKeyTypeRows.cs`), and one list
  holds the server and the package:
  `What_the_server_takes_for_a_key_is_what_the_package_does_not_refuse` asks SQL Server 2022 for
  each row as a key of either kind of index and as a carried column, and
  `The_package_refuses_the_types_the_server_does` asks the package. Refused are the three types
  with `max`, `text`, `ntext`, `image`, `xml`, `geography`, `geometry` and SQL Server's other
  names for them. `text`, `ntext` and `image` are no carried column either (Msg 1999), so their
  message does not name `include:`; one that is carried is still the server's to refuse. A type
  is added with the server's word. Left to it: an alias type, whose base type no model says, and `json` and `vector`, which SQL Server 2022 does not
  have.
- **What the server refuses for a column's type or option is asked as a grid, and no chosen case**
  (#559, `Harness/TakenGrid.cs`): every store type, every option of a column, every way an index
  stands to the column and every option of the index. The server's word is `Harness/TakenGrid.txt`,
  which `TakenGridLiveTests` holds to SQL Server 2022 by the very statements the package writes: a
  third context diffs two models it does not own, so what the package refuses is written as well.
  `TakenGridTests` holds the package to the file without a server, in both directions, and a cell
  the server refuses and the package does not stands on `LeftToTheServer` with its reason. A new
  type, option or kind is one line, and the file is written with `SCHEMAKIT_WRITE_TAKEN_GRID` set.
  What is about the table and no column has a record of its own beside it: a memory-optimized table
  takes no `CREATE INDEX` (Msg 10794, #576, left for 11.x;
  `A_memory_optimized_table_takes_no_index_and_the_diff_does_not_say_so`).
- **A sparse column is no key of a clustered index** (`SK3003`, Msg 1919), whatever its type; the
  finding's `storeType` is the type alone, `nvarchar(50)`, and `sparse` says `true` (#653, in place of
  the `nvarchar(50) SPARSE` of #559): of any key's column that is sparse, a nonclustered index's too,
  whose type is then what is not taken (`A_sparse_key_says_its_type_and_that_it_is_sparse`). A filter reads no `hierarchyid`, `geography` or
  `geometry` (Msg 10619) and compares no `text`, `ntext`, `image` or `xml` (Msg 402), which are
  reasons of `SK3002`; a comparison inside SQL written by hand is not read. The way out of
  those two, and of a column that is computed, is `FilterByAnotherColumn` alone, which names no form of a
  condition: each form the others name is refused of such a column too, SQL written by hand that reads a
  computed one included (`WaysOutTests` follows it). A reason and its way out are one `NotAFilter`.
- **A `text`, an `ntext` and an `image` are carried by no index** (`SK3007`, Msg 1999), **and a column
  can rule out an option of an index that does not read it** (`SK3008`): a compression beside a
  sparse column (Msg 10622), `online:` for a clustered index beside one of the three types
  (Msg 2725) or any other type no key has (Msg 10635, below). The ids, names and `Details` are the maintainer's, 2026-12-22 (#559). They are
  `SqlServerKeyTypes`' to say, `SqlServerColumnRuleTests` holds them, and a computed column is not
  asked there either.
- **Beside a `max` type, an `xml`, a `geography` or a `geometry` the server builds a clustered index
  online only where the transaction has written nothing before** (#585, decided by the maintainer on
  2026-12-23: refused as `SK3008`). EF Core commits each migration by itself, so a database whose index
  came by a migration of its own has it, and its application throws from `Migrate()` until `online:`
  is taken out: say that, and never that no database can be created. A large column the same
  migration drops or gives a length stops no build, and the package takes both
  (`A_large_column_that_goes_in_the_same_migration_stops_no_online_build`). What the model does not
  show is the server's to refuse, a record: a computed column and an alias type
  (`A_large_column_the_model_does_not_show_is_the_servers_to_refuse`). `json` and
  `vector` are measured by nobody. So `TakenGridLiveTests` asks for each cell in a
  transaction that has written something: asked by itself, the statement was taken, and the grid said
  so. The document's column of a JSON mapping is one of these, though no property has it
  (`A_string_without_a_length_and_a_document_are_large_columns_too`).
- **`SK3008` refuses a model that two migrations reach, too** (decided by the maintainer on
  2026-12-22, as #400 for `SK3001`): the server adds a `text` beside a clustered index it built
  online, and builds that index online no more. The check reads the model and not the migration,
  and the way out, `online:` taken off, is no migration
  (`A_model_reached_in_two_migrations_is_refused_and_the_way_out_writes_nothing_for_the_index`). The
  compression half needs no such word: beside a compressed index the server adds no sparse column
  and makes none sparse (Msg 11418,
  `The_server_takes_no_sparse_column_beside_a_compressed_index_that_is_there_already`).
- **Two columns are not judged by the type the model has for them** (#405). A computed one: EF
  Core has `nvarchar(max)` for a computed string without a length and writes no type, and the
  server gives the column its expression's, `nvarchar(81)`, which it takes. The package names
  such a column as the way out for a key that is an expression, so a refusal would have closed
  it (`A_computed_key_is_the_type_of_its_expression_to_the_server`). And one of a table that is
  excluded from migrations, which the model does not create
  (`A_key_of_a_table_excluded_from_migrations_is_the_servers_to_judge`, decided 2026-12-22).
- **How wide the keys are together is not checked** (Msg 1944 for the index, Msg 1946 for a
  row), a record:
  `A_key_that_may_be_too_wide_is_taken_and_a_row_that_is_too_wide_is_refused`.
- **A clustered index is created ahead of its table's others and dropped behind them** (#406,
  `SqlServerIndexContributor.OrderOf`, `The_clustered_index_is_built_first_and_dropped_last`).
  The server builds each of the others again when the clustered one comes after it or goes ahead
  of it (`The_server_builds_the_others_again_under_a_clustered_index_that_comes_or_goes`).
  Measured once with 400,000 rows: 845 ms against 20 ms for the drops, 3.1 s against 2.2 s for the
  creates. The catalog is the same either way.
- **SQL Server looks a column's type up when it compiles the batch** (a record, with an alias type
  of the tests' own): a type and a table made of it are refused in one batch (Msg 2715), which is
  what a migrations script makes of one migration, whatever the order. By commands,
  `EnsureCreated()` and the create script it applies
  (`A_type_and_a_table_made_of_it_are_refused_in_one_batch`).
- **`where:` is a nonclustered index's alone** (#379): a parameter of `ss.Nonclustered(…)`
  and the property `Where` of `SqlServerIndex.Nonclustered`, a `Predicate`. It is stored as
  `where`, segments, between `compression` and `online`, and left out where there is none, so
  what #378 stored for an index without a condition has not moved
  (`An_index_without_a_condition_is_stored_as_it_was_before_an_index_had_one`, with #378's own
  key and value; `SqlServerFilterTests` holds two more keys and values verbatim). A condition
  several declarations share is `SqlServerSchema.Where<T>(…)`, also over an interface, added
  to the record with `AndWhereUnchecked` through `Redeclare`, which is the route a
  convention's loop takes (decided with #29;
  `A_condition_added_to_the_record_is_joined_to_the_one_it_has`).
- **A condition carries its entity type and its provider, as in the PostgreSQL package**
  (#385): `SqlServerSchema.Where<TEntity>` returns a `SqlServerPredicate<TEntity>`, an
  `ISqlServerPredicate<TEntity>`, contravariant, and `AndWhere` on a nonclustered index the
  factory hands out takes a lambda or such a condition (`SqlServerIndexDeclarationExtensions`).
  A lambda goes through `SqlServerSchema.Where`, so it is held to a filter's forms where it is
  written, as `where:` is. One made for another entity type, a bare `Predicate` and a
  condition of the PostgreSQL package's do not compile there, and neither does `AndWhere` on
  a clustered index. The untyped `Predicate` goes in by `AndWhereUnchecked`, on the record
  and on a nonclustered index the factory hands out (#457), which joins as `AndWhere` does,
  and on a clustered index or a declaration of another package's kind does not compile
  (`AndWhere_is_not_offered_on_a_declaration_of_another_packages_kind`). Since that method,
  `AndWhereUnchecked` on a clustered record is `CS0411` and not `CS1061`: the compiler weighs
  the extension too. What the
  typed condition closes and what the binding refuses on the other routes (#452) is said
  with the PostgreSQL package, and held here by
  `A_lambda_written_for_another_entity_type_is_refused_on_every_route` too.
  Nothing stored moved: the typed route and the record's make one key and one value
  (`A_condition_added_to_what_the_factory_hands_out_is_the_one_the_record_gets`), and
  `SqlServerIndexProbeTests` has the two probe methods the PostgreSQL package's tests have,
  under the same names.
- **Nothing adds a condition** (decided with #29). A unique index over a column that can be
  null takes two nulls for one value, and the declaration says `where: x => x.… != null` or
  has no filter (`A_unique_filtered_index_holds_among_the_rows_it_covers_and_no_others`).
- **`SqlServerSpelling` is how the provider's queries spell a lambda,** with its tables in
  full: `LOWER`, `UPPER`, `LTRIM(RTRIM(…))`, `REPLACE`, `SUBSTRING(…, start + 1, …)` with the
  sum not folded, `CAST(LEN(…) AS int)`, `+` with a `CAST` to `nvarchar(max)` for an operand
  that is no string, `ISNULL` for a `??`, around the operands before it for a chain (#519),
  and for an operand that can be null, a bit compared
  with `CAST(1 AS bit)`, the `CASE` of a negated comparison that can be null, and the
  complement of one that cannot (`KeepsNegation` is false, #412). It is
  `SqlServerSchema.Spelling` for a package that adds SQL Server declarations of its own. The
  second provider's `ProbeSqlServerSpelling` was the evidence it started from, not its code.
- **The sweep is what says the spelling is right** (`SqlServerSpellingParityTests`,
  `Harness/SpellingSweep.cs`): every method and member of its tables over a column that cannot
  be null and one that can, every literal type, and each form the kernel asks of it, compared
  with `ToQueryString()` of EF Core's SQL Server provider as one expression
  (`Harness/TSqlShape.cs` writes both with every group in parentheses). A construct added to a
  table is swept with no edit. Four rows are waived and two refused, each with its reason, and
  none is the spelling's: the kernel keeps `<> CAST(1 AS bit)` where the query compares with
  what false is, for `x.Bool != true` and for `!(x.Bool == true)`, and hands the
  spelling the `int` the compiler made of a value beside a `short`; and a `char` is stored
  through a converter on this provider, so a value beside one is refused (#338).
  `SqlServerSpellingLiveTests` runs every row both sides write on SQL Server 2022 and holds
  that the two select the same rows, the waived ones among them. `SqlServerDepthTwoTests` is the
  kernel's catalogue at depth two on this provider (#548), declared on a model through the public
  contract (`Harness/DepthTwoSweep.cs`), with the accepted differences of its own.
- **A comparison behind a null test of its column is a filter** (#548): `x.Tag != null && x.Tag !=
  "spam"`, with more values right behind it too, and `x.Score.HasValue && !(x.Score > 5)` have no
  `OR` and no `CASE`, which is the way out the messages of `SK3002` name, and rows of
  `SqlServerFilterForms.Taken`. Two shapes beside them that keep one are rows of
  `RefusedAtTheDiff`.
- **Each literal is the one the provider's mapping writes**
  (`Each_literal_is_the_one_the_providers_mapping_writes`): a `long` as
  `CAST(5 AS bigint)`, a decimal with its fraction, a double with seventeen digits and an
  exponent, a float as a `real`. No literal for the unsigned types and the signed byte, which
  the provider stores through a converter, and none for a NaN or an infinity, which SQL
  Server's float does not have: refused where the lambda is written. A text with a line break
  is one constant to the spelling and a `CONCAT` to the mapping, a record.
- **What a filter of SQL Server takes was measured first, and is `SqlServerFilters`' to say**
  (#379): a column compared with a constant, with the column first, a null test, `IN` with
  constants, and those joined by `AND`, with parentheses anywhere and a constant in a `CAST`.
  Refused by the server: `OR`, `NOT`, `BETWEEN`, `LIKE` (Msg 156), `NOT IN` (Msg 102), a
  function or an operator over a column, a cast of a column, two columns, a constant on the
  left, a `CASE`, a `COLLATE` (Msg 10735), a comparison with `NULL` (Msg 10620), a constant of
  a type that ranks above the column's (Msg 10611) or with `max` (Msg 10612), and a computed
  column, persisted or not (Msg 10609).
  `The_servers_grammar_for_a_filter_and_the_packages_reading_of_it` holds each form to the
  server and to the package's reading. A rule is added with the server's word.
- **A lambda outside those forms is refused at one of two moments, never at apply.** Where it
  is written, `SqlServerFilters.RequireForm` refuses what no model makes a filter of: an
  `||`, an `&&` under a negation, anything computed from a property, two properties, a value
  on the left (`A_form_no_model_makes_a_filter_of_is_refused_where_it_is_written`), and the
  analyzer reports each where it is compiled, `SK2013` to `SK2016`, under the role
  `SqlServerFilter` (#409, `SqlServerAnalyzerTests`). At the diff, of the context's own
  model, on either side of it, the contributor's `Check` reads each condition as it is stored
  and refuses what `SqlServerFilters.RequireTaken` cannot read as a filter: the `OR` of a
  comparison that keeps its null rows, the `CASE` of a negated one, the `NOT` in front of SQL
  written by hand, the cast of a column the compiler widened, and a column the relational
  model says is computed, as `FilterNotTaken`, `SK3002` (#411, `SqlServerFilters.WhyNotTaken`,
  `A_form_only_the_model_knows_is_refused_at_the_diff`). A member of a document is the
  dialect's to refuse, wherever an index reads it. The second is the rule and the first the
  same rule earlier: `What_is_refused_where_it_is_written_is_refused_at_the_diff_too`.
  `SqlServerFilterLiveTests` sends the SQL of every refused lambda to the server and holds the
  message it is refused with, and creates an index for every lambda that is taken.
- **Whether a value is null is asked of the value the lambda compares with** (#764, `SqlServerFilters.IsNull`), with
  every conversion around it: an operator of the consumer's own may make a null of a text and an object of a
  null. Asked of what the operator was handed, `empty == x.Code` was refused for having the value first, where it is
  `[Code] IS NULL`, and `none == x.Mail` was taken and refused at the diff
  (`A_value_an_operator_makes_is_what_the_filter_asks`). So the operator runs here once more than in the
  translator, and what it throws leaves the call
  (`What_an_operator_throws_while_the_filter_asks_it_is_not_swallowed`).
- **The refusal moved from when the model is built to the first diff** (#411, decided by the
  maintainer on 2026-12-21; the package's EF Core convention that held it, and its `Audit:`,
  are gone). An application that only builds its model no longer hears of such a filter;
  `migrations add`, `EnsureCreated()`, the pending-changes check and the verifier do. A
  condition that passes both moments is written inside `EXEC` as one constant, through
  `sql.StatementConstant` (below, #156). No resolver says that a
  column is computed, and none needs to: the check reads the column by the name the filter's
  fragment records, in the relational table the index landed on. A snapshot that holds such a
  condition is read on either side of a diff
  (`A_snapshot_with_a_condition_the_server_takes_no_filter_of_is_read_both_ways`).
- **`!(x.Rank > 1)` is the filter `[Rank] <= 1`** (#412), and `!(a || b)` the `AND` of the
  complements; until then the stored text was `NOT ({Rank} > 1)`, which no filter is. No
  published version could scaffold an index with it: `preview.6` refused it when the model was
  built. A snapshot that holds it anyway is read as an index of another condition, dropped and
  created by the next migration
  (`A_snapshot_with_the_negation_as_it_was_written_before_is_rebuilt_as_the_complement`), and so
  is an object of another package that spelled its condition with `SqlServerSchema.Spelling`.
  It is no new epoch: what an epoch writes is fixed at `11.0.0`, and nothing a published
  version wrote for this package moved.
- **SQL written by hand is not judged:** alone or as a part, `Sql.Raw<bool>("{Rank} IN (1, 2)")`
  is the server's to take or refuse (`SQL_written_by_hand_is_not_judged`). Only a lambda is
  promised a refusal before a migration exists.
- **A filtered index is created inside `EXEC`, always** (#379, from #119's audit). The server
  binds a filter's columns when it compiles the batch, and a statement is rendered before
  anyone has said whether it is applied as a script:
  `A_filter_on_a_column_the_same_migration_renames_applies_as_a_script` on
  `Harness/FilterStepped.cs`, the idempotent script on a database at any migration, and
  `Migrate()`. The same script with the statement taken out of its `EXEC` is refused, Msg 207
  (`Written_as_a_plain_statement_the_same_script_is_refused`). The constant is the dialect's
  (`sql.StatementConstant`, #156), which for every condition taken before is the text the
  provider's literal wrote, so no statement a migration holds moved. The literal was the way
  until then, an `Audit:`, and a `CONCAT` for a text with a line break, which `EXEC` does not
  take (Msg 102, `EXEC_takes_a_constant_and_no_CONCAT`, a record): SQL by hand with a line
  break was refused at the diff, and is now created
  (`A_condition_by_hand_with_a_line_break_is_written_into_one_constant`,
  `A_condition_by_hand_with_a_line_break_creates_the_index`). What one constant cannot
  carry is refused at the diff
  (`A_condition_by_hand_the_constant_cannot_carry_is_refused_at_the_diff`).
- **A `;` at the end of a filter is taken off where the index is resolved, for every model**
  (#511, decided by the maintainer on 2026-12-22; by the kernel's resolver since #546, for every
  provider).
  `sql.StatementConstant` refuses a statement that brings its terminator, and that stays; the
  server took one inside `EXEC`, so `preview.6`'s snapshots and 5.x's hold such filters, and with
  the refusal the migration that takes the index out could not be scaffolded: Down creates the
  snapshot's index. Taken off in `Resolve` and not in `Create`, a filter with it and without it
  are one descriptor, and the diff between them is empty both ways
  (`A_terminator_taken_off_or_put_at_the_end_of_a_condition_is_no_migration`,
  `A_snapshot_whose_condition_ends_with_a_terminator_is_left_and_gone_back_to`,
  `A_filter_that_ends_with_a_terminator_is_dropped_and_created_again_by_the_way_back`). The
  stored key and value keep it, as `preview.6` wrote them
  (`A_condition_by_hand_that_ends_with_a_terminator_is_written_without_it`). Every one at the end
  goes, with the blanks behind it. What stands before it stays as written: the line break that
  ends a comment has to, or the comment takes in `WITH (…)`
  (`What_a_terminator_at_the_end_of_a_condition_by_hand_becomes`). One ahead of a last comment
  goes too (#557). One anywhere else is the consumer's own. A filter that is nothing else is still refused, or the index would be one over
  every row. On the server, `A_condition_by_hand_that_ends_with_a_terminator_creates_the_index_on_every_path`
  and `The_index_preview_6_built_with_a_terminator_is_the_one_built_without_it`.
- **A `;` the kernel leaves is taken out by `SqlServerText`, by SQL Server's own reading** (#670):
  strings, names in brackets and in double quotes, a comment in another, no backslash that escapes
  and no dollar quote. The kernel leaves one ahead of a last comment where another database could
  read it into a value or a name, `[Path] <> N'c:\'; -- it's` and `[it's] = 1; -- it's`, and SQL Server
  refused what stood behind it (Msg 102). It goes where only blanks, comments and further ones part
  it from a `)` or from `WITH (`, which begin no statement, so no text the server takes is changed:
  with nothing behind it, it stays. A dialect sees text and not who wrote it, so one of the
  consumer's own ahead of a `)` goes too, as on PostgreSQL. It is asked in `StatementConstant`, ahead
  of the doubled quotes, since to `Carried` a constant is one string, and in `Carried` for a statement
  in no constant, of which this package writes none with SQL by hand in it
  (`A_terminator_that_ends_nothing_is_taken_out`,
  `A_terminator_only_SQL_Servers_reading_knows_is_taken_out_ahead_of_what_the_package_writes`; the
  server's word is `HostileTextTests`'). A new clause the package writes behind a condition has to be
  told to it. Nothing stored and no descriptor moved, so such a filter with its `;` and without it are
  still two descriptors, and the change between them a rebuild that was not needed
  (`One_only_SQL_Servers_reading_knows_is_still_another_index_without_it`, a record).
- **`WITH (…)` is in no comment of a condition written by hand** (#521), by the kernel's rule and
  by nothing in `Create` (#546). On the comment's line the options were lost without an error
  (`The_options_behind_a_condition_by_hand_are_in_no_comment`; on the server
  `A_condition_by_hand_that_ends_with_a_comment_leaves_every_option_on_every_path`; that `ONLINE`
  and `SORT_IN_TEMPDB` are read, which the catalog does not say,
  `The_server_reads_how_an_index_is_built_behind_a_comment`). What a line break does not help is
  the server's to refuse (`What_a_line_break_cannot_end_is_refused_by_the_server`). An index
  `preview.7` built without its options is no migration, since the descriptors are equal
  (`The_index_preview_7_built_without_its_options_has_them_after_a_rebuild`).
- **The planner's word that a filtered index is used is a test**
  (`The_planner_uses_the_index_for_the_query_EF_Core_writes_with_the_same_lambda`): the plan
  of the query EF Core writes for the filter's lambda reads the index, for a flag, a null
  test, a string, an enum stored as its name, an order and two joined by `AND`, and the plan
  of a query without the condition does not. Two records of the server's beside it. A filter
  that tests a column for null serves a query only when the index carries the column, as a
  key or in `include:`
  (`A_filter_that_tests_for_null_serves_a_query_only_when_the_index_carries_the_column`). And
  a query whose value is a parameter is not served
  (`A_query_whose_value_is_a_parameter_is_not_served`). The package's page says both.
- **`Legacy/Internal/ComplexIndexes5xIndexReader` and `ComplexIndexes5xPropertyIndexReader` read
  5.x's indexes on SQL Server into `SqlServerIndex`** (#380): `CustomIndex:CompositeIndexes` and
  the marker `CustomIndex:IsIndexed`, with the six options of SQL Server's 5.x stored beside
  them. `UseSchemaKit()` registers both. Their builder, `ComplexIndexes5xIndexes`, is the
  PostgreSQL package's copied and not moved into the contract (decided with #380): the format
  is finished, the PostgreSQL one is Npgsql's, and a member of the contract would be public
  API every contributor's package sees.
- **5.x had a differ and no generator on SQL Server,** so its migrations are EF Core's own
  `CreateIndex` with `SqlServer:*` annotations and need no rewriter
  (`The_migration_5x_scaffolded_carries_only_what_EF_Cores_generator_writes`). EF Core's
  generator needs the migration's target model for them: without one it writes `IS NOT NULL`
  for every key of a unique index, which the designer file's model prevents.
- **The filter `IS NOT NULL` is read as 5.x gave it:** from the third rendering version
  (5.5.0) on, for a unique, nonclustered index without a condition of its own, over each key
  whose column can be null, in the keys' order, written as the translator writes the lambda
  `x.A != null && x.B != null` (`A_unique_index_over_keys_that_can_be_null_has_the_filter_5x_gave_it`).
  The package adds no condition to a declaration, so the model declares it; without it the
  indexes are rebuilt (`Without_the_filter_IS_NOT_NULL_the_indexes_5x_gave_it_are_rebuilt`).
- **The oracle is 5.x's own script:** `LegacyIndexHandoverLiveTests` builds a database with the
  fixture's `Initial.sql` and one with `EnsureCreated()` for the model declared here, and
  compares every index, its filter as the catalog writes it and the compressions. The server
  keeps a filter in one form, so 5.x's text and the translator's parentheses are one there.
- **What `SqlServerIndex` cannot say is refused by name, with the way off it**
  (`ComplexIndexes5xIndexReaderTests`): an expression, an order of nulls, an option that is not
  SQL Server's, a fill factor outside 1 to 100, a compression other than none, row and page, an
  included entry that names nothing, a clustered index with included columns or a condition,
  a property named twice, and before 5.5.0 an index on a TPC type with derived types.
- **The golden corpus holds the epoch here too** (#633, `GoldenCorpus/epoch-1.txt` of this
  package's tests): the create statement of every declaration of twenty models, from the
  configured model and from its snapshot: the 29 indexes 5.x built, both kinds with each option by
  itself, default and stated names, a schema, TPC and split tables, conditions by lambda and by
  hand. `EpochCorpus` in the kernel's test harness reads and compares for both packages. A line
  break inside a statement is `⏎` in that file, so that the one behind a comment is held (#521).
  A new form is added to `CorpusModels`.
- **No `ICatalogProbe`:** the verifier is in `11.0.0` for the PostgreSQL kinds, and reports an
  index of SQL Server as `Unverifiable`, without a connection
  (`The_verifier_reports_an_index_as_unverifiable_and_opens_no_connection`).
- **A character no migration carries is refused at the diff, `SK3006`** (#541, `CharacterNotCarried`,
  decided by the maintainer on 2026-12-22, the id, the name and the four keys of its `Details` with
  it): U+0085, U+2028 or U+2029 in the condition or in a name the statement has. One finding for
  each character, by the contributor's `Check`, so a snapshot that holds one is read
  (`A_snapshot_with_such_a_character_is_read_both_ways`); EF Core scaffolded none, since its
  migration did not compile. A line break in a value is another matter: the provider writes it as a
  function, which is no filter, `SK3002`.
- **No pin of `System.Security.Cryptography.Pkcs`** (#67): the provider's 11.0.0 names the
  package itself at 10.0.13, the first version without the two advisories.
- **The consumer smoke test has a script of its own, `test/ConsumerSmokeTest/SqlServer/run.sh`**
  (#381). It packs every package under `src/`, restores the SQL Server package into consumers
  outside the repository and drives the paths the PostgreSQL script drives, on SQL Server
  2022: `migrations add` (whose migration has the filtered index inside `EXEC`), `remove`,
  `has-pending-model-changes`, `database update` up, to 0 and up again, the plain script, the
  idempotent one applied twice, a bundle, the runtime through a context, a pool and a factory
  with `Migrate()` and `EnsureCreated()`, a compiled model, and a design-time factory with a
  migrations assembly of its own. `Judge/` is a program on SqlClient alone that reads the
  indexes and the primary key from `sys.*` and inserts rows a unique index must reject
  (Msg 2601) and rows its condition leaves out, in a transaction it rolls back. `Mixed/` and
  `Refused/` are the PostgreSQL script's two, for this package. `SMOKE_BREAK` has the same
  three values, and each fails the run at `migrations add`; the control with the user's own
  differ builds a database with no index and takes both duplicates.
- **The SQL Server smoke test has a project that comes from 5.x, `LegacyIndexes/`** (#419). The
  script copies the snapshot and the migration of `test/Fixtures/ComplexIndexes5xSqlServer/ScaffoldedIndexes`
  into it as they are, under the model `MovedIndexes.Declared` declares, the filter `IS NOT NULL`
  included: `has-pending-model-changes` says no changes, `migrations add` is empty, and the
  database 5.x's migration builds holds the 29 indexes, line for line from `sys.*`, that 5.x's
  `Initial.sql` and `EnsureCreated()` of the model build (`Judge check <db> legacy`), and refuses
  a second handle and a second nick. Without the package's two readers the run fails at its
  first row, refused as an annotation of 5.x's that no reader reads.
- **The script applied with `QUOTED_IDENTIFIER` off is rejected with Msg 1934, and that is a
  record:** it is how `sqlcmd` starts without `-I`, and the page says to pass `-I`. The rule is
  SQL Server's for every filtered index, EF Core's own too; the second provider found it first.
- **`VerifySchemaKitAsync()` in the smoke test is four `Unverifiable` and a connection that
  stays closed,** since the package has no probe. When it gets one, that row is where it shows.
- **`Harness/SqlServerInstance.cs` of the second provider's tests finds the server for both
  projects,** linked into this one. Locally the integration tests go inconclusive without
  `SCHEMAKIT_TEST_MSSQL`, and fail when `CI` is set.

## The second provider

`test/CodoMetis.EFCore.SchemaKit.SecondProvider.Tests` (#119; its epic is #111). Evidence for the
contract's shape, measured before the contract freezes. It is not the beginning of the SQL Server
package (#29): nothing moves from it to `src/` without its `Audit:` comments being read.

- **Nothing under `src/` was changed for it, and nothing may be.** Where the contract cannot say
  what SQL Server or SQLite needs, the contributor goes around it and says so, or a test holds
  the failure. `PublicContractTests` holds that the kernel grants the assembly no internals.
- **Each database has a spelling here** (#184): `ProbeSqlServerSpelling` and
  `ProbeSqliteSpelling`, a handful of constructs each, derived from `SqlSpelling` through the
  public contract. `SpellingParityTests` compares what they write with EF Core's
  `ToQueryString()` on that provider. Two members of the contract have their shape from it: SQL
  Server has no boolean that is a condition, so `Condition` takes the negation too
  (`[Active] = CAST(0 AS bit)`), and its queries do not fold a substring's start, so an argument
  arrives as SQL and as a value.
- **Each database's dialect has a kind of name of its own and says whether two names are one**
  (#396), through the public contract alone. `ProbeSqliteDialect.TablesAndIndexes` is SQLite's
  one namespace, claimed in `SchemaScope.Database`, and its `Compare` folds the letters of
  ASCII and nothing else, a rule that decides every pair
  (`The_dialect_folds_the_letters_of_ASCII_and_nothing_else`, and the database's word for an
  umlaut and for an ASCII letter in the two tests beside it).
  `ProbeSqlServerDialect.SchemaObjects` is SQL Server's object of a schema; an index within
  its table is the kernel's own kind, which that dialect keeps, and how two names compare is
  the kernel's answer for a database nobody measured: two that differ in case are refused at
  the diff as `SK1002`, with the server's word under two collations
  (`Two_names_the_collation_takes_for_one_are_refused_at_the_diff_and_by_the_server`,
  `Two_names_that_differ_in_case_are_two_in_a_case_sensitive_database_and_not_decided_at_the_diff`).
  Each finding names its namespace in the dialect's words, where the audit found PostgreSQL's.
- **Each database's dialect writes a member of a JSON document** (#208, `JsonMemberParityTests`):
  SQL Server's `JSON_VALUE` with a path and a cast, SQLite's `->>` with a name or a path,
  compared with `ToQueryString()`. The path is a literal of the non-Unicode string type,
  `'$.Rank'` as the query writes it, through `ISchemaDialect.Literal(value, unicode: false)` (#343);
  the contract's only literal was the Unicode one, `N'$.Rank'`.
- **A rule is held when a test fails with the rule changed, and that was measured by hand, once.**
  Each line of the two contributors, dialects and declarations was changed in turn and the
  project run on the server: 102 changes, of which 94 fail a test and 8 are no rules (#119 says
  why for each: the answer to `TableDropped`, an answer to a change the provider never makes,
  which of `Plan`'s descriptors names the table, and on SQLite `WithName` and a `Lost` beside
  the rebuild's). Nothing repeats that run: a rule added later is held once its change is shown
  to fail. `ImpactOverride` and `CreateAsAPlainStatement` change a rule inside the suite:
  `Answered_as_…` and `Written_as_…` apply the migration with one answer changed and assert the
  server's message number. `ClaimedAs` lets the index stand in for an object of the schema,
  which this contributor has none of, so that the dialect's claims for EF Core's tables,
  constraints and sequences are compared with something.
- **SQL Server's impact table is not PostgreSQL's.** A dropped column and a change of a column's
  type are refused under an index (Msg 5074, Msg 4922), so both are `RebuildAround`; `Lost` is
  for a dropped table alone. A column that becomes optional and a default leave the index where
  it is, unless its filter reads the column: the change says what was altered, and the column's
  role says whether the filter reads it (#117). One that becomes required is refused under an
  index and is `RebuildAround` (#402, `Making_a_key_column_required`).
  The rename of a key or an included column follows, the rename of a column the filter reads is
  refused. The contributor finds a changed column by its name, and would by the change's table
  and name alike since #552
  (`Looked_up_by_the_changes_table_and_name_the_filters_column_is_found`): the audit found that
  the second was in no list, and the rename then refused by the server (Msg 5074).
- **A filtered index is created through `EXEC`, always.** EF Core writes a migration into a
  script as one batch, and SQL Server binds a filter's columns when it compiles the batch: after
  a rename of the column in the same migration the plain statement fails with Msg 207, in the
  migrations script and in the idempotent one, while the same migration applies by commands.
  The constant is `sql.StatementConstant`'s since #156, written by the probe's own dialect. Under
  the kernel's own dialect the filtered index is therefore refused at the diff, so the tests that
  ask that dialect about names write it as a plain statement (`CreateAsAPlainStatement`).
- **A trigger is created inside `EXEC`, as one constant** (#156, `ProbeTrigger.cs`). A
  contributor against the public contract alone writes a `CREATE TRIGGER` of several lines, with
  a name and a literal that each hold a quote, through `sql.StatementConstant`
  (`SqlServerTriggerTests`). On SQL Server 2022 it applies from the migrations script, from the
  idempotent script twice and by the migrator's commands twice, and the trigger is the one
  named and refuses what it was declared to (`SqlServerTriggerLiveTests`). The controls: through
  the provider's literal it is refused on every path (Msg 102), and as the statement it is it
  fails the migrations script (Msg 111) and the idempotent one (Msg 156). Its `ImpactOf` is
  the cautious one and measured by no test.
- **A rename is `sp_rename`,** with the index's delimited name and the new name as it is, both as
  literals. The way from composed SQL to that literal is still `SqlFragment.ToString()`: a
  name is a value there, not a statement.
- **The scripts are EF Core's own Migrator's.** `Harness/Scripted.cs` is a context with three
  migrations in the test assembly; each holds what the differ scaffolds for its step and the
  compiled snapshot of its target model. They are applied batch by batch on SqlClient, whose
  session has `QUOTED_IDENTIFIER` on. With it off, which is how `sqlcmd` starts without `-I`,
  SQL Server refuses to create a filtered index, EF Core's own too (Msg 1934): the script tests
  say the batches compile, not that `sqlcmd` applies them. The SQL Server package's smoke test
  holds both from a packed package since #381: the script applied with the setting on, and
  rejected with Msg 1934 with it off.
- **The live tests take a database each** (`SqlServerDatabase`, also with a collation of its own)
  and compare the indexes a migration leaves with what `EnsureCreated()` builds. An index that
  was renamed is told from one that was rebuilt by its storage (`hobt_id`); a change of
  nullability can rebuild the storage by itself (#402), so an altered column is judged by a
  property on the index that goes with a drop (`SqlServerDatabase.Mark`).
- **On SQLite every migration that rebuilds a table under an index is refused at the diff**
  (#145): the four that failed at apply and the three that applied and lost the index. One
  helper holds all seven, and that the database is not touched.
- **`SCHEMAKIT_TEST_MSSQL` is a SqlClient connection string** to a server the tests may create
  databases on. Without it the tests of category `Integration` go inconclusive, and fail when
  `CI` is set. The lane `integration-sqlserver` starts SQL Server 2022 in a step, with a password
  it makes there, since a service's environment would have to be in the file.

## The cross-tests with ValueRanges

`test/CodoMetis.EFCore.SchemaKit.ValueRanges.Tests` (#4): a consumer of SchemaKit and of
CodoMetis.ValueRanges `11.0.0`, the same maintainer's range types, mapped to
PostgreSQL's range and multirange columns. The mirror tests on the other side are
CaffeinatedCoder/CodoMetis.ValueRanges#333.

- **Neither library references the other, and that stays so** (decided). The contract between
  them is the column's store type: `daterange`, `datemultirange`, `timerange`. SchemaKit reads
  it for the `btree_gist` rule and reads nothing else of ValueRanges. `IndependenceTests` holds
  both directions, the project files under `src/`, and that the packages grant the assembly no
  internals: what compiles there compiles for a consumer. This project is the only one that may
  reference ValueRanges.
- **A range of ValueRanges is an element through `WithUncheckedOperator(x => x.Period, "&&")`,**
  since the typed `Overlaps` takes Npgsql's `NpgsqlRange<T>` forms alone. The factory has the
  method too, which starts the elements (#257, below): the range alone and the range first are
  written with it, and the models here are. The typed form for ValueRanges' types comes with
  its satellite (CaffeinatedCoder/CodoMetis.ValueRanges#540). `TypedOverlaps` in the harness is
  what that package can write today with nothing experimental, where the elements start and
  after another element, and `SatelliteSurfaceTests` holds that each makes the declaration the
  records say, and that nothing public makes an `ExclusionElements<TEntity>` or a draft
  outside SchemaKit.
- **The models that were records before #257 have a twin that still is,**
  `Bookings.DuringAloneAsRecords` and one without a name for the range first: a project's
  snapshot holds that declaration. The model written with the factory has the same key and
  value and diffs to nothing against the other form's compiled snapshot, both ways
  (`Written_with_the_factory_a_constraint_is_the_declaration_a_snapshot_holds_from_the_records`).
- **Each model has a twin over Npgsql's own range,** with the same table, columns and names.
  The first migration, the create script and the catalog `EnsureCreated()` leaves are compared
  between the two, so a difference is the property type's. None was found.
- **A snapshot holds a property of ValueRanges as the `NpgsqlRange<T>` its converter writes,**
  never as ValueRanges' type, and the column's type as text. On that side Npgsql's mapping is
  asked, on the model's ValueRanges'. To a snapshot such a column is one of Npgsql's own, so a
  5.x snapshot over one is the fixture's form: `ComingFrom5xTests` diffs one against the model
  declared here, both ways. Its snapshot is written in the test, since no fixture was
  scaffolded by 5.x beside ValueRanges 10.x.
- **The snapshot of a `TimeRange` column is the target of a diff like any other's** (#260).
  Up to ValueRanges `11.0.0-preview.1` nothing mapped `NpgsqlRange<TimeOnly>` to `timerange`,
  and EF Core's own differ threw a `NullReferenceException`, also with no SchemaKit in the
  context (CaffeinatedCoder/CodoMetis.ValueRanges#561). From `preview.2` the model and its
  snapshot differ in nothing, both ways, with and without SchemaKit
  (`The_snapshot_of_a_TimeRange_column_is_the_target_of_a_diff_with_or_without_SchemaKit`),
  and `Shifts` is held beside the other columns. `MapRange<TimeOnly>("timerange")`, the way
  round it that was measured then, still works beside the fixed `UseValueRanges()`, and its
  test stays as the record for a project that kept the line.
- **`timerange` is created by the model** (`HasPostgresRange`), as an `AlterDatabaseOperation`
  of EF Core's. SchemaKit's create comes after EF Core's operations, the type's among them
  (`One_migration_creates_the_range_type_the_table_and_the_constraint`). `LiveDatabase` there
  calls `ReloadTypes` after a migration, as Npgsql's migrator does: a data source keeps the
  types it read before the type existed.
- **The README's sample is a model of these tests** (`Bookings.AsInTheReadme`). The sample
  tests compile against the shipped assemblies alone and cannot see a type of ValueRanges, so
  the page's entity has Npgsql's range, and the test here holds the statements the page shows.
- **Dependabot raises ValueRanges here on purpose:** the pull request that brings its next
  preview is where the cross-tests meet it.

## The pgvector satellite

`test/CodoMetis.EFCore.SchemaKit.Pgvector.Tests` (#391): what a package for an index of an
extension's access method needs, measured before the contract freezes. `PgIndex` is closed for
the major, so pgvector's `hnsw`, `ivfflat`, `bloom` or `rum` is an owner of its own with a
contributor of its own, and what the built-in index has is internal to the PostgreSQL package.

- **Nothing under `src/` was changed for it.** The kernel and the PostgreSQL package grant the
  assembly no internals (`PublicContractTests`). Where the contributor needs something internal,
  it copies the rule or goes without, and a comment that begins `Audit:` says which. The list
  is on #391, and each item has a decision since 2026-12-21 (#431): an issue for eight (#424,
  #425, #426, #387, and #433 to #436, which are public helpers of the PostgreSQL package in
  11.1), a copy that stays for the table of operator classes, and #120 for the version check.
- **What the server takes for `hnsw` was measured first** (pgvector 1.0.0 on PostgreSQL 18.7): one
  key column, an operator class always (none is a type's default), no order, no `INCLUDE`, no
  `UNIQUE`; `m` 2 to 100, `ef_construction` 4 to 1000 and at least twice `m`. `HnswIndex`
  refuses the rest where it is written, the pair of the two parameters in the factory and in
  `Resolve`, since an object initializer sets one before the other.
- **It goes through `DeclarePostgres`:** `HnswIndex` is an `IPostgresObject`, the factory method
  `Hnsw` is an extension on `PgSchema<TEntity>`, and `HnswDeclaration<TEntity>` is an
  `IPgDeclaration<TEntity>`. Its claim is `PgNameKinds.Relation`, the package's own kind, so a
  native index under its name is `SK1001` (#200 asked for this to be shown).
- **Its lambdas are marked for the analyzer with an attribute of its own** (#426):
  `HnswSatellite.Internal.DeclarationLambdaAttribute`, internal and outside SchemaKit's
  namespaces, on the key and the condition of `Hnsw`. The key's states the role `Path`
  (#409), since `Hnsw` refuses a key that is more than one property. `HnswAnalyzerTests`
  compiles a consumer against the satellite and holds each row reported exactly when the
  factory method refuses it, the key's refusal included; the project references the analyzer
  for that test alone.
- **`AndWhere` is not offered on the satellite's kind** (#387): it is an extension for the
  PostgreSQL package's own two unions, so `HnswDeclaration<TEntity>` has a `Map` of its own
  and no `AndWhere`, and the record in a `PgDeclaration<TEntity, TDeclaration>` would have
  none either.
- **`DeclarePostgres` refuses a satellite's declaration made over an interface** (#424): it
  knows which members its own package's declarations read and not which this one does.
  `A_key_made_over_an_interface_is_refused_by_DeclarePostgres` holds it; passed through, as it
  was, the key landed on another column. So the index is declared for an entity type and never
  over an interface several types share, and that is the satellite's `Audit:` now.
- **`ImpactOf` has the rows `PgImpact` has for an index, each with the server's word in
  `HnswImpactLiveTests`,** a column of the condition whose type or collation changes among them
  (#552): answered as a key is, the index kept comparing the old type. A type the class does not
  take is refused under the index, and the contributor refuses such a model at the diff.
- **The probe compares what the catalog holds in columns and says `Unverifiable` for a
  condition,** which the package compares through `PgShadow`. It reads a storage parameter as a
  decimal number: `A_parameter_written_with_a_zero_in_front_is_read_as_a_decimal_number` is a
  record of the false `Present` that leaves.
- **The integration lane runs `pgvector/pgvector`,** PostgreSQL's own image of the major with
  the extension installed and not created. A server without pgvector leaves the live tests
  inconclusive, and fails them when `CI` is set.

## Packaging and the release

`.github/workflows/release.yml`, `nightly.yml`, and the tests under `Conventions/` of the kernel's
test project that hold them, ported from 5.x (#35). The guards of 5.x whose subject does not exist
here yet are listed in #152, each with what has to exist first.

- **The PostgreSQL package depends on the kernel at exactly its own version,** `[11.0.0-preview.8]`,
  and so does the SQL Server package.
  Pack writes a project reference as a lower bound; the target `ExactKernelVersion` in each
  package's project file brackets it. It hooks `_GetProjectReferenceVersions`, a name of NuGet's
  that is no contract, so the test reads the packed `.nuspec` and not the project file.
- **The pack checks open the `.nupkg`.** They pack every project under `src/` into a temporary
  folder with its own `bin` and `obj`, under a version no release has (`….packcheck`): the exact
  pin, a README of its own in each package, license, repository and commit, `net11.0` only, a
  `.snupkg` whose PDB has Source Link. With `SCHEMAKIT_PACKAGES` set they read that folder
  instead, which is how the release workflow checks the packages it is about to push.
- **What a package holds is written out in the pack checks** (#597): every file of the `.nupkg` and
  of the `.snupkg`, and every dependency with its range, in `PackagingConventionTests.Contents`,
  compared whole (`Each_package_has_its_dependencies_and_no_other`,
  `Each_package_holds_its_files_and_no_other`). Until then a check named what it looked for, so an
  upstream package as a bare lower bound, a further dependency and a file packed as content passed
  them all. A change that is meant goes into the list with it, and it is never read from a project
  file.
- **`InternalsVisibleTo` for the test assemblies stays in the Release build.** What CI tests is
  what is packed; nothing internal is a promise.
- **`RepositoryUrl` is stated, `PublishRepositoryUrl` is not set:** it would put the clone's
  `origin` into the nuspec.
- **A tag `v*` publishes; `Directory.Build.props` holds the version** and the tag is checked
  against it. `ci` calls `dotnet.yml`, `verify` packs, runs the pack checks and the consumer
  smoke test on what it packed, `publish` is the only job with `id-token: write` and waits for the `nuget` environment's approval, `release`
  the only one with `contents: write`. `publish` names the events it runs for; do not turn its
  condition into an exclusion, or an event added to `on:` publishes.
- **The version needs its section in `CHANGELOG.md`,** `## [x.y.z] — yyyy-mm-dd`: `verify` fails
  a tag without one, and the section is the GitHub release's notes. A version with a suffix is a
  prerelease there and never Latest.
- **`— unreleased` stands for the date of the version being prepared,** and of no other section
  (`ChangelogConsistencyTests`). The commit that is tagged puts the date there; `release.yml`
  refuses a tag while it stands. A run from a branch goes on with a warning and notes that say
  it is a dry run, as for a version with no section, so a dry run reaches `publish`'s approval
  from `main` while it is headed `— unreleased` (#151). The heading is read to its line's last character, as the
  step's `grep` reads it, and the step is handed the changelog itself, with the date put in.
- **Every version of the changelog has a definition at the end of the file that links its release**
  (`Every_version_links_its_release`, #152), the one being prepared included: it comes with the
  section, so that the commit that dates the version changes the date alone.
- **`verify` writes one CycloneDX SBOM per package** with the tool `.config/dotnet-tools.json`
  pins, before the pack checks, so that the packed folder is uploaded as it was checked, and
  `release` attaches them once the release exists. A reference with `PrivateAssets="all"` is named in the
  step's `--exclude-filter`, and nothing else is; the references are read as MSBuild evaluates
  a project, since `Directory.Build.props` can give every project one.
- **`verify` runs both consumer smoke tests on the folder `publish` pushes** (#230, #381),
  `dist`, the PostgreSQL one on a PostgreSQL 18 service and the SQL Server one on a SQL Server
  2022 the step `Start SQL Server` starts, with a password it makes there and writes into the
  job's environment as `SCHEMAKIT_TEST_MSSQL`: a service's environment would have to be in the
  file. A server that does not answer within two minutes fails the release
  (`A_sql_server_that_does_not_answer_stops_the_release`). `dotnet.yml` runs the SQL Server
  script in the lane `smoke-sqlserver`, packed by the script and packed beforehand. `ci` runs the script on packages it packs itself, on both servers;
  a package that differed from those by how `verify` builds or packs was restored by no
  consumer before it was on nuget.org. The step stands after the pack checks, since the script
  packs the kernel a second time under another version and builds over its `bin`, and before
  the upload. The script writes nothing into a folder it is handed (read from it, and measured
  on a folder packed beforehand, up to its first word with a server), and the step does not
  rest on that: it compares the folder's files and their hashes around the run, so one added,
  changed or taken away fails the release
  (`A_consumer_smoke_test_that_changes_the_packed_folder_stops_the_release`). The test runs
  `Pack` to learn where it packs, and the step with a script of its own in `run.sh`'s place
  that says which folder it was handed: called with no folder, the script packs for itself.
- **Two lanes of `dotnet.yml` run on the newest upstream releases the packages take, and every
  other lane on the floor** (#230, #276, #498): the newest EF Core within the range the kernel
  references it by, and the newest Npgsql EF within the PostgreSQL package's. `test-newest-ef`
  runs the offline tests, `smoke-newest-ef` the two consumer smoke tests.
  `.github/scripts/newest-release.sh` finds a release, for both lanes: it reads the range from
  our project and asks nuget.org for the list, so no version stands in a file, where nothing
  would raise it. While no release is newer than the floor the lane is on the floor for that
  package and its summary says so. Both are in the gate (decided 2026-11-29 with #230 and
  2026-12-22 with #498). A red lane on a commit that changed nothing means a release is out that
  a consumer can be on and on which something of theirs does not behave: it stops every pull
  request and a tag until the packages work on it or their range leaves it out, and the nightly
  run reports it the night it appears.
- **One smoke lane raises both** (decided 2026-12-22 with #276), through `SMOKE_EF_VERSION` and
  `SMOKE_NPGSQL_EF_VERSION`; whose release broke a path is said by a run of the script with one
  of the two. So once Npgsql EF has a patch, no lane has the newest EF Core beside Npgsql EF at the
  floor. It runs both smoke tests (#418): PostgreSQL's on a service, then SQL Server's on a SQL
  Server 2022 started as `smoke-sqlserver` starts one, also when the first failed. The SQL
  Server script takes the SQL Server provider at EF Core's version and has no switch for Npgsql EF.
- **The offline tests on the newest versions are every one of the four projects'** (#498), the
  kernel's, the two packages' and the second provider's, the pack checks among them, which take
  seconds: a list of the tests that ask EF Core would miss the next one. What it is for: an
  index serves a query only when its expression is the query's, and the parity sweeps and the
  tests of what each generator writes had compared with EF Core `11.0.0` alone. The live tests
  stay on the floor (decided 2026-12-22 with #498), and so do the two satellites, which take
  another library's packages with ranges of their own
  (`Every_test_project_but_the_satellites_is_run_on_the_newest_upstream_releases` names them). A
  pull request leaves out the category `Nightly` here as in every lane.
- **`test/Directory.Build.targets` raises what a test project references,** from
  `SCHEMAKIT_TEST_EF_VERSION` and `SCHEMAKIT_TEST_NPGSQL_EF_VERSION`, and is not above `src/`,
  whose packages keep their range
  (`The_test_projects_reference_the_floor_and_the_versions_given_from_outside`). A provider a
  test project got through a project under `src/` alone would stay at the floor, so the
  PostgreSQL package's tests reference both providers themselves. The lane reads the
  dependency file beside each built assembly, which is what the host loads by, and fails before a test runs when
  one of EF Core's packages or Npgsql EF is at another version than the one it found
  (`The_offline_tests_lane_fails_on_other_versions_than_it_found`).
- **`CiInputConventionTests` runs the steps of both lanes,** the ones that find a release with a
  list of its own in nuget.org's place: the tenth patch is above the ninth, a prerelease and the
  range's upper end are not taken. Each smoke test step runs its own script once with the
  versions and does not run without one.
- **A rule about what a step does is held by running the step.** `WorkflowFile.RunStep` takes a
  step's `run:` block, or the command on the line of its `run:`, out of the workflow and
  `Harness/Bash.cs` runs it as a runner does, in a folder of the test's and with what the
  step's own `env:` states as text: the tag check, the release's notes, the SBOMs, the smoke
  test of the packed folder, `dotnet.yml`'s gate and its lanes on the newest upstream releases,
  the nightly report. A value of `env:` that is an expression is the test's to give. A rule matched against the text passes with the lines rewritten into something
  that never matches. A step that writes into the checkout takes its folder from a variable.
  The script runs with `pipefail` only where the step, its job or its workflow says
  `shell: bash`; with no shell a runner runs `bash -e`.
- **`WorkflowFile` sees every job or fails.** Each line at two spaces under `jobs:` is a job's
  key, with a comment behind it or in quotes; a job written on its key's line fails the test
  that loads the file. A job the reader passed over would be a lane no rule is asked of.
- **Every script that pipes does so with `pipefail`** (`WorkflowGateConventionTests`, #160): the
  `run:` scripts of every workflow, by the shell the step is given (the nearest of the step, its
  job and the workflow) or by `set -o pipefail` ahead of the first pipe, and the repository's
  `.sh` files, which take nothing from the step that calls them and say it themselves. Without it
  a failed `dotnet test … | tee` is green (#150). `PipedScript` takes every `|` that is no `||`
  for a pipe, in a string too, and does not see one in a `bash -c '…'`. `WorkflowFile.Scripts`
  hands out every script of a job, a step's without a name and a folded one too, and fails at a
  `run:` or a `defaults:` it does not read.
- **No job says `continue-on-error`,** every action is used at a commit with its version in a
  comment, and no workflow but `release.yml` writes anything but the nightly's issue
  (`WorkflowGateConventionTests`, `CiInputConventionTests`, `ReleaseWiringConventionTests`).
- **Every test project directly under `test/` has a NuGet entry in `dependabot.yml`**
  (`DependabotConventionTests`, #236). What is deeper, the smoke test's consumers and the 5.x
  fixture, pins what it measures and has none.
- **Every test project of the solution is run by the `test` lane, and one with integration
  tests by a lane that has a server** (`TestLaneConventionTests`). `dotnet.yml` names each
  lane's projects, so that a project that ran no test fails its step; one nobody added to the
  list would be run by no lane. The steps are run with a function in `dotnet`'s place that
  records what it was called with.
- **The projects of `test` and of `test-newest-ef` run side by side** (#814), a row of the lane's
  matrix for a project or a few small ones, so a lane takes what its slowest project takes. A new
  test project goes into a row of each.
- **A pull request leaves out the category `Nightly`, and a push to `main`, the nightly run and a
  release run it** (#814, decided by the maintainer on 2026-12-29), offline and on a server
  (`A_push_the_nightly_run_and_a_release_run_the_tests_a_pull_request_leaves_out`). It is for a
  generated family that takes more than about half a minute, on a method or on the rows of one
  (`TestDataRow.TestCategories`): a family with plain rows keeps those in the pull request, as
  `HostileTextTests` does. So a pull request can be green and turn the push red: after a change
  to what such a family is about, run the family. The aim is a pull request that is through in
  about ten minutes, and each lane prints its slowest classes and methods into its summary
  (`.github/scripts/slowest-tests.sh`), which is where to look when one is not.
- **A pull request that changes no code runs the lanes `pages` and `probes` alone** (#814). The job
  `changes` says whether it does, by a list of what is no code: `*.md`, `docs/`, `design/`,
  `.claude/` and the issue templates. Everything else is code, and so are what is under
  `analyzers/` and `test/` and the two pages whose statements a live test runs,
  `docs/check-the-database.md` and `docs/write-your-own-package.md`. A page a live test begins to
  read goes onto that list. `pages` runs the convention tests, the documentation tests and the one
  test beside the SQL Server package's findings that reads the README, on every pull request. The
  gate takes a skipped lane for no failure only where `changes` said `false`, and a lane has no
  other condition (`Every_lane_but_those_that_read_the_pages_is_skipped_where_no_code_changed`,
  `A_pull_request_changes_no_code_when_every_file_is_a_page`).
- **A test that reads the repository reads what git tracks** (`RepositoryLayout.Files`), not
  the folder: a file that was never added and another worktree's copy are on the disk and in no
  commit. Add a new file before a test is asked about it.
- **`nightly.yml` calls `dotnet.yml` every night** and opens an issue, or comments on the open
  one, for every result but success (`CiInputConventionTests`). Nothing may depend on it: GitHub
  turns a schedule off after 60 days without activity.
- **SECURITY.md supports what is released** (`SecurityPolicyConsistencyTests`): no row before a
  version without a suffix has its date in the changelog, then one row for the latest minor. The
  commit that dates `11.0.0` fails until the policy has its table.
- **Never tag or publish:** a release is the maintainer's to trigger.

## The documentation

`README.md`, `docs/moving-from-complexindexes-5x.md` (#73), `docs/check-the-database.md`,
`docs/row-guards.md` and `docs/value-ranges.md`, which the README sums up under a heading that
published links name (#153), `docs/write-your-own-package.md`, the contract's guide for the author
of a package (#628), `CHANGELOG.md` and a README per package
under `src/*/README.md`, which is what nuget.org shows. Held by
`test/…PostgreSQL.Tests/Documentation`, for every package: that project references the SQL
Server package for these tests alone, and a sample is compiled with both providers' namespaces
in scope:

- **Every ` ```csharp ` block compiles against the shipped assemblies with nothing suppressed.** A
  block with a type declaration is a file of its own; any other is statements, compiled in a method
  that has `modelBuilder`, `options`, `services` and `connectionString`, beside the entity types the
  samples name. Both are in the test, so a sample's surroundings are visible. 5.x code is fenced
  ` ```csharp 5.x ` and is not compiled; any other marker fails.
- **The guide of the contract is one package** (#628, `PackageOfThePage`): its blocks are compiled
  together, opted into the contract by the `NoWarn` of the project file the page shows and by
  nothing else, and no other page's are. The contributor they make is run: what the page shows as
  its statements and its stored form is compared, and each row of its `ImpactOf` has the server's
  word in `PackageOfThePageLiveTests`. `GuideProbeTests` compiles the samples with the SDK's own
  compiler, where a missing arm of that switch is CS8509. A change of the contract that breaks an outside package
  fails there, and the page changes with it.
- **Every link resolves:** a relative one to a file and a heading that exist, an absolute one to
  this repository's `blob/main` or `tree/main` the same way. A package README has absolute links
  only, since nuget.org resolves no relative one.
- **Every API a page names in its prose exists** (`DocumentationApiTests`): a `Name(` or a
  `Type.Member` in inline code is public API of this repository, or on the test's list of EF Core,
  Npgsql and BCL calls. The first column of a table headed `5.x` is 5.x's API and is not read.
  A package's README names no call only another provider's package has.
- **What CLAUDE.md and the skills cite exists** (`ClaudeMdConsistencyTests`): a path, in
  backticks or in a command of a code block; a file name; an annotation key under `CodoMetis:`
  or `Custom…:`; a member written with its type; a test class; what a command's `--filter`
  names. A name written alone, be it a type, a member or a call, has to occur in a C# or
  project file, which is less: nothing says whose member it is, and a name that lingers in a
  comment counts. Write each as it is, a placeholder of a command in angle brackets, and a
  name that is another library's and that the source does not use on the test's short list.
- **The guide is complete, and each of its rows names a test** (`MovingGuideTests`, #73, #10).
  `ComplexIndexes5xEntryPoints.txt` is the public API of the published 5.6.0, read from its
  assemblies by reflection: every name in it has a row in a table headed `5.x`, and every call such
  a column names is in it. Such a table ends in a column `Held by`, which names a test or begins
  with "No test"; one of what has no replacement has `Why it is gone` in its place. A test that a
  README or the guide names exists. `GuideRowTests` holds the rows the 5.x fixtures do not reach,
  from snapshots written there.
- **`docs/where-the-database-answers-otherwise.md` is a list of records** (#551): each point is a row
  of `LambdaOverARowLiveTests`, in the package's tests of the database it is about, and goes when the
  row fails; the one about a document is in `IntervalLiteralTests`. A new difference between a condition and C# gets its row first and then its point; one a
  consumer can write another way is refused instead, as #518, #549 and #550 are.
- **Write only what is measured.** A statement about what a migration does names the test that
  shows it, or is left out.
- **The voice of a page a consumer reads is the skill `plain-docs`,** and the README and the
  guide are in it since #153 and #73.

## A stored model, and what is refused of it

EF Core scaffolds Down with Up, and Down creates the snapshot's object. So a refusal that is right
for the context's own model keeps a project from the very migration it asks for when a snapshot
meets it too (#545, whose rule comes behind these guards). Two guards, tests alone:

- **The corpus of published snapshots** (`PreviewCorpusTests` of both packages, `PreviewCorpus`): for
  each file, every object taken out is a drop and its way back the create this version writes, and
  the same model declared here is no operations both ways. What this version declares otherwise on
  purpose is a row with both texts, #127's float of previews 2 to 4 the one there is.
- **The table of refusals** (`RefusalTableTests` in the kernel's tests and both packages',
  `Harness/Refusals.cs`): each shape the own model is refused for, in a snapshot, against the model
  without the object and the one the message says to write, through the differ and through EF Core's
  own scaffolder (`Leaving`). A shape that cannot be left has `Kept`, the ways that are refused and
  the issue or the decision, compared word for word: a row whose shape can be left fails until
  `Kept` goes. The shapes 5.6.0 scaffolded come from its own snapshot, one entity type at a time.
- **Every message of `SchemaKitStrings`, `PgStrings` and `SqlServerStrings`, and every kind of
  finding, has a row or stands on the list `WithoutARow` under its reason.** A refusal you add fails
  there until you say which model meets it. One that a snapshot or a statement for one can meet
  gets a row, and no row gets a `Kept` for a new refusal: refuse it of the own model alone.
  `NeverScaffolded` is a claim about the published 5.6.0 too, so ask its generator: three shapes that
  stood under it were in its snapshots (`LegacyShapesOutOfReachTests`). One is a declaration on a
  type mapped to a view or to a query, which 5.x kept and built nothing for: its annotation is
  passed over in a snapshot, whatever it holds.
- **What a message tells a consumer to do is followed too** (#578, `WaysOutTests` of the three test
  projects, `Harness/WaysOut.cs`; `WaysOutLiveTests` on the servers). Eight messages led to the same
  refusal again or to another. A row is one way of one message: the words that name it, the model
  that is refused, and the model it leads to, which has to be a migration Up, Down and as
  `migrations remove` asks, and no second one against its own snapshot. Each clause of a
  message that begins with an imperative (the regex there) needs a row that names its words, a
  `Corrected` in the table of refusals with those words in `Says`, or the name of the test that
  follows it (`Every_way_out_a_message_names_is_followed`); a listed test has to exist. It cannot
  hold that the model does what the words say, nor does it read the analyzer's descriptors or advice
  handed to a message as an argument: #578 has the list. A `Corrected` is followed
  from the model without the object as well, since a snapshot that is not read said nothing of the
  advice (`The_model_it_asks_for_is_a_migration`). Scaffolding is not enough: SQL Server refused one
  way that scaffolded (Msg 1925, EF Core's own statement).
- **A 5.x reader's refusal is followed to a migration** (#524, `LegacyReaderAdviceTests` of both
  packages, beside `ComplexIndexes5xOperatorClassTests`): still refused while the snapshot holds the
  shape, and with the 5.x half of the advice done, the migration the message leads to. The places
  are read from the readers' source (`RefusalSites`), so one without a row fails. Advice that cannot
  be followed is a record with its issue.

- **A value carries what is to say against it, and nothing on the way to a statement throws for
  what a declaration says** (#545, decided by the maintainer on 2026-12-22). A dialect returns a
  name that is too long with a finding (`Identifier.Finding`, `SqlName.Finding`), a contributor
  attaches one to a fragment (`SqlFragment.WithFinding`), and composition keeps it as it keeps the
  dependencies. `DeclaredObjects.RequireSound` writes the create of each object of the own model
  once, for nobody, and reports what its parts carry (`Written`): the kernel sees a descriptor's
  name, scope and dependencies, and a collation in a field of the package's own is none of them.
  A finding takes no part in equality. **A value you leave out of the statement takes its finding
  with it:** a collation folded into its column's own hands it to the key
  (`A_collation_the_server_would_shorten_is_refused_also_where_it_is_the_columns_own`).
  And SQL you write anew from a fragment's text has lost what the fragment carried: the row guard
  asks the resolver for its condition's findings beside it.
- **Whose an attached finding is, `Written` says** (#652, decided by the maintainer on 2026-12-25), by
  one member of `SchemaDiagnostic`, `SaidOf(declaredObject, table)`, marked `SK9001`: whoever attaches
  a finding knows a part of a statement and not the object. The five attached kinds (`SK3004`,
  `SK3005`, `SK4002`, `SK4003`, `SK4005`) override it with a `with` and have an internal constructor
  for where they are made. Equal findings are one within an object and never across objects
  (`A_finding_is_said_of_each_object_whose_statement_carries_it`): merged, of two indexes with one
  mistake the consumer was told of one. `SK1010` and `SK1011` are one thing to fix, and stay one
  finding with `usedBy`: a name, and a member of an entity type, which is told by the entity type itself
  and not by what the finding calls it. Keyed by a short name, two entity types that share one were
  one finding (`A_member_of_each_of_two_entity_types_of_one_short_name_is_two_findings_of_SK1011`).
  The member has a default, by the test of `OrderOf` (#406): a kind that never
  heard of it is reported as it was made, once for each object
  (`A_finding_that_takes_no_object_is_reported_once_for_each_index`). A finding is attached and no
  factory of one, since `SqlServerFilters` reads a fragment's findings by their type.
- **What a package would throw in `Resolve` it attaches, with an id of its own block:** `SK4002` to
  `SK4005` in the PostgreSQL package but for `SK4004`, which `Check` asks since #660, `SK3004` and `SK3005` in SQL Server's (confirmed by the
  maintainer on 2026-12-22). `Check` has no resolver and could not ask a member's store type. A
  dialect attaches what it knows alone: `JsonMember` a name read as NULL, `AgainstAConstant` a text
  `EXEC`'s constant does not carry on every way. A snapshot's text is written as it is: through
  `sqlcmd` the constant builds the index 5.x's plain statement built, for all three texts of #540
  (measured on SQL Server 2022; `LeavingLiveTests` by commands), but for a line break in a string
  through the idempotent script, which indents the line as it did for 5.x (#539, on the list of
  `HostileTextTests`). `RefusalTable` demands one finding for one mistake, which is how
  a member as a key was found to be `SK3003` as well, and one in a filter `SK3002`.
- **`SK1010`, `NameTooLong`, is the kernel's for every name in a create,** one finding for a name
  with every object that writes it. `NameTooLongTests` of each package has a cell for each kind and
  each place a statement writes a name in: a new kind or a new name in a statement gets its row.
  `BaseChanges` and `EffectOf` ask `Identifier` as before, and
  EF Core's own names are no longer refused there.
- **5.x's copies under a shortened name are the kernel's to name** (`LegacyCopyNames`), not a
  reader's: 5.x cut in one pass over all copies of a kind, in the order of their tables and then of
  their names in full (`Copies_that_are_cut_to_one_name_are_told_apart_in_the_order_of_their_tables`), with
  EF Core's own names taken, `~`, `~1`, `~2`. A default name is a copy's where there are several
  tables; a stated one in every table but the declaring type's own, the one table below an abstract
  root too, whose shape every other fixture lacks. `LegacyCopyNamesTests` has what the published
  5.6.0 wrote for the same models, a hundred seeded hierarchies among them
  (`Every_object_of_a_hierarchy_has_the_name_5x_gave_it`). The limit is the snapshot's and never the
  own model's.

## What counts as correct

The failure this package exists to prevent is a migration that scaffolds and applies cleanly while
the database does not enforce what the model declared. Example tests do not catch it. The plan's
section 4 names the oracles that do: catalog equivalence on a live server, behaviour (writes that
must fail do fail), the golden corpus per renderer epoch, translator parity against EF's own query
SQL, and the removal of each registration in turn from a packed consumer.

A guard is not done until it has been shown to fail without what it guards. That is one run for the guard a
change adds, and no campaign of seeded defects over the code around it.

- **A finding counts when a project would write the lambda** (#810, decided by the maintainer on 2026-12-29;
  #783 has what came before). After `preview.7` the release waited for days on findings that came out of
  generated grids alone: a cast to `object` in a comparison, a cast to an interface around a joined array, a
  `?:` with a cast in it. No model had reported one. Each was filed as a silent bug, each fix was a narrow
  rule with edges of its own, each review generated the next grid, and what that grid met beside the change
  was filed in turn. So the first question of a finding is who writes it, and only then what the database
  does.
- **What holds a release** is a silent wrong answer, a migration that applies while the database differs
  from the model, in one of three places: a declaration that a model reported; an everyday declaration,
  which is a sample of the README or of a guide, or a model of the 5.x fixtures, of the published previews
  (`test/Fixtures/Previews`) or of the consumer smoke tests; or something of those that the last published
  version got right. The maintainer may hold a release for anything else, and says so on the issue. Nothing
  else holds one: no finding from a generated lambda, no statement the server rejects, no gap inside
  `Sql.Unchecked(…)`. The list of what holds `rc.1` is closed on the day the next preview is published, and
  only a finding of this kind is added to it afterwards.
- **A finding from a generated lambda is a line and no issue.** It goes on the tracking issue of its
  family as one line, the lambda and what differs: #808 for a comparison under `object`, #783 for any other.
  It gets no `bug`, no `silent`, no milestone and no fix, unless the maintainer picks it up.
- **EF Core's own query judges a finding that counts** (#715, points 4 to 7; decided by the maintainer on
  2026-12-27). A lambda whose parts are measured means what C# says. Everything else means what the same
  lambda means in an EF Core query on that database. So the query is asked: `Where(lambda)`, or for a key
  the query that orders or filters by it, over the same rows in the same database, once with the value as a
  constant and once as a variable. It is judged by its rows, never by its text. The answer sorts the finding:
  (a) the query answers as C# does and the object does not: `bug`, with `silent` where the migration applies;
  (b) the query answers as the object does: `documentation`, and a point on
  `docs/where-the-database-answers-otherwise.md` with its row;
  (c) EF Core has no query for it, or the query throws: `bug`, and the proposal is a refusal;
  (d) the server rejects the statement: `bug` without `silent`.
  No text is invented for a (b) or a (c). The issue has the declaration, the rows, the three answers, which
  of (a) to (d) it is, and who wrote the lambda or which everyday declaration it is.
- **A fix is the coarsest rule that is right.** Refuse the construct, or say it on
  `docs/where-the-database-answers-otherwise.md`. A rule that tells an odd lambda that is right from an odd
  one that is wrong is not written without the maintainer's word: every such rule had edges, and the edges
  were the next findings.
- **A review is one read** (#810). The diff, the repository's own tests and CI. It holds a pull request for
  a red lane, for a regression in what holds a release, and for a false sentence in the changelog or on a
  page. It generates no lambdas, builds no second tree, starts no server but the tests' own, and seeds no
  defect but the one that shows the change's own guard. What it notices beside the change is a line, as
  above. After one round of fixes the pull request is merged or closed.
- **No sweep, probe or grid is written or run unless the maintainer asks for that one.**
  `design/coverage-inventory.md` is a map of what the tests vary, and no list of work.

## Upstream pins

Npgsql EF 11.0.0 depends on EF Core `[11.0.0, 12.0.0)`, and the three packages reference their
upstream by the same range: the kernel `Microsoft.EntityFrameworkCore.Relational`, the PostgreSQL
package `Npgsql.EntityFrameworkCore.PostgreSQL` (#174), the SQL Server package
`Microsoft.EntityFrameworkCore.SqlServer` (#377). Every test project, the probes and the
spikes reference 11.0.0, the floor: what is tested is the lowest version the packages promise.
Two lanes run on the newest releases within the ranges beside that, the offline tests (#498) and
the consumer smoke tests (#230, #276); "Packaging and the release" has them. On 2026-12-22 those
are EF Core 11.0.1 and Npgsql EF 11.0.0.
Nothing upstream is a prerelease any more, so nothing upstream keeps SchemaKit one.

Npgsql EF 11.0.0 brings the driver Npgsql 11.0.0; rc.3 ran on 10.0.3.

`Microsoft.EntityFrameworkCore.SqlServer` 11.0.0 brings `Microsoft.Data.SqlClient` 7.1.1 and names
`System.Security.Cryptography.Pkcs` 10.0.13 itself, the first version without the two advisories
of #67 (read 2026-12-03 from its nuspec and GitHub's advisory database), so the SQL Server
package pins nothing beside the provider.

The published `11.0.0-preview.1` depends on rc.3. A consumer that references Npgsql EF 11.0.0
beside it restores 11.0.0 of everything without a warning (measured 2026-11-24, restore and build
only).

The probes of `test/SchemaKit.ApiProbes` drive the compiler of the SDK that builds them, from its
own folder (`RoslynCoreAssembliesPath`), and no package of Roslyn (#15): what does not compile is a
claim about the compiler a consumer has. `SdkCompilerTests` holds that the assemblies loaded are
the SDK's. `SCHEMAKIT_PROBE_ROSLYN=5.9.0` runs them on that version from nuget.org instead, and 18
probes fail: it does not see a switch over a closed type of another assembly as whole. Measured
2026-12-22: the compilers of SDK 11.0.100 and 11.0.101, nuget.org's 5.12.0 and the rc.2 build
pinned until then answer every probe alike.

The probes and samples in the packages' own test projects compile with Roslyn 5.9.0, which EF Core
Design 11.0.0 brings (`PgIndexProbeTests`, `SqlServerIndexProbeTests`, `ConsumerCompileTests`, the
documentation's samples, the analyzer's tests). On the same day they passed on the SDK's compiler
too, put in its place in a scratch copy. It cannot stay there: 5.9.0's Workspaces, which EF Core
Design scans, does not load beside it. So a switch over a closed record is probed in
`SchemaKit.ApiProbes` alone (`PostgresProbeTests`).

## Tracking

Work is tracked as labelled GitHub issues, not as lists in docs or memory: open the issue before
the work, give the PR the issue's labels and milestone, open it with `Closes #n`. `AGENTS.md` has
the rules in short form, `CONTRIBUTING.md` the legend. The pinned Roadmap issue holds the `11.0.0`
epic; spikes and slices are its sub-issues.

## Coming from the 5.x repository

Its `CLAUDE.md` is the record of what went wrong there and why each guard exists. The convention
tests, the workflows, the translator parity sweep and the skills are ported from it as files,
each adapted to what is true here (#35). The skills are under `.claude/skills`:
`migration-safety-review` for a change that can make a migration answer wrongly,
`verify-the-guard` for showing that a test fails without its subject, `plain-docs` for the pages
a consumer reads.

`MigrationHarness` is not ported. It built a differ subclass from five EF-internal services and
rendered with or without the package's generator; here the differ is a decorator the context
hands out, and no object depends on a generator when a migration is applied. `Contexts` in the
PostgreSQL tests' `Harness/Models.cs` builds a context wired as a consumer wires it and diffs two
models through it, and `LiveDatabase` applies the diff to a server.
