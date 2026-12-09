using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyBlockSelectionLifecycleTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WholeTableSelectionIsVisibleAndCarriesNativeRichClipboardContent(bool textApi) => Session.Dispatch(() =>
    {
        var source = Source(); var table = source.Blocks.Single();
        using var owner = new OpenDocumentEditingSession(source); var view = new DocumentView(); view.AttachDocument(owner);
        var window = Show(view);
        try
        {
            view.Focus().Should().BeTrue(); var initial = owner.GetCommittedState();
            CountSelectionFill(view).Should().Be(0);
            if (textApi) view.SelectAllText(); else view.SelectAll();
            view.HasSelection.Should().BeTrue(); view.HasBodyBlockSelection.Should().BeTrue();
            view.SelectedText.Should().Be("0:0\t0:1\n1:0\t1:1");
            CountSelectionFill(view).Should().BeGreaterThanOrEqualTo(4);
            var fragment = view.CaptureBodyBlockClipboardDocument(); fragment.Should().NotBeNull();
            fragment!.Blocks.Should().ContainSingle().Which.Should().BeOfType<Table>();
            fragment.Blocks[0].Should().NotBeSameAs(table);
            var content = FreeWClipboardApplicationWorkflow.CreateWriteContent(view.SelectedText, fragment, fragment);
            content.Should().NotBeNull(); content!.Text.Should().Be(view.SelectedText);
            var bytes = content.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat); bytes.Should().NotBeNullOrEmpty();
            using var input = new MemoryStream(bytes!); var fresh = DocxReader.Read(input);
            var copied = fresh.Blocks.OfType<Table>().Should().ContainSingle().Which;
            copied.ColumnWidthsPt.Should().Equal(96, 144);
            copied.Rows.SelectMany(row => row.Cells).Select(cell => cell.PlainText).Should().Equal("0:0", "0:1", "1:0", "1:1");
            var run = copied.Rows[0].Cells[0].Paragraphs.Single().Runs.Single(); run.StyleId.Should().Be("Marked");
            RunStyleCascade.Resolve(fresh, copied.Rows[0].Cells[0].Paragraphs[0], run).Underline.Should().BeTrue();
            source.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
            owner.GetCommittedState().Should().Be(initial); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    [Theory]
    [InlineData("cell-caret")]
    [InlineData("rebind")]
    [InlineData("header")]
    [InlineData("equal-block")]
    public Task MovingOrReplacingTheOwnerRetiresTheWholeBlockSelection(string role) => Session.Dispatch(() =>
    {
        var source = Source(); var table = source.Blocks.Single();
        using var owner = new OpenDocumentEditingSession(source); var view = new DocumentView(); view.AttachDocument(owner);
        using var other = new OpenDocumentEditingSession(Source()); var window = Show(view);
        try
        {
            view.Focus().Should().BeTrue(); view.SelectAll(); view.HasBodyBlockSelection.Should().BeTrue();
            var initial = owner.GetCommittedState();
            switch (role)
            {
                case "cell-caret": view.PlaceCaretInCell(0, 0, 0, 0, 1); break;
                case "rebind": view.AttachDocument(other); break;
                case "header": view.PlaceCaretInHeaderFooter(false); view.IsHeaderFooterCaretActive.Should().BeTrue(); break;
                case "equal-block": source.Blocks[0] = DocumentModelCloner.CloneBlock(table, RevisionClonePolicy.Preserve); break;
                default: throw new ArgumentOutOfRangeException(nameof(role));
            }
            view.HasBodyBlockSelection.Should().BeFalse(); view.CaptureBodyBlockClipboardDocument().Should().BeNull();
            view.CaptureQuickPartSelection().Status.Should().NotBe(QuickPartRichCaptureStatus.Captured);
            if (role == "header") { view.ExitHeaderFooterCaret(); view.HasBodyBlockSelection.Should().BeFalse(); }
            if (role != "equal-block")
            {
                source.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
                owner.GetCommittedState().Should().Be(initial);
            }
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    [Fact]
    public Task AnEmptySingleCellStillCopiesAsNativeStructuralContent() => Session.Dispatch(() =>
    {
        var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear(); var table = Table.Create(1, 1);
        source.Blocks.Add(table); using var owner = new OpenDocumentEditingSession(source);
        var view = new DocumentView(); view.AttachDocument(owner); var window = Show(view);
        try
        {
            view.Focus().Should().BeTrue(); var initial = owner.GetCommittedState(); view.SelectAll();
            view.HasSelection.Should().BeTrue(); view.SelectedText.Should().BeEmpty();
            var document = view.CaptureBodyBlockClipboardDocument(); document.Should().NotBeNull();
            var content = FreeWClipboardApplicationWorkflow.CreateWriteContent(view.SelectedText, document, document);
            content.Should().NotBeNull(); content!.Text.Should().BeEmpty();
            var bytes = content.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat); bytes.Should().NotBeNullOrEmpty();
            using var input = new MemoryStream(bytes!); var fresh = DocxReader.Read(input);
            fresh.Blocks.OfType<Table>().Should().ContainSingle().Which.Rows.Single().Cells.Single().PlainText.Should().BeEmpty();
            FreeWClipboardApplicationWorkflow.CreateWriteContent(string.Empty).Should().BeNull();
            source.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
            owner.GetCommittedState().Should().Be(initial); view.CanUndo.Should().BeFalse();
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    [Theory]
    [InlineData("cut-delete")]
    [InlineData("typing")]
    [InlineData("paste")]
    [InlineData("keys")]
    public Task UnsupportedStructuralEditsRefuseWithoutBorrowingATextCaret(string role) => Session.Dispatch(() =>
    {
        var source = Source(); var table = (Table)source.Blocks.Single();
        using var owner = new OpenDocumentEditingSession(source); var view = new DocumentView(); view.AttachDocument(owner);
        var window = Show(view);
        try
        {
            view.Focus().Should().BeTrue(); view.SelectAll();
            view.HasBodyBlockSelection.Should().BeTrue("the refusal probe requires an established structural selection");
            var initial = owner.GetCommittedState(); var text = view.SelectedText;
            switch (role)
            {
                case "cut-delete": view.TryDeleteSelection().Should().BeFalse(); break;
                case "typing":
                    view.InsertText("NO");
                    view.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "NO" });
                    break;
                case "paste":
                    view.PastePlainText("NO").Should().BeFalse(); view.PasteMergeFormatting("NO").Should().BeFalse();
                    break;
                case "keys":
                    view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Back });
                    view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete });
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(role));
            }
            view.HasBodyBlockSelection.Should().BeTrue(); view.SelectedText.Should().Be(text);
            source.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
            table.Rows.SelectMany(row => row.Cells).Select(cell => cell.PlainText).Should().Equal("0:0", "0:1", "1:0", "1:1");
            owner.GetCommittedState().Should().Be(initial); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    private static int CountSelectionFill(DocumentView view)
    {
        var group = new DrawingGroup(); using (var context = group.Open()) view.Render(context);
        int Count(Drawing drawing) => drawing is DrawingGroup nested ? nested.Children.Sum(Count)
            : drawing is GeometryDrawing { Geometry: { } geometry, Brush: ISolidColorBrush brush }
                && brush.Color == Color.FromArgb(0x66, 0x33, 0x99, 0xFF) && geometry.Bounds.Width > 0 && geometry.Bounds.Height > 0 ? 1 : 0;
        return Count(group);
    }
    private static TextDocument Source()
    {
        var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear(); source.Styles.Clear();
        source.Styles["Marked"] = new DocumentStyle { Id = "Marked", Name = "Marked", Type = StyleType.Character,
            Run = new RunFormatting { Underline = true } };
        var table = Table.Create(2, 2); table.ColumnWidthsPt.AddRange([96, 144]);
        for (var row = 0; row < 2; row++) for (var column = 0; column < 2; column++)
            table.Rows[row].Cells[column].Paragraphs[0].Runs.Add(new Run($"{row}:{column}", new RunFormatting { Bold = row == 0 })
                { StyleId = "Marked" });
        source.Blocks.Add(table); return source;
    }
    private static Window Show(DocumentView view)
    {
        var window = new Window { Width = 900, Height = 750, Content = view }; window.Show(); window.UpdateLayout();
        view.Measure(new Size(900, 750)); view.Arrange(new Rect(0, 0, 900, 750)); return window;
    }
}
