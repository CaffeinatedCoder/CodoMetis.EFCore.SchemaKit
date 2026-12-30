# CodoMetis.EFCore.SchemaKit

The kernel of SchemaKit for EF Core 11: the host that carries schema objects EF Core has no API
for through every migration path, and the contract provider packages contribute through.

You do not reference this package by itself. Reference the package of your provider, which brings
the kernel at the version it was built against:

- [CodoMetis.EFCore.SchemaKit.PostgreSQL](https://www.nuget.org/packages/CodoMetis.EFCore.SchemaKit.PostgreSQL)
- [CodoMetis.EFCore.SchemaKit.SqlServer](https://www.nuget.org/packages/CodoMetis.EFCore.SchemaKit.SqlServer)

From `11.0.0` on, the API your application calls and what SchemaKit writes into your model snapshot
change only with a new major version
([what stays the same in later versions](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/README.md#what-stays-the-same-in-later-versions)).
There is one exception: the contributor contract, which you need only to write a
package of your own, is marked experimental (`SK9001`) and stays so in `11.0.0`.
[Write a package that adds a schema object](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/docs/write-your-own-package.md)
builds such a package step by step.

Documentation, the design and the issues are in the
[repository](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit).
