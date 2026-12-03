using System.IO.Compression;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class FontDialogAdvancedZeroResetTests
{
    public enum Property { CharacterSpacing, Position }
    private const string StyleId = "ResetStyle";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(Property.CharacterSpacing, false)]
    [InlineData(Property.CharacterSpacing, true)]
    [InlineData(Property.Position, false)]
    [InlineData(Property.Position, true)]
    public Task ImportedOmissionAndExplicitZeroRemainDistinctOverAnInheritedTwo(Property property, bool explicitZero) =>
        Session.Dispatch(() =>
    {
        var package = ImportedPackage(property, explicitZero);
        SavedValue(package, property).Should().Be(explicitZero ? "0" : null);
        var document = Read(package);
        Value(document.Styles[StyleId].Run, property).Should().Be(2);
        var paragraph = OnlyParagraph(document);
        Value(paragraph.Runs.Single().Formatting, property).Should().Be(0);

        Effective(document, property).Should().Be(explicitZero ? 0 : 2,
            "an authored zero is a direct reset, while omission retains the style level");

        var saved = Write(document);
        SavedValue(saved, property).Should().Be(explicitZero ? "0" : null);
        var reopened = Read(saved);
        Value(reopened.Styles[StyleId].Run, property).Should().Be(2);
        Effective(reopened, property).Should().Be(explicitZero ? 0 : 2);
    }, CancellationToken.None);

    [Theory]
    [InlineData(Property.CharacterSpacing)]
    [InlineData(Property.Position)]
    public Task PublicFontAcceptanceAuthorsInheritedTwoToZeroAndKeepsUndoRedoAndDocx(Property property) =>
        Session.Dispatch(() => WithDialog(Document(property, inherited: true), (view, dialog, complete) =>
        {
            var before = OnlyParagraph(view.Document).Runs.Single().Formatting;
            Value(before, property).Should().Be(0); Effective(view.Document, property).Should().Be(2);
            Box(dialog, property).Text.Should().Be("2");
            Box(dialog, property).Text = "0";
            Accept(dialog); complete();

            Effective(view.Document, property).Should().Be(0, "accepted Normal/zero must override inherited two");
            var after = OnlyParagraph(view.Document).Runs.Single().Formatting;
            Value(after, property).Should().Be(0);
            Value(view.Document.Styles[StyleId].Run, property).Should().Be(2);
            after.FontFamily.Should().Be(before.FontFamily); after.FontSizePt.Should().Be(before.FontSizePt);
            after.NoProof.Should().Be(before.NoProof); after.TextEffects.Should().Be(before.TextEffects);
            view.CanUndo.Should().BeTrue(); view.Undo();
            OnlyParagraph(view.Document).Runs.Single().Formatting.Should().Be(before);
            Effective(view.Document, property).Should().Be(2); view.CanUndo.Should().BeFalse();
            view.Redo(); Effective(view.Document, property).Should().Be(0);
            OnlyParagraph(view.Document).Runs.Single().Formatting.Should().Be(after);
            var saved = Write(view.Document);
            SavedValue(saved, property).Should().Be("0");
            var reopened = Read(saved);
            Value(reopened.Styles[StyleId].Run, property).Should().Be(2);
            Effective(reopened, property).Should().Be(0);
        }), CancellationToken.None);

    [Theory]
    [InlineData(Property.CharacterSpacing)]
    [InlineData(Property.Position)]
    public Task CancelAndUnchangedAcceptancePreserveRawInheritanceAndHistory(Property property) =>
        Session.Dispatch(() =>
        {
            var document = Document(property, inherited: true);
            var before = OnlyParagraph(document).Runs.Single().Formatting;
            WithDialog(document, (view, dialog, complete) =>
            {
                Box(dialog, property).Text.Should().Be("2"); Box(dialog, property).Text = "0";
                ActionButton(dialog, cancel: true).RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
                complete();
                OnlyParagraph(view.Document).Runs.Single().Formatting.Should().Be(before);
                Effective(view.Document, property).Should().Be(2); view.CanUndo.Should().BeFalse();
            });
            WithDialog(document, (view, dialog, complete) =>
            {
                Box(dialog, property).Text.Should().Be("2"); Accept(dialog); complete();
                OnlyParagraph(view.Document).Runs.Single().Formatting.Should().Be(before);
                Effective(view.Document, property).Should().Be(2); view.CanUndo.Should().BeFalse();
                SavedValue(Write(view.Document), property).Should().BeNull();
            });
        }, CancellationToken.None);

    [Theory]
    [InlineData(Property.CharacterSpacing)]
    [InlineData(Property.Position)]
    public Task DirectTwoToZeroWithoutAnInheritedValueIsAPositiveControl(Property property) =>
        Session.Dispatch(() => WithDialog(Document(property, inherited: false), (view, dialog, complete) =>
        {
            Effective(view.Document, property).Should().Be(2);
            Box(dialog, property).Text.Should().Be("2"); Box(dialog, property).Text = "0";
            Accept(dialog); complete(); Effective(view.Document, property).Should().Be(0);
            view.CanUndo.Should().BeTrue(); view.Undo(); Effective(view.Document, property).Should().Be(2);
            view.CanUndo.Should().BeFalse(); view.Redo(); Effective(view.Document, property).Should().Be(0);
        }), CancellationToken.None);

    private static double Value(RunFormatting formatting, Property property) => property switch
    {
        Property.CharacterSpacing => formatting.CharacterSpacingPt,
        Property.Position => formatting.PositionPt,
        _ => throw new ArgumentOutOfRangeException(nameof(property)),
    };
    private static RunFormatting Set(RunFormatting formatting, Property property, double value) => property switch
    {
        Property.CharacterSpacing => formatting with { CharacterSpacingPt = value },
        Property.Position => formatting with { PositionPt = value },
        _ => throw new ArgumentOutOfRangeException(nameof(property)),
    };
    private static TextDocument Document(Property property, bool inherited)
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear(); document.Styles.Clear(); document.DefaultRun = RunFormatting.Default;
        document.Styles[StyleId] = new DocumentStyle
        {
            Id = StyleId, Name = "Reset style", Run = Set(RunFormatting.Default, property, inherited ? 2 : 0),
        };
        var paragraph = new Paragraph { StyleId = StyleId };
        var raw = DocumentEmbeddedFontTests.Formatting() with
        {
            NoProof = true,
            TextEffects = new RunTextEffects().WithContextualAlternates(false),
        };
        paragraph.Runs.Add(new Run("selected source", Set(raw, property, inherited ? 0 : 2)));
        document.Blocks.Add(paragraph); return document;
    }
    private static Paragraph OnlyParagraph(TextDocument document) => document.Blocks.OfType<Paragraph>().Single();
    private static double Effective(TextDocument document, Property property)
    {
        var paragraph = OnlyParagraph(document);
        return Value(DocumentRunFormattingResolver.Resolve(document, paragraph, paragraph.Runs.Single()), property);
    }
    private static TextBox Box(FontDialog dialog, Property property)
    {
        var field = property == Property.CharacterSpacing ? FontDialogFieldKind.CharacterSpacing : FontDialogFieldKind.Position;
        return dialog.GetLogicalDescendants().OfType<TextBox>()
            .Where(control => AutomationProperties.GetAutomationId(control) == FontDialogPlanner.Surface.Field(field).AutomationId)
            .Distinct<TextBox>(ReferenceEqualityComparer.Instance).Single();
    }
    private static Button ActionButton(FontDialog dialog, bool cancel) => dialog.GetLogicalDescendants().OfType<Button>()
        .Where(button => cancel ? button.IsCancel : button.IsDefault)
        .Distinct<Button>(ReferenceEqualityComparer.Instance).Single();
    private static void Accept(FontDialog dialog) => ActionButton(dialog, cancel: false)
        .RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    private static void WithDialog(TextDocument document, Action<DocumentView, FontDialog, Action> test)
    {
        using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        view.LoadDocument(document);
        var owner = new Window { Width = 816, Height = 1000, Content = view };
        FontDialog? dialog = null;
        try
        {
            owner.Show(); view.Measure(new global::Avalonia.Size(816, 1000));
            view.Arrange(new global::Avalonia.Rect(0, 0, 816, 1000)); view.SelectAll();
            var pending = FontDialog.ShowAndApplyAsync(owner, view);
            dialog = owner.OwnedWindows.OfType<FontDialog>().Single(); dialog.IsVisible.Should().BeTrue();
            dialog.GetLogicalDescendants().OfType<TabControl>().Distinct<TabControl>(ReferenceEqualityComparer.Instance)
                .Single().SelectedIndex = 1;
            dialog.UpdateLayout();
            test(view, dialog, () =>
            {
                Dispatcher.UIThread.RunJobs(); pending.IsCompletedSuccessfully.Should().BeTrue();
                pending.GetAwaiter().GetResult();
            });
        }
        finally
        {
            if (dialog?.IsVisible == true) dialog.Close(); owner.Close(); Dispatcher.UIThread.RunJobs();
        }
    }
    private static byte[] Write(TextDocument document)
    {
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray();
    }
    private static TextDocument Read(byte[] package)
    {
        using var stream = new MemoryStream(package, writable: false); return DocxReader.Read(stream);
    }
    private static string Element(Property property) => property == Property.CharacterSpacing ? "spacing" : "position";
    private static string? SavedValue(byte[] package, Property property)
    {
        using var stream = new MemoryStream(package, writable: false); using var zip = new ZipArchive(stream);
        using var part = zip.GetEntry("word/document.xml")!.Open();
        return XDocument.Load(part).Descendants(W + "r").Single().Element(W + "rPr")?
            .Element(W + Element(property))?.Attribute(W + "val")?.Value;
    }
    private static byte[] ImportedPackage(Property property, bool explicitZero)
    {
        var original = Write(Document(property, inherited: true));
        using var stream = new MemoryStream(); stream.Write(original); stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/document.xml")!; XDocument xml;
            using (var part = entry.Open()) xml = XDocument.Load(part);
            var run = xml.Descendants(W + "r").Single();
            var properties = run.Element(W + "rPr");
            if (properties is null) { properties = new XElement(W + "rPr"); run.AddFirst(properties); }
            properties.Elements(W + Element(property)).Remove();
            if (explicitZero) properties.Add(new XElement(W + Element(property), new XAttribute(W + "val", "0")));
            entry.Delete(); using var replacement = zip.CreateEntry("word/document.xml").Open(); xml.Save(replacement);
        }
        return stream.ToArray();
    }
}
