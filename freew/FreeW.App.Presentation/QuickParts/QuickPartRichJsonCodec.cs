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
        options.Converters.Add(new CellBordersConverter());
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
    private sealed class CellBordersConverter : JsonConverter<CellBorders>
    {
        public override CellBorders Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            var value = document.RootElement;
            if (value.ValueKind != JsonValueKind.Object) throw new JsonException("Cell borders require an object.");
            foreach (var property in value.EnumerateObject())
                if (property.Name is not ("Top" or "Left" or "Bottom" or "Right"
                    or "TopAbsence" or "LeftAbsence" or "BottomAbsence" or "RightAbsence"
                    or "NoTop" or "NoLeft" or "NoBottom" or "NoRight" or "IsEmpty"))
                    throw new JsonException("Unknown cell-border property.");
            // Old writers emitted both typed values and boolean aliases. The typed value is
            // authoritative regardless of property order; boolean-only entries keep their old meaning.
            CellBorderAbsence Absence(string typed, string alias)
            {
                var legacy = value.TryGetProperty(alias, out var old) ? old.GetBoolean() : (bool?)null;
                if (!value.TryGetProperty(typed, out var raw))
                    return legacy == true ? CellBorderAbsence.Nil : CellBorderAbsence.Unspecified;
                var result = raw.Deserialize<CellBorderAbsence>(options);
                if (!Enum.IsDefined(result)) throw new JsonException("Unknown cell-border absence.");
                return result;
            }
            CellBorderEdge? Edge(string name) => value.TryGetProperty(name, out var edge)
                ? edge.Deserialize<CellBorderEdge>(options) : null;
            if (value.TryGetProperty("IsEmpty", out var empty)) _ = empty.GetBoolean();
            return new CellBorders
            {
                Top = Edge("Top"), Left = Edge("Left"), Bottom = Edge("Bottom"), Right = Edge("Right"),
                TopAbsence = Absence("TopAbsence", "NoTop"), LeftAbsence = Absence("LeftAbsence", "NoLeft"),
                BottomAbsence = Absence("BottomAbsence", "NoBottom"), RightAbsence = Absence("RightAbsence", "NoRight")
            };
        }
        public override void Write(Utf8JsonWriter writer, CellBorders value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach (var (name, edge, absence) in new[]
            {
                ("Top", value.Top, value.TopAbsence), ("Left", value.Left, value.LeftAbsence),
                ("Bottom", value.Bottom, value.BottomAbsence), ("Right", value.Right, value.RightAbsence)
            })
            {
                if (!Enum.IsDefined(absence)) throw new JsonException("Unknown cell-border absence.");
                writer.WritePropertyName(name); JsonSerializer.Serialize(writer, edge, options);
                writer.WritePropertyName(name + "Absence"); JsonSerializer.Serialize(writer, absence, options);
            }
            writer.WriteEndObject();
        }
    }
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
