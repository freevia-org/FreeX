using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.IO;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class FontDialogNumberDefaultResetTests(Xunit.Abstractions.ITestOutputHelper output)
{
    public enum Property { NumberForm, NumberSpacing }
    private const string StyleId = "NumberResetStyle";
    private const string Text = "0123456789";
    private static readonly Color Ink = Color.Parse("#602B80");
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(Property.NumberForm, false)]
    [InlineData(Property.NumberForm, true)]
    [InlineData(Property.NumberSpacing, false)]
    [InlineData(Property.NumberSpacing, true)]
    public Task ImportedDefaultAndOmissionRemainDistinctOverAnInheritedNumberChoice(Property property, bool explicitDefault) =>
        Session.Dispatch(() =>
        {
            var package = ImportedPackage(property, explicitDefault);
            SavedValue(package, property).Should().Be(explicitDefault ? "default" : null);
            var document = Read(package);
            var paragraph = OnlyParagraph(document);
            Choice(document.Styles[StyleId].Run, property).Should().Be(InheritedChoice(property));
            // No new model representation is assumed here: the actual public dialog display
            // must distinguish an authored font default from the inherited nondefault choice.
            Choice(Effective(document), property).Should().Be(explicitDefault ? 0 : InheritedChoice(property));
            var saved = Write(document);
            SavedValue(saved, property).Should().Be(explicitDefault ? "default" : null);
            Choice(Effective(Read(saved)), property).Should().Be(explicitDefault ? 0 : InheritedChoice(property));
            paragraph.Runs.Single().Text.Should().Be(Text);
        }, CancellationToken.None);

    [Theory]
    [InlineData(Property.NumberForm)]
    [InlineData(Property.NumberSpacing)]
    public Task PublicFontAcceptanceAuthorsInheritedChoiceToDefaultWithUndoRedoAndDocx(Property property) =>
        Session.Dispatch(() => WithDialog(Document(property), (view, dialog, complete) =>
        {
            var before = OnlyParagraph(view.Document).Runs.Single().Formatting;
            Choice(before, property).Should().Be(0);
            Choice(Effective(view.Document), property).Should().Be(InheritedChoice(property));
            Box(dialog, property).SelectedIndex.Should().Be(InheritedChoice(property));
            Box(dialog, property).SelectedIndex = 0;
            Accept(dialog); complete();
            Choice(Effective(view.Document), property).Should().Be(0,
                "the accepted font default must replace the inherited number choice");
            var after = OnlyParagraph(view.Document).Runs.Single().Formatting;
            Choice(view.Document.Styles[StyleId].Run, property).Should().Be(InheritedChoice(property));
            after.FontFamily.Should().Be(before.FontFamily); after.FontSizePt.Should().Be(before.FontSizePt);
            after.TextEffects.Should().Be(before.TextEffects); after.NoProof.Should().Be(before.NoProof);
            view.CanUndo.Should().BeTrue(); view.Undo();
            OnlyParagraph(view.Document).Runs.Single().Formatting.Should().Be(before);
            Choice(Effective(view.Document), property).Should().Be(InheritedChoice(property));
            view.CanUndo.Should().BeFalse(); view.Redo();
            OnlyParagraph(view.Document).Runs.Single().Formatting.Should().Be(after);
            Choice(Effective(view.Document), property).Should().Be(0);
            var saved = Write(view.Document);
            SavedValue(saved, property).Should().Be("default");
            Choice(Effective(Read(saved)), property).Should().Be(0);
        }), CancellationToken.None);

    [Theory]
    [InlineData(Property.NumberForm)]
    [InlineData(Property.NumberSpacing)]
    public Task CancelAndUnchangedAcceptancePreserveRawNumberInheritance(Property property) => Session.Dispatch(() =>
    {
        var document = Document(property);
        var before = OnlyParagraph(document).Runs.Single().Formatting;
        WithDialog(document, (view, dialog, complete) =>
        {
            Box(dialog, property).SelectedIndex.Should().Be(InheritedChoice(property));
            Box(dialog, property).SelectedIndex = 0;
            ActionButton(dialog, cancel: true).RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
            complete();
            OnlyParagraph(view.Document).Runs.Single().Formatting.Should().Be(before);
            Choice(Effective(view.Document), property).Should().Be(InheritedChoice(property));
            view.CanUndo.Should().BeFalse();
        });
        WithDialog(document, (view, dialog, complete) =>
        {
            Box(dialog, property).SelectedIndex.Should().Be(InheritedChoice(property));
            Accept(dialog); complete();
            OnlyParagraph(view.Document).Runs.Single().Formatting.Should().Be(before);
            Choice(Effective(view.Document), property).Should().Be(InheritedChoice(property));
            SavedValue(Write(view.Document), property).Should().BeNull();
            view.CanUndo.Should().BeFalse();
        });
    }, CancellationToken.None);

    [Theory]
    [InlineData(Property.NumberForm)]
    [InlineData(Property.NumberSpacing)]
    public Task ImportedDefaultPaintUsesFontDefaultInsteadOfInheritedNumberFeatures(Property property) => Session.Dispatch(() =>
    {
        var document = Read(ImportedPackage(property, explicitDefault: true));
        var paragraph = OnlyParagraph(document);
        var raw = paragraph.Runs.Single().Formatting;
        var bytes = DocumentEmbeddedFontTests.FontBytes(document, false).ToArray();
        using var view = new DocumentView(); view.LoadDocument(document);
        var observed = new Dictionary<GlyphRunDrawing, PaintedRun>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } glyph || node.Foreground is not ISolidColorBrush brush || brush.Color != Ink) return;
            glyph.GlyphTypeface.PlatformTypeface.TryGetStream(out var stream).Should().BeTrue();
            using (stream) using (var copy = new MemoryStream())
            {
                stream!.CopyTo(copy); copy.ToArray().Should().Equal(bytes);
                observed[node] = new(glyph.GlyphTypeface, glyph.FontRenderingEmSize,
                    glyph.Characters.Span.ToString(), glyph.GlyphInfos.ToArray());
            }
        }))
        {
            using var context = drawing.Open();
            context.DrawText(view.Build(Text, Effective(document)), new global::Avalonia.Point());
        }
        var captured = GlyphDrawings(drawing).Where(observed.ContainsKey).Select(node => observed[node]).ToArray();
        captured.Should().NotBeEmpty(); string.Concat(captured.Select(run => run.Text)).Should().Be(Text);
        var face = captured[0].Face; var em = captured[0].Em;
        captured.Should().OnlyContain(run => run.Em == em);
        var off = Shape(face, em, property, inherited: false);
        var on = Shape(face, em, property, inherited: true);
        off.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        on.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        output.WriteLine("Typed defaults: " + string.Join(";", off.Select(info => $"{info.GlyphIndex}:{info.GlyphAdvance:R}")));
        output.WriteLine("Typed inherited: " + string.Join(";", on.Select(info => $"{info.GlyphIndex}:{info.GlyphAdvance:R}")));
        output.WriteLine("Actual: " + string.Join(";", captured.SelectMany(run => run.Glyphs).Select(info => $"{info.GlyphIndex}:{info.GlyphAdvance:R}")));
        paragraph.Runs.Single().Formatting.Should().BeSameAs(raw); paragraph.Runs.Single().Text.Should().Be(Text);
        DocumentEmbeddedFontTests.FontBytes(document, false).Should().Equal(bytes);
        on.Select(info => (info.GlyphIndex, info.GlyphAdvance)).Should().NotEqual(
            off.Select(info => (info.GlyphIndex, info.GlyphAdvance)),
            "REFERENCE CONTROL: this exact face must provide a real inherited-number substitution or advance change");
        var actual = captured.SelectMany(run => run.Glyphs).ToArray();
        actual.Select(info => info.GlyphIndex).Should().Equal(off.Select(info => info.GlyphIndex));
        actual.Select(info => info.GlyphAdvance).Should().Equal(off.Select(info => info.GlyphAdvance));
    }, CancellationToken.None);

    [Theory]
    [InlineData(0, null)]
    [InlineData(3, "#FF0000")]
    public Task PublicExplicitColorChoiceReplacesTheCustomSeedAndRemainsUndoable(int index, string? expected) =>
        Session.Dispatch(() => WithDialog(Document(Property.NumberForm), (view, dialog, complete) =>
        {
            var before = OnlyParagraph(view.Document).Runs.Single().Formatting;
            before.ColorHex.Should().Be("#602B80");
            dialog.GetLogicalDescendants().OfType<TabControl>().Distinct<TabControl>(ReferenceEqualityComparer.Instance)
                .Single().SelectedIndex = 0;
            dialog.UpdateLayout();
            var color = dialog.GetLogicalDescendants().OfType<ComboBox>()
                .Where(control => AutomationProperties.GetAutomationId(control) == FontDialogPlanner.Surface.Field(FontDialogFieldKind.Color).AutomationId)
                .Distinct<ComboBox>(ReferenceEqualityComparer.Instance).Single();
            color.IsVisible.Should().BeTrue();
            color.SelectedIndex.Should().Be(FontDialogPlanner.ColorChoices.Count);
            color.Items.Should().HaveCount(FontDialogPlanner.ColorChoices.Count + 1);
            color.SelectedIndex = index; Accept(dialog); complete();
            var after = OnlyParagraph(view.Document).Runs.Single().Formatting;
            after.ColorHex.Should().Be(expected); after.TextEffects.Should().Be(before.TextEffects);
            after.NoProof.Should().Be(before.NoProof); after.NumberForm.Should().Be(before.NumberForm);
            after.NumberSpacing.Should().Be(before.NumberSpacing);
            view.CanUndo.Should().BeTrue(); view.Undo();
            OnlyParagraph(view.Document).Runs.Single().Formatting.Should().Be(before); view.CanUndo.Should().BeFalse();
            view.Redo(); OnlyParagraph(view.Document).Runs.Single().Formatting.Should().Be(after);
            OnlyParagraph(Read(Write(view.Document))).Runs.Single().Formatting.ColorHex.Should().Be(expected);
        }), CancellationToken.None);

    private static IEnumerable<GlyphRunDrawing> GlyphDrawings(DrawingGroup group)
    {
        foreach (var child in group.Children)
            if (child is GlyphRunDrawing glyph) yield return glyph;
            else if (child is DrawingGroup nested)
                foreach (var nestedGlyph in GlyphDrawings(nested)) yield return nestedGlyph;
    }
    private sealed record PaintedRun(GlyphTypeface Face, double Em, string Text, GlyphInfo[] Glyphs);
    private static GlyphInfo[] Shape(GlyphTypeface face, double em, Property property, bool inherited)
    {
        // Independent typed backend reference. Required ccmp/mark/mkmk/rlig remain untouched.
        FontFeature[] features =
        [
            Feature("kern", 0), Feature("liga", 0), Feature("clig", 0), Feature("dlig", 0), Feature("hlig", 0), Feature("calt", 0),
            Feature("lnum", 0), Feature("onum", inherited && property == Property.NumberForm ? 1 : 0),
            Feature("tnum", 0), Feature("pnum", inherited && property == Property.NumberSpacing ? 1 : 0),
        ];
        using var shaped = TextShaper.Current.ShapeText(Text.AsMemory(), new TextShaperOptions(face,
            fontRenderingEmSize: em, bidiLevel: 0, culture: CultureInfo.CurrentCulture,
            incrementalTabWidth: 0, letterSpacing: 0, fontFeatures: features));
        return shaped.ToArray();
    }
    private static FontFeature Feature(string tag, int value) => new() { Tag = tag, Value = value, Start = 0, End = int.MaxValue };
    private static int InheritedChoice(Property property) => property == Property.NumberForm ? 2 : 1;
    private static int Choice(RunFormatting formatting, Property property)
    {
        var initial = FontDialogPlanner.CreateSession(formatting, CultureInfo.InvariantCulture).InitialState;
        return property == Property.NumberForm ? initial.NumberFormIndex : initial.NumberSpacingIndex;
    }
    private static TextDocument Document(Property property)
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear(); document.Styles.Clear(); document.DefaultRun = RunFormatting.Default;
        document.Styles[StyleId] = new DocumentStyle
        {
            Id = StyleId, Name = "Number reset style",
            Run = property == Property.NumberForm ? RunFormatting.Default with { NumberForm = NumberForm.OldStyle }
                : RunFormatting.Default with { NumberSpacing = NumberSpacing.Proportional },
        };
        var paragraph = new Paragraph { StyleId = StyleId };
        paragraph.Runs.Add(new Run(Text, DocumentEmbeddedFontTests.Formatting() with
        { ColorHex = "#602B80", NoProof = true, TextEffects = new RunTextEffects().WithContextualAlternates(false) }));
        document.Blocks.Add(paragraph); return document;
    }
    private static Paragraph OnlyParagraph(TextDocument document) => document.Blocks.OfType<Paragraph>().Single();
    private static RunFormatting Effective(TextDocument document)
    {
        var paragraph = OnlyParagraph(document);
        return DocumentRunFormattingResolver.Resolve(document, paragraph, paragraph.Runs.Single());
    }
    private static ComboBox Box(FontDialog dialog, Property property)
    {
        var field = property == Property.NumberForm ? FontDialogFieldKind.NumberForm : FontDialogFieldKind.NumberSpacing;
        return dialog.GetLogicalDescendants().OfType<ComboBox>()
            .Where(control => AutomationProperties.GetAutomationId(control) == FontDialogPlanner.Surface.Field(field).AutomationId)
            .Distinct<ComboBox>(ReferenceEqualityComparer.Instance).Single();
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
    private static string Element(Property property) => property == Property.NumberForm ? "numForm" : "numSpacing";
    private static string? SavedValue(byte[] package, Property property)
    {
        using var stream = new MemoryStream(package, writable: false); using var zip = new ZipArchive(stream);
        using var part = zip.GetEntry("word/document.xml")!.Open();
        return XDocument.Load(part).Descendants(W + "r").Single().Element(W + "rPr")?
            .Element(W14 + Element(property))?.Attribute(W14 + "val")?.Value;
    }
    private static byte[] ImportedPackage(Property property, bool explicitDefault)
    {
        var original = Write(Document(property));
        using var stream = new MemoryStream(); stream.Write(original); stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/document.xml")!; XDocument xml;
            using (var part = entry.Open()) xml = XDocument.Load(part);
            var run = xml.Descendants(W + "r").Single();
            var properties = run.Element(W + "rPr");
            if (properties is null) { properties = new XElement(W + "rPr"); run.AddFirst(properties); }
            properties.Elements(W14 + Element(property)).Remove();
            if (explicitDefault) properties.Add(new XElement(W14 + Element(property), new XAttribute(W14 + "val", "default")));
            entry.Delete(); using var replacement = zip.CreateEntry("word/document.xml").Open(); xml.Save(replacement);
        }
        return stream.ToArray();
    }
}
