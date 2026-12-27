using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

/// <summary>
/// Character decoration follows the selected character span. At a collapsed body caret,
/// the model-only WPF fallback decorates the current paragraph.
/// </summary>
public sealed class CharacterFormattingParityTests
{
    private static TextDocument DocumentWithRuns()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();

        var first = new Paragraph();
        first.Runs.Add(new Run("first"));
        first.Runs.Add(new Run(" paragraph", RunFormatting.Default with { Bold = true }));
        document.Blocks.Add(first);

        var second = new Paragraph();
        second.Runs.Add(new Run("second"));
        second.Runs.Add(new Run(" paragraph", RunFormatting.Default with { Italic = true }));
        document.Blocks.Add(second);
        return document;
    }

    [Fact]
    public void Character_border_formats_only_the_selected_text_across_mixed_runs()
    {
        var view = new DocumentView();
        view.LoadDocument(DocumentWithRuns());
        view.SetSelectionRangePublic(0, 2, 1, 3);

        view.SetCharacterBorder(new ParagraphBorder("#0070C0", 1.5));

        var paragraphs = view.Document.Blocks.OfType<Paragraph>().ToArray();
        Assert.Equal("fi", paragraphs[0].Runs.First().Text);
        Assert.Null(paragraphs[0].Runs.First().Formatting.CharacterBorder);
        Assert.All(paragraphs[0].Runs.Skip(1), run => Assert.Equal("#0070C0", run.Formatting.CharacterBorder?.ColorHex));
        Assert.Equal("sec", paragraphs[1].Runs.First().Text);
        Assert.Equal("#0070C0", paragraphs[1].Runs.First().Formatting.CharacterBorder?.ColorHex);
        Assert.All(paragraphs[1].Runs.Skip(1), run => Assert.Null(run.Formatting.CharacterBorder));
        Assert.True(paragraphs[0].Runs.Last().Formatting.Bold);
        Assert.True(paragraphs[1].Runs.Last().Formatting.Italic);
        view.Undo();
        Assert.All(view.Document.Blocks.OfType<Paragraph>().SelectMany(p => p.Runs),
            run => Assert.Null(run.Formatting.CharacterBorder));
        Assert.False(view.CanUndo);
        view.Redo();
        Assert.Equal("#0070C0", paragraphs[0].Runs.Last().Formatting.CharacterBorder?.ColorHex);
    }

    [Fact]
    public void Character_shading_at_collapsed_caret_formats_the_whole_current_paragraph()
    {
        var view = new DocumentView();
        view.LoadDocument(DocumentWithRuns());
        view.MoveCaretToBlock(0, 2);

        view.SetCharacterShading("#FFF2CC", ShadingPattern.Solid);

        view.Document.Blocks.OfType<Paragraph>().First().Runs
            .All(run => run.Formatting.CharacterShadingHex == "#FFF2CC")
            .Should().BeTrue();
        view.Document.Blocks.OfType<Paragraph>().Skip(1).First().Runs
            .All(run => run.Formatting.CharacterShadingHex is null)
            .Should().BeTrue();
    }

    [Fact]
    public void Character_formatting_across_paragraphs_is_one_undoable_operation()
    {
        var view = new DocumentView();
        view.LoadDocument(DocumentWithRuns());
        view.SetSelectionRangePublic(0, 1, 1, 4);

        view.SetCharacterShading("#D9EAD3");
        view.CanUndo.Should().BeTrue();
        view.Undo();

        view.Document.Blocks.OfType<Paragraph>()
            .SelectMany(paragraph => paragraph.Runs)
            .All(run => run.Formatting.CharacterShadingHex is null)
            .Should().BeTrue();
    }
}
