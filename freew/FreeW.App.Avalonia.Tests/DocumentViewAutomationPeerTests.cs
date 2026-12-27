using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

/// <summary>
/// AV-A11Y: DocumentView must expose a real UI Automation peer instead of forfeiting to the
/// framework default (Control.OnCreateAutomationPeer()'s NoneAutomationPeer, which excludes the
/// control from the accessibility tree entirely). This is the closest Avalonia 12.0.4 equivalent
/// to the WPF twin's inherited RichTextBox TextPattern support — see
/// DocumentViewAutomationPeer's doc comment for exactly what Avalonia cannot express.
/// </summary>
public sealed class DocumentViewAutomationPeerTests
{
    [Fact]
    public async Task Nested_table_automation_uses_its_own_geometry_and_caret()
    {
        var ran = await OnUiThread(() =>
        {
            var outer = Table.Create(1, 1);
            var first = Table.Create(1, 1);
            first.Rows[0].Cells[0] = new TableCell("First nested");
            var second = Table.Create(1, 1);
            second.Rows[0].Cells[0] = new TableCell("");
            var paragraph = second.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("Second "));
            paragraph.Runs.Add(new Run("target"));
            outer.Rows[0].Cells[0].NestedTables.Add(first);
            outer.Rows[0].Cells[0].NestedTables.Add(second);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));

