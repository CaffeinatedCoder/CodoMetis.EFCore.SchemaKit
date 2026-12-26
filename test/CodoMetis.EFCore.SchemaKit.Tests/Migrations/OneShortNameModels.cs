// Two entity types of one short name, and a type derived from each, again of one: what a finding
// has to tell apart (#675). Each has a document with a member whose type the snapshot does not keep.

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sales
{
    public class Account
    {
        public int Id { get; set; }
        public string Holder { get; set; } = "";
        public AccountTerms Terms { get; set; } = new();
    }

    public sealed class Savings : Account
    {
        public int Rate { get; set; }
    }

    public sealed class AccountTerms
    {
        public decimal Limit { get; set; }
    }
}

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations.Purchasing
{
    public class Account
    {
        public int Id { get; set; }
        public string Holder { get; set; } = "";
        public AccountTerms Terms { get; set; } = new();
    }

    public sealed class Savings : Account
    {
        public int Rate { get; set; }
    }

    public sealed class AccountTerms
    {
        public decimal Limit { get; set; }
    }
}
