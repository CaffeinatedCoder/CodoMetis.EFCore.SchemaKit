# CodoMetis.EFCore.SchemaKit

The kernel of SchemaKit for EF Core 11: the host that carries schema objects EF Core has no API
for through every migration path, and the contract provider packages contribute through.

You do not reference this package by itself. Reference the package of your provider, which brings
the kernel at the version it was built against:

- [CodoMetis.EFCore.SchemaKit.PostgreSQL](https://www.nuget.org/packages/CodoMetis.EFCore.SchemaKit.PostgreSQL)
- [CodoMetis.EFCore.SchemaKit.SqlServer](https://www.nuget.org/packages/CodoMetis.EFCore.SchemaKit.SqlServer)

This is a release candidate: what `11.0.0` is meant to be. An API can still change before `11.0.0`
if something is found, and so can the stored form of a declaration in the model snapshot: the
migrations would then be scaffolded again. That does not change a database already built, so try it
on a database you can build again. The permanent promise
starts at `11.0.0`, with one exception: the contributor contract, which you need only to write a
package of your own, is marked experimental (`SK9001`) and stays so in `11.0.0`.
[Write a package that adds a schema object](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/docs/write-your-own-package.md)
builds such a package step by step.

Documentation, the design and the issues are in the
[repository](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit).
