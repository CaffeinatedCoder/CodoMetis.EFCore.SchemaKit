using CodoMetis.EFCore.SchemaKit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>The model of a folder 5.x scaffolded: its tables alone, and with each object declared again where a test has that model.</summary>
internal sealed record LegacyFolder(Action<ModelBuilder> Tables, Action<ModelBuilder>? Declared = null);

/// <summary>
/// The first migration after the move from 5.x, over everything the published version stored (#479):
/// nothing goes unless something of its name is in its place or the model lets it go.
/// </summary>
/// <remarks>
/// The rows are read from the disk, a folder of <c>Scaffolded…</c> for each and in it each
/// annotation that declares an object: a folder without a model of its tables fails, and so does an
/// annotation that hands out no object, so neither a fixture nor a reader is added without its row.
/// </remarks>
/// <param name="provider">The provider's options.</param>
/// <param name="fixtures">The folder that holds the scaffolded ones.</param>
/// <param name="load">Compiles a folder and makes its snapshot, a new one each time.</param>
/// <param name="folders">The model of each folder, by its name.</param>
/// <param name="rename">Gives every declaration on an entity type another name.</param>
internal sealed class LegacyDropGrid(
    Action<DbContextOptionsBuilder<ModelOf>> provider,
    string fixtures,
    Func<string, ModelSnapshot> load,
    IReadOnlyDictionary<string, LegacyFolder> folders,
    Action<IMutableEntityType> rename)
{
    public IEnumerable<object[]> Folders => OnDisk().Select(folder => new object[] { folder });

    public void Every_folder_has_a_model() => CollectionAssert.AreEquivalent(OnDisk(), folders.Keys.ToList());

    /// <summary>Every reader of the package's assembly has an annotation in some folder, and each of those is a row that has to hand out an object.</summary>
    public void Every_reader_has_a_row(System.Reflection.Assembly package)
    {
        var readers = package.GetTypes()
            .Where(type => !type.IsAbstract && type.GetInterfaces().Any(of => of.Name == "ILegacyDeclarationSource"))
            .ToDictionary(type => type.Name, type => (string)type.GetProperty("Annotation")!.GetValue(Activator.CreateInstance(type, nonPublic: true))!);
        Assert.IsNotEmpty(readers);

        var stored = OnDisk().SelectMany(folder => Declaring(Model(folder)).Select(row => row.Annotation)).ToHashSet(StringComparer.Ordinal);
        CollectionAssert.AreEqual(Array.Empty<string>(), readers.Where(reader => !stored.Contains(reader.Value)).Select(reader => $"{reader.Key} reads '{reader.Value}', which no folder holds.").ToList());
    }

    /// <summary>
    /// With nothing declared: Up is refused with every object the way back would create, and Down
    /// and what <c>migrations remove</c> asks are not; with the printed lines in the model Up drops
    /// each, Down creates it, EF Core's scaffolder writes the two, and the migration after it is
    /// empty with the lines deleted; and with one name left out the refusal has that name alone.
    /// </summary>
    public void With_nothing_in_its_place_each_object_is_refused_and_can_be_let_go(string folder)
    {
        var tables = folders[folder].Tables;
        foreach (var row in Declaring(Model(folder)))
        {
            var at = $"{folder}, {row.Entity}, {row.Annotation}";
            IReadOnlyList<Leaving.Answer> Ask(Action<ModelBuilder> model)
            {
                using var now = Leaving.Context(provider, model);
                return Leaving.Ask(now, Only(folder, row));
            }

            var nothing = Ask(tables);
            Assert.IsNotNull(nothing[0].Refusal, $"{at}: Up drops what nothing replaces:\n{string.Join("\n", nothing[0].Shape)}");
            Assert.IsTrue(ConfirmedDrops.Is(nothing[0].Refusal!), $"{at}: {nothing[0].Refusal}");
            foreach (var way in nothing.Skip(1)) Assert.IsNull(way.Refusal, $"{at}, {way.Way}: {way.Refusal}");

            var message = nothing[0].Refusal!.Message;
            var objects = ConfirmedDrops.Objects(message);
            Assert.HasCount(Made(nothing[1]).Count, objects, $"{at}: the way back creates\n{string.Join("\n", Made(nothing[1]))}\nand the refusal is\n{message}");
            Assert.IsNotEmpty(objects, at);

            var lines = ConfirmedDrops.Lines(message);
            var confirmed = Ask(ConfirmedDrops.With(tables, lines));
            foreach (var way in confirmed) Assert.IsNull(way.Refusal, $"{at}, confirmed, {way.Way}: {way.Refusal}");
            Assert.HasCount(objects.Count, confirmed[0].Shape, $"{at}: confirmed, Up is\n{string.Join("\n", confirmed[0].Shape)}");
            Assert.IsTrue(confirmed[0].Shape.All(sql => sql.Contains("DROP ", StringComparison.Ordinal)), string.Join("\n", confirmed[0].Shape));
            CollectionAssert.AreEqual(Made(nothing[1]), Made(confirmed[1]), $"{at}: confirmed, the way back creates something else.");

            // EF Core's own scaffolder writes that migration, Down included.
            var letGo = ConfirmedDrops.With(tables, lines);
            StringAssert.Contains(Leaving.MigrationsAdd(provider, Only(folder, row), letGo), "DROP ");

            // The one after it starts from the snapshot of the first, with the lines deleted: nothing to do and nothing to refuse.
            using var later = Leaving.Context(provider, tables);
            foreach (var way in Leaving.Ask(later, Leaving.Written(provider, letGo)))
            {
                Assert.IsNull(way.Refusal, $"{at}, the next migration, {way.Way}: {way.Refusal}");
                Assert.IsEmpty(way.Shape, $"{at}, the next migration, {way.Way}: {string.Join("\n", way.Shape)}");
            }

            foreach (var name in lines.SelectMany(line => line.Names).Distinct())
            {
                var others = lines.Select(line => (line.Entity, line.Names.Where(other => other != name).ToArray())).Where(line => line.Item2.Length > 0);
                var refused = Ask(ConfirmedDrops.With(tables, others))[0].Refusal;
                Assert.IsNotNull(refused, $"{at}: without a line for '{name}' it goes all the same.");
                CollectionAssert.AreEqual(new[] { name }, ConfirmedDrops.Objects(refused.Message).Select(gone => gone.Name).Distinct().ToList(), $"{at}: {refused.Message}");
            }
        }
    }

    /// <summary>Declared again, declared under another name, and an index of EF Core's under the name of each: nothing to confirm, and nothing when a declaration is taken out later.</summary>
    public void With_something_in_its_place_nothing_is_refused(string folder)
    {
        if (folders[folder].Declared is { } declared)
        {
            Passes("declared again", declared);
            Passes("under another name", modelBuilder =>
            {
                declared(modelBuilder);
                foreach (var type in modelBuilder.Model.GetEntityTypes().ToList()) rename(type);
            });
        }

        using var bare = Leaving.Context(provider, folders[folder].Tables);

        // Declared here and taken out by a later migration: an ordinary drop, which nobody confirms.
        if (folders[folder].Declared is { } since)
        {
            var later = Leaving.Ask(bare, Leaving.Written(provider, since));
            foreach (var way in later) Assert.IsNull(way.Refusal, $"{folder}, taken out later, {way.Way}: {way.Refusal}");
            Assert.IsTrue(later[0].Shape.Any(sql => sql.Contains("DROP ", StringComparison.Ordinal)), $"{folder}: taken out later, Up drops nothing.");
        }

        var objects = ConfirmedDrops.Objects(Leaving.Ask(bare, Model(folder))[0].Refusal!.Message);
        Passes("an index of EF Core's", modelBuilder =>
        {
            folders[folder].Tables(modelBuilder);
            foreach (var (name, table) in objects)
            {
                var type = modelBuilder.Model.GetEntityTypes().First(type => type.GetSchemaQualifiedTableName() == table);
                type.AddIndex([type.FindPrimaryKey()!.Properties[0]], $"{table} {name}").SetDatabaseName(name);
            }
        });

        void Passes(string what, Action<ModelBuilder> model)
        {
            using var now = Leaving.Context(provider, model);
            foreach (var way in Leaving.Ask(now, Model(folder))) Assert.IsNull(way.Refusal, $"{folder}, {what}, {way.Way}: {way.Refusal}");
        }
    }

    /// <summary>
    /// Two entity types of one short name, each with an index 5.x stored under one name (#680): the
    /// message has a line for each, the two pasted are a migration that drops both, and one of them
    /// leaves the other's index to be said.
    /// </summary>
    public void Two_entity_types_of_one_short_name_are_let_go_by_a_line_each()
    {
        static void Tables(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Migrations.Sales.Account>().ToTable("sales_accounts").Ignore(x => x.Terms).Property(x => x.Holder).HasMaxLength(50);
            modelBuilder.Entity<Migrations.Purchasing.Account>().ToTable("purchasing_accounts").Ignore(x => x.Terms).Property(x => x.Holder).HasMaxLength(50);
        }
        IModel Snapshot() => Leaving.Written(provider, modelBuilder =>
        {
            Tables(modelBuilder);
            modelBuilder.HasAnnotation("CustomIndex:RenderingVersion", 3);
            foreach (var type in modelBuilder.Model.GetEntityTypes().ToList())
                type.SetAnnotation("CustomIndex:CompositeIndexes", """[{"paths":["Holder"],"unique":true,"name":"ix_h"}]""");
        });
        Leaving.Answer Up(IEnumerable<(string, string[])> lines)
        {
            using var now = Leaving.Context(provider, ConfirmedDrops.With(Tables, lines));
            return Leaving.Ask(now, Snapshot())[0];
        }

        var lines = ConfirmedDrops.Lines(Up([]).Refusal!.Message);
        CollectionAssert.AreEquivalent(new[] { $"Entity<{typeof(Migrations.Sales.Account).FullName}>()", $"Entity<{typeof(Migrations.Purchasing.Account).FullName}>()" }, lines.Select(line => line.Entity).ToList());

        var confirmed = Up(lines);
        Assert.IsNull(confirmed.Refusal, $"{confirmed.Refusal}");
        Assert.HasCount(2, confirmed.Shape);
        Assert.IsTrue(confirmed.Shape.All(sql => sql.Contains("DROP INDEX ", StringComparison.Ordinal)), string.Join("\n", confirmed.Shape));
        StringAssert.Contains(Leaving.MigrationsAdd(provider, Snapshot(), ConfirmedDrops.With(Tables, lines)), "DROP INDEX ");

        foreach (var line in lines) Assert.HasCount(1, ConfirmedDrops.Objects(Up([line]).Refusal!.Message));
    }

    private List<string> OnDisk()
        => [.. Directory.GetDirectories(fixtures, "Scaffolded*").Where(folder => Directory.GetFiles(folder, "*ModelSnapshot.cs").Length > 0).Select(folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal)];

    private IModel Model(string folder) => load(Path.Combine(fixtures, folder)).Model;

    private static List<string> Made(Leaving.Answer down)
        => [.. down.Operations.OfType<SqlOperation>().Select(operation => operation.Sql).Where(sql => sql.Contains(" INDEX ", StringComparison.Ordinal) || sql.Contains(" ADD CONSTRAINT ", StringComparison.Ordinal))];

    private sealed record Row(string Entity, string Annotation);

    /// <summary>Each annotation of the snapshot that declares objects: one of an entity type, or the marker on its properties.</summary>
    private static List<Row> Declaring(IModel model)
        =>
        [
            .. from entity in model.GetEntityTypes()
               from annotation in entity.GetAnnotations().Select(annotation => annotation.Name)
                   .Concat(Properties(entity).SelectMany(property => property.GetAnnotations()).Where(annotation => annotation is { Name: Marker, Value: true }).Select(annotation => annotation.Name))
                   .Where(name => name.StartsWith("Custom", StringComparison.Ordinal))
                   .Distinct()
               select new Row(entity.Name, annotation),
        ];

    private const string Marker = "CustomIndex:IsIndexed";

    /// <summary>The snapshot with what one annotation declares, and nothing of the others.</summary>
    private IModel Only(string folder, Row row)
    {
        var model = Model(folder);
        foreach (var entity in ((IMutableModel)model).GetEntityTypes())
        {
            Strip((IMutableAnnotatable)entity, keep: entity.Name == row.Entity ? row.Annotation : null);
            if (entity.Name != row.Entity || row.Annotation != Marker)
                foreach (var property in Properties(entity)) Strip((IMutableAnnotatable)property, keep: null);
        }

        return model;
    }

    private static void Strip(IMutableAnnotatable annotatable, string? keep)
    {
        foreach (var annotation in annotatable.GetAnnotations().Where(annotation => annotation.Name.StartsWith("Custom", StringComparison.Ordinal) && annotation.Name != keep).ToList())
            annotatable.RemoveAnnotation(annotation.Name);
    }

    private static IEnumerable<IReadOnlyProperty> Properties(IReadOnlyTypeBase type)
        => type.GetDeclaredProperties().Concat(type.GetDeclaredComplexProperties().SelectMany(complex => Properties(complex.ComplexType)));
}
