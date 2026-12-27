using SchemaKit.Spikes.H;

// Npgsql reads the switch once, so group 15 runs in a process of its own.
if (Environment.GetEnvironmentVariable(Group15.Variable) is not null) AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

// The groups to run, by number; all of them without an argument.
(int Number, string Title, Action Run)[] groups =
[
    (1, "An order over an enum type of PostgreSQL's", Group01.Run),
    (2, "A null in an element of an exclusion constraint compared by =", Group02.Run),
    (3, "A converter or a store type that ConfigureConventions gives", Group03.Run),
    (4, "Two columns whose store types differ", Group04.Run),
    (5, "A member of a JSON document beside a value", Group05.Run),
    (6, "A string method over a column that is no text", Group06.Run),
    (7, "ToLower() and ToUpper() over letters outside ASCII, by the database's locale", Group07.Run),
    (8, "The types a plugin maps", Group08.Run),
    (9, "A migration that changes how a type is mapped", Group09.Run),
    (10, "What a migration changes, applied as a script", Group10.Run),
    (11, "An option of an object, over a change after which the server rebuilds the object by itself", Group11.Run),
    (12, "An operator of a value object's own beside a value", Group12.Run),
    (13, "A text under object beside a type whose kind nobody says", Group13.Run),
    (14, "A converter the provider puts between a C# type and a store type of another", Group14.Run),
    (15, "Npgsql.EnableLegacyTimestampBehavior", Group15.Run),
    (16, "A table excluded from migrations whose columns are not what the model says", Group16.Run),
    (17, "The settings of the session that applies a migration", Group17.Run),
    (18, "A column's collation under an expression", Group18.Run),
    (19, "A database in another collation or encoding, beside a value", Group19.Run),
    (20, "A method or a ?? inside an exclusion constraint or a row guard", Group20.Run),
    (21, "Provider options that change EF Core's query and not the declaration", Group21.Run),
    (22, "A virtual column in a guard, over rows", Group22.Run),
    (23, "A converter that converts nulls", Group23.Run),
];

var asked = args.Select(int.Parse).ToHashSet();
foreach (var (number, title, run) in groups.Where(group => asked.Count == 0 || asked.Contains(group.Number)))
{
    Say.Group(number, title);
    try
    {
        run();
    }
    catch (Exception thrown)
    {
        Say.Line(Say.Of(thrown) + thrown.StackTrace);
    }
}
