using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ParagraphSpacingSelectionTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    public void FormattingAppliesToEverySelectedParagraphAndUndoesOnce(bool reverse, int command)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var first = new Paragraph("first") { Formatting = ParagraphFormatting.Default with { IndentRightPt = 8 } };
        var second = new Paragraph("second") { Formatting = ParagraphFormatting.Default with { IndentRightPt = 19 } };
        document.Blocks.Add(first);
        document.Blocks.Add(second);
        var originalFirst = first.Formatting;
        var originalSecond = second.Formatting;
        var view = new DocumentView();
        view.LoadDocument(document);
        if (reverse) view.SetSelectionRangePublic(1, 2, 0, 1);
        else view.SetSelectionRangePublic(0, 1, 1, 2);

        switch (command)
        {
            case 0: view.SetSpaceBefore(12); break;
            case 1: view.SetSpaceAfter(18); break;
            case 2: view.SetLineSpacing(LineSpacingRule.Exact, 24); break;
            case 3: view.SetIndents(leftPt: 15); break;
        }

        foreach (var paragraph in new[] { first, second })
        {
            var f = paragraph.Formatting;
            switch (command)
            {
                case 0: Assert.Equal(12, f.SpaceBeforePt); Assert.True(f.SpaceBeforeIsSet); Assert.False(f.BeforeAutoSpacing); break;
                case 1: Assert.Equal(18, f.SpaceAfterPt); Assert.True(f.SpaceAfterIsSet); Assert.False(f.AfterAutoSpacing); break;
                case 2: Assert.Equal(LineSpacingRule.Exact, f.LineRule); Assert.Equal(24, f.LineHeightPt); Assert.True(f.LineSpacingIsSet); break;
                case 3: Assert.Equal(15, f.IndentLeftPt); Assert.True(f.IndentLeftIsSet); break;
            }
        }
        Assert.Equal(8, first.Formatting.IndentRightPt);
        Assert.Equal(19, second.Formatting.IndentRightPt);
        view.Undo();
        Assert.Equal(originalFirst, first.Formatting);
        Assert.Equal(originalSecond, second.Formatting);
        Assert.False(view.CanUndo);
    }

    [Fact]
    public void LockedDocumentRejectsSpacingAndIndentCommands()
    {
        var document = TextDocument.CreateEmpty();
        var paragraph = (Paragraph)document.Blocks[0];
        var original = paragraph.Formatting;
        var view = new DocumentView();
        view.LoadDocument(document);
        view.SetProtection(ProtectionMode.CommentsOnly);
        view.SetSpaceBefore(12);
        view.SetSpaceAfter(18);
        view.SetLineSpacing(LineSpacingRule.Multiple, 2);
        view.SetIndents(leftPt: 15);
        Assert.Equal(original, paragraph.Formatting);
    }
}
