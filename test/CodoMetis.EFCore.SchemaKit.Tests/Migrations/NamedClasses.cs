// Classes whose names in C# are not EF Core's, and namespaces that hide one another where a line is
// pasted: what the line that lets a dropped object of 5.x go has to name (#680).

using CodoMetis.EFCore.SchemaKit.Tests.Migrations;

public sealed class PetOfNoNamespace : NamedClass;

public sealed class NoteOfNoNamespace<T> : NamedClass
{
    public T? Of { get; set; }
}

public static class ShelfOfNoNamespace
{
    public sealed class Box<T> : NamedClass
    {
        public T? Of { get; set; }
    }
}

public static class ShelfOfNoNamespace<T>
{
    public sealed class Tray : NamedClass
    {
        public T? Of { get; set; }
    }
}

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations
{
    public abstract class NamedClass
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }
}

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations.@event
{
    public sealed class Ticket : NamedClass;

    public sealed class @class : NamedClass;
}

namespace Inventory
{
    public sealed class Inventory : NamedClass;

    public sealed class Warehouse : NamedClass;
}

namespace Billing
{
    public sealed class Account : NamedClass;
}

namespace Fabrikam.Billing
{
    public sealed class Account : NamedClass;
}
