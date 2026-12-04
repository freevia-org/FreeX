using System.Text.Json;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class NestedParagraphFormattingCoordinatorTests
{
    [Theory]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("footer")]
    public void TypedPolicyUsesTheNestedSourceAndRetainsRedoAcrossNoOpAndStaleRefusal(string surface)
    {
        var document = new TextDocument(); var body = new Paragraph("body trap"); document.Blocks.Add(body);
        var source = new Paragraph { MarkFormatting = RunFormatting.Default with { FontSizePt = 9 } };
        source.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        source.Runs.Add(new Run("literal", RunFormatting.Default with { Italic = true }));
        ParagraphFormattingTarget target; object owner;
        if (surface == "cell")
        {
            var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(source); document.Blocks.Add(table); owner = table;
            target = ParagraphFormattingTarget.ForCell(document, 1, 0, 0, 0, source);
        }
        else
        {
            var story = new HeaderFooter { Paragraphs = { source } }; owner = story;
            if (surface == "header") document.Header = story; else document.Footer = story;
            target = ParagraphFormattingTarget.ForHeaderFooter(document, 0, true, surface == "header" ? 0 : 1, 0, source);
        }
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var before = source.Formatting; var bodyBefore = JsonSerializer.Serialize(body);
        var raw = JsonSerializer.Serialize(source.Runs); var mark = source.MarkFormatting;
        session.Paragraphs.SetLineSpacingTargets([target], LineSpacingRule.Exact, 0).Should().BeTrue();
        var expected = before with { LineRule = LineSpacingRule.Exact, LineHeightPt = 1, LineSpacingIsSet = true };
        source.Formatting.Should().Be(expected);
        session.Commands.Undo().Should().BeTrue(); source.Formatting.Should().Be(before);
        session.FormatParagraphTargets([target], formatting => formatting).Should().BeFalse();
        session.Commands.CanUndo.Should().BeFalse(); session.Commands.CanRedo.Should().BeTrue();
        if (surface == "cell")
        {
            var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(source); document.Blocks[1] = table;
        }
        else
        {
            var story = new HeaderFooter { Paragraphs = { source } };
            if (surface == "header") document.Header = story; else document.Footer = story;
        }
        session.Paragraphs.ToggleKeepWithNextTargets([target]).Should().BeFalse();
        source.Formatting.Should().Be(before); session.Commands.CanUndo.Should().BeFalse(); session.Commands.CanRedo.Should().BeTrue();
        if (surface == "cell") document.Blocks[1] = (Table)owner;
        else if (surface == "header") document.Header = (HeaderFooter)owner; else document.Footer = (HeaderFooter)owner;
        session.Commands.Redo().Should().BeTrue(); source.Formatting.Should().Be(expected);
        JsonSerializer.Serialize(body).Should().Be(bodyBefore);
        JsonSerializer.Serialize(source.Runs).Should().Be(raw); source.MarkFormatting.Should().BeSameAs(mark);
    }
}
