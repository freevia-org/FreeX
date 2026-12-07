using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Options;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>Actual native owner and gallery dispatch; no injected target or validation-host path.</summary>
public sealed class NativeNamedStyleTargetRoutingTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly string[] Surfaces = ["body", "cell", "header", "footer", "footnote", "endnote"];
    public static IEnumerable<object[]> Cases => Surfaces.SelectMany(surface =>
        new[] { "paragraph", "character", "linked" }.SelectMany(kind =>
            new[] { "direct", "ui" }.Select(route => new object[] { surface, kind, route })));

    [Theory]
    [MemberData(nameof(Cases))]
    public Task NamedStyleUsesTheNativeOwnerWithCanonicalUndoAndSavedStyleLinks(string surface, string kind, string route) =>
        InWindow(async window =>
        {
            var document = window.Editor.Document; Layout(window);
            window.Editor.FindNext("BODY_TARGET").Should().BeTrue(); Focus(window, window.Editor);
            var target = Target(document, surface); var token = Token(surface);
            var editor = SelectOwner(window, surface); editor.FindNext(token).Should().BeTrue(); Focus(window, editor);
            editor.SelectedText.Should().Be(token); editor.IsEditingLocked.Should().BeFalse();
            editor.CanFormatParagraphSelection.Should().BeTrue();
            editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph.Should().BeSameAs(target);
            if (surface is "footnote" or "endnote") window.Editor.SelectedText.Should().Be("BODY_TARGET");
            window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeFalse();
            var before = Snapshot(document); var unrelated = Snapshot(document, token, kind);
            var requested = kind == "paragraph" ? "Quote" : kind == "character" ? "Strong" : "Heading1";
            var effective = kind == "linked" ? "Heading1Char" : requested;
            Observe("before", window, editor, target, surface, kind, route);
            if (route == "direct") editor.ApplyNamedStyle(requested).Should().Be(requested);
            else ActivateStyleUi(window, requested, kind);
            Layout(window); target = Target(document, surface);
            Observe("after", window, editor, target, surface, kind, route);

            if (kind == "paragraph") target.StyleId.Should().Be(effective);
            else
            {
                target.StyleId.Should().Be("Original");
                AssertCharacterStyle(document, target, token, effective);
            }
            Snapshot(document, token, kind).Should().Be(unrelated,
                "stale body text, other stories, note marks, direct paragraph state and every unselected run remain authored as before");
            FocusWasRestoredToOwner(window, editor);
            window.Editor.CanUndo.Should().BeTrue(); window.Editor.CanRedo.Should().BeFalse();
            AssertPaint(editor, document, token, effective);
            var after = Snapshot(document);
            window.Editor.Undo(); Layout(window); Snapshot(document).Should().Be(before);
            window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
            window.Editor.Redo(); Layout(window); Snapshot(document).Should().Be(after);
            window.Editor.CanRedo.Should().BeFalse(); AssertPaint(editor, document, token, effective);

            using var temporary = new TestTemporaryDirectory(nameof(NativeNamedStyleTargetRoutingTests));
            var path = Path.Combine(temporary.Path, "named-style.docx");
            (await window.SaveCopyToPathAsync(path)).Should().BeTrue();
            Snapshot(document).Should().Be(after, "public Save Copy cannot rewrite the accepted source graph");
            window.Editor.CanUndo.Should().BeTrue(); window.Editor.CanRedo.Should().BeFalse();
            var reopened = DocxReader.Read(path);
            ParagraphStyleLinks(reopened).Should().Equal(ParagraphStyleLinks(document));
            AllParagraphs(reopened).Select(paragraph => paragraph.PlainText).Should()
                .Equal(AllParagraphs(document).Select(paragraph => paragraph.PlainText));
            var savedTarget = Target(reopened, surface);
            if (kind == "paragraph") savedTarget.StyleId.Should().Be(effective);
            else AssertCharacterStyle(reopened, savedTarget, token, effective);
            window.Editor.Undo(); Layout(window); Snapshot(document).Should().Be(before);
        });

    private static TextDocument CreateDocument()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting(); document.UseWordApplicationDefaultRunFormatting = false;
        var inherited = RunFormatting.Default with { FontFamily = "Carlito", FontSizePt = null, ColorHex = null,
            LanguageTag = "en-GB", CharacterSpacingPt = 0.25 };
        Paragraph Literal(string token)
        {
            var paragraph = new Paragraph { StyleId = "Original", MarkFormatting = inherited };
            paragraph.Runs.Add(new Run(token, inherited)); return paragraph;
        }
        document.Styles["Original"] = new DocumentStyle { Id = "Original", Name = "Original", Run = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#212121" } };
        document.Styles["Quote"] = new DocumentStyle { Id = "Quote", Name = "Quote", Run = StyleFormatting("#702080", 24) };
        document.Styles["Strong"] = new DocumentStyle { Id = "Strong", Name = "Strong", Type = StyleType.Character, Run = StyleFormatting("#167A41", 20) };
        document.Styles["Heading1"] = new DocumentStyle { Id = "Heading1", Name = "Heading 1", LinkedStyleId = "Heading1Char", Run = StyleFormatting("#702080", 24) };
        document.Styles["Heading1Char"] = new DocumentStyle { Id = "Heading1Char", Name = "Heading 1 Char", Type = StyleType.Character, LinkedStyleId = "Heading1", Run = StyleFormatting("#285CA8", 22) };
        document.Styles["Marker"] = new DocumentStyle { Id = "Marker", Name = "Marker", Type = StyleType.Character,
            Run = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 7, ColorHex = "#666666", VerticalAlign = VerticalAlign.Superscript } };
        document.Blocks.Add(Literal(Token("body")));
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(Literal(Token("cell"))); document.Blocks.Add(table);
        var references = Literal("REFERENCES "); references.Runs.Add(Run.FootnoteReference(47)); references.Runs.Add(Run.EndnoteReference(48)); document.Blocks.Add(references);
        document.Header = new HeaderFooter { Paragraphs = { Literal(Token("header")) } };
        document.Footer = new HeaderFooter { Paragraphs = { Literal(Token("footer")) } };
        foreach (var footnote in new[] { true, false })
        {
            var paragraph = Literal(Token(footnote ? "footnote" : "endnote"));
            paragraph.Runs.Insert(0, new Run(string.Empty, document.Styles["Marker"].Run)
                { StyleId = "Marker", NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote });
            if (footnote) document.Footnotes[47] = new Footnote(47) { Content = { paragraph } };
            else document.Endnotes[48] = new Endnote(48) { Content = { paragraph } };
        }
        return document;
    }
    private static RunFormatting StyleFormatting(string color, double points) =>
        DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = points, ColorHex = color };
    private static string Token(string surface) => surface.ToUpperInvariant() + "_TARGET";
    private static Paragraph Target(TextDocument d, string surface) => surface switch
    {
        "body" => (Paragraph)d.Blocks[0], "cell" => ((Table)d.Blocks[1]).Rows[0].Cells[0].Paragraphs[0],
        "header" => d.Header!.Paragraphs[0], "footer" => d.Footer!.Paragraphs[0],
        "footnote" => d.Footnotes[47].Content[0], "endnote" => d.Endnotes[48].Content[0],
        _ => throw new ArgumentOutOfRangeException(nameof(surface))
    };
    private static IEnumerable<Paragraph> AllParagraphs(TextDocument d) =>
        new[] { Target(d, "body"), Target(d, "cell"), (Paragraph)d.Blocks[2], Target(d, "header"), Target(d, "footer"), Target(d, "footnote"), Target(d, "endnote") };
    private static IEnumerable<string?> ParagraphStyleLinks(TextDocument d) => AllParagraphs(d).Select(p => p.StyleId);
    private static string Snapshot(TextDocument d, string? targetToken = null, string? kind = null)
    {
        var node = JsonSerializer.SerializeToNode(new { blocks = d.Blocks.Cast<object>().ToArray(), d.Header, d.Footer,
            footnotes = d.Footnotes.OrderBy(pair => pair.Key).ToArray(), endnotes = d.Endnotes.OrderBy(pair => pair.Key).ToArray(),
            d.DefaultRun, d.DefaultParagraph, d.Page, d.FootnoteNumbering, d.EndnoteNumbering,
            styles = d.Styles.OrderBy(pair => pair.Key).ToArray(),
            fonts = d.EmbeddedFonts.SelectMany(f => new[] { f.Regular, f.Bold }.Where(b => b is not null).Select(b => DocumentEmbeddedFontTests.Hash(b!))).ToArray() })!;
        if (targetToken is not null) Visit(node);
        return node.ToJsonString();
        void Visit(JsonNode? item)
        {
            if (item is JsonObject obj)
            {
                if (obj["Runs"] is JsonArray runs && string.Concat(runs.Select(r => r?["Text"]?.GetValue<string>())) == targetToken)
                {
                    if (kind == "paragraph") obj["StyleId"] = null;
                    else
                    {
                        // A formatting command may split a selected literal into several runs.
                        // Compare every UTF16 unit's OTHER metadata losslessly; retain every zero-width
                        // run/mark intact. Only StyleId and this fixture style's three changed axes
                        // are normalized; language, spacing, script, controls and other metadata stay exact.
                        var units = new JsonArray();
                        foreach (var run in runs.OfType<JsonObject>())
                        {
                            var text = run["Text"]?.GetValue<string>() ?? string.Empty;
                            if (text.Length == 0) { units.Add(run.DeepClone()); continue; }
                            foreach (var unit in text)
                            {
                                var unitNode = (JsonObject)run.DeepClone(); unitNode["Text"] = unit.ToString();
                                unitNode["StyleId"] = null;
                                if (unitNode["Formatting"] is JsonObject formatting)
                                    foreach (var axis in new[] { "Bold", "FontSizePt", "ColorHex" }) formatting[axis] = null;
                                units.Add(unitNode);
                            }
                        }
                        obj["Runs"] = units;
                    }
                }
                foreach (var child in obj.ToArray()) Visit(child.Value);
            }
            else if (item is JsonArray array) foreach (var child in array) Visit(child);
        }
    }
    private static void AssertPaint(DocumentView editor, TextDocument document, string token, string styleId)
    {
        var format = document.Styles[styleId].Run;
        var paint = BodyTableGlyphPdfSaveTests.Capture(editor.Render, Color.Parse(format.ColorHex!));
        paint.Text.Should().Contain(token); paint.Runs.Should().OnlyContain(run =>
            Math.Abs(run.EmSizeDip - format.FontSizePt!.Value * 96 / 72) < 0.001
            && DocumentEmbeddedFontTests.Hash(run.FontBytes) == DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, true)));
    }
    private static DocumentView SelectOwner(MainWindow window, string surface)
    {
        var editor = window.Editor;
        if (surface == "cell") editor.PlaceCaretInCell(1, 0, 0, 0, 0);
        else if (surface is "header" or "footer") editor.PlaceCaretInHeaderFooter(surface == "footer", 0, 0);
        else if (surface is "footnote" or "endnote")
        {
            var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
            pane.ShowAndSelect(surface == "footnote", surface == "footnote" ? 47 : 48); Layout(window);
            editor = pane.GetVisualDescendants().OfType<DocumentView>().Single(); editor.IsVisible.Should().BeTrue();
        }
        editor.ShowRuler = false;
        if (surface == "cell") editor.CellCaretInfo.Should().NotBeNull();
        if (surface is "header" or "footer") editor.HeaderFooterCaretInfo.Should().NotBeNull();
        return editor;
    }
    private static void ActivateStyleUi(MainWindow window, string style, string kind)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(t => t.Items.OfType<TabItem>().Any(item => Equals(item.Tag, "home")));
        tabs.ApplyTemplate(); tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(p => p.Name == "PART_ItemsPresenter").ApplyTemplate(); Layout(window);
        AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(tabs, "H").Should().BeTrue(); Layout(window);
        if (kind != "character")
        {
            // MainWindow injects DocumentStylesGallery: real swatches have names, not canonical tags.
            var name = style == "Heading1" ? "Heading 1" : "Quote";
            var button = window.GetVisualDescendants().OfType<Button>().Single(b =>
                b.Tag is null && AutomationProperties.GetName(b) == name && b.IsVisible);
            button.BringIntoView(); Layout(window); button.IsEnabled.Should().BeTrue(); button.Focus().Should().BeTrue();
            var viewport = button.FindAncestorOfType<ScrollViewer>(); viewport.Should().NotBeNull();
            var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), viewport!);
            center.Should().NotBeNull(); new Rect(viewport!.Bounds.Size).Contains(center!.Value).Should().BeTrue();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); return;
        }

        // The shipping strip lists paragraph styles only. Strong is selected through its real
        // More -> Manage Styles -> Apply UI, not an invented character-gallery entry.
        var more = window.GetVisualDescendants().OfType<Button>().Single(b =>
            AutomationProperties.GetName(b) == FreeWUiTextCatalog.MoreStylesToolTip && b.IsVisible);
        var presenters = new List<MenuFlyoutPresenter>();
        using var observe = ItemsControl.ItemsSourceProperty.Changed.AddClassHandler<MenuFlyoutPresenter>((presenter, _) => presenters.Add(presenter));
        more.Focus().Should().BeTrue(); more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(window);
        var presenter = presenters.Distinct().Single(p => p.IsVisible && p.Items.OfType<MenuItem>()
            .Any(item => Equals(item.Header, "Manage Styles…")));
        TopLevel.GetTopLevel(presenter).Should().NotBeNull();
        var manage = presenter.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Manage Styles…"));
        manage.IsEnabled.Should().BeTrue(); manage.Focus().Should().BeTrue();
        try { manage.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); }
        finally { presenter.Close(); Layout(window); }
        var dialog = window.OwnedWindows.OfType<ManageStylesDialog>().Single();
        dialog.IsVisible.Should().BeTrue(); dialog.UpdateLayout(); Pump();
        var list = dialog.GetVisualDescendants().OfType<ListBox>().Single(control =>
            AutomationProperties.GetAutomationId(control) == "ManageStylesListBox");
        var visibleChoice = list.Items.OfType<string>().Single(text => text == "Strong  (built-in)");
        list.IsVisible.Should().BeTrue(); list.IsEnabled.Should().BeTrue();
        list.SelectedItem = visibleChoice; Pump(); list.SelectedItem.Should().Be(visibleChoice);
        var apply = dialog.GetVisualDescendants().OfType<Button>().Single(control =>
            AutomationProperties.GetAutomationId(control) == "ManageStylesApplyButton");
        apply.IsVisible.Should().BeTrue(); apply.IsEnabled.Should().BeTrue();
        apply.Focus().Should().BeTrue(); apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(window);
        dialog.IsVisible.Should().BeFalse();
    }
    private static void AssertCharacterStyle(TextDocument document, Paragraph paragraph, string token, string styleId)
    {
        var literals = paragraph.Runs.Where(run => run.NoteReferenceMark is null && run.Text.Length > 0).ToArray();
        string.Concat(literals.Select(run => run.Text)).Should().Be(token, "no selected source character may be dropped or replaced");
        literals.Should().NotBeEmpty(); var expected = document.Styles[styleId].Run;
        foreach (var run in literals)
        {
            run.StyleId.Should().Be(styleId, "EVERY selected source character needs the live named-style link, regardless of run partition");
            var format = DocumentRunFormattingResolver.Resolve(document, paragraph, run);
            format.Bold.Should().Be(expected.Bold); format.FontSizePt.Should().Be(expected.FontSizePt);
            format.ColorHex.Should().Be(expected.ColorHex); format.FontFamily.Should().Be(expected.FontFamily);
        }
    }
    private void Observe(string stage, MainWindow window, DocumentView editor, Paragraph target, string surface, string kind, string route)
    {
        if (surface is not ("footnote" or "endnote") || kind == "paragraph") return;
        output.WriteLine(JsonSerializer.Serialize(new { stage, surface, kind, route,
            actualUiRoute = route == "direct" ? "direct editor" : kind == "character" ? "More/Manage Styles/Apply" : "named-style swatch",
            selectedText = editor.SelectedText, staleBodySelection = window.Editor.SelectedText,
            ranges = editor.GetSelectionRichSnapshot().Ranges.Select(range => new { range.StartOffset, range.EndOffset,
                canonicalTarget = ReferenceEquals(range.Paragraph, target), paragraphText = range.Paragraph.PlainText }).ToArray(),
            sourceRuns = target.Runs.Select(run => new { run.Text, run.StyleId, run.NoteReferenceMark, run.Formatting }).ToArray() }));
    }
    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Pump(); FocusWasRestoredToOwner(window, editor);
    }
    private static void FocusWasRestoredToOwner(MainWindow window, DocumentView editor) => window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Layout(MainWindow window) { window.UpdateLayout(); Pump(); window.UpdateLayout(); Pump(); }
    private static Task InWindow(Func<MainWindow, Task> action) => Session.Dispatch<bool>(async () =>
    {
        using var startup = new TestTemporaryDirectory("freew-native-named-style-startup-");
        var input = Path.Combine(startup.Path, "source.docx"); DocxSnapshotCodec.Write(CreateDocument(), input);
        var app = global::Avalonia.Application.Current!; var theme = new FluentTheme(); app.Styles.Add(theme); MainWindow? window = null;
        try
        {
            window = new MainWindow([input], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(startup.Path, "recent.json"))) { Width = 1920, Height = 1100 };
            window.Show(); Layout(window); await action(window); return true;
        }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) child.Close();
                window.Close(); var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                while (window.IsVisible && DateTime.UtcNow < deadline) { Pump(); await Task.Delay(5); }
                window.IsVisible.Should().BeFalse();
            }
            app.Styles.Remove(theme);
        }
    }, CancellationToken.None);
}
