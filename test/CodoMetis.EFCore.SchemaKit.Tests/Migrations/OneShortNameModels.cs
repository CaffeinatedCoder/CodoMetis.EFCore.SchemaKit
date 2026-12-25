// Two entity types of one short name, which is what a finding of the kernel's names an entity
// type by: each has a document with a member whose type the snapshot does not keep.

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sales
{
    public sealed class Account
    {
        public int Id { get; set; }
        public AccountTerms Terms { get; set; } = new();
    }

    public sealed class AccountTerms
    {
        public decimal Limit { get; set; }
    }
}

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations.Purchasing
{
    public sealed class Account
    {
        public int Id { get; set; }
        public AccountTerms Terms { get; set; } = new();
    }

    public sealed class AccountTerms
    {
        public decimal Limit { get; set; }
    }
}
