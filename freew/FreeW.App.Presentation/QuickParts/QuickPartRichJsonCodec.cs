using System.Text.Json;
using System.Text.Json.Serialization;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.QuickParts;

/// <summary>Versioned value transport only. Accepted authority is always recreated through Core validation.</summary>
internal static class QuickPartRichJsonCodec
{
    internal const string Kind = "LiteralParagraphFragment";
    private const string SimpleFieldKind = "ParagraphFragment";
    private const string BlockKind = "BlockFragment";
    private static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        options.Converters.Add(new LineSourceConverter());
        options.Converters.Add(new ParagraphSourceConverter());
        return options;
    }

    internal static JsonElement Encode(QuickPartRichContent content)
    {
        var data = content.ExportData();
        return JsonSerializer.SerializeToElement(new Envelope(data.Version == QuickPartRichContent.BlockVersion ? BlockKind
            : data.Version == QuickPartRichContent.SimpleFieldVersion ? SimpleFieldKind : Kind, data), Options);
    }

    internal static bool TryDecode(JsonElement element, out QuickPartRichContent? content,
        out QuickPartEntryAvailability availability)
    {
        content = null; availability = QuickPartEntryAvailability.Invalid;
        try
        {
            if (element.ValueKind != JsonValueKind.Object || !UniqueProperties(element)) return false;
            if (!element.TryGetProperty("Kind", out var kind) || kind.ValueKind != JsonValueKind.String) return false;
            if (kind.GetString() is not (Kind or SimpleFieldKind or BlockKind))
            { availability = QuickPartEntryAvailability.Unsupported; return false; }
            if (!element.TryGetProperty("Data", out var data) || data.ValueKind != JsonValueKind.Object) return false;
            if (!data.TryGetProperty("Version", out var version) || !version.TryGetInt32(out var number)) return false;
            if (number is not (QuickPartRichContent.CurrentVersion or QuickPartRichContent.SimpleFieldVersion or QuickPartRichContent.BlockVersion)
                || number == QuickPartRichContent.CurrentVersion && kind.GetString() != Kind
                || number == QuickPartRichContent.SimpleFieldVersion && kind.GetString() != SimpleFieldKind
                || number == QuickPartRichContent.BlockVersion && kind.GetString() != BlockKind)
            { availability = QuickPartEntryAvailability.Unsupported; return false; }
            if (number != QuickPartRichContent.BlockVersion && data.TryGetProperty("Blocks", out _)) return false;
            // Presence itself is not a literal-v1 contract, even when the descriptor is null.
            if (number == QuickPartRichContent.CurrentVersion
                && data.TryGetProperty("Paragraphs", out var paragraphs) && paragraphs.ValueKind == JsonValueKind.Array
                && paragraphs.EnumerateArray().Any(p => p.ValueKind == JsonValueKind.Object
                    && p.TryGetProperty("Runs", out var runs) && runs.ValueKind == JsonValueKind.Array
                    && runs.EnumerateArray().Any(run => run.ValueKind == JsonValueKind.Object && run.TryGetProperty("SimpleField", out _))))
                return false;
            var envelope = element.Deserialize<Envelope>(Options);
            if (envelope is null || !QuickPartRichContent.TryCreate(envelope.Data, out content, out _)) return false;
            availability = QuickPartEntryAvailability.RichFragment;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException or InvalidOperationException)
        { return false; }
    }

    internal static bool UniqueProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
                if (!names.Add(property.Name) || !UniqueProperties(property.Value)) return false;
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var value in element.EnumerateArray()) if (!UniqueProperties(value)) return false;
        return true;
    }

    private sealed record Envelope(string Kind, QuickPartFragmentData Data);
    private sealed class LineSourceConverter : JsonConverter<InheritedLineSpacingSource>
    {
        public override InheritedLineSpacingSource Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            InheritedLineSpacingSource.RestoreState(JsonSerializer.Deserialize<InheritedLineSpacingState>(ref reader, options));
        public override void Write(Utf8JsonWriter writer, InheritedLineSpacingSource value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.ExportState(), options);
    }
    private sealed class ParagraphSourceConverter : JsonConverter<InheritedParagraphSpacingSource>
    {
        public override InheritedParagraphSpacingSource Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            InheritedParagraphSpacingSource.RestoreState(JsonSerializer.Deserialize<InheritedParagraphSpacingState>(ref reader, options));
        public override void Write(Utf8JsonWriter writer, InheritedParagraphSpacingSource value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.ExportState(), options);
    }
}
