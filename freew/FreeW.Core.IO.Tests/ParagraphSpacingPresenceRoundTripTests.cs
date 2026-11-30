using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class ParagraphSpacingPresenceRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData("paragraph", true)] [InlineData("paragraph", false)]
    [InlineData("style", true)] [InlineData("style", false)]
    [InlineData("defaults", true)] [InlineData("defaults", false)]
    public void NativeExplicitZeroWritesOnlyItsAuthoredAxis(string scope, bool before)
    {
        var format = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 0,
            SpaceBeforeIsSet = before, SpaceAfterIsSet = !before };
        var saved = Write(Native(scope, format));
        var spacing = Spacing(saved, scope);
        ((string?)spacing?.Attribute(W + Axis(before))).Should().Be("0");
        spacing?.Attribute(W + Axis(!before)).Should().BeNull();
        var read = Read(saved); var actual = Formatting(read, scope);
        (before ? actual.SpaceBeforeIsSet : actual.SpaceAfterIsSet).Should().BeTrue();
    }

    [Theory]
    [InlineData("paragraph")] [InlineData("style")] [InlineData("defaults")]
    public void NativeAfterSpacingDoesNotInventUnrequestedZeroBefore(string scope)
    {
        var saved = Write(Native(scope, ParagraphFormatting.Default with { SpaceBeforePt = 0,
            SpaceAfterPt = 8, SpaceBeforeIsSet = false, SpaceAfterIsSet = true }));
        ((string?)Spacing(saved, scope)?.Attribute(W + "after")).Should().Be("160");
        Spacing(saved, scope)?.Attribute(W + "before").Should().BeNull();
    }

    [Theory]
    [InlineData("paragraph", true, 0)] [InlineData("paragraph", false, 0)]
    [InlineData("style", true, 0)] [InlineData("style", false, 0)]
    [InlineData("defaults", true, 0)] [InlineData("defaults", false, 0)]
    [InlineData("paragraph", true, 8)] [InlineData("paragraph", false, 8)]
    [InlineData("style", true, 8)] [InlineData("style", false, 8)]
    [InlineData("defaults", true, 8)] [InlineData("defaults", false, 8)]
    public void ImportedNumericAxisRetainsExplicitPresenceAndNoOppositeAxis(string scope, bool before, int points)
    {
        var document = Imported(scope, $"w:{Axis(before)}=\"{points * 20}\"");
        for (var pass = 0; pass < 3; pass++)
        {
            var format = Formatting(document, scope);
            (before ? format.SpaceBeforeIsSet : format.SpaceAfterIsSet).Should().BeTrue();
            var saved = Write(document); var spacing = Spacing(saved, scope);
            ((string?)spacing?.Attribute(W + Axis(before))).Should().Be((points * 20).ToString());
            spacing?.Attribute(W + Axis(!before)).Should().BeNull();
            document = Read(saved);
        }
    }

    [Theory]
    [InlineData("paragraph", true)] [InlineData("paragraph", false)]
    [InlineData("style", true)] [InlineData("style", false)]
    [InlineData("defaults", true)] [InlineData("defaults", false)]
    public void ExplicitFalseAutomaticTokenRemainsAuthoredWithoutInventingNumericAxis(string scope, bool before)
    {
        var document = Imported(scope, $"w:{Axis(before)}Autospacing=\"0\"");
        for (var pass = 0; pass < 3; pass++)
        {
            var format = Formatting(document, scope);
            (before ? format.SpaceBeforeIsSet : format.SpaceAfterIsSet).Should().BeTrue();
            var saved = Write(document); var spacing = Spacing(saved, scope);
            ((string?)spacing?.Attribute(W + Axis(before) + "Autospacing")).Should().Be("0");
            spacing?.Attribute(W + Axis(before)).Should().BeNull();
            spacing?.Attribute(W + Axis(!before)).Should().BeNull();
            document = Read(saved);
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void BodyOmittedAxesInheritEightWithoutMaterializingDirectSpacing(bool pPr)
    {
        var document = Read(Package(pPr ? "<w:pPr/>" : "", Defaults("w:before=\"160\" w:after=\"160\""), ""));
        var format = ((Paragraph)document.Blocks[0]).Formatting;
        format.SpaceBeforePt.Should().Be(8); format.SpaceAfterPt.Should().Be(8);
        format.SpaceBeforeIsSet.Should().BeFalse(); format.SpaceAfterIsSet.Should().BeFalse();
        var first = Write(document);
        Spacing(first, "paragraph").Should().BeNull();
        var second = Write(Read(first)); var third = Write(Read(second));
        second.Should().Equal(first); third.Should().Equal(second);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void StyleWithNoSpacingKeepsItsAuthoredAbsence(bool pPr)
    {
        var style = "<w:style w:type=\"paragraph\" w:styleId=\"Selected\"><w:name w:val=\"Selected\"/>" + (pPr ? "<w:pPr/>" : "") + "</w:style>";
        var document = Read(Package("<w:pPr><w:pStyle w:val=\"Selected\"/></w:pPr>", Defaults("w:after=\"160\""), style));
        var first = Write(document); Spacing(first, "style").Should().BeNull();
        Write(Read(first)).Should().Equal(first);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void UnflaggedEditToInheritedAxisWritesTheChangeIncludingZero(bool before)
    {
        var document = Read(Package("<w:pPr/>", Defaults("w:before=\"160\" w:after=\"160\""), ""));
        var paragraph = (Paragraph)document.Blocks[0];
        paragraph.Formatting = before ? paragraph.Formatting with { SpaceBeforePt = 0 }
            : paragraph.Formatting with { SpaceAfterPt = 0 };
        var spacing = Spacing(Write(document), "paragraph");
        ((string?)spacing?.Attribute(W + Axis(before))).Should().Be("0");
        spacing?.Attribute(W + Axis(!before)).Should().BeNull();
    }

    [Theory]
    [InlineData("paragraph")] [InlineData("style")] [InlineData("defaults")]
    public void UnannotatedLegacyPositiveSetterStillWrites(string scope)
    {
        var saved = Write(Native(scope, ParagraphFormatting.Default with { SpaceBeforePt = 6,
            SpaceAfterPt = 0, SpaceBeforeIsSet = false, SpaceAfterIsSet = false }));
        ((string?)Spacing(saved, scope)?.Attribute(W + "before")).Should().Be("120");
        Spacing(saved, scope)?.Attribute(W + "after").Should().BeNull();
    }

    [Fact]
    public void CloneAndUnrelatedUndoPreserveInheritedSpacingAbsence()
    {
        var document = Read(Package("<w:pPr/>", Defaults("w:before=\"160\" w:after=\"160\""), ""));
        var original = (Paragraph)document.Blocks[0];
        var clone = DocumentModelCloner.CloneParagraph(original, RevisionClonePolicy.Preserve);
        document.Blocks[0] = clone;
        var command = new SetParagraphFormattingCommand(0, clone.Formatting with { Alignment = TextAlignment.Center });
        var context = new Context(document); command.Apply(context); command.Revert(context);
        Spacing(Write(document), "paragraph").Should().BeNull();
    }

    [Fact]
    public void DefaultKnownAxisEditRetainsUnknownXmlNamespaceAndChildren()
    {
        var defaults = "<w:docDefaults xmlns:ext=\"urn:freew:spacing\" ext:root=\"kept\"><w:pPrDefault><w:pPr><w:spacing w:after=\"160\" ext:known=\"kept\"/><ext:unknown/></w:pPr></w:pPrDefault></w:docDefaults>";
        var document = Read(Package("", defaults, ""));
        document.DefaultParagraph = document.DefaultParagraph with { SpaceAfterPt = 0, SpaceAfterIsSet = true };
        var saved = Write(document); var root = Xml(saved, "word/styles.xml").Root!.Element(W + "docDefaults")!;
        ((string?)root.Attribute((XNamespace)"urn:freew:spacing" + "root")).Should().Be("kept");
        root.Descendants((XNamespace)"urn:freew:spacing" + "unknown").Should().ContainSingle();
        ((string?)Spacing(saved, "defaults")?.Attribute((XNamespace)"urn:freew:spacing" + "known")).Should().Be("kept");
        ((string?)Spacing(saved, "defaults")?.Attribute(W + "after")).Should().Be("0");
        Write(Read(saved)).Should().Equal(saved);
    }

    [Fact]
    public void SourceContextIsNeutralToEqualityHashCommandsAndComparison()
    {
        var format = ParagraphFormatting.Default;
        var sourced = format with { InheritedParagraphSpacing = InheritedParagraphSpacingSource.Capture(format) };
        sourced.Should().Be(format); sourced.GetHashCode().Should().Be(format.GetHashCode());
        var source = sourced.InheritedParagraphSpacing;
        source.MatchesBefore(sourced with { SpaceBeforePt = 6 }).Should().BeFalse();
        source.MatchesAfter(sourced with { SpaceBeforePt = 6 }).Should().BeTrue();
        var plain = Native("paragraph", format); var annotated = Native("paragraph", sourced);
        new SetParagraphFormattingCommand(0, sourced).HasEffect(new Context(plain)).Should().BeFalse();
        plain.TrackRevisions = true;
        var command = new SetParagraphFormattingCommand(0, sourced);
        command.Apply(new Context(plain)); ((Paragraph)plain.Blocks[0]).ParagraphFormatRevision.Should().BeNull();
        command.Revert(new Context(plain));
        TrackChanges.HasRevisions(DocumentCompare.Compare(plain, annotated, "Reference")).Should().BeFalse();
        System.ComponentModel.TypeDescriptor.GetProperties(format)[nameof(ParagraphFormatting.InheritedParagraphSpacing)]!
            .IsBrowsable.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void InheritedAutomaticAxesStayOmittedAtTheParagraph(bool pPr)
    {
        var document = Read(Package(pPr ? "<w:pPr/>" : "", Defaults("w:beforeAutospacing=\"1\" w:afterAutospacing=\"1\""), ""));
        var format = ((Paragraph)document.Blocks[0]).Formatting;
        format.SpaceBeforePt.Should().Be(14); format.SpaceAfterPt.Should().Be(14);
        format.SpaceBeforeIsSet.Should().BeFalse(); format.SpaceAfterIsSet.Should().BeFalse();
        var saved = Write(document); Spacing(saved, "paragraph").Should().BeNull();
        Write(Read(saved)).Should().Equal(saved);
    }

    [Fact]
    public void ExplicitZeroBeforeDoesNotMaterializeInheritedEightAfter()
    {
        var document = Read(Package("<w:pPr><w:spacing w:before=\"0\"/></w:pPr>", Defaults("w:after=\"160\""), ""));
        var saved = Write(document);
        ((string?)Spacing(saved, "paragraph")?.Attribute(W + "before")).Should().Be("0");
        Spacing(saved, "paragraph")?.Attribute(W + "after").Should().BeNull();
        ((Paragraph)Read(saved).Blocks[0]).Formatting.SpaceAfterPt.Should().Be(8);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<w:docDefaults/>")]
    [InlineData("<w:docDefaults><w:rPrDefault/></w:docDefaults>")]
    [InlineData("<w:docDefaults><w:pPrDefault/></w:docDefaults>")]
    [InlineData("<w:docDefaults><w:pPrDefault><w:pPr/></w:pPrDefault></w:docDefaults>")]
    [InlineData("<w:docDefaults><w:pPrDefault><w:pPr><w:spacing w:line=\"276\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>")]
    public void AbsentEmptyAndLineOnlyDefaultRootsDoNotAcquireSpacingAxes(string defaults)
    {
        var document = Read(Package("", defaults, ""));
        document.DefaultParagraph.SpaceBeforeIsSet.Should().BeFalse();
        document.DefaultParagraph.SpaceAfterIsSet.Should().BeFalse();
        var saved = Write(document);
        foreach (var scope in new[] { "defaults", "paragraph" })
        {
            Spacing(saved, scope)?.Attribute(W + "before").Should().BeNull();
            Spacing(saved, scope)?.Attribute(W + "after").Should().BeNull();
        }
        Write(Read(saved)).Should().Equal(saved);
    }

    private static string Axis(bool before) => before ? "before" : "after";
    private static TextDocument Native(string scope, ParagraphFormatting format)
    {
        var document = new TextDocument(); var paragraph = new Paragraph("Spacing control."); document.Blocks.Add(paragraph);
        if (scope == "paragraph") paragraph.Formatting = format;
        else if (scope == "defaults") document.DefaultParagraph = format;
        else { document.Styles["Selected"] = new DocumentStyle { Id = "Selected", Name = "Selected", Paragraph = format }; paragraph.StyleId = "Selected"; }
        return document;
    }
    private static TextDocument Imported(string scope, string attributes)
    {
        var pPr = scope == "paragraph" ? "<w:pPr><w:spacing " + attributes + "/></w:pPr>" : "";
        var style = scope == "style" ? "<w:style w:type=\"paragraph\" w:styleId=\"Selected\"><w:name w:val=\"Selected\"/><w:pPr><w:spacing " + attributes + "/></w:pPr></w:style>" : "";
        return Read(Package(pPr, scope == "defaults" ? Defaults(attributes) : Defaults(""), style));
    }
    private static string Defaults(string attributes) => "<w:docDefaults><w:pPrDefault><w:pPr><w:spacing " + attributes + "/></w:pPr></w:pPrDefault></w:docDefaults>";
    private static ParagraphFormatting Formatting(TextDocument document, string scope) => scope == "defaults" ? document.DefaultParagraph : scope == "style" ? document.Styles["Selected"].Paragraph : ((Paragraph)document.Blocks[0]).Formatting;
    private static XElement? Spacing(byte[] bytes, string scope)
    {
        var root = Xml(bytes, scope == "paragraph" ? "word/document.xml" : "word/styles.xml").Root!;
        var owner = scope == "paragraph" ? root.Element(W + "body")!.Element(W + "p") : scope == "style" ? root.Elements(W + "style").Single(s => (string?)s.Attribute(W + "styleId") == "Selected") : root.Element(W + "docDefaults")?.Element(W + "pPrDefault");
        return owner?.Element(W + "pPr")?.Element(W + "spacing");
    }
    private static byte[] Package(string pPr, string defaults, string style)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            void Add(string path, string xml) { using var writer = new StreamWriter(archive.CreateEntry(path).Open(), new UTF8Encoding(false)); writer.Write(xml); }
            Add("word/document.xml", $"<w:document xmlns:w=\"{W}\"><w:body><w:p>{pPr}<w:r><w:t>Spacing control.</w:t></w:r></w:p></w:body></w:document>");
            Add("word/styles.xml", $"<w:styles xmlns:w=\"{W}\">{defaults}{style}</w:styles>");
        }
        return stream.ToArray();
    }
    private static TextDocument Read(byte[] bytes) => DocxReader.Read(new MemoryStream(bytes));
    private static byte[] Write(TextDocument document) { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static XDocument Xml(byte[] bytes, string path) { using var archive = new ZipArchive(new MemoryStream(bytes)); using var stream = archive.GetEntry(path)!.Open(); return XDocument.Load(stream); }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
