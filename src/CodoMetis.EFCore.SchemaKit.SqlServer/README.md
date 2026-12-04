# CodoMetis.EFCore.SchemaKit.SqlServer

SchemaKit for EF Core 11 on SQL Server. This package registers SchemaKit on a context that uses
SQL Server. You cannot declare an object with it yet: the index, clustered and nonclustered, is
the next step of this preview
([#378](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/378)).

```csharp
services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString, o => o.UseSchemaKit()));
```

That call is all you need. It puts SchemaKit into every path that turns your model into DDL:
`dotnet ef migrations add`, `EnsureCreated()`, `GenerateCreateScript()` and the pending-changes
check.

With a service provider of your own, add `AddEntityFrameworkSchemaKitSqlServer()` to its
collection after `AddEntityFrameworkSqlServer()`. Call `UseInternalServiceProvider` before
`UseSqlServer` on the options.

## SQL Server's rules the package follows

Each of these was measured on SQL Server 2022:

- **A table without a schema is in `dbo`.** SQL Server puts it there for the owner of the
  database. A user with another default schema was not measured.
- **An index is named within its table.** A table, a sequence and every constraint are named
  within their schema. A primary key and a unique constraint also take their name among the
  indexes of their table.
- **A name is at most 128 characters long.** A character outside the Basic Multilingual Plane,
  such as an emoji, counts as two.
- **Two names that differ only in case may be one name.** SQL Server compares two names by the
  collation of the database, and your model does not say which collation that is. `IX_orders`
  and `IX_ORDERS` on one table are one name under the collation a server has by default. They
  are two names under a case-sensitive collation. The same holds for an accent, for `ß` and
  `ss`, and for a full-width letter. A trailing blank never makes another name. When two
  objects in one place have such names and you declared at least one of them with SchemaKit,
  `dotnet ef migrations add` fails with `SK1002` and names both. Give one of them a name that
  differs in more.
- **A soft hyphen and an ideographic space count as nothing and as a blank.** Some collations
  pass over a soft hyphen in a name, and most take an ideographic space (U+3000) for a blank.
  Two names that differ only in one of them fail with `SK1002` as well.
- **Some collations read a group of letters as another, and SchemaKit does not check that.**
  `Hungarian_CI_AS` takes `IX_ccs` and `IX_cscs` for one name, and `German_PhoneBook_CI_AS`
  takes `IX_Baer` and `IX_Bär` for one. `dotnet ef migrations add` writes the migration for
  such a pair. SQL Server rejects the second index when you apply it (Msg 1913), and nothing is
  replaced.
- **A script keeps a statement that runs outside a transaction.** That includes the script
  `dotnet ef migrations script --idempotent` writes.

## Good to know

- **Call `UseSchemaKit()` inside `UseSqlServer`.** `UseAzureSql` and `UseAzureSynapse` have
  builders of their own and no `UseSchemaKit()`. Nothing of this package is measured on either
  service
  ([#393](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/393)).
- **Update this package and the kernel together.** It depends on
  [CodoMetis.EFCore.SchemaKit](https://www.nuget.org/packages/CodoMetis.EFCore.SchemaKit), the
  package the others depend on, at exactly its own version. It is built against EF Core 11 and
  `Microsoft.EntityFrameworkCore.SqlServer` 11, from 11.0.0 of both.
- **This is a preview.** Any API may change between previews. The permanent promise starts at
  `11.0.0`.

Documentation, the design and the issues are in the
[repository](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit). Its
[README](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/README.md)
says what SchemaKit is.
