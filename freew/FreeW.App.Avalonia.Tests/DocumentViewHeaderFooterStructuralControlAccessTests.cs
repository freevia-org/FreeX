using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewHeaderFooterStructuralControlAccessTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    public static IEnumerable<object[]> LockedCases
    {
        get
        {
            foreach (var owner in Owners)
            foreach (var mode in new[] { ContentControlLockMode.ContentLocked, ContentControlLockMode.ControlAndContentLocked })
            foreach (var operation in new[] { "type", "replace" })
                yield return new object[] { owner, mode, operation };
        }
    }

    public static IEnumerable<object[]> StructuralCases => Owners.SelectMany(owner =>
        new[] { "enter", "delete" }.Select(operation => new object[] { owner, operation }));

    public static IEnumerable<object[]> EditableCases
    {
        get
        {
            foreach (var owner in Owners)
            foreach (var mode in new[] { ContentControlLockMode.Unlocked, ContentControlLockMode.ControlLocked })
            foreach (var operation in new[] { "type", "replace" })
                yield return new object[] { owner, mode, operation };
        }
    }

    public static IEnumerable<object[]> InteractionCases => Owners.SelectMany(owner =>
        new[] { ContentControlLockMode.ContentLocked, ContentControlLockMode.ControlLocked }
            .Select(mode => new object[] { owner, mode }));

    public static IEnumerable<object[]> FormatOnlyCases
    {
        get
        {
            foreach (var owner in Owners)
            foreach (var mode in new[] { ContentControlLockMode.ContentLocked,
                ContentControlLockMode.ControlAndContentLocked, ContentControlLockMode.ControlLocked })
                yield return new object[] { owner, mode };
        }
    }

    public static IEnumerable<object[]> Slots => Enum.GetValues<HeaderFooterSlotKind>()
        .Select(slot => new object[] { slot });

    private static readonly string[] Owners = ["outer-row", "outer-cell", "inner-row", "inner-cell"];

    [Theory]
    [MemberData(nameof(LockedCases))]
    public Task AncestorContentLockRefusesTextAndFormattedReplaceEvenWithEditableInlineChild(
        string owner, ContentControlLockMode mode, string operation) => OnUi(() =>
    {
        var fixture = Create(owner, mode, inlineChild: operation == "type");
        var view = View(fixture.Story, HeaderFooterSlotKind.Header);
        Prepare(view, fixture, operation);
        var caret = view.HeaderFooterCaretInfo;
        var selection = view.SelectedText;
        Apply(view, operation);
        fixture.Target.PlainText.Should().Be("see cat here");
        fixture.Target.Runs.Should().Equal(fixture.Runs);
        fixture.Target.Runs.Should().OnlyContain(run => !run.Formatting.Bold);
        if (operation != "replace")
        {
            view.HeaderFooterCaretInfo.Should().Be(caret);
            view.SelectedText.Should().Be(selection);
        }
        view.CanUndo.Should().BeFalse();
        view.CanRedo.Should().BeFalse();
        AssertMetadata(fixture);
    });

    [Theory]
    [MemberData(nameof(StructuralCases))]
    public Task AncestorContentLockRefusesEnterAndSelectionDeletion(string owner, string operation) => OnUi(() =>
    {
        var fixture = Create(owner, ContentControlLockMode.ContentLocked, inlineChild: false);
        var view = View(fixture.Story, HeaderFooterSlotKind.Header);
        Prepare(view, fixture, operation);
        var caret = view.HeaderFooterCaretInfo;
        var selection = view.SelectedText;
        Apply(view, operation);
        fixture.Target.PlainText.Should().Be("see cat here");
        fixture.Story.Paragraphs.Should().Equal(fixture.Aliases);
        view.HeaderFooterCaretInfo.Should().Be(caret);
        view.SelectedText.Should().Be(selection);
        view.CanUndo.Should().BeFalse();
        AssertMetadata(fixture);
    });

    [Theory]
    [MemberData(nameof(EditableCases))]
    public Task UnlockedAndControlOnlyLockedOwnersKeepTextEditableAndUndoable(
        string owner, ContentControlLockMode mode, string operation) => OnUi(() =>
    {
        var fixture = Create(owner, mode, inlineChild: operation == "type");
        var view = View(fixture.Story, HeaderFooterSlotKind.Header);
        Prepare(view, fixture, operation);
        Apply(view, operation);
        fixture.Target.PlainText.Should().Be(operation == "type" ? "see Xcat here" : "see tiger here");
        if (operation == "replace") fixture.Target.Runs.Should().Contain(run => run.Formatting.Bold);
        view.CanUndo.Should().BeTrue();
        AssertMetadata(fixture);
        view.Undo();
        fixture.Target.PlainText.Should().Be("see cat here");
        view.CanUndo.Should().BeFalse();
        AssertMetadata(fixture);
        view.Redo();
        fixture.Target.PlainText.Should().Be(operation == "type" ? "see Xcat here" : "see tiger here");
        AssertMetadata(fixture);
    });

    [Theory]
    [MemberData(nameof(FormatOnlyCases))]
    public Task AncestorLocksControlFormatOnlyFindWithoutDeletingTheEditableInlineChild(
        string owner, ContentControlLockMode mode) => OnUi(() =>
    {
        var fixture = Create(owner, mode, inlineChild: true);
        fixture.Target.Runs[0].Control = fixture.Target.Runs[0].Control! with { LockMode = ContentControlLockMode.ControlLocked };
        var control = fixture.Target.Runs[0].Control;
        var view = View(fixture.Story, HeaderFooterSlotKind.Header);
        view.FindNext("cat").Should().BeTrue();
        view.ReplaceNext(new FindReplaceReplaceRequest("cat", string.Empty,
            new FindReplaceSearchOptions(), ReplaceFormat: new FindFormat { Bold = true }));
        fixture.Target.PlainText.Should().Be("see cat here");
        fixture.Target.Runs.Should().OnlyContain(run => ReferenceEquals(run.Control, control));
        if (mode == ContentControlLockMode.ControlLocked)
        {
            fixture.Target.Runs.Should().Contain(run => run.Formatting.Bold);
            view.CanUndo.Should().BeTrue();
            view.Undo();
            fixture.Target.Runs.Should().OnlyContain(run => !run.Formatting.Bold);
        }
        else
        {
            fixture.Target.Runs.Should().OnlyContain(run => !run.Formatting.Bold);
            view.CanUndo.Should().BeFalse();
        }
        AssertMetadata(fixture);
    });

    [Theory]
    [MemberData(nameof(InteractionCases))]
    public Task CheckboxInteractionHonorsStructuralAncestorsAndKeepsDatePayload(
        string owner, ContentControlLockMode mode) => OnUi(() =>
    {
        var fixture = Create(owner, mode, inlineChild: false);
        var checkbox = Run.CheckBoxControl(@checked: false, tag: "Source checkbox");
        checkbox.HyperlinkAnchor = "Target";
        fixture.Target.Runs.Clear();
        fixture.Target.Runs.Add(checkbox);
        var view = View(fixture.Story, HeaderFooterSlotKind.Header);
        view.PlaceCaretInHeaderFooter(false, fixture.Story.Paragraphs.IndexOf(fixture.Target), 0);
        var editable = mode == ContentControlLockMode.ControlLocked;
        view.ActivateHfContentControlForTest().Should().Be(editable);
        fixture.Target.Runs.Single().Control!.Checked.Should().Be(editable);
        view.CanUndo.Should().Be(editable);
        AssertMetadata(fixture);
        if (editable)
        {
            view.Undo();
            fixture.Target.Runs.Single().Control!.Checked.Should().BeFalse();
            AssertMetadata(fixture);
            view.Redo();
            fixture.Target.Runs.Single().Control!.Checked.Should().BeTrue();
            AssertMetadata(fixture);
        }
    });

    [Theory]
    [MemberData(nameof(Slots))]
    public Task OpeningAndLeavingEverySlotPreservesStructuralDateMetadataAndHistory(HeaderFooterSlotKind slot) => OnUi(() =>
    {
        var fixture = Create("outer-row", ContentControlLockMode.ContentLocked, inlineChild: true);
        var view = View(fixture.Story, slot);
        view.EditHeaderFooterSlot(slot);
        var item = view.HeaderFooterItemsFull.Single(item => item.Text == "see cat here");
        view.HitTestHeaderFooterForTest(new Point(item.X + 1, item.Y + 3)).Should().BeTrue();
        view.ExitHeaderFooterCaret();
        fixture.Target.PlainText.Should().Be("see cat here");
        view.CanUndo.Should().BeFalse();
        view.CanRedo.Should().BeFalse();
        AssertMetadata(fixture);
    });

    private static void Prepare(DocumentView view, Fixture fixture, string operation)
    {
        if (operation == "replace") view.FindNext("cat").Should().BeTrue();
        else
        {
            view.PlaceCaretInHeaderFooter(false, fixture.Story.Paragraphs.IndexOf(fixture.Target), 4);
            if (operation == "delete")
                for (var index = 0; index < 3; index++) view.SimulateKeyForTest(Key.Right, shift: true);
        }
    }

    private static void Apply(DocumentView view, string operation)
    {
        switch (operation)
        {
            case "type": view.InsertText("X"); break;
            case "replace": view.ReplaceNext(new FindReplaceReplaceRequest("cat", "tiger",
                new FindReplaceSearchOptions(), ReplaceFormat: new FindFormat { Bold = true })); break;
            case "enter": view.InsertParagraphBreakForTest(); break;
            case "delete": view.DeleteForwardForTest(); break;
            default: throw new ArgumentOutOfRangeException(nameof(operation));
        }
    }

    private sealed record Fixture(HeaderFooter Story, Table Outer, Table Inner, Paragraph Target,
        TableContentControl Control, ContentControl Properties, Paragraph[] Aliases, Block[] Roots, Run[] Runs, string Owner);

    private static Fixture Create(string owner, ContentControlLockMode mode, bool inlineChild)
    {
        var target = new Paragraph { MarkFormatting = RunFormatting.Default with { Italic = true } };
        var run = inlineChild ? Run.PlainTextControl("see cat here", tag: "Inline source") : new Run("see cat here");
        run.HyperlinkAnchor = "Target";
        target.Runs.Add(run);
        target.BookmarkNames.Add("Source");
        var inner = Table.Create(1, 1);
        inner.Rows[0].Cells[0].Paragraphs.Clear();
        inner.Rows[0].Cells[0].Paragraphs.Add(target);
        var outer = Table.Create(1, 1);
        var cell = outer.Rows[0].Cells[0];
        cell.Paragraphs.Clear();
        cell.Paragraphs.Add(new Paragraph("before"));
        cell.Paragraphs.Add(new Paragraph("after"));
        cell.NestedTables.Add(inner);
        cell.NestedTableParagraphOffsets.Add(1);
        var properties = new ContentControl(ContentControlKind.DatePicker, Tag: "Source date", Alias: "Date",
            DateFormat: "MMMM d, yyyy", LockMode: mode,
            WordMetadata: new ContentControlWordMetadata(Id: "811", PlaceholderDocPart: "DatePlaceholder",
                DataBinding: new ContentControlDataBinding("date-store", "/document/date", null)),
            DateMetadata: new ContentControlDateMetadata("2008-08-20T00:00:00Z", "gregorian", "en-US", "dateTime"));
        var control = new TableContentControl(properties);
        switch (owner)
        {
            case "outer-row": outer.Rows[0].RowContentControl = control; break;
            case "outer-cell": outer.Rows[0].Cells[0].CellContentControl = control; break;
            case "inner-row": inner.Rows[0].RowContentControl = control; break;
            case "inner-cell": inner.Rows[0].Cells[0].CellContentControl = control; break;
            default: throw new ArgumentOutOfRangeException(nameof(owner));
        }
        var story = HeaderFooter.FromOrderedBlocks([new Paragraph("lead"), outer, new Paragraph("tail")]);
        return new(story, outer, inner, target, control, properties, story.Paragraphs.ToArray(),
            story.OrderedBlocks!.ToArray(), target.Runs.ToArray(), owner);
    }

    private static void AssertMetadata(Fixture fixture)
    {
        var current = fixture.Owner switch
        {
            "outer-row" => fixture.Outer.Rows[0].RowContentControl,
            "outer-cell" => fixture.Outer.Rows[0].Cells[0].CellContentControl,
            "inner-row" => fixture.Inner.Rows[0].RowContentControl,
            "inner-cell" => fixture.Inner.Rows[0].Cells[0].CellContentControl,
            _ => throw new InvalidOperationException()
        };
        current.Should().BeSameAs(fixture.Control);
        current!.Properties.Should().BeSameAs(fixture.Properties);
        fixture.Story.OrderedBlocks.Should().Equal(fixture.Roots);
        fixture.Story.Paragraphs.Should().Equal(fixture.Aliases);
        fixture.Target.BookmarkNames.Should().Equal("Source");
        fixture.Target.MarkFormatting.Should().Be(RunFormatting.Default with { Italic = true });
        fixture.Target.Runs.Should().OnlyContain(run => run.HyperlinkAnchor == "Target");
        fixture.Story.EnsureValidStructure();
    }

    private static DocumentView View(HeaderFooter story, HeaderFooterSlotKind slot)
    {
        var document = TextDocument.CreateEmpty();
        document.Page.WidthPt = 360;
        document.Page.HeightPt = 600;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = 180;
        document.Page.MarginLeftPt = document.Page.MarginRightPt = 36;
        document.Page.HeaderDistancePt = document.Page.FooterDistancePt = 18;
        document.Page.DifferentFirstPage = slot is HeaderFooterSlotKind.FirstHeader or HeaderFooterSlotKind.FirstFooter;
        document.Page.DifferentOddEvenPages = slot is HeaderFooterSlotKind.EvenHeader or HeaderFooterSlotKind.EvenFooter;
        if (document.Page.DifferentOddEvenPages)
        {
            document.Blocks.Clear();
            var pageBreak = new Paragraph();
            pageBreak.Runs.Add(Run.PageBreak());
            document.Blocks.Add(pageBreak);
            document.Blocks.Add(new Paragraph());
        }
        HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, slot, story);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(816, 4000));
        view.Arrange(new Rect(0, 0, 816, 4000));
        return view;
    }

    private static Task OnUi(Action action) => Session.Dispatch(action, CancellationToken.None);
}
