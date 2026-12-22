using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;

namespace CodoMetis.EFCore.SchemaKit.Declarations.Internal;

/// <summary>
/// The stored form of a declaration: its annotation key and its annotation value. Both end up in
/// consumers' model snapshots, so everything here is permanent from 11.0.0.
/// </summary>
/// <remarks>
/// <para>
/// <b>The value</b> is one JSON object, written by hand in a fixed order: <c>$kind</c>, <c>v</c>,
/// <c>r</c>, <c>name</c> when there is one, then the declaration's own properties in the order it
/// writes them. <c>v</c> is the format version. The 5.x blobs are the format before 2, which
/// 11.0.0-preview.1 wrote with SQL as one string; 3 holds SQL as segments. A reader that meets
/// another version refuses it.
/// </para>
/// <para>
/// <b>The key</b> is <c>CodoMetis:{Owner}:{hash}</c>, the first 16 hex digits of SHA-256 over the
/// declaration's identity: kind and name for a named declaration, kind and every property that is
/// not operational for one without a name. A declaration never replaces another: the store refuses
/// a key that is taken.
/// </para>
/// <para>
/// <b>A declaration of the model</b> (<see cref="IModelSchemaObject" />) has <c>schema</c> before
/// its name and <c>signature</c> behind it in the value, each when there is one, and a key of its
/// own form: a name does not tell two functions of two schemas apart, nor two overloads of one.
/// Its identity is three lines and one JSON object: <c>model</c>, then <c>name</c> or
/// <c>content</c>, then the kind, then the object with the schema, the name and the signature,
/// or with the schema, the signature and every property that is not operational. A name and a
/// schema may hold a line break, which is why they are not lines themselves: the object is
/// written by <see cref="CanonicalJson" />, which escapes one. No key of an entity type's
/// declaration is over a text that begins so.
/// </para>
/// </remarks>
internal static class DeclarationCodec
{
    public const string Prefix = "CodoMetis:";

    /// <summary>The format this version writes and the only one it reads here. The 5.x readers are their own.</summary>
    public const int FormatVersion = 3;

    // Strings do not go through this encoder: CanonicalJson writes them, by a rule that is the same
    // on every runtime and that keeps an operator readable in a snapshot ("&&", not "\u0026\u0026").
    // What is left to the encoder are property names, which are ASCII letters, digits and "_", and
    // "$kind". The relaxed encoder writes each of those as itself.
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string KeyPrefix(string owner) => $"{Prefix}{owner}:";

    /// <summary>The owner in a declaration's annotation key, or null when the annotation is not a declaration.</summary>
    public static string? OwnerOf(string annotation)
    {
        if (!annotation.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        // CodoMetis:{Owner}:{hash}, and an owner holds no colon.
        var parts = annotation.Split(':');
        return parts.Length == 3 && parts[1].Length > 0 && parts[2].Length > 0 ? parts[1] : null;
    }

    /// <summary>
    /// Whether the declaration holds a lambda that is not bound yet. Its stored form does not exist
    /// until its model is finalized; its name, if it has one, is its key already.
    /// </summary>
    public static bool IsUnbound(ISchemaObject declaration)
    {
        Validate(declaration);
        TemplateWriting templates = new() { AsWritten = true };
        Json(declaration, forIdentity: false, templates);
        return templates.SawUnbound;
    }

    /// <summary>
    /// The property path of the first column segment the declaration holds, in any property, an
    /// operational one included, or null when its SQL is text throughout. A lambda that is not
    /// bound has no segments yet and is not asked.
    /// </summary>
    public static string? ColumnOf(ISchemaObject declaration)
    {
        Validate(declaration);
        TemplateWriting templates = new() { AsWritten = true };
        Json(declaration, forIdentity: false, templates);
        return templates.Column;
    }

    /// <param name="declaration">The declaration.</param>
    /// <param name="bind">What makes segments of a lambda, for a declaration that is not bound yet; null for one that is.</param>
    public static string Key(ISchemaObject declaration, Func<UnboundLambda, SqlTemplate>? bind = null)
    {
        Validate(declaration);
        var identity = declaration switch
        {
            IModelSchemaObject { Name: null } => $"model\ncontent\n{declaration.Kind}\n{Json(declaration, forIdentity: true, new TemplateWriting { Bind = bind })}",
            IModelSchemaObject                => $"model\nname\n{declaration.Kind}\n{Json(declaration, forIdentity: true, new TemplateWriting { Bind = bind })}",
            { Name: { } name }                => $"name\n{declaration.Kind}\n{name}",
            _                                 => $"content\n{declaration.Kind}\n{Json(declaration, forIdentity: true, new TemplateWriting { Bind = bind })}",
        };

        return KeyPrefix(declaration.Owner) + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16];
    }

