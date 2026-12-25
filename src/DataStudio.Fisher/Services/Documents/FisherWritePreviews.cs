using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

using Fisher.Serialization;

using DataStudio.Services.Json;
using DataStudio.StoreKit.Services.Documents;

namespace DataStudio.Fisher.Services.Documents;

/// <summary>
/// The studio's own round trip of an edit (D7), as a pure function: what saving would keep, worked out through the store's own serializer and nothing else. No file, no session, no scope.
/// </summary>
/// <remarks>
/// <para>
/// The edit is parsed, built into the document's CLR type with <c>Options.Serializer</c> and written back out; <c>Dropped</c> in the diff of the edit against the round trip is what the type has no
/// member for. Fisher's own preview (<c>StoreEditPreview</c>, the kit's) is laid beside it by the caller. An edit that carries another id than the document's is refused here, as Fisher's writer
/// refuses it, so that the dialog says so before the save does.
/// </para>
/// </remarks>
internal static class FisherWritePreviews
{
    /// <summary>The parse limit of an edit: a document nested deeper than this is one nobody edits by hand, and an uncapped parse of pasted JSON is a stack overflow.</summary>
    private static readonly JsonDocumentOptions EditedJsonOptions = new() { MaxDepth = 64 };

    private const int MaxMessageLength = 600;

    /// <summary>A preview and, when it is ready, the instance the round trip built.</summary>
    /// <param name="Preview">What the save would do.</param>
    /// <param name="Document">The built document, or <see langword="null" /> when the preview is not ready.</param>
    internal readonly record struct Result(WritePreview Preview, object? Document);

    /// <summary>Works out what saving <paramref name="editedJson" /> over <paramref name="storedJson" /> would do.</summary>
    /// <param name="alias">The collection's alias.</param>
    /// <param name="id">The document's id as the URL carried it.</param>
    /// <param name="documentType">The concrete type the row is.</param>
    /// <param name="serializer">The store's own serializer.</param>
    /// <param name="storedJson">The document as it is stored.</param>
    /// <param name="storedId">The row's id, as stored.</param>
    /// <param name="idMember">The document type's identity member.</param>
    /// <param name="editedJson">The edit.</param>
    /// <param name="currentToken">The version the row carries.</param>
    /// <param name="kind">Where the collection keeps its version.</param>
    /// <param name="unexpected">What is said of an exception that says nothing about the edit: the document the edit built would not serialize back.</param>
    public static Result Build(
        string alias,
        string id,
        Type documentType,
        ISerializer serializer,
        string storedJson,
        string storedId,
        MemberInfo? idMember,
        string editedJson,
        DocumentConcurrencyToken currentToken,
        FisherVersionKind kind,
        Func<Exception, string> unexpected)
    {
        ArgumentNullException.ThrowIfNull(documentType);
        ArgumentNullException.ThrowIfNull(serializer);
        ArgumentNullException.ThrowIfNull(unexpected);

        string typeName = documentType.Name;

        if (!TryParseEdited(editedJson, out string parseError))
        {
            return new Result(
                WritePreview.Refused(alias, id, parseError, editedJson: editedJson, storedJson: storedJson, documentTypeName: typeName, currentToken: currentToken, auditReason: FisherWords.WriteEditNotJsonAudit),
                null);
        }

        if (!TryDeserialize(serializer, documentType, editedJson, out object document, out string typeError, out string typeAudit))
        {
            return new Result(
                WritePreview.Refused(alias, id, typeError, typeIsConstructible: false, editedJson: editedJson, storedJson: storedJson, documentTypeName: typeName, currentToken: currentToken, auditReason: typeAudit),
                null);
        }

        if (idMember is not null && IdChange(serializer, idMember, document, storedId) is { } idChange)
        {
            return new Result(
                WritePreview.Refused(alias, id, idChange, editedJson: editedJson, storedJson: storedJson, documentTypeName: typeName, currentToken: currentToken, auditReason: FisherWords.WriteIdChangedAudit),
                null);
        }

        string roundTripped;

        try
        {
            roundTripped = serializer.ToJson(document);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new Result(
                WritePreview.Refused(
                    alias,
                    id,
                    FisherWords.WriteTypeCouldNotBeSerialized(typeName, unexpected(exception)),
                    typeIsConstructible: false,
                    editedJson: editedJson,
                    storedJson: storedJson,
                    documentTypeName: typeName,
                    currentToken: currentToken,
                    auditReason: FisherWords.WriteTypeCouldNotBeSerializedAudit(typeName, exception.GetType().Name)),
                null);
        }

        // Edited against round-tripped is the loss; stored against edited is the change.
        JsonDiffResult roundTripDiff = RoundTripDiffer.Diff(editedJson, roundTripped);
        JsonDiffResult editDiff = RoundTripDiffer.Diff(storedJson, editedJson);

        string? caveat = kind == FisherVersionKind.Content
            ? FisherWords.WriteNoVersionColumn
            : currentToken.IsKnown ? null : FisherWords.WriteVersionUnreadable;

        return new Result(
            WritePreview.Ready(alias, id, typeName, storedJson, editedJson, roundTripped, roundTripDiff, editDiff, currentToken, caveat),
            document);
    }

