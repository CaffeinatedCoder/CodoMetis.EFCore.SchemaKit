using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

/// <summary>The C# type of what a column of a list holds, which is what a package's list of measured pairs is asked with (#715).</summary>
[TestClass]
public sealed class StoredAsTests
{
    public enum Step { First, Second = 5 }

    public enum Mapped { One, Two }

    public sealed record Held(int[] Values);

    public sealed class Listed
    {
        public int Id { get; set; }
        public Step[] Steps { get; set; } = [];
        public List<Step?> Gaps { get; set; } = [];
        public List<Step> Named { get; set; } = [];
        public List<int> Texts { get; set; } = [];
        public Mapped[] InTheirType { get; set; } = [];
        public ulong[] Wide { get; set; } = [];
        public List<string> Tags { get; set; } = [];
        public System.Collections.ObjectModel.ObservableCollection<Step> Watched { get; set; } = [];
        public Held Held { get; set; } = new([]);
        public HashSet<Step> Once { get; set; } = [];
        public HashSet<int> OnceAsTexts { get; set; } = [];
    }

    private static Type? Of(Provider provider, string path)
    {
        using var context = Leaving.Context(
            options => _ = provider == Provider.Npgsql ? options.UseNpgsql("Host=nowhere", o => o.MapEnum<Mapped>("mapped")) : options.UseSqlServer("Server=nowhere"),
            modelBuilder => modelBuilder.Entity<Listed>(listed =>
            {
                listed.PrimitiveCollection(x => x.Named).ElementType().HasConversion<string>();
                listed.PrimitiveCollection(x => x.Texts).ElementType().HasConversion<string>();
                // EF Core composes no such converter with the one that makes a text of a list.
                if (provider == Provider.Npgsql) listed.Property(x => x.Held).HasConversion(v => v.Values, v => new Held(v));
                else listed.Ignore(x => x.Held);
                listed.PrimitiveCollection(x => x.OnceAsTexts).ElementType().HasConversion<string>();
            }));
        return new ModelFacts(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Listed))!, mappings: null, types: context.GetService<IRelationalTypeMappingSource>()).StoredAs(path);
    }

    /// <summary>
    /// An enum's number and what a stated converter writes are what the elements are, as for one value. The converter a type has by itself is not
    /// looked through: a <c>ulong[]</c> is in a <c>numeric(20,0)[]</c>, where a <c>decimal[]</c> is cut.
    /// </summary>
    [TestMethod]
    [DataRow("Steps", typeof(int[])), DataRow("Gaps", typeof(int?[])), DataRow("Named", typeof(string[])), DataRow("Texts", typeof(string[])), DataRow("InTheirType", typeof(Mapped[])), DataRow("Wide", typeof(ulong[])), DataRow("Tags", typeof(List<string>))]
    // What a value object holds is its converter's to say, a class that is a list is looked into as one, and a set stays itself.
    [DataRow("Held", typeof(int[])), DataRow("Watched", typeof(int[])), DataRow("Once", typeof(HashSet<Step>))]
    public void The_elements_of_an_array_are_what_the_column_holds(string path, Type stored) => Assert.AreEqual(stored, Of(Provider.Npgsql, path));

    /// <summary>SQL Server has no array: a list is one text there.</summary>
    [TestMethod]
    [DataRow("Steps"), DataRow("Tags"), DataRow("Texts"), DataRow("Once"), DataRow("OnceAsTexts")]
    public void A_list_in_one_text_is_the_text(string path) => Assert.AreEqual(typeof(string), Of(Provider.SqlServer, path));
}
