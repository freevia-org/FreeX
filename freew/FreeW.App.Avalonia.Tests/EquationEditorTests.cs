using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Ribbon;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class EquationEditorTests
{
    [Fact]
    public async Task Loading_another_document_closes_the_pending_editor()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var view = new DocumentView();
            view.LoadDocument(TextDocument.CreateEmpty());
            view.BeginNewEquation();
            view.IsEquationEditorOpen.Should().BeTrue();
            view.LoadDocument(TextDocument.CreateEmpty());
            view.IsEquationEditorOpen.Should().BeFalse();
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Equation_replaces_body_selection_in_one_undo()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("selected text"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));
            view.SelectAllText();
            var equation = EquationLinearFormat.Parse("x^2");
            view.InsertEquation(equation);
            EquationLocator.Find(doc, equation).Should().NotBeNull();
            ((Paragraph)doc.Blocks[0]).PlainText.Should().NotContain("selected text");
            view.Undo();
            ((Paragraph)doc.Blocks[0]).PlainText.Should().Be("selected text");
            EquationLocator.Find(doc, equation).Should().BeNull();
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Equation_does_not_replace_a_locked_selection()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("locked")
            {
                BlockContentControl = new BlockContentControl(BlockContentControlKind.RichText,
                    LockMode: ContentControlLockMode.ContentLocked)
            });
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));
            view.SelectAllText();
            var equation = EquationLinearFormat.Parse("x");
            view.InsertEquation(equation);
            ((Paragraph)doc.Blocks[0]).PlainText.Should().Be("locked");
            EquationLocator.Find(doc, equation).Should().BeNull();
            view.CanUndo.Should().BeFalse();
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Display_equation_inserts_at_caret_and_undoes_as_one_edit()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("before after"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));
            view.MoveCaretToBlockForTest(0, 7);
            var equation = EquationLinearFormat.Parse("x^2");
            equation.IsDisplayMath = true;
            view.InsertEquation(equation);
            doc.Blocks.Count.Should().Be(3);
            EquationLocator.Find(doc, equation)!.ParagraphIndex.Should().Be(1);
            ((Paragraph)doc.Blocks[0]).PlainText.Should().Be("before ");
            ((Paragraph)doc.Blocks[2]).PlainText.Should().Be("after");
            view.Undo();
            doc.Blocks.Count.Should().Be(1);
            ((Paragraph)doc.Blocks[0]).PlainText.Should().Be("before after");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Selection_conversion_and_undo_preserve_equation_identity()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var equation = EquationLinearFormat.Parse("x^2");
            var paragraph = new Paragraph("before ");
            paragraph.Runs.Add(Run.FromEquation(equation));
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));
            var context = new EquationRibbonContextSource(view);
            var bounds = view.EquationBoundsForTest(equation)!.Value;
            view.TrySelectEquation(bounds.Center, edit: false).Should().BeTrue();
            context.Current.IsActive(EquationRibbonContextSource.ContextKey).Should().BeTrue();
            var replacement = EquationLinearFormat.Parse("y^3");
            view.ReplaceEquation(equation, replacement);
            view.SelectedEquation().Should().BeSameAs(replacement);
            EquationLocator.Find(doc, replacement).Should().NotBeNull();
            view.Undo();
            EquationLocator.Find(doc, equation).Should().NotBeNull();
            view.SelectedEquation().Should().BeNull();
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Replacement_respects_locked_equation_content(bool blockLock)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var equation = EquationLinearFormat.Parse("x");
            var run = Run.FromEquation(equation);
            var paragraph = new Paragraph();
            paragraph.Runs.Add(run);
            if (blockLock)
                paragraph.BlockContentControl = new BlockContentControl(BlockContentControlKind.RichText,
                    LockMode: ContentControlLockMode.ContentLocked);
            else
                run.Control = new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.ReplaceEquation(equation, EquationLinearFormat.Parse("y"));
            EquationLocator.Find(doc, equation).Should().NotBeNull();
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Accept_uses_current_text_before_text_changed_is_dispatched()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var window = new EquationEditorWindow(EquationEditorSession.ForNew(), _ => new global::Avalonia.Controls.TextBlock());
            EquationEditorCommit? commit = null;
            window.Committed += value => commit = value;
            window.LinearTextBox.Text = "x+1";
            window.Accept();
            commit.Should().NotBeNull();
            commit!.Equation.LinearText.Should().Be("x+1");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Editor_inserts_template_and_commits_built_equation()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var session = EquationEditorSession.ForNew();
            var window = new EquationEditorWindow(session, _ => new global::Avalonia.Controls.TextBlock());
            EquationEditorCommit? commit = null;
            window.Committed += value => commit = value;
            window.InsertText("x^2");
            window.Accept();
            commit.Should().NotBeNull();
            commit!.Equation.Runs.Should().NotBeEmpty();
        });
        ran.Should().BeTrue();
    }
}
