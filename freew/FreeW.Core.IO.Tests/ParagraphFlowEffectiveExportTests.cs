using System.Text.Json;

namespace FreeW.Core.IO.Tests;

/// <summary>
/// Effective-format interchange contracts. Passing these does not establish preservation of the
/// original named-style/default hierarchy; that remains a separate fidelity requirement.
/// </summary>
public sealed class ParagraphFlowEffectiveExportTests
{
    public static IEnumerable<object[]> Cases()
    {
        foreach (var format in new[] { "rtf", "html", "odt" })
        foreach (var field in new[] { "pageBreakBefore", "keepNext", "keepLines" })
        foreach (var origin in new[] { "document-default", "based-on-style", "explicit-false" })
            yield return [format, field, origin];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void ExportRetainsEffectiveInheritedFlowOrExplicitFalseWithoutMutatingSource(
        string format, string field, string origin)
    {
        var (document, source) = Create(field, origin);
        var before = Snapshot(document);
        Value(source.Formatting, field).Should().BeFalse();
        IsSet(source.Formatting, field).Should().Be(origin == "explicit-false");
        var effective = ParagraphStyleCascade.Resolve(document, source);
        Value(effective, field).Should().Be(origin != "explicit-false",
            "the fixture must first demonstrate a genuine inherited true seed or its authored false override");
        Snapshot(document).Should().Be(before, "the shared neutral resolver is read-only");

        var exported = RoundTrip(document, format);
        var actual = exported.Blocks.OfType<Paragraph>().Single(p => p.PlainText.Contains("FLOW_TARGET", StringComparison.Ordinal));
        Value(ParagraphStyleCascade.Resolve(exported, actual), field).Should().Be(Value(effective, field),
            "effective paragraph flow must survive the real exporter and reader even when only a style/default authored it");
        Snapshot(document).Should().Be(before, "export/readback must not rewrite the source's direct properties, raw runs, styles or defaults");

        if (origin == "explicit-false")
        {
            IsSet(actual.Formatting, field).Should().BeTrue("false must retain explicit presence rather than merely matching an empty destination default");
            exported.DefaultParagraph = Format(field, true, false);
            Value(ParagraphStyleCascade.Resolve(exported, actual), field).Should().BeFalse(
                "the reloaded explicit false remains an override when its destination defaults become true");
            Snapshot(document).Should().Be(before);
        }
    }

    private static (TextDocument Document, Paragraph Source) Create(string field, string origin)
    {
        var document = new TextDocument();
        if (origin == "document-default") document.DefaultParagraph = Format(field, true, false);
        else
        {
            document.Styles.Add("ExportFlowBase", new DocumentStyle { Id = "ExportFlowBase", Name = "Export flow base", Paragraph = Format(field, true, false) });
            document.Styles.Add("ExportFlowDerived", new DocumentStyle { Id = "ExportFlowDerived", Name = "Export flow derived", BasedOnStyleId = "ExportFlowBase" });
        }
        var source = new Paragraph { StyleId = origin == "document-default" ? null : "ExportFlowDerived",
            Formatting = (origin == "explicit-false" ? Format(field, false, true) : ParagraphFormatting.Default)
                with { SpaceBeforePt = 3, SpaceBeforeIsSet = true },
            MarkFormatting = RunFormatting.Default with { FontSizePt = 9 } };
        source.Runs.Add(new Run("FLOW_TARGET", RunFormatting.Default with { Bold = true }));
        source.Runs.Add(new Run(" literal", RunFormatting.Default with { Italic = true }));
        document.Blocks.Add(source); document.Blocks.Add(new Paragraph("unrelated source paragraph"));
        return (document, source);
    }

    private static TextDocument RoundTrip(TextDocument document, string format)
    {
        using var stream = new MemoryStream();
        if (format == "rtf") RtfWriter.Write(document, stream);
        else if (format == "html") new HtmlFileAdapter().Save(document, stream);
        else new OdtFileAdapter().Save(document, stream);
        stream.Position = 0;
        return format == "rtf" ? RtfReader.Read(stream)
            : format == "html" ? new HtmlFileAdapter().Load(stream) : new OdtFileAdapter().Load(stream);
    }
    private static ParagraphFormatting Format(string field, bool value, bool presence) => field switch
    {
        "pageBreakBefore" => ParagraphFormatting.Default with { PageBreakBefore = value, PageBreakBeforeIsSet = presence },
        "keepNext" => ParagraphFormatting.Default with { KeepWithNext = value, KeepWithNextIsSet = presence },
        "keepLines" => ParagraphFormatting.Default with { KeepLinesTogether = value, KeepLinesTogetherIsSet = presence },
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };
    private static bool Value(ParagraphFormatting p, string field) => field switch
    { "pageBreakBefore" => p.PageBreakBefore, "keepNext" => p.KeepWithNext, "keepLines" => p.KeepLinesTogether, _ => throw new ArgumentOutOfRangeException(nameof(field)) };
    private static bool IsSet(ParagraphFormatting p, string field) => field switch
    { "pageBreakBefore" => p.PageBreakBeforeIsSet, "keepNext" => p.KeepWithNextIsSet, "keepLines" => p.KeepLinesTogetherIsSet, _ => throw new ArgumentOutOfRangeException(nameof(field)) };
    private static string Snapshot(TextDocument d) => JsonSerializer.Serialize(new
        { Blocks = d.Blocks.Cast<object>().ToArray(), d.DefaultRun, d.DefaultParagraph, d.Styles });
}
