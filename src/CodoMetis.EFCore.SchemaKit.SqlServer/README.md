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