            var nodes = view.AutomationSemanticTree().ById.Values;
            var a = nodes.Single(node => node.Kind == DocumentAccessibilityNodeKind.Paragraph && node.Value == "First nested");
            var b = nodes.Single(node => node.Kind == DocumentAccessibilityNodeKind.Paragraph && node.Value == "Second target");
            a.TablePath!.Single().TableIndex.Should().Be(0);
            b.TablePath!.Single().TableIndex.Should().Be(1);
            var firstBounds = view.AutomationNodeBounds(a);
            var secondBounds = view.AutomationNodeBounds(b);
            firstBounds.Width.Should().BeGreaterThan(0);
            secondBounds.Y.Should().BeGreaterThan(firstBounds.Y);
            var run = b.SemanticChildren.Single(node => node.Kind == DocumentAccessibilityNodeKind.TextRun && node.Value == "target");
            view.AutomationFocusNode(run);
            view.NestedCaretTextForTest.Should().Be("Second target");
            view.NestedCaretOffsetForTest.Should().Be(7);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Nested_inline_picture_focus_uses_its_own_run_boundary()
    {
        var ran = await OnUiThread(() =>
        {
            var outer = Table.Create(1, 1);
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("prefix"));
            paragraph.Runs.Add(Run.FromImage(new InlineImage([1], 12, 12) { AltText = "First picture" }));
            paragraph.Runs.Add(new Run("between"));
            paragraph.Runs.Add(Run.FromImage(new InlineImage([1], 12, 12) { AltText = "Second picture" }));
            paragraph.Runs.Add(new Run("tail"));
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            var window = new global::Avalonia.Controls.Window { Content = view, Width = 900, Height = 800 };
            window.Show();
            try
            {
                view.Measure(new Size(900, 2000));
                var images = view.AutomationSemanticTree().ById.Values
                    .Where(node => node.Kind == DocumentAccessibilityNodeKind.Image)
                    .OrderBy(node => node.RunIndex).ToArray();
                Assert.Equal(2, images.Length);

                view.AutomationFocusNode(images[0]);
                Assert.Equal(6, view.NestedCaretOffsetForTest);
                Assert.True(view.AutomationNodeHasKeyboardFocus(images[0]));
                Assert.False(view.AutomationNodeHasKeyboardFocus(images[1]));

                view.AutomationFocusNode(images[1]);
                // Inline pictures occupy no authored text, including the preceding picture.
                Assert.Equal(13, view.NestedCaretOffsetForTest);
                Assert.True(view.AutomationNodeHasKeyboardFocus(images[1]));
                Assert.False(view.AutomationNodeHasKeyboardFocus(images[0]));
            }
            finally
            {
                window.Close();
            }
        });
        Assert.True(ran);
    }

    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    // Delegates to the shared helper: the local copy this replaced swallowed ASSERTION failures too,
    // so every "if (!ran) return;" below turned a failing assertion into a silently passing test.
    private static Task<bool> OnUiThread(Action action) => HeadlessUiThread.Run(action);

    private static TableRow Row(params string[] values)
    {
        var row = new TableRow();
        foreach (var value in values)
            row.Cells.Add(new TableCell(value));
        return row;
    }

    [Fact]
    public async Task DocumentView_automation_peer_reports_document_type_and_full_text_via_value_provider()
    {
        AutomationPeer? peer = null;
        AutomationControlType controlType = default;
        string? accessibleName = null;
        string? helpText = null;
        IValueProvider? valueProvider = null;
        string? value = null;
        bool isReadOnly = false;

        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph { Runs = { new Run("Hello accessible world") } });

            var view = new DocumentView();
            view.LoadDocument(doc);

            peer = view.CreateAutomationPeerForTests();
            controlType = peer.GetAutomationControlType();
            accessibleName = peer.GetName();
            helpText = peer.GetHelpText();
            valueProvider = peer.GetProvider<IValueProvider>();
            value = valueProvider?.Value;
            isReadOnly = valueProvider?.IsReadOnly ?? false;
        });

        if (!ran)
            return;

        peer.Should().NotBeNull().And.BeOfType<DocumentViewAutomationPeer>();
        // Before the fix, Control.OnCreateAutomationPeer()'s default (NoneAutomationPeer) reports
        // AutomationControlType.None and exposes no providers at all — a screen reader sees nothing.
        controlType.Should().Be(AutomationControlType.Document);
        accessibleName.Should().Be("Document editor");
        helpText.Should().Contain("paragraph 1 of 1").And.Contain("word: Hello");
        valueProvider.Should().NotBeNull(
            "Avalonia has no ITextProvider — IValueProvider is the only pattern that can expose document text");
        value.Should().Be("Hello accessible world");
        isReadOnly.Should().BeTrue("edits must go through DocumentView's command bus, not raw automation SetValue");
    }

    [Fact]
    public async Task Automation_snapshot_exposes_range_addressable_body_selection()
    {
        FreeW.App.Presentation.DocumentView.AccessibleDocumentSnapshot? snapshot = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Alpha beta"));
            doc.Blocks.Add(new Paragraph("Gamma"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.SetSelectionRangePublic(0, 2, 1, 3);

            snapshot = view.AutomationSnapshot();
        });

        if (!ran)
            return;

        snapshot.Should().NotBeNull();
        snapshot!.Text.Should().Be("Alpha beta\nGamma");
        snapshot.CaretOffset.Should().Be(14);
        snapshot.Selection.Should().Be(new FreeW.App.Presentation.DocumentView.AccessibleTextRange(2, 12));
        snapshot.GetText(snapshot.Selection!).Should().Be("pha beta\nGam");
    }

    [Fact]
    public async Task DocumentView_automation_value_provider_SetValue_is_rejected()
    {
        IValueProvider? valueProvider = null;

        var ran = await OnUiThread(() =>
        {
            var view = new DocumentView();
            var peer = view.CreateAutomationPeerForTests();
            valueProvider = peer.GetProvider<IValueProvider>();
        });

        if (!ran)
            return;

        valueProvider.Should().NotBeNull();
        var act = () => valueProvider!.SetValue("replaced");
        act.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public async Task Editing_the_document_raises_an_automation_value_changed_notification()
    {
        var raisedCount = 0;
        AutomationProperty? raisedProperty = null;
        string? oldValue = null;
        string? newValue = null;

        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph { Runs = { new Run("Hello") } });

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 400));

            var peer = view.CreateAutomationPeerForTests();
            peer.PropertyChanged += (_, e) =>
            {
                if (e.Property != ValuePatternIdentifiers.ValueProperty)
                    return;
                raisedCount++;
                raisedProperty = e.Property;
                oldValue = e.OldValue as string;
                newValue = e.NewValue as string;
            };

            view.MoveCaretToBlockForTest(0, 5);
            view.InsertParagraphBreakPublic(); // real edit call site: splits the paragraph, mutates the model
        });

        if (!ran)
            return;

        raisedCount.Should().BeGreaterThan(0,
            "DocumentView.DocumentChanged fires on every committed edit and must push a Value-changed automation event");
        raisedProperty.Should().Be(ValuePatternIdentifiers.ValueProperty);
        oldValue.Should().Be("Hello");
        newValue.Should().Contain("Hello");
        newValue.Should().NotBe(oldValue);
    }

    [Fact]
    public async Task Moving_the_caret_into_a_table_cell_raises_an_automation_selection_changed_notification()
    {
        var raisedCount = 0;
        var helpTextRaisedCount = 0;
        AutomationProperty? raisedProperty = null;

        var ran = await OnUiThread(() =>
        {
            var table = new Table();
            table.Rows.Add(Row("North", "120"));
            table.Rows.Add(Row("South", "98"));
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(table);

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 1200));

            var peer = view.CreateAutomationPeerForTests();
            peer.PropertyChanged += (_, e) =>
            {
                if (e.Property == AutomationElementIdentifiers.HelpTextProperty)
                    helpTextRaisedCount++;
                if (e.Property != AutomationElementIdentifiers.ItemStatusProperty)
                    return;
                raisedCount++;
                raisedProperty = e.Property;
            };

            // PlaceCaretInCell is DocumentView's real (non-test-only) public API for moving the
            // caret into a table cell — it invokes CaretMoved like every other body/table/H-F
            // caret-move call site in the class. Row 1 / col 1 (not the default (0,0,0,0) caret
            // position) so the caret genuinely moves and the status string changes.
            view.PlaceCaretInCell(0, 1, 1, 0, 0);
        });

        if (!ran)
            return;

        raisedCount.Should().BeGreaterThan(0,
            "DocumentView.CaretMoved fires on this call site and must push an ItemStatus-changed automation event");
        raisedProperty.Should().Be(AutomationElementIdentifiers.ItemStatusProperty);
        helpTextRaisedCount.Should().BeGreaterThan(0,
            "caret context is projected through HelpText as well as ItemStatus");
    }

    [Fact]
    public async Task Selecting_a_table_range_raises_an_automation_selection_changed_notification()
    {
        var itemStatusChanged = 0;
        string? status = null;

        var ran = await OnUiThread(() =>
        {
            var table = new Table();
            table.Rows.Add(Row("North", "120"));
            table.Rows.Add(Row("South", "98"));
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(table);

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 1200));

            var peer = view.CreateAutomationPeerForTests();
            peer.PropertyChanged += (_, e) =>
            {
                if (e.Property == AutomationElementIdentifiers.ItemStatusProperty)
                    itemStatusChanged++;
            };

            view.SetCellBlockSelection(0, 0, 0, 1, 1);
            status = view.AutomationSelectionStatus();
        });

        if (!ran)
            return;

        itemStatusChanged.Should().BeGreaterThan(0);
        status.Should().Be("Table 1; selected cell range from row 1, column 1 through row 2, column 2; 2 rows by 2 columns");
    }

    [Fact]
    public async Task Editing_shape_text_reports_the_shape_caret_and_selection_instead_of_only_object_selection()
    {
        AccessibleDocumentSnapshot? snapshot = null;
        string? status = null;

        var ran = await OnUiThread(() =>
        {
            var shape = Shape.TextBoxWith("Alpha beta", 160, 60);
            shape.AltText = "Results callout";
            shape.Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromShape(shape));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 400));
            view.SelectFloating(0, 0);
            view.EnterSelectedShapeTextEditing().Should().BeTrue();
            view.SelectShapeTextRangeForTest(0, 2, 7).Should().BeTrue();

            snapshot = view.AutomationSnapshot();
            status = view.AutomationSelectionStatus();
        });

        if (!ran)
            return;

        snapshot.Should().NotBeNull();
        snapshot!.Text.Should().Be("Alpha beta");
        snapshot.Selection.Should().Be(new AccessibleTextRange(2, 5));
        snapshot.GetText(snapshot.Selection!).Should().Be("pha b");
        status.Should().StartWith("Shape text: Results callout; Caret 7 of 10;")
            .And.Contain("selected 5 characters: pha b");
    }
}
