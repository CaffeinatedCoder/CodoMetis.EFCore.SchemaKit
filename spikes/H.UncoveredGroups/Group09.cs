using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace SchemaKit.Spikes.H;

/// <summary>A migration that moves a property: into a document, into tables of derived types, into a second table, or under another converter.</summary>
internal static class Group09
{
    public sealed class Address
    {
        public string City { get; set; } = "";
        public string Street { get; set; } = "";
    }

    public sealed class Customer
    {
        public int Id { get; set; }
        public string Note { get; set; } = "";
        public int Rank { get; set; }
        public Status Status { get; set; }
        public Address Address { get; set; } = new();
    }

    public enum Status
    {
        Open,
        Closed,
    }

    public abstract class Vehicle
    {
        public int Id { get; set; }
        public string Plate { get; set; } = "";
    }

    public sealed class Car : Vehicle
    {
        public int Doors { get; set; }
    }

    public sealed class Truck : Vehicle
    {
        public int Load { get; set; }
    }

    private static Setup Customers(Action<EntityTypeBuilder<Customer>> configure) => new(model =>
    {
        // A name of its own for a class of the probes: the snapshot is compiled without it.
        model.Entity<Customer>(customer =>
        {
            customer.ToTable("customers");
            configure(customer);
        });
    });

    private static Setup Vehicles(Server server, Action<EntityTypeBuilder<Vehicle>> strategy) => new(model =>
    {
        model.Entity<Car>();
        model.Entity<Truck>();
        if (server.IsPostgres) model.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        model.Entity<Vehicle>(vehicle =>
        {
            // EF Core changes no identity column into a sequence's on SQL Server, which TPC asks for.
            vehicle.Property(x => x.Id).ValueGeneratedNever();
            vehicle.Property(x => x.Plate).HasMaxLength(20);
            strategy(vehicle);
            if (server.IsPostgres) vehicle.DeclarePostgres(pg => [pg.Unique(x => x.Plate, name: "ux_plate"), pg.DeleteGuard("rc_plate", when: x => x.Plate != "")]);
            else vehicle.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Plate, unique: true, where: x => x.Plate != "", name: "ux_plate")]);
        });
    });

    public static void Run()
    {
        foreach (var server in Server.All)
        {
            void Indexed(EntityTypeBuilder<Customer> customer)
            {
                if (server.IsPostgres) customer.DeclarePostgres(pg => [pg.Unique(x => x.Address.City, where: x => x.Address.Street != "", name: "ux_city")]);
                else
                {
                    customer.ComplexProperty(x => x.Address, a => a.Property(x => x.City).HasMaxLength(50));
                    customer.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Address.City, unique: true, where: x => x.Address.Street != "", name: "ux_city")]);
                }
            }

            Changes.Ask(server, "the first cell, ToJson() on a complex property",
                Customers(c =>
                {
                    c.ComplexProperty(x => x.Address);
                    Indexed(c);
                }),
                Customers(c =>
                {
                    c.ComplexProperty(x => x.Address, a => a.ToJson());
                    Indexed(c);
                }));

            Changes.Ask(server, "TPH to TPC, declared on the root", Vehicles(server, v => v.UseTphMappingStrategy()), Vehicles(server, v => v.UseTpcMappingStrategy()));
            Changes.Ask(server, "TPH to TPT, declared on the root", Vehicles(server, v => v.UseTphMappingStrategy()), Vehicles(server, v => v.UseTptMappingStrategy()));

            void Ranked(EntityTypeBuilder<Customer> customer)
            {
                customer.ComplexProperty(x => x.Address);
                if (server.IsPostgres) customer.DeclarePostgres(pg => [pg.BTree(x => x.Rank, where: x => x.Rank > 5, name: "ix_rank")]);
                else customer.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Rank, where: x => x.Rank > 5, name: "ix_rank")]);
            }

            Changes.Ask(server, "a table that is split, the index on what moves", Customers(Ranked), Customers(c =>
            {
                Ranked(c);
                c.SplitToTable("customer_ranks", t => t.Property(x => x.Rank));
            }));

            // The column stays, what is stored in it does not: 0 and 1, then 10 and 11.
            void ByStatus(EntityTypeBuilder<Customer> customer)
            {
                customer.ComplexProperty(x => x.Address);
                if (server.IsPostgres) customer.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Status == Status.Closed, name: "ix_status")]);
                else customer.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: x => x.Status == Status.Closed, name: "ix_status")]);
            }

            Changes.Ask(server, "a converter changed under a column that stays", Customers(ByStatus), Customers(c =>
            {
                c.Property(x => x.Status).HasConversion(v => (int)v + 10, v => (Status)(v - 10));
                ByStatus(c);
            }));
        }
    }
}