    /// <param name="declaration">The declaration.</param>
    /// <param name="bind">What makes segments of a lambda, for a declaration that is not bound yet; null for one that is.</param>
    public static string Value(ISchemaObject declaration, Func<UnboundLambda, SqlTemplate>? bind = null)
    {
        Validate(declaration);
        return Json(declaration, forIdentity: false, new TemplateWriting { Bind = bind });
    }

    /// <summary>What a message calls the declaration: its owner, its kind, and its name or its content, a lambda as C# prints it.</summary>
    /// <remarks>A declaration of the model with a name is called by what tells it apart: its schema, its name and its signature.</remarks>
    public static string Describe(ISchemaObject declaration)
        => declaration is { Name: { } name } and not IModelSchemaObject
            ? $"{declaration.Owner} {declaration.Kind} '{name}'"
            : $"{declaration.Owner} {declaration.Kind} {Json(declaration, forIdentity: true, new TemplateWriting { AsWritten = true })}";

    public static TDeclaration Read<TDeclaration>(string key, string value)
        where TDeclaration : class, ISchemaDeclaration<TDeclaration>
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(value);
        }
        catch (JsonException e)
        {
            throw new InvalidOperationException(SchemaKitStrings.DeclarationNotJson(key), e);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException(SchemaKitStrings.DeclarationNotJson(key));

            // Before anything is read: a property that is there twice has two values, and the reader
            // would take the second without a word.
            if (Repeated(root, key) is var (path, name))
                throw new InvalidOperationException(SchemaKitStrings.DeclarationPropertyTwice(path, name));

            // The version first: what the other properties mean depends on it.
            // Any whole number written as its digits is a version, one an int does not hold too: it
            // is higher than this one, and a newer package wrote it. A fraction or an exponent is
            // no digit, so 3.0 and 3e0 are no version, though each is the number 3.
            BigInteger? version = root.TryGetProperty(DeclarationCodecNames.Version, out var v) && v.ValueKind == JsonValueKind.Number
                                  && BigInteger.TryParse(v.GetRawText(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                ? number
                : null;
            if (version != FormatVersion)
                throw new InvalidOperationException(SchemaKitStrings.UnknownFormatVersion(key, v.ValueKind == JsonValueKind.Undefined ? "none" : v.GetRawText(), version, FormatVersion));

            // On an entity type "schema" and "signature" are a declaration's own names to write,
            // so only a declaration of the model has them read here.
            var ofTheModel = typeof(IModelSchemaObject).IsAssignableFrom(typeof(TDeclaration));
            var reader = new SchemaJsonReader(root, key);
            reader.Skip(DeclarationCodecNames.Version);
            var header = new SchemaDeclarationHeader(
                reader.String(DeclarationCodecNames.Kind),
                reader.OptionalString(DeclarationCodecNames.Name),
                reader.Int32(DeclarationCodecNames.Epoch))
            {
                Schema = ofTheModel ? reader.OptionalString(DeclarationCodecNames.Schema) : null,
                Signature = ofTheModel ? reader.OptionalStrings(DeclarationCodecNames.Signature) : null,
            };

            var declaration = TDeclaration.Read(header, reader)
                              ?? throw new InvalidOperationException(SchemaKitStrings.ReadReturnedNull(typeof(TDeclaration), key));
            reader.ThrowIfUnread();

            // The declaration is what the differ resolves and what Redeclare writes back. One that
            // does not carry what its header said would move to another key, or resolve under
            // another epoch, the next time it is stored.
            if (declaration.Kind != header.Kind || declaration.Name != header.Name || declaration.Epoch != header.Epoch)
                throw new InvalidOperationException(SchemaKitStrings.ReadLostTheHeader(typeof(TDeclaration), key));

            // Every other property the same way, the schema and the signature of a declaration of
            // the model among them: a Read that takes a property and then drops it, or
            // puts a default in its place, has satisfied the reader and built another declaration.
            // Writing what was read must give what was stored. The comparison is of the JSON and
            // not of the text, so it does not depend on how a character is escaped.
            var rewritten = Value(declaration);
            using var again = JsonDocument.Parse(rewritten);
            if (!JsonElement.DeepEquals(again.RootElement, root))
                throw new InvalidOperationException(SchemaKitStrings.ReadChangedTheDeclaration(typeof(TDeclaration), key, value, rewritten));

            return declaration;
        }
    }

    /// <summary>The first property an object of the value holds twice, with the path of that object.</summary>
    private static (string Path, string Name)? Repeated(JsonElement element, string path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                HashSet<string> seen = new(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!seen.Add(property.Name)) return (path, property.Name);
                    if (Repeated(property.Value, $"{path}.{property.Name}") is { } nested) return nested;
                }

                return null;

            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    if (Repeated(item, $"{path}[{index++}]") is { } nested) return nested;
                }

                return null;

            default:
                return null;
        }
    }

    /// <summary>
    /// Whether the owner has no prefix in front of its name. Such a name is kept for a declaration
    /// every provider's package can render (decided 2026-12-03, #22). There is none yet, and a
    /// package that took one would have its annotation keys in consumers' snapshots by then.
    /// </summary>
    public static bool IsReserved(string owner) => owner.IndexOf('.') is var dot && (dot <= 0 || dot == owner.Length - 1);

    private static void Validate(ISchemaObject declaration)
    {
        var owner = declaration.Owner;
        if (string.IsNullOrEmpty(owner) || owner.Any(c => c == ':' || char.IsWhiteSpace(c) || char.IsControl(c)))
            throw new InvalidOperationException(SchemaKitStrings.InvalidOwner(declaration.GetType(), owner));
        if (IsReserved(owner))
            throw new InvalidOperationException(SchemaKitStrings.ReservedOwner(declaration.GetType(), owner));
        if (string.IsNullOrEmpty(declaration.Kind))
            throw new InvalidOperationException(SchemaKitStrings.DeclarationWithoutKind(declaration.GetType()));

        // A named declaration's identity is its kind and its name with a line break between them.
        // A kind that brings one would give two declarations one key: kind "index\nx" named "y",
        // and kind "index" named "x\ny".
        if (declaration.Kind.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            throw new InvalidOperationException(SchemaKitStrings.InvalidKind(declaration.GetType(), declaration.Kind));
        if (declaration.Name is { Length: 0 })
            throw new InvalidOperationException(SchemaKitStrings.EmptyDeclarationName(declaration.Owner, declaration.Kind));
        if (declaration.Epoch < 1)
            throw new InvalidOperationException(SchemaKitStrings.InvalidEpoch(declaration.Owner, declaration.Kind, declaration.Epoch));

        if (declaration is not IModelSchemaObject ofTheModel) return;

        // No schema is a null, as no name is: an empty one would be a third way to say it, with
        // a key of its own.
        if (ofTheModel.Schema is { Length: 0 })
            throw new InvalidOperationException(SchemaKitStrings.EmptyDeclarationSchema(declaration.Owner, declaration.Kind));
        if (ofTheModel.Signature is { } signature && signature.Any(part => part is null))
            throw new InvalidOperationException(SchemaKitStrings.NullInSignature(declaration.Owner, declaration.Kind));
    }

    private static string Json(ISchemaObject declaration, bool forIdentity, TemplateWriting templates)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, Options))
        {
            var ofTheModel = declaration as IModelSchemaObject;

            json.WriteStartObject();
            if (!forIdentity)
            {
                json.WriteCanonicalString(DeclarationCodecNames.Kind, declaration.Kind);
                json.WriteNumber(DeclarationCodecNames.Version, FormatVersion);
                json.WriteNumber(DeclarationCodecNames.Epoch, declaration.Epoch);
            }

            // What tells a declaration of the model apart is in its value and in its identity
            // alike: the schema, the name, the signature, each when there is one. On an entity
            // type the name is in the value alone, and its identity is the name itself.
            if (ofTheModel?.Schema is { } schema) json.WriteCanonicalString(DeclarationCodecNames.Schema, schema);
            if ((!forIdentity || ofTheModel is not null) && declaration.Name is { } name) json.WriteCanonicalString(DeclarationCodecNames.Name, name);
            if (ofTheModel?.Signature is { } signature)
            {
                json.WriteStartArray(DeclarationCodecNames.Signature);
                foreach (var part in signature) json.WriteCanonicalStringValue(DeclarationCodecNames.Signature, part);
                json.WriteEndArray();
            }

            // With a name, a declaration of the model is the three above and nothing else: what
            // it holds besides may change without making it another declaration.
            if (!(forIdentity && ofTheModel is not null && declaration.Name is not null))
                declaration.Write(new SchemaJsonWriter(json, forIdentity, templates, ofTheModel: ofTheModel is not null));

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
