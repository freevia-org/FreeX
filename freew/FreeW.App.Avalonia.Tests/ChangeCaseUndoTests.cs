using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ChangeCaseUndoTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PartialMultiParagraphSelectionIsOneUndoableChange(bool reverse)
    {
        var document = MakeDocument("alpha", "beta", "gamma");
        var view = new DocumentView();
        view.LoadDocument(document);
        if (reverse) view.SetSelectionRangePublic(2, 3, 0, 2);
        else view.SetSelectionRangePublic(0, 2, 2, 3);

        view.ChangeSelectionCase(CaseKind.Upper);
        AssertTexts(document, "alPHA", "BETA", "GAMma");
        view.Undo();
        AssertTexts(document, "alpha", "beta", "gamma");
        Assert.False(view.CanUndo);
        view.Redo();
        AssertTexts(document, "alPHA", "BETA", "GAMma");
    }

    [Fact]
    public void UnchangedSelectionPreservesRedo()
    {
        var document = MakeDocument("UPPER", "lower");
        var view = new DocumentView();
        view.LoadDocument(document);
        view.SetSelectionRangePublic(1, 0, 1, 5);
        view.ChangeSelectionCase(CaseKind.Upper);
        view.Undo();
        Assert.True(view.CanRedo);

        view.SetSelectionRangePublic(0, 0, 0, 5);
        view.ChangeSelectionCase(CaseKind.Upper);
        Assert.True(view.CanRedo);
        Assert.False(view.CanUndo);
        view.Redo();
        AssertTexts(document, "UPPER", "LOWER");
    }

    [Fact]
    public void CollapsedCaretLeavesTextAndRedoHistoryUnchanged()
    {
        var document = MakeDocument("alpha", "beta");
        var view = new DocumentView();
        view.LoadDocument(document);
        view.SetSelectionRangePublic(1, 0, 1, 4);
        view.ChangeSelectionCase(CaseKind.Upper);
        view.Undo();
        Assert.True(view.CanRedo);

        view.SetSelectionRangePublic(0, 2, 0, 2);
        view.ChangeSelectionCase(CaseKind.Upper);
        AssertTexts(document, "alpha", "beta");
        Assert.True(view.CanRedo);
        Assert.False(view.CanUndo);
        view.Redo();
        AssertTexts(document, "alpha", "BETA");
    }

    [Fact]
    public void LockedSelectionIsUnchanged()
    {
        var document = MakeDocument("alpha", "beta");
        var view = new DocumentView();
        view.LoadDocument(document);
        view.SelectAll();
        view.SetProtection(ProtectionMode.CommentsOnly);
        view.ChangeSelectionCase(CaseKind.Upper);
        AssertTexts(document, "alpha", "beta");
    }

    private static TextDocument MakeDocument(params string[] texts)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        foreach (var text in texts)
            document.Blocks.Add(new Paragraph(text));
        return document;
    }

    private static void AssertTexts(TextDocument document, params string[] expected) =>
        Assert.Equal(expected, document.Blocks.OfType<Paragraph>().Select(p => p.PlainText));
}