    private static bool TryParseEdited(string editedJson, out string reason)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(editedJson, EditedJsonOptions);
            reason = string.Empty;
            return true;
        }
        catch (JsonException exception)
        {
            reason = FisherWords.WriteEditNotJson(Where(exception), Bounded(exception.Message));
            return false;
        }
    }

    private static bool TryDeserialize(ISerializer serializer, Type documentType, string json, out object document, out string reason, out string auditReason)
    {
        try
        {
            object? built = serializer.FromJson(documentType, json);

            if (built is null)
            {
                document = null!;
                reason = FisherWords.WriteEditBuiltNothing(documentType.Name);
                auditReason = reason;
                return false;
            }

            document = built;
            reason = string.Empty;
            auditReason = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            string where = Where(exception);
            document = null!;
            reason = FisherWords.WriteTypeCouldNotBeBuilt(documentType.Name, where, Bounded(exception.Message));
            auditReason = FisherWords.WriteTypeCouldNotBeBuiltAudit(documentType.Name, where, exception.GetType().Name);
            return false;
        }
    }

    /// <summary>
    /// Why an edit may not be saved because it carries another id than the document's own, or <see langword="null" /> when it keeps the id or when the studio cannot tell: Fisher's own writer refuses
    /// an id that disagrees, so this only says so first.
    /// </summary>
    private static string? IdChange(ISerializer serializer, MemberInfo idMember, object edited, string storedId)
    {
        string? to = IdText(serializer, idMember, edited);

        if (to is null || string.Equals(to, storedId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return FisherWords.WriteIdChanged(Cap(storedId), Cap(to));
    }

    private static string? IdText(ISerializer serializer, MemberInfo member, object instance)
    {
        try
        {
            object? value = member switch
            {
                PropertyInfo property => property.GetValue(instance),
                FieldInfo field => field.GetValue(instance),
                _ => null,
            };

            return value switch
            {
                null => null,
                string text => text,
                Guid guid => guid.ToString("D", CultureInfo.InvariantCulture),
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => Unwrapped(serializer, value),
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>The primitives a Fisher id column holds, and so what a strong-typed id wraps.</summary>
    private static readonly Type[] InnerIdTypes = [typeof(Guid), typeof(string), typeof(int), typeof(long)];

    /// <summary>
    /// A strong-typed id, as the text the table holds. The table holds the value the wrapper wraps (a <c>Guid</c>, <c>string</c>, <c>int</c> or <c>long</c>), never the wrapper's own JSON
    /// (<c>{"value":"..."}</c>), so that value is read: the wrapper's one public member of an id type, as <see cref="FisherWriteTarget" /> finds it. A shape with no such member falls back to its serialized
    /// form, without the quotes of a string.
    /// </summary>
    private static string? Unwrapped(ISerializer serializer, object value)
    {
        Type type = value.GetType();

        object?[] inner =
        [
            .. type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(static x => x.GetIndexParameters().Length == 0 && InnerIdTypes.Contains(x.PropertyType)).Select(x => x.GetValue(value)),
            .. type.GetFields(BindingFlags.Public | BindingFlags.Instance).Where(static x => InnerIdTypes.Contains(x.FieldType)).Select(x => x.GetValue(value)),
        ];

        if (inner is [{ } only])
        {
            return only switch
            {
                string text => text,
                Guid guid => guid.ToString("D", CultureInfo.InvariantCulture),
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => only.ToString(),
            };
        }

        string json = serializer.ToJson(value);

        return json.Length >= 2 && json[0] == '"' && json[^1] == '"' ? json[1..^1] : json;
    }

    private static string Cap(string value) => WriteAuditText.Sanitize(value, WriteAuditText.MaxTokenLength);

    private static string Bounded(string message) => message.Length <= MaxMessageLength ? message : message[..MaxMessageLength] + "…";

    /// <summary>Where in the document a JSON failure happened, when the exception knows.</summary>
    private static string Where(Exception exception)
    {
        if (exception is not JsonException json)
        {
            return string.Empty;
        }

        StringBuilder builder = new();

        if (!string.IsNullOrEmpty(json.Path))
        {
            builder.Append(" at ").Append(json.Path);
        }

        if (json.LineNumber.HasValue)
        {
            builder.Append(builder.Length == 0 ? " at " : ", ").Append("line ").Append(json.LineNumber.Value.ToString(CultureInfo.InvariantCulture));

            if (json.BytePositionInLine.HasValue)
            {
                builder.Append(", column ").Append(json.BytePositionInLine.Value.ToString(CultureInfo.InvariantCulture));
            }
        }

        return builder.ToString();
    }
}
