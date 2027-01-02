using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewSimpleFieldBoundaryTypingTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TypingAtDisplayedFieldBoundaryPreservesFieldAndHistory(bool mixed, bool after)
    {
        var (view, paragraph, field) = Create(mixed);
        var offset = (mixed ? 2 : 0) + (after ? 1 : 0);
        view.MoveCaretToBlockForTest(0, offset);

        view.InsertText("XY");

        var texts = paragraph.Runs.Select(run => run.Text).ToArray();
        texts.Should().Equal(mixed
            ? after ? ["ab", "cached-source", "XY", "cd"] : ["ab", "XY", "cached-source", "cd"]
            : after ? ["cached-source", "XY"] : ["XY", "cached-source"]);
        paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Should().BeSameAs(field);
        field.Text.Should().Be("cached-source");
        view.CaretPositionForTest.Should().Be((0, offset + 2));

        view.Undo();
        paragraph.Runs.Should().ContainSingle(run => run.FieldKind == RunFieldKind.PageNumber);
        paragraph.PlainText.Should().Be(mixed ? "abcached-sourcecd" : "cached-source");
        view.Redo();
        paragraph.Runs.Select(run => run.Text).Should().Equal(texts);
        paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Should().BeSameAs(field);
    }

    [Fact]
    public void TrackedTypingAtFieldBoundaryPreservesFieldAndCanUndo()
    {
        var (view, paragraph, field) = Create(true);
        view.ToggleTrackChanges();
        view.MoveCaretToBlockForTest(0, 3);

        view.InsertText("X");

        var inserted = paragraph.Runs.Single(run => run.Text == "X");
        inserted.Revision.Should().Be(RevisionKind.Inserted);
        paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Should().BeSameAs(field);
        view.Undo();
        paragraph.Runs.Should().NotContain(run => run.Text == "X");
        view.Redo();
        paragraph.Runs.Single(run => run.Text == "X").Revision.Should().Be(RevisionKind.Inserted);
    }

    [Fact]
    public void ReadOnlyProtectionPreventsBoundaryTyping()
    {
        var (view, paragraph, field) = Create(true);
        view.SetProtection(ProtectionMode.ReadOnly);
        view.MoveCaretToBlockForTest(0, 3);

        view.InsertText("X");

        paragraph.PlainText.Should().Be("abcached-sourcecd");
        paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Should().BeSameAs(field);
        view.CanUndo.Should().BeFalse();
    }

    private static (DocumentView View, Paragraph Paragraph, Run Field) Create(bool mixed)
    {
        var field = new Run("cached-source") { FieldKind = RunFieldKind.PageNumber };
        var paragraph = new Paragraph();
        if (mixed)
            paragraph.Runs.Add(new Run("ab"));
        paragraph.Runs.Add(field);
        if (mixed)
            paragraph.Runs.Add(new Run("cd"));
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(paragraph);
        var view = new DocumentView();
        view.LoadDocument(document);
        return (view, paragraph, field);
    }
}
