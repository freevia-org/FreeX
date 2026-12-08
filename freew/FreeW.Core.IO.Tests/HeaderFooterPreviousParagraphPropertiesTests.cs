using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

public sealed class HeaderFooterPreviousParagraphPropertiesTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string PriorStyle = "PriorSnapshot";
    private const string CurrentStyle = "CurrentSnapshot";
    private const string Author = "Snapshot reviewer";
    private const string Date = "2026-01-02T03:04:05Z";

    public static IEnumerable<object[]> SnapshotCases => new[]
    {
        "widow-on", "widow-off", "hyphen-on", "hyphen-off", "lines-on", "lines-off", "flow-on", "flow-off",
        "border", "border-off", "shading", "shading-nil", "tabs", "spacing-exact", "spacing-atleast",
        "spacing-automatic", "indents", "direction-outline-context",
    }.Select((family, index) => new object[] { family, index % 2 != 0 });

    [Theory]
    [MemberData(nameof(SnapshotCases))]
    public void ModeledPriorPropertiesSurvivePublicWriteFreshReadAndSelectiveHistory(string family, bool footer)
    {
        using var input = Fixture(family, footer);
        AssertSchemaValid(input);
        var expectedResolved = ReadOriginalPriorAsNormalParagraph(input, footer);
        var document = Read(input); var target = Target(document, footer);
        var revision = target.ParagraphFormatRevision.Should().NotBeNull().And.BeOfType<ParagraphFormatRevision>().Which;
        var previous = revision.PreviousParagraphFormatting;
        AssertFamily(previous, family); // Reader/model support is proved before the first writer oracle.
        revision.Author.Should().Be(Author); revision.DateXml.Should().Be(Date);
        revision.PreviousStyle!.StyleId.Should().Be(PriorStyle); target.StyleId.Should().Be(CurrentStyle);
        var source = Capture(document, footer);

        using var saved = Write(document);
        AssertSourceReferences(document, footer, source);
        var reopened = Read(saved); var actual = Target(reopened, footer);
        actual.StyleId.Should().Be(CurrentStyle);
        actual.ParagraphFormatRevision.Should().NotBeNull();
        actual.ParagraphFormatRevision!.Author.Should().Be(Author); actual.ParagraphFormatRevision.DateXml.Should().Be(Date);
        actual.ParagraphFormatRevision.PreviousStyle!.StyleId.Should().Be(PriorStyle);
        AssertFormatting(actual.ParagraphFormatRevision.PreviousParagraphFormatting, previous);
        ResolveRejectAndReplay(reopened, footer, expectedResolved);
        AssertSourceReferences(document, footer, source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectiveRejectRestoresTheWholeDecodedPriorBeforeAnySave(bool footer)
    {
        using var input = Fixture("all", footer);
        AssertSchemaValid(input); var expectedResolved = ReadOriginalPriorAsNormalParagraph(input, footer);
        var document = Read(input); var previous = Target(document, footer).ParagraphFormatRevision!.PreviousParagraphFormatting;
        AssertFamily(previous, "widow-on"); AssertFamily(previous, "hyphen-on"); AssertFamily(previous, "lines-on");
        AssertFamily(previous, "border"); AssertFamily(previous, "shading"); AssertFamily(previous, "tabs");
        AssertFamily(previous, "indents");
        ResolveRejectAndReplay(document, footer, expectedResolved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OppositeCurrentDirectionDoesNotRewritePriorLogicalAxesOrPriorStyle(bool previousRtl)
    {
        using var input = Fixture("logical", footer: previousRtl, previousRtl: previousRtl);
        AssertSchemaValid(input); var expectedResolved = ReadOriginalPriorAsNormalParagraph(input, previousRtl);
        var document = Read(input); var target = Target(document, previousRtl);
        var revision = target.ParagraphFormatRevision!; var previous = revision.PreviousParagraphFormatting;
        previous.LogicalIndents.Should().Be(new ParagraphLogicalIndents(18, 36, 42, 54));
        previous.RtlIsSet.Should().BeFalse("the previous snapshot inherits its captured style's direction");
        ParagraphStyleCascade.ResolveDirection(document, target).Should().Be(!previousRtl);
        foreach (var currentRtl in new[] { !previousRtl, previousRtl })
        {
            target.Formatting = target.Formatting with { Rtl = currentRtl, RtlIsSet = true };
            var source = Capture(document, previousRtl);
            using var saved = Write(document);
            AssertSourceReferences(document, previousRtl, source);
            var prior = PriorXml(saved, previousRtl);
            prior.Element(W + "bidi").Should().BeNull();
            var indent = prior.Element(W + "ind")!;
            foreach (var (name, value) in new[] { ("start", "360"), ("end", "720"), ("left", "840"), ("right", "1080") })
                ((string?)indent.Attribute(W + name)).Should().Be(value);
            ((string?)prior.Element(W + "pStyle")!.Attribute(W + "val")).Should().Be(PriorStyle);
            var fresh = Read(saved); var freshTarget = Target(fresh, previousRtl);
            AssertFormatting(freshTarget.ParagraphFormatRevision!.PreviousParagraphFormatting, previous);
            ResolveRejectAndReplay(fresh, previousRtl, expectedResolved);
            var commands = new DocumentCommandBus(new Context(fresh));
            var row = RevisionList.Enumerate(fresh).Should().ContainSingle(entry => entry.Target == RevisionEntryTarget.ParagraphProperties).Which;
            RevisionResolutionCoordinator.Reject(commands, fresh, row).Should().BeTrue();
            freshTarget.StyleId.Should().Be(PriorStyle);
            ParagraphStyleCascade.ResolveDirection(fresh, freshTarget).Should().Be(previousRtl);
            var projected = ParagraphStyleCascade.Resolve(fresh, freshTarget);
            projected.IndentLeftPt.Should().Be(previousRtl ? 36 : 18);
            projected.IndentRightPt.Should().Be(previousRtl ? 18 : 36);
        }
        target.ParagraphFormatRevision.Should().BeSameAs(revision); revision.PreviousParagraphFormatting.Should().BeSameAs(previous);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void CapturedAbsenceAndMalformedMissingPreviousPropertiesRemainDistinct(bool footer, bool missing)
    {
        using var input = Fixture(missing ? "missing" : "empty", footer);
        if (missing) AssertSchemaInvalid(input); else AssertSchemaValid(input);
        var document = Read(input); var target = Target(document, footer); var revision = target.ParagraphFormatRevision!;
        if (missing)
        {
            revision.PreviousStyle.Should().BeNull();
            revision.PreviousParagraphFormatting.Should().Be(ParagraphFormatting.Default);
        }
        else
        {
            revision.PreviousStyle.Should().NotBeNull(); revision.PreviousStyle!.StyleId.Should().BeNull();
        }
        var commands = new DocumentCommandBus(new Context(document));
        var row = RevisionList.Enumerate(document).Should().ContainSingle(entry => entry.Target == RevisionEntryTarget.ParagraphProperties).Which;
        var runs = target.Runs.ToArray(); var current = target.Formatting;
        RevisionResolutionCoordinator.Reject(commands, document, row).Should().BeTrue();
        target.StyleId.Should().Be(missing ? CurrentStyle : null); target.ParagraphFormatRevision.Should().BeNull(); target.Runs.Should().Equal(runs);
        commands.Undo().Should().BeTrue(); target.ParagraphFormatRevision.Should().BeSameAs(revision);
        target.Formatting.Should().BeSameAs(current); target.StyleId.Should().Be(CurrentStyle);
        if (missing)
        {
            // Invalid required-child absence is preserved as source, not manufactured into a
            // new captured-empty snapshot by claiming a lossless modeled save.
            AssertOpaqueSaveKeepsPart(input, footer);
        }
        else
        {
            using var saved = Write(document); var fresh = Read(saved);
            Target(fresh, footer).ParagraphFormatRevision!.PreviousStyle.Should().NotBeNull();
            Target(fresh, footer).ParagraphFormatRevision!.PreviousStyle!.StyleId.Should().BeNull();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidPreviousParagraphMarkPropertiesStayAnOpaqueSourceContrast(bool footer)
    {
        using var input = Fixture("prior-mark", footer);
        // CT_PPrChange requires previous CT_PPrBase; previous rPr is not a legal child.
        // This is a malformed-source preservation control, not a Word editing requirement.
        AssertSchemaInvalid(input); PriorXml(input, footer).Element(W + "rPr").Should().NotBeNull();
        AssertOpaqueSaveKeepsPart(input, footer);
    }

    private static void ResolveRejectAndReplay(TextDocument document, bool footer, NormalRoleExpectation expectedResolved)
    {
        var target = Target(document, footer); var source = Capture(document, footer);
        var previous = source.Revision.PreviousParagraphFormatting; var priorStyle = source.Revision.PreviousStyle!.StyleId;
        var commands = new DocumentCommandBus(new Context(document)); var changed = 0; commands.Changed += () => changed++;
        var row = RevisionList.Enumerate(document).Should().ContainSingle(entry => entry.Target == RevisionEntryTarget.ParagraphProperties).Which;
        row.Paragraph.Should().BeSameAs(target); RevisionResolutionCoordinator.Reject(commands, document, row).Should().BeTrue();
        target.Formatting.Should().BeSameAs(previous); target.StyleId.Should().Be(priorStyle); target.ParagraphFormatRevision.Should().BeNull();
        AssertGraphReferences(document, footer, source); commands.CanUndo.Should().BeTrue();
        commands.Undo().Should().BeTrue(); AssertSourceReferences(document, footer, source); commands.CanRedo.Should().BeTrue();
        commands.Redo().Should().BeTrue(); target.Formatting.Should().BeSameAs(previous);
        target.StyleId.Should().Be(priorStyle); target.ParagraphFormatRevision.Should().BeNull(); changed.Should().Be(3);
        AssertGraphReferences(document, footer, source);
        expectedResolved.StyleId.Should().Be(priorStyle);
        using var saved = Write(document); var fresh = Read(saved); var resolved = Target(fresh, footer);
        resolved.ParagraphFormatRevision.Should().BeNull(); resolved.StyleId.Should().Be(expectedResolved.StyleId);
        // A normal paragraph is read with document defaults; the nested previous-pPr parser has
        // no such context. Derive ALL expected normal-role fields from the original source XML,
        // never from this writer's output and never by ignoring an unused line-spacing axis.
        AssertFormatting(resolved.Formatting, expectedResolved.Formatting);
        ParagraphStyleCascade.ResolveDirection(fresh, resolved).Should().Be(expectedResolved.EffectiveRtl);
        changed.Should().Be(3);
        // Return to the accepted pending source for caller checks, using actual history.
        commands.Undo().Should().BeTrue(); AssertSourceReferences(document, footer, source); changed.Should().Be(4);
    }

    private static void AssertFormatting(ParagraphFormatting actual, ParagraphFormatting expected)
    {
        actual.TabStops.Should().Equal(expected.TabStops);
        var differences = typeof(ParagraphFormatting).GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.CanRead && property.GetIndexParameters().Length == 0)
            .Select(property => (property.Name, Actual: property.GetValue(actual), Expected: property.GetValue(expected)))
            .Where(value => value.Name == nameof(ParagraphFormatting.TabStops)
                ? !actual.TabStops.SequenceEqual(expected.TabStops) : !Equals(value.Actual, value.Expected))
            .Select(value => $"{value.Name}: actual={JsonSerializer.Serialize(value.Actual)}; expected={JsonSerializer.Serialize(value.Expected)}")
            .ToArray();
        var diagnostic = string.Join(" | ", differences)
            + $" | neutral source annotations: actualLine={JsonSerializer.Serialize(actual.InheritedLineSpacing)}; expectedLine={JsonSerializer.Serialize(expected.InheritedLineSpacing)}"
            + $"; actualParagraph={JsonSerializer.Serialize(actual.InheritedParagraphSpacing)}; expectedParagraph={JsonSerializer.Serialize(expected.InheritedParagraphSpacing)}";
        (ComparableDecorationXml(actual) with { TabStops = expected.TabStops }).Should().Be(ComparableDecorationXml(expected),
            "all modeled scalar, presence, source and decoration fields must survive; tab list identity alone is not data. Property differences: {0}", diagnostic);
    }

    private sealed record NormalRoleExpectation(ParagraphFormatting Formatting, string? StyleId, bool EffectiveRtl);
    private static NormalRoleExpectation ReadOriginalPriorAsNormalParagraph(Stream original, bool footer)
    {
        original.Position = 0; using var promoted = new MemoryStream(); original.CopyTo(promoted); promoted.Position = 0;
        using (var zip = new ZipArchive(promoted, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry(Part(footer))!; XElement root;
            using (var source = entry.Open()) root = XDocument.Load(source).Root!;
            var current = root.Elements(W + "p").First().Element(W + "pPr")!;
            var previous = current.Element(W + "pPrChange")!.Elements(W + "pPr").Should().ContainSingle().Which;
            current.ReplaceWith(new XElement(previous));
            entry.Delete(); using var output = zip.CreateEntry(Part(footer)).Open(); new XDocument(root).Save(output);
        }
        var expectedDocument = Read(promoted); var target = Target(expectedDocument, footer);
        target.ParagraphFormatRevision.Should().BeNull();
        return new(target.Formatting, target.StyleId, ParagraphStyleCascade.ResolveDirection(expectedDocument, target));
    }

    private static ParagraphFormatting ComparableDecorationXml(ParagraphFormatting formatting)
    {
        ParagraphBorderStroke? Edge(ParagraphBorderStroke? edge) => edge is null ? null : edge with { SourceXml = SemanticXml(edge.SourceXml) };
        var border = formatting.BorderDefinition;
        return formatting with
        {
            BorderDefinition = border is null ? null : border with { SourceXml = SemanticXml(border.SourceXml),
                Edges = new(Edge(border.Edges.Top), Edge(border.Edges.Left), Edge(border.Edges.Bottom),
                    Edge(border.Edges.Right), Edge(border.Edges.Between), Edge(border.Edges.Bar)) },
            Shading = formatting.Shading is not { } shading ? null : shading with { SourceXml = SemanticXml(shading.SourceXml) },
        };
    }

    private static string? SemanticXml(string? source)
    {
        if (source is null) return null;
        var result = new StringBuilder(); Element(XElement.Parse(source, LoadOptions.PreserveWhitespace)); return result.ToString();
        void Token(string kind, string value) => result.Append(kind).Append(value.Length).Append(':').Append(value);
        void Element(XElement element)
        {
            Token("E", element.Name.NamespaceName); Token("L", element.Name.LocalName);
            // Retain every nonredundant binding as well: unknown QName-valued payload must not
            // compare equal after a namespace rebinding. Repeated child declarations are syntax.
            foreach (var attribute in element.Attributes().Where(attribute => attribute.IsNamespaceDeclaration)
                .OrderBy(attribute => attribute.Name.ToString(), StringComparer.Ordinal))
            {
                var prefix = attribute.Name.LocalName == "xmlns" ? "" : attribute.Name.LocalName;
                var inherited = prefix.Length == 0 ? element.Parent?.GetDefaultNamespace() : element.Parent?.GetNamespaceOfPrefix(prefix);
                if (inherited?.NamespaceName == attribute.Value) continue;
                Token("N", prefix); Token("U", attribute.Value);
            }
            foreach (var attribute in element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration)
                .OrderBy(attribute => attribute.Name.NamespaceName, StringComparer.Ordinal).ThenBy(attribute => attribute.Name.LocalName, StringComparer.Ordinal))
            {
                Token("A", attribute.Name.NamespaceName); Token("L", attribute.Name.LocalName); Token("V", attribute.Value);
            }
            var preserveSpace = element.AncestorsAndSelf().Select(parent => (string?)parent.Attribute(XNamespace.Xml + "space"))
                .FirstOrDefault(value => value is not null) == "preserve";
            foreach (var node in element.Nodes())
            {
                if (node is XElement child) Element(child);
                else if (node is XText text)
                {
                    // Only this known element-only decoration container has ignorable indentation.
                    // Unknown payload/leaf whitespace and xml:space=preserve remain exact.
                    if (element.Name == W + "pBdr" && !preserveSpace && string.IsNullOrWhiteSpace(text.Value)) continue;
                    Token("T", text.Value);
                }
                else if (node is XComment comment) Token("C", comment.Value);
                else if (node is XProcessingInstruction instruction) { Token("P", instruction.Target); Token("D", instruction.Data); }
                else Token("O", node.ToString(SaveOptions.DisableFormatting));
            }
            Token("Z", "");
        }
    }

    private static void AssertFamily(ParagraphFormatting value, string family)
    {
        switch (family)
        {
            case "widow-on": case "widow-off": value.WidowControl.Should().Be(family.EndsWith("on")); value.WidowControlIsSet.Should().BeTrue(); break;
            case "hyphen-on": case "hyphen-off": value.SuppressAutoHyphens.Should().Be(family.EndsWith("on")); value.SuppressAutoHyphensIsSet.Should().BeTrue(); break;
            case "lines-on": case "lines-off": value.SuppressLineNumbers.Should().Be(family.EndsWith("on")); value.SuppressLineNumbersIsSet.Should().BeTrue(); break;
            case "flow-on": case "flow-off":
                var enabled = family.EndsWith("on"); value.KeepWithNext.Should().Be(enabled); value.KeepLinesTogether.Should().Be(enabled);
                value.PageBreakBefore.Should().Be(enabled); value.KeepWithNextIsSet.Should().BeTrue();
                value.KeepLinesTogetherIsSet.Should().BeTrue(); value.PageBreakBeforeIsSet.Should().BeTrue(); break;
            case "border":
                value.BorderDefinition.Should().NotBeNull(); value.BorderDefinition!.Edges.Top!.WidthPt.Should().Be(1.5);
                value.BorderDefinition.Edges.Top.SpacePt.Should().Be(3); value.BorderDefinition.Edges.Top.Shadow.Should().BeTrue();
                value.BorderDefinition.Edges.Top.Frame.Should().BeFalse(); value.BorderDefinition.Edges.Top.Color!.LiteralToken.Should().Be("123456");
                value.BorderDefinition.Edges.Bottom!.Color!.Theme!.ThemeToken.Should().Be("accent1");
                value.BorderDefinition.Edges.Left!.StyleToken.Should().Be("nil"); value.BorderDefinition.Edges.Right!.StyleToken.Should().Be("none");
                value.BorderDefinition.Edges.Between.Should().NotBeNull(); value.BorderDefinition.Edges.Bar.Should().NotBeNull(); break;
            case "border-off": value.Border.Should().BeNull(); value.BorderDefinition.Should().NotBeNull(); value.BorderDefinition!.Edges.Values.Should().OnlyContain(edge => !edge.IsVisible); break;
            case "shading":
                value.Shading.Should().NotBeNull(); value.Shading!.PatternToken.Should().Be("pct25");
                value.Shading.Foreground!.LiteralToken.Should().Be("auto"); value.Shading.Background!.Theme!.ThemeToken.Should().Be("accent2");
                value.Shading.Background.Theme.TintHex.Should().Be("80"); value.Shading.SourceXml.Should().NotBeNullOrEmpty(); break;
            case "shading-nil": value.Shading.Should().NotBeNull(); value.Shading!.IsNil.Should().BeTrue(); break;
            case "tabs": value.TabStops.Should().Equal(new TabStop(18, TabStopAlignment.Left, TabLeader.Dots),
                new TabStop(36, TabStopAlignment.Center, TabLeader.Dashes), new TabStop(54, TabStopAlignment.Right, TabLeader.Underline),
                new TabStop(72, TabStopAlignment.Decimal), new TabStop(90, IsClear: true)); break;
            case "spacing-exact": case "spacing-atleast":
                value.LineRule.Should().Be(family == "spacing-exact" ? LineSpacingRule.Exact : LineSpacingRule.AtLeast);
                value.LineHeightPt.Should().Be(18); value.LineSpacingIsSet.Should().BeTrue(); value.SpaceBeforePt.Should().Be(0);
                value.SpaceAfterPt.Should().Be(12); value.SpaceBeforeIsSet.Should().BeTrue(); value.SpaceAfterIsSet.Should().BeTrue(); break;
            case "spacing-automatic": value.BeforeAutoSpacing.Should().BeTrue(); value.AfterAutoSpacing.Should().BeFalse();
                value.SpaceBeforePt.Should().Be(14); value.SpaceAfterPt.Should().Be(12); value.LineSpacing.Should().Be(1.5); break;
            case "indents": value.IndentLeftPt.Should().Be(36); value.IndentRightPt.Should().Be(18); value.FirstLineIndentPt.Should().Be(-9);
                value.IndentLeftIsSet.Should().BeTrue(); value.IndentRightIsSet.Should().BeTrue(); value.FirstLineIndentIsSet.Should().BeTrue(); break;
            case "direction-outline-context": value.Rtl.Should().BeTrue(); value.RtlIsSet.Should().BeTrue(); value.OutlineLevel.Should().Be(2);
                value.ContextualSpacing.Should().BeFalse(); value.Alignment.Should().Be(TextAlignment.Left); value.AlignmentIsSet.Should().BeTrue(); break;
            default: throw new ArgumentOutOfRangeException(nameof(family));
        }
    }

    private static XElement Previous(string family)
    {
        if (family == "empty") return new XElement(W + "pPr");
        var parts = new List<string> { "<w:spacing w:before='120' w:after='240' w:line='360' w:lineRule='auto'/>" };
        foreach (var item in family == "all" ? new[] { "widow-on", "hyphen-on", "lines-on", "flow-on", "border", "shading", "tabs", "indents" } : new[] { family })
        {
            var on = item.EndsWith("on") ? "1" : "0";
            parts.Add(item switch
            {
                "widow-on" or "widow-off" => $"<w:widowControl w:val='{on}'/>",
                "hyphen-on" or "hyphen-off" => $"<w:suppressAutoHyphens w:val='{on}'/>",
                "lines-on" or "lines-off" => $"<w:suppressLineNumbers w:val='{on}'/>",
                "flow-on" or "flow-off" => $"<w:keepNext w:val='{on}'/><w:keepLines w:val='{on}'/><w:pageBreakBefore w:val='{on}'/>",
                "border" => "<w:pBdr><w:top w:val='double' w:sz='12' w:space='3' w:shadow='1' w:frame='0' w:color='123456'/><w:left w:val='nil'/><w:bottom w:val='single' w:sz='8' w:themeColor='accent1' w:color='010203' w:themeTint='80'/><w:right w:val='none'/><w:between w:val='dotted' w:sz='8'/><w:bar w:val='thick' w:sz='16'/></w:pBdr>",
                "border-off" => "<w:pBdr><w:top w:val='nil'/><w:left w:val='none'/><w:bottom w:val='nil'/><w:right w:val='none'/></w:pBdr>",
                "shading" => "<w:shd w:val='pct25' w:color='auto' w:fill='112233' w:themeFill='accent2' w:themeFillTint='80'/>",
                "shading-nil" => "<w:shd w:val='nil'/>",
                "tabs" => "<w:tabs><w:tab w:val='left' w:pos='360' w:leader='dot'/><w:tab w:val='center' w:pos='720' w:leader='hyphen'/><w:tab w:val='right' w:pos='1080' w:leader='underscore'/><w:tab w:val='decimal' w:pos='1440'/><w:tab w:val='clear' w:pos='1800'/></w:tabs>",
                "spacing-exact" => "<w:spacing w:before='0' w:after='240' w:line='360' w:lineRule='exact'/>",
                "spacing-atleast" => "<w:spacing w:before='0' w:after='240' w:line='360' w:lineRule='atLeast'/>",
                "spacing-automatic" => "<w:spacing w:beforeAutospacing='1' w:afterAutospacing='0' w:after='240' w:line='360' w:lineRule='auto'/>",
                "indents" => "<w:ind w:left='720' w:right='360' w:hanging='180'/>",
                "logical" => "<w:ind w:start='360' w:end='720' w:left='840' w:right='1080'/>",
                "direction-outline-context" => "<w:bidi/><w:contextualSpacing w:val='0'/><w:jc w:val='left'/><w:outlineLvl w:val='2'/>",
                "prior-mark" => "<w:rPr><w:b/></w:rPr>",
                _ => throw new ArgumentOutOfRangeException(nameof(family)),
            });
        }
        var previous = XElement.Parse($"<w:pPr xmlns:w='{W}'><w:pStyle w:val='{PriorStyle}'/>{string.Concat(parts)}</w:pPr>");
        var order = new[] { "pStyle", "keepNext", "keepLines", "pageBreakBefore", "widowControl", "suppressLineNumbers", "pBdr", "shd", "tabs", "suppressAutoHyphens", "bidi", "spacing", "ind", "contextualSpacing", "jc", "outlineLvl", "rPr" };
        // A family overrides the common spacing once, rather than producing invalid duplicates.
        var children = previous.Elements().GroupBy(element => element.Name).Select(group => group.Last()).ToArray();
        previous.ReplaceNodes(children.OrderBy(element => Array.IndexOf(order, element.Name.LocalName)));
        return previous;
    }

    private static MemoryStream Fixture(string family, bool footer, bool previousRtl = false)
    {
        using var original = File.OpenRead(TestWorkspaceFileLocator.Find("freew", "FreeW.Core.IO.Tests", "Fixtures",
            "NativeHeaderFooterSdt", "unbound-richtext-six-slots.docx"));
        var output = new MemoryStream(); original.CopyTo(output); output.Position = 0;
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, leaveOpen: true))
        {
            Rewrite(Part(footer), root =>
            {
                var blocks = root.Element(W + "sdt")!.Element(W + "sdtContent")!.Elements().Select(element => new XElement(element)).ToArray();
                root.ReplaceNodes(blocks); var paragraph = root.Elements(W + "p").First();
                var change = new XElement(W + "pPrChange", new XAttribute(W + "id", "72"), new XAttribute(W + "author", Author), new XAttribute(W + "date", Date));
                if (family != "missing") change.Add(Previous(family));
                var current = new XElement(W + "pPr", new XElement(W + "pStyle", new XAttribute(W + "val", CurrentStyle)),
                    family == "logical" ? new XElement(W + "bidi", new XAttribute(W + "val", previousRtl ? "0" : "1")) : null,
                    new XElement(W + "spacing", new XAttribute(W + "before", "0"), new XAttribute(W + "after", "0"), new XAttribute(W + "line", "240"), new XAttribute(W + "lineRule", "auto")),
                    new XElement(W + "jc", new XAttribute(W + "val", "right")), change);
                paragraph.Element(W + "pPr")!.ReplaceWith(current);
            });
            Rewrite("word/styles.xml", root =>
            {
                foreach (var (id, rtl) in new[] { (PriorStyle, previousRtl), (CurrentStyle, !previousRtl) })
                    root.Add(new XElement(W + "style", new XAttribute(W + "type", "paragraph"), new XAttribute(W + "styleId", id),
                        new XElement(W + "name", new XAttribute(W + "val", id)), new XElement(W + "pPr", new XElement(W + "bidi", new XAttribute(W + "val", rtl ? "1" : "0")))));
            });
            void Rewrite(string name, Action<XElement> change)
            {
                var entry = zip.GetEntry(name)!; XElement root;
                using (var stream = entry.Open()) root = XDocument.Load(stream).Root!;
                change(root); entry.Delete(); using var target = zip.CreateEntry(name).Open(); new XDocument(root).Save(target);
            }
        }
        output.Position = 0; return output;
    }

    private sealed record SourceReferences(HeaderFooter Story, Paragraph Target, ParagraphFormatting Current,
        ParagraphFormatRevision Revision, Block[] Roots, Paragraph[] Paragraphs, Run[] Runs, Block[] Body);
    private static SourceReferences Capture(TextDocument document, bool footer)
    {
        var story = Story(document, footer); var target = Target(document, footer);
        return new(story, target, target.Formatting, target.ParagraphFormatRevision!, story.OrderedBlocks!.ToArray(),
            story.Paragraphs.ToArray(), target.Runs.ToArray(), document.Blocks.ToArray());
    }
    private static void AssertGraphReferences(TextDocument document, bool footer, SourceReferences before)
    {
        Story(document, footer).Should().BeSameAs(before.Story); Target(document, footer).Should().BeSameAs(before.Target);
        before.Story.OrderedBlocks.Should().Equal(before.Roots); before.Story.Paragraphs.Should().Equal(before.Paragraphs);
        before.Target.Runs.Should().Equal(before.Runs); document.Blocks.Should().Equal(before.Body);
    }
    private static void AssertSourceReferences(TextDocument document, bool footer, SourceReferences before)
    {
        AssertGraphReferences(document, footer, before); before.Target.Formatting.Should().BeSameAs(before.Current);
        before.Target.ParagraphFormatRevision.Should().BeSameAs(before.Revision); before.Target.StyleId.Should().Be(CurrentStyle);
    }
    private static TextDocument Read(Stream source)
    { source.Position = 0; return DocxFileAdapter.Docx(HeaderFooterImportMode.StrictOrdered).Load(source); }
    private static MemoryStream Write(TextDocument document)
    { var stream = new MemoryStream(); DocxFileAdapter.Docx().Save(document, stream); stream.Position = 0; return stream; }
    private static HeaderFooter Story(TextDocument document, bool footer) =>
        (footer ? document.Sections[0].HeadersFooters.Footer : document.Sections[0].HeadersFooters.Header)!;
    private static Paragraph Target(TextDocument document, bool footer) => Story(document, footer).Paragraphs[0];
    private static string Part(bool footer) => footer ? "word/footer1.xml" : "word/header1.xml";
    private static XElement PriorXml(Stream source, bool footer) =>
        XDocument.Load(new MemoryStream(Entry(source, Part(footer)), writable: false)).Descendants(W + "pPrChange").Single().Element(W + "pPr")!;
    private static byte[] Entry(Stream source, string name)
    {
        source.Position = 0; using var zip = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        using var input = zip.GetEntry(name)!.Open(); using var bytes = new MemoryStream(); input.CopyTo(bytes); return bytes.ToArray();
    }
    private static void AssertSchemaValid(Stream input)
    {
        input.Position = 0; using var package = WordprocessingDocument.Open(input, false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error => error.Description).Should().BeEmpty();
        package.PackageProperties.Creator.Should().BeNullOrEmpty(); package.PackageProperties.LastModifiedBy.Should().BeNullOrEmpty();
    }
    private static void AssertSchemaInvalid(Stream input)
    { input.Position = 0; using var package = WordprocessingDocument.Open(input, false); new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Should().NotBeEmpty(); }
    private static void AssertOpaqueSaveKeepsPart(Stream input, bool footer)
    {
        var original = Entry(input, Part(footer)); input.Position = 0;
        var preserving = DocxFileAdapter.Docx(HeaderFooterImportMode.SupportedOrderedOrPreserveSource); var document = preserving.Load(input);
        var story = Story(document, footer); story.IsReadOnly.Should().BeTrue(); story.Paragraphs.Should().BeEmpty();
        document.Blocks.Add(new Paragraph("Owned body change")); using var saved = new MemoryStream(); preserving.Save(document, saved);
        Entry(saved, Part(footer)).Should().Equal(original);
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
