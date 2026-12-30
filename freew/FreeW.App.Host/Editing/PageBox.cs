using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Host.Editing;

/// <summary>Delegate used by <see cref="PageBox"/> to notify the panel that a cross-page
/// Shift+arrow selection boundary was crossed.</summary>
internal delegate void CrossPageShiftArrowHandler(PageBox source, bool movingForward);

/// <summary>Backspace at the top of a page (<paramref name="backward"/>) or Delete at the bottom of one.</summary>
internal delegate void CrossPageBoundaryEditHandler(PageBox source, bool backward);

/// <summary>Document-level caret movement the page itself cannot perform.</summary>
internal enum PageNavigationTarget
{
    DocumentStart,
    DocumentEnd,
    PreviousPage,
    NextPage
}

internal delegate void PageNavigationHandler(PageBox source, PageNavigationTarget target, bool extendSelection);


/// <summary>
/// One physical page slot in the <see cref="PaginatedEditorPanel"/>.  Hosts an editable header
/// region at the top (Phase 4), a body <see cref="RichTextBox"/> that the user edits, an optional
/// read-only footnote region (separator rule + numbered footnote texts) above the footer, and an
/// editable footer region at the bottom (Phase 4).  The body is fixed to the page content area so
/// each box represents exactly one page.
///
/// <para>
/// <strong>Phase 4 — In-page WYSIWYG header/footer:</strong>  The header and footer strips are
/// replaced by compact <see cref="DocumentView"/> sub-editors loaded via the same wrapper-document
/// pattern used by the Wave 11 docked pane (<see cref="MainWindow.OpenHeaderFooterPane"/>).  Each
/// sub-editor is seeded with the appropriate <see cref="HeaderFooter"/> slot for this page (default,
/// even, or first-page) and dimmed until the user clicks it (Word-style activation).  On
/// <see cref="CommitHeaderSlot"/>/<see cref="CommitFooterSlot"/> the sub-editors' blocks are read back
/// into the model slots they own.
/// </para>
///
/// <para>
/// The body RichTextBox wraps a freshly created <see cref="FlowDocument"/> whose blocks have been
/// moved directly from the source FlowDocument produced by <see cref="PaginatedEditorPanel.Build"/>.
/// Moving — rather than serialising and re-parsing — is the critical Tag-preservation strategy: every
/// WPF <see cref="System.Windows.Documents.Block"/> element carries its original <c>Tag</c> payload
/// (<c>ParagraphTag</c>, <c>RunMarkers</c>, <c>FootnoteMarker</c>, etc.) intact, so
/// <see cref="PaginatedCommitCoordinator"/> can read them back with the same logic that
/// <see cref="DocumentView.CommitToModel"/> uses for the continuous editor.
/// </para>
///
/// <para>
/// <strong>Cross-page caret routing (Phase 3b-1):</strong> <c>PreviewKeyDown</c> intercepts
/// Down/Right at the last caret position in this box and routes focus to the next box's start;
/// Up/Left at the first position routes to the previous box's end.  Home/End/PageUp/PageDown fall
/// through to the native RichTextBox behaviour.
/// </para>
/// </summary>
internal sealed class PageBox : Border
{
    // ── geometry constants ────────────────────────────────────────────────────────────────────────
    private const double PageGapDip = 20;        // vertical gap rendered above each page box
    private const double HeaderHeightDip = 36;   // in-page header region height (Phase 4; was 24)
    private const double FooterHeightDip = 36;   // in-page footer region height (Phase 4; was 24)
    private const double FootnoteSeparatorHeight = 1.0; // thin horizontal rule
    private const double FootnoteTextSizePt = 9.0;      // slightly smaller than body (Word default)

    // ── public surface ────────────────────────────────────────────────────────────────────────────
    /// <summary>The editable body RichTextBox for this page.</summary>
    internal RichTextBox Body { get; }

    /// <summary>1-based page number (informational; shown in header strip label).</summary>
    internal int PageNumber { get; }

    /// <summary>Formatted PAGE field display text for this page, including section start/style.</summary>
    internal string PageNumberText { get; }

    /// <summary>
    /// The ordered footnote IDs whose text is rendered in this page's footnote region.
    /// Empty when the page has no footnotes.  Set by <see cref="PaginatedEditorPanel.Build"/>.
    /// </summary>
    internal IReadOnlyList<int> FootnoteIds { get; private set; } = Array.Empty<int>();

    /// <summary>
    /// The ordered endnote IDs rendered in this page's endnote region (used when this box is the
    /// synthetic endnotes page appended at the end of the document).
    /// </summary>
    internal IReadOnlyList<int> EndnoteIds { get; private set; } = Array.Empty<int>();

    /// <summary>
    /// True when this page box is the synthetic endnotes page appended after all body pages.
    /// It has no body blocks but retains the final section's header/footer regions. Used by the
    /// FidelityRender tool to identify the synthetic page and render it separately from the body
    /// FlowDocument paginator.
    /// </summary>
    internal bool IsEndnoteSyntheticPage { get; private set; }

    /// <summary>
    /// True when this is a print-only blank page inserted to satisfy an EvenPage or OddPage section
    /// start. It owns no model blocks, notes, or editable header/footer slots.
    /// </summary>
    internal bool IsParitySyntheticPage { get; private set; }

    /// <summary>
    /// freew-cc-3: content-control lock probe wired by <see cref="PaginatedEditorPanel"/> right after
    /// construction (see <see cref="DocumentView.TryEvaluateContentControlLock"/>). <see cref="Body"/> is
    /// a plain, un-subclassed <see cref="RichTextBox"/> with none of <see cref="DocumentView"/>'s
    /// lock-aware overrides, so every native editing gesture here (typing, Enter, Backspace/Delete,
    /// Paste/Cut) is otherwise completely unaware of <see cref="ContentControlLockMode"/> even though the
    /// same Tag-borne <c>RunMarkers</c> that gate the continuous editor are present on these runs too
    /// (moved, not cloned -- see the class doc on Tag preservation). Returns null when a position is not
    /// on a content-control run at all (nothing to gate); true/false for allowed/blocked otherwise. Left
    /// null on a stray/test-constructed <see cref="PageBox"/> means every position is treated as
    /// unlocked -- callers that need the lock enforced must wire this.
    /// </summary>
    internal Func<TextPointer?, bool?>? ContentControlLockProbe { get; set; }

    /// <summary>True when <paramref name="position"/> sits on a content-control run the probe denies.</summary>
    private bool IsLockedAt(TextPointer? position) => ContentControlLockProbe?.Invoke(position) == false;

    // ── Phase 4: in-page editable header/footer sub-editors ───────────────────────────────────────

    /// <summary>
    /// The in-page header sub-editor (a <see cref="DocumentView"/> loaded with the wrapper document
    /// for this page's header slot).  Null when the slot was null and no content exists.
    /// Caller (<see cref="PaginatedCommitCoordinator"/>) commits this back to the model slot via
    /// <see cref="CommitHeaderSlot"/>.
    /// </summary>
    internal DocumentView? HeaderSubEditor { get; private set; }

    /// <summary>
    /// The in-page footer sub-editor.  Null when the slot was null and no content exists.
    /// </summary>
    internal DocumentView? FooterSubEditor { get; private set; }

    /// <summary>
    /// The model slot that <see cref="HeaderSubEditor"/> belongs to, so the commit coordinator can
    /// write back to the right section slot.
    /// </summary>
    internal HeaderFooterSlotKind? HeaderSlot { get; }

    /// <summary>
    /// The resolved header/footer content this page shows (null when the slot is absent) and the field
    /// values it resolves against. Print composition lays these out itself, at the section's real
    /// header/footer distances and full height, instead of rasterising the fixed-height sub-editors.
    /// </summary>
    internal HeaderFooter? HeaderSlotContent { get; }

    internal HeaderFooter? FooterSlotContent { get; }

    /// <summary>Total page count used for NUMPAGES on this page.</summary>
    internal int FieldPageCount { get; private set; }

    /// <summary>1-based ordinal of the section this page belongs to.</summary>
    internal int SectionOrdinal { get; }

    /// <summary>Number of pages in this page's section (SECTIONPAGES).</summary>
    internal int SectionPageCount { get; private set; }

    internal string? HeaderSlotName => HeaderSlot is { } slot
        ? HeaderFooterDialogPlanner.SlotNameFor(slot)
        : null;

    /// <summary>
    /// The model slot that <see cref="FooterSubEditor"/> belongs to.
    /// </summary>
    internal HeaderFooterSlotKind? FooterSlot { get; }

    internal string? FooterSlotName => FooterSlot is { } slot
        ? HeaderFooterDialogPlanner.SlotNameFor(slot)
        : null;

    /// <summary>
    /// The <see cref="SectionHeadersFooters"/> that this page box's HEADER sub-editor should commit
    /// back to -- the nearest preceding section (including this page's own) that actually OWNS the
    /// header slot being edited, resolved via
    /// <see cref="FreeW.App.Presentation.Ribbon.HeaderFooterPagePlanner.ResolveSlotOwner"/>. Set by
    /// <see cref="PaginatedEditorPanel.Build"/> so the commit coordinator writes to the section that
    /// really defines the slot rather than always writing to the section being viewed (which would
    /// silently create a new local definition and break "link to previous").
    /// </summary>
    internal SectionHeadersFooters? OwnerSectionHf { get; set; }

    // ── W9: what this page shows of the model (set by the paged editor) ──────────────────────────
    /// <summary>Index of the first top-level model block on this page.</summary>
    internal int ModelStart { get; set; }

    /// <summary>The top-level model blocks this page shows, as committed (null while unknown).</summary>
    internal FreeW.Core.Model.Block[]? ModelBlocks { get; set; }

    /// <summary>The page facts this box was built from (number, section, slots, notes); null: never reused.</summary>
    internal string? ModelKey { get; set; }

    // ── split blocks: a paragraph, list or table that continues from or onto a neighbouring page ─────
    /// <summary>The top-level blocks of this page that are pieces of a block split across pages.</summary>
    internal Dictionary<System.Windows.Documents.Block, PagePiece> Pieces { get; } = new();

    /// <summary>
    /// The page starts inside a model block that started on the page before (its text, list item or table
    /// rows continue here): a commit reads the two pages together.
    /// </summary>
    internal bool ContinuesPrevious { get; set; }

    /// <summary>The model block this page continues (when <see cref="ContinuesPrevious"/>), as committed.</summary>
    internal FreeW.Core.Model.Block? LeadingModelBlock { get; set; }

    /// <summary>Set when this page's body was edited since it was built.</summary>
    internal bool ContentEditedSinceBuild { get; set; }

    /// <summary>The piece <paramref name="block"/> is on this page, if it is one.</summary>
    internal PagePiece? PieceOf(System.Windows.Documents.Block? block) =>
        block is not null && Pieces.TryGetValue(block, out var piece) ? piece : null;

    /// <summary>The page's first line continues the text of the page before (a paragraph or list item split mid-text).</summary>
    internal bool StartsWithTextSeam =>
        PieceOf(Body.Document.Blocks.FirstBlock) is { ContinuesPrevious: true, IsTextSeam: true };

    /// <summary>
    /// Set by the paged editor: handles Backspace/Delete/Left/Right (no modifiers, no selection) at the
    /// edge of a cell of a table row split across pages; true when it did.
    /// </summary>
    internal Func<PageBox, Key, bool>? CellSeamKey { get; set; }

    /// <summary>
    /// The <see cref="SectionHeadersFooters"/> that this page box's FOOTER sub-editor should commit
    /// back to. Resolved independently of <see cref="OwnerSectionHf"/> because the header and footer
    /// slots can each link to a different preceding section.
    /// </summary>
    internal SectionHeadersFooters? FooterOwnerSectionHf { get; set; }

    /// <summary>
    /// The <see cref="PageSettings"/> that governs this page's geometry (width, height, orientation,
    /// margins).  Set from the section that owns this page so portrait and landscape sections can
    /// render at different sizes inside the same panel.
    /// </summary>
    internal PageSettings PageGeometry { get; private set; } = null!;

    // ── neighbour references (set by PaginatedEditorPanel after all boxes are created) ────────────
    internal PageBox? PreviousBox { get; set; }
    private PageBox? _nextBox;
    internal PageBox? NextBox
    {
        get => _nextBox;
        set
        {
            _nextBox = value;
            ScheduleJustification();
        }
    }

    // ── cross-page selection (Phase 3b-2) ─────────────────────────────────────────────────────────
    /// <summary>
    /// Fired when a Shift+Down/Right at the document end (or Shift+Up/Left at the document start)
    /// means the selection should extend into an adjacent box.  The panel intercepts this to update
    /// the <see cref="CrossPageSelection"/> model.
    /// </summary>
    internal event CrossPageShiftArrowHandler? ShiftArrowBoundaryReached;

    /// <summary>
    /// Fired for Backspace with the caret at the very start of this page, or Delete at its very end
    /// (no selection): the panel joins the paragraphs on either side of the page boundary.
    /// </summary>
    internal event CrossPageBoundaryEditHandler? BoundaryEditRequested;

    /// <summary>Fired for Ctrl+Home / Ctrl+End / Page Up / Page Down (Shift extends the selection).</summary>
    internal event PageNavigationHandler? DocumentNavigationRequested;

    // ── construction ─────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Creates a page box for <paramref name="pageNumber"/> using geometry from <paramref name="page"/>.
    /// <paramref name="pageBlocks"/> are the WPF Block elements (already detached from their previous
    /// parent) that belong on this page; they are added directly to the body FlowDocument so Tags are
    /// preserved.
    ///
    /// <para>
    /// <strong>Phase 4:</strong> <paramref name="headerSlot"/>, <paramref name="footerSlot"/>,
    /// <paramref name="headerSlotKind"/>, <paramref name="footerSlotKind"/>, and
    /// <paramref name="sourceModel"/> drive the in-page editable sub-editors via the wrapper-document
    /// pattern.  Pass null slots to suppress the sub-editor for that region (the old placeholder strip
    /// is shown instead).
    /// </para>
    ///
    /// <para>
    /// <strong>Live page numbers (W18):</strong> <paramref name="pageCount"/> is passed to the sub-editor
    /// so PAGE field runs in the header/footer render as the actual 1-based page number for this box, and
    /// NUMPAGES renders the real total.  The underlying model field run is unchanged (round-trip lossless).
    /// </para>
    ///
    /// <para>
    /// <strong>Footnotes:</strong> <paramref name="footnoteIds"/> lists the IDs of footnotes that
    /// appeared on this page (determined by scanning the body blocks for <c>FootnoteMarker</c> tags).
    /// When non-empty a footnote region is inserted between the body and the footer: a short horizontal
    /// separator followed by the footnote paragraphs in smaller text.
    /// </para>
    /// </summary>
    internal PageBox(
        int pageNumber,
        PageSettings page,
        IReadOnlyList<System.Windows.Documents.Block> pageBlocks,
        TextDocument? sourceModel = null,
        HeaderFooter? headerSlot = null,
        HeaderFooterSlotKind? headerSlotKind = null,
        HeaderFooter? footerSlot = null,
        HeaderFooterSlotKind? footerSlotKind = null,
        int pageCount = 1,
        string? pageNumberText = null,
        int sectionOrdinal = 1,
        int sectionPageCount = 1,
        IReadOnlyList<int>? footnoteIds = null,
        IReadOnlyList<int>? endnoteIds = null,
        bool isEndnoteSyntheticPage = false,
        bool isParitySyntheticPage = false,
        bool deferChrome = false,
        IReadOnlyList<int>? blockPageIndices = null,
        IReadOnlyList<StyleReferencePageSpan>? blockPageSpans = null)
    {
        PageNumber = pageNumber;
        PageNumberText = pageNumberText
            ?? pageNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);
        PageGeometry = page;
        HeaderSlot = headerSlotKind;
        FooterSlot = footerSlotKind;
        HeaderSlotContent = headerSlot;
        FooterSlotContent = footerSlot;
        FieldPageCount = pageCount;
        SectionOrdinal = sectionOrdinal;
        SectionPageCount = sectionPageCount;
        if (footnoteIds is { Count: > 0 }) FootnoteIds = footnoteIds;
        if (endnoteIds is { Count: > 0 })
            EndnoteIds = endnoteIds;
        IsEndnoteSyntheticPage = isEndnoteSyntheticPage;
        IsParitySyntheticPage = isParitySyntheticPage;
        _sourceModel = sourceModel;
        _blockPageIndices = blockPageIndices;
        _blockPageSpans = blockPageSpans;
        _hfPageNumberText = pageNumberText;

        var (pageWidth, _) = PageLayout.PageSizeDip(page);
        var (marginLeft, marginTop, marginRight, marginBottom) = PageLayout.MarginsDip(page);
        var (contentWidth, contentHeight) = PageLayout.ContentAreaDip(page);
        var mirrorExpansion = DocumentView.GetMirrorScreenExpansion(pageBlocks, marginLeft, marginRight);

        // ── page-chrome border (the white page "sheet") ───────────────────────────────────────────
        Background = Brushes.White;
        BorderBrush = ChromeBorderBrush;
        BorderThickness = new Thickness(1);
        Margin = new Thickness(0, PageGapDip, 0, 0);
        Width = pageWidth;

        // ── body RichTextBox ──────────────────────────────────────────────────────────────────────
        var bodyFlow = new FlowDocument { PagePadding = new Thickness(0) };
        // The document's default font, as the continuous editor's flow and the paginator's flows carry it:
        // text that inherits it (empty paragraphs, list markers, line heights) lays out as it is paginated.
        if (sourceModel is not null)
        {
            bodyFlow.FontFamily = new FontFamily(sourceModel.DefaultRun.FontFamily ?? "Calibri");
            bodyFlow.FontSize = (sourceModel.DefaultRun.FontSizePt ?? 11) * FreeW.Core.Model.PageLayout.PointsToDip(1);
            Typography.SetKerning(bodyFlow, false);
        }

        // W18: Apply multi-column layout to the body FlowDocument so that pages using
        // PageSettings.ColumnCount > 1 render columns inside the page box correctly.
        // DocumentView.ApplyColumnLayout computes the per-column width from contentWidth and the
        // column spacing — the same calculation used by the continuous editor.
        // Single-column pages (the default) are a no-op (ColumnWidth stays +Infinity).
        DocumentView.ApplyColumnLayout(bodyFlow, page);
        if (page.ColumnCount > 1)
        {
            // Each column grows into its adjacent gaps. Keep column origins and authored
            // widths fixed after paragraph/table compensation; WPF cannot use negative gaps.
            mirrorExpansion = Math.Min(mirrorExpansion, Math.Max(0, bodyFlow.ColumnGap / 2));
            if (mirrorExpansion > 0)
            {
                bodyFlow.ColumnWidth += 2 * mirrorExpansion;
                bodyFlow.ColumnGap -= 2 * mirrorExpansion;
                bodyFlow.IsColumnWidthFlexible = false;
            }
        }
        if (contentWidth > 0)
            bodyFlow.PageWidth = contentWidth + 2 * mirrorExpansion;

        // pageNumber is the physical ordinal, not the section's displayed PAGE field.
        // The panel has already cut spanning paragraphs into page-owned pieces.
        DocumentView.ProjectMirrorIndentsForPhysicalPage(pageBlocks, pageNumber, mirrorExpansion);

        DocumentView.ResolvePageSectionFields(pageBlocks, sectionOrdinal, sectionPageCount);

        // Footnote in-body reference marks were built continuously-numbered (no page known yet at
        // that point); now that this page's own footnote ids are resolved (the same list already
        // handed to the footnote-region builder below), re-derive each mark's text so
        // NoteNumberRestart.EachPage's body mark agrees with the region it points to. See
        // DocumentView.RenumberFootnoteReferenceMarksForPage's doc comment.
        if (sourceModel is not null && footnoteIds is { Count: > 0 })
            DocumentView.RenumberFootnoteReferenceMarksForPage(pageBlocks, sourceModel, footnoteIds);

        // Move the pre-rendered blocks into the body FlowDocument.  Moving preserves Tags because
        // the block objects themselves are not recreated — only their parent pointer changes.
        foreach (var block in pageBlocks)
            bodyFlow.Blocks.Add(block);

        Body = new RichTextBox
        {
            Document = bodyFlow,
            IsReadOnly = isParitySyntheticPage,
            IsDocumentEnabled = true,
            AcceptsTab = true,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(marginLeft - mirrorExpansion, marginTop, marginRight - mirrorExpansion, marginBottom),
            VerticalContentAlignment = page.VerticalAlignment switch
            {
                PageVerticalAlignment.Center => VerticalAlignment.Center,
                PageVerticalAlignment.Bottom => VerticalAlignment.Bottom,
                _ => VerticalAlignment.Top
            },
            // Fix height to the full page content height so the box has a definite page size.
            MinHeight = contentHeight + marginTop + marginBottom,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        // ── Cross-page caret routing ──────────────────────────────────────────────────────────────
        Body.PreviewKeyDown += OnBodyPreviewKeyDown;

        // freew-cc-3: block typed characters and native Enter/Backspace/Delete from reaching a locked
        // content control (see ContentControlLockProbe's doc comment -- this box has none of
        // DocumentView's lock-aware overrides on its own).
        Body.PreviewTextInput += OnBodyPreviewTextInput;

        // freew-cc-3: native Paste/Cut (keyboard Ctrl+V/Ctrl+X or any menu binding) bypasses
        // OnBodyPreviewKeyDown/OnBodyPreviewTextInput entirely -- same reasoning as
        // DocumentView.OnPreviewCanExecuteClipboardMutation, mirrored here for this plain RichTextBox.
        CommandManager.AddPreviewCanExecuteHandler(Body, OnBodyPreviewCanExecuteClipboardMutation);
        CommandManager.AddPreviewExecutedHandler(Body, OnBodyPreviewExecutedClipboardMutation);
        _bodyMinHeight = Body.MinHeight;
        _bodyHost = new PageBodyHost { BottomOverhang = marginBottom };
        _bodyHost.Children.Add(Body);

        if (page.VerticalAlignment == PageVerticalAlignment.Justified)
        {
            _justifiedContentHeight = contentHeight;
            Body.Loaded += (_, _) => ScheduleJustification();
            Body.SizeChanged += (_, _) => ScheduleJustification();
            // Restore authored values before WPF can split, paste, copy, or replay a
            // paragraph. Focus alone is not a mutation and must not move the text.
            Body.PreviewKeyDown += (_, e) =>
            {
                if (e.Key is Key.Enter or Key.Back or Key.Delete)
                    BeforeJustifiedEdit();
            };
            TextCompositionManager.AddPreviewTextInputStartHandler(Body, (_, _) =>
            {
                _compositionActive = true;
                ClearJustification();
            });
            Body.PreviewTextInput += (_, _) =>
            {
                _compositionActive = false;
                BeforeJustifiedEdit();
            };
            Body.LostKeyboardFocus += (_, _) =>
            {
                _compositionActive = false;
                ScheduleJustification();
            };
            Body.PreviewDrop += (_, _) => BeforeJustifiedEdit();
            CommandManager.AddPreviewExecutedHandler(Body, (_, _) => BeforeJustifiedEdit());
            Body.TextChanged += (_, _) => ScheduleJustification();
        }

        if (deferChrome)
            Child = BuildPlaceholder(NominalHeight(page));
        else
            BuildChrome();
    }

    // ── W10: deferred page chrome (page virtualisation) ──────────────────────────────────────────
    private static readonly Brush ChromeBorderBrush = CreateFrozenBrush(Color.FromRgb(0xC0, 0xC0, 0xC0));

    private static Brush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private readonly TextDocument? _sourceModel;
    private IReadOnlyList<int>? _blockPageIndices;
    private IReadOnlyList<StyleReferencePageSpan>? _blockPageSpans;
    internal IReadOnlyList<int>? BlockPageIndices => _blockPageIndices;
    internal IReadOnlyList<StyleReferencePageSpan>? BlockPageSpans => _blockPageSpans;
    private readonly string? _hfPageNumberText;
    private readonly double _bodyMinHeight;
    private readonly PageBodyHost _bodyHost;
    private double _justifiedContentHeight;
    private bool _justificationPending;
    private bool _updatingJustification;
    private bool _compositionActive;
    private readonly HashSet<System.Windows.Documents.Block> _justifiedPadding = new();
    private IDisposable? _justificationStyles;
    private Grid? _chrome;
    internal Action? RefreshFootnotePlacement { get; private set; }

    private void ClearJustification()
    {
        _updatingJustification = true;
        try
        {
            foreach (var block in _justifiedPadding)
                WpfPageBodyAlignment.ClearJustificationStyle(block);
            _justifiedPadding.Clear();
            _justificationStyles?.Dispose();
            _justificationStyles = null;
        }
        finally { _updatingJustification = false; }
    }

    private void BeforeJustifiedEdit()
    {
        ClearJustification();
        ScheduleJustification();
    }

    private void ScheduleJustification()
    {
        if (_updatingJustification || _compositionActive || _justifiedContentHeight <= 0 || _justificationPending || !Body.IsLoaded)
            return;
        _justificationPending = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            _justificationPending = false;
            if (_compositionActive)
                return;
            ClearJustification();
            if (!Body.IsLoaded || !WpfPageBodyAlignment.IsJustifiablePage(this))
                return;
            Body.UpdateLayout();
            // Chrome reserves the measured footnote band by reducing Body.MinHeight.
            var available = Math.Min(_justifiedContentHeight,
                Math.Max(0, Body.MinHeight - Body.Padding.Top - Body.Padding.Bottom));
            var gaps = WpfPageBodyAlignment.ResolveJustification(Body.Document, available,
                [SectionOrdinal], [NextBox!.SectionOrdinal]);
            if (gaps.Count == 0)
                return;
            _updatingJustification = true;
            try
            {
                _justificationStyles = WpfPageBodyAlignment.InstallJustificationStyles(Body.Document);
                if (_justificationStyles is null)
                    return;
                foreach (var (block, gap) in gaps)
                {
                    _justifiedPadding.Add(block);
                    WpfPageBodyAlignment.ApplyJustificationStyle(block, gap);
                }
            }
            finally { _updatingJustification = false; }
        }));
    }

    /// <summary>
    /// True when the page's chrome (header/footer sub-editors, note region, the body in the visual tree)
    /// is built. A virtualised page keeps its body document -- every edit, commit, search and caret
    /// operation still works on it -- but shows a sized placeholder instead.
    /// </summary>
    internal bool IsRealized { get; private set; }

    /// <summary>Set when a header/footer sub-editor on this page was edited since its slots were committed.</summary>
    internal bool HeaderFooterEdited => HeaderEdited || FooterEdited;

    /// <summary>The header sub-editor was edited since its slot was committed.</summary>
    internal bool HeaderEdited { get; set; }

    /// <summary>The footer sub-editor was edited since its slot was committed.</summary>
    internal bool FooterEdited { get; set; }

    /// <summary>The height a page of these settings occupies before layout (header strip, page, footer strip, border).</summary>
    internal static double NominalHeight(PageSettings page)
    {
        var (_, pageHeight) = PageLayout.PageSizeDip(page);
        return HeaderHeightDip + pageHeight + FooterHeightDip + 2;
    }

    /// <summary>The distance between two stacked pages.</summary>
    internal static double PageGap => PageGapDip;

    private static Border BuildPlaceholder(double height) => new()
    {
        Height = Math.Max(1, height - 2),
        Background = Brushes.White
    };

    /// <summary>Builds the page chrome (no-op when already realised).</summary>
    internal void Realize()
    {
        if (IsRealized)
            return;
        BuildChrome();
    }

    /// <summary>
    /// Drops the chrome and shows a placeholder of the page's current height. The body document (and so
    /// every edit on it) is kept. Callers must not virtualise a page with keyboard focus or unsaved
    /// header/footer edits.
    /// </summary>
    internal void Virtualize()
    {
        if (!IsRealized)
            return;
        var height = ActualHeight > 0 ? ActualHeight : NominalHeight(PageGeometry);
        _chrome?.Children.Clear();
        _chrome = null;
        HeaderSubEditor = null;
        FooterSubEditor = null;
        AnchoredHeaderFooterLayers = [];
        Child = BuildPlaceholder(height);
        IsRealized = false;
    }

    /// <summary>
    /// Updates the page and section page counts this page shows (NUMPAGES / SECTIONPAGES) without
    /// rebuilding the page: the body's section fields are re-resolved and realised header/footer
    /// sub-editors are rebuilt. Returns true when the header/footer sub-editors were replaced.
    /// </summary>
    internal bool UpdatePageCounts(int pageCount, int sectionPageCount)
    {
        if (FieldPageCount == pageCount && SectionPageCount == sectionPageCount)
            return false;
        FieldPageCount = pageCount;
        SectionPageCount = sectionPageCount;
        DocumentView.ResolvePageSectionFields(Body.Document.Blocks.ToList(), SectionOrdinal, sectionPageCount);
        if (!IsRealized || _chrome is null)
            return false;
        var (marginLeft, _, marginRight, _) = PageLayout.MarginsDip(PageGeometry);
        var replaced = false;
        if (_sourceModel is not null && HeaderSubEditor is { } oldHeader)
        {
            _chrome.Children.Remove(oldHeader);
            HeaderSubEditor = BuildHfSubEditor(
                _sourceModel, HeaderSlotContent, marginLeft, marginRight, isHeader: true, isActivated: false,
                hfPageNumber: PageNumber, hfPageNumberText: _hfPageNumberText, hfPageCount: FieldPageCount,
                hfSectionOrdinal: SectionOrdinal, hfSectionPageCount: SectionPageCount,
                physicalPageIndex: PageNumber - 1, blockPageIndices: _blockPageIndices, blockPageSpans: _blockPageSpans);
            Grid.SetRow(HeaderSubEditor, 0);
            _chrome.Children.Add(HeaderSubEditor);
            replaced = true;
        }
        if (_sourceModel is not null && FooterSubEditor is { } oldFooter)
        {
            _chrome.Children.Remove(oldFooter);
            FooterSubEditor = BuildHfSubEditor(
                _sourceModel, FooterSlotContent, marginLeft, marginRight, isHeader: false, isActivated: false,
                hfPageNumber: PageNumber, hfPageNumberText: _hfPageNumberText, hfPageCount: FieldPageCount,
                hfSectionOrdinal: SectionOrdinal, hfSectionPageCount: SectionPageCount,
                physicalPageIndex: PageNumber - 1, blockPageIndices: _blockPageIndices, blockPageSpans: _blockPageSpans);
            Grid.SetRow(FooterSubEditor, 3);
            _chrome.Children.Add(FooterSubEditor);
            replaced = true;
        }
        return replaced;
    }

    /// <summary>Refresh display-only fields on reused pages when body pagination changes.</summary>
    internal void UpdateStyleReferencePages(IReadOnlyList<int> blockPageIndices, IReadOnlyList<StyleReferencePageSpan> blockPageSpans)
    {
        var changed = _blockPageIndices is null || !_blockPageIndices.SequenceEqual(blockPageIndices)
            || _blockPageSpans is null || !_blockPageSpans.SequenceEqual(blockPageSpans);
        _blockPageIndices = blockPageIndices;
        _blockPageSpans = blockPageSpans;
        if (!changed || _sourceModel is not { } model || !IsRealized)
            return;
        if (HeaderSubEditor is { } header)
            DocumentView.ResolveHeaderFooterStyleReferences(header.Document, model, PageNumber - 1, blockPageIndices, blockPageSpans);
        if (FooterSubEditor is { } footer)
            DocumentView.ResolveHeaderFooterStyleReferences(footer.Document, model, PageNumber - 1, blockPageIndices, blockPageSpans);
        if (_chrome is { } chrome && AnchoredHeaderFooterLayers.Count > 0)
        {
            if (VisualTreeHelper.GetParent(chrome) is Panel parent)
                parent.Children.Remove(chrome);
            Child = null;
            Child = AddAnchoredLayers(chrome, model, PageGeometry, new HeaderFooterBandContext(
                PageNumber, _hfPageNumberText, FieldPageCount, SectionOrdinal, SectionPageCount,
                PageNumber - 1, blockPageIndices, blockPageSpans));
        }
    }

    private void BuildChrome()
    {
        var sourceModel = _sourceModel;
        var page = PageGeometry;
        var pageNumber = PageNumber;
        var (pageWidth, _) = PageLayout.PageSizeDip(page);
        var (marginLeft, _, marginRight, _) = PageLayout.MarginsDip(page);
        var (contentWidth, _) = PageLayout.ContentAreaDip(page);
        var footnoteIds = FootnoteIds;
        var endnoteIds = EndnoteIds;
        Body.MinHeight = _bodyMinHeight;

        // ── outer grid: row 0 = header | row 1 = body | row 2 = footnote region | row 3 = footer ──
        // The footnote row is always present but has zero height when there are no footnotes, so
        // the layout is identical to the pre-footnote behaviour for pages without footnotes.
        var stack = new Grid();
        stack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderHeightDip) });    // row 0: header
        stack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                     // row 1: body
        stack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                     // row 2: footnotes
        stack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(FooterHeightDip) });    // row 3: footer

        // ── Phase 4: header region ────────────────────────────────────────────────────────────────
        if (sourceModel is not null && HeaderSlot is not null)
        {
            HeaderSubEditor = BuildHfSubEditor(
                sourceModel, HeaderSlotContent, marginLeft, marginRight, isHeader: true, isActivated: false,
                hfPageNumber: pageNumber, hfPageNumberText: _hfPageNumberText, hfPageCount: FieldPageCount,
                hfSectionOrdinal: SectionOrdinal, hfSectionPageCount: SectionPageCount,
                physicalPageIndex: PageNumber - 1, blockPageIndices: _blockPageIndices, blockPageSpans: _blockPageSpans);
            Grid.SetRow(HeaderSubEditor, 0);
            stack.Children.Add(HeaderSubEditor);
        }
        else
        {
            // Fallback: read-only label (no slot or no source model provided).
            var headerStrip = BuildStrip($"— Page {pageNumber} —", marginLeft, marginRight);
            Grid.SetRow(headerStrip, 0);
            stack.Children.Add(headerStrip);
        }

        if (VisualTreeHelper.GetParent(Body) is Panel bodyParent && !ReferenceEquals(bodyParent, _bodyHost))
            bodyParent.Children.Remove(Body);
        if (Body.Parent is null)
            _bodyHost.Children.Add(Body);
        Grid.SetRow(_bodyHost, 1);
        stack.Children.Add(_bodyHost);

        // ── Footnote / endnote region (row 2) ─────────────────────────────────────────────────────
        // Rendered as a read-only StackPanel: separator rule + one TextBlock per note entry.
        // If neither footnotes nor endnotes are present, the row collapses to zero height.
        var noteIds = endnoteIds is { Count: > 0 } ? endnoteIds : footnoteIds;
        bool isEndnoteBox = endnoteIds is { Count: > 0 };
        if (sourceModel is not null && noteIds is { Count: > 0 })
        {
            var noteRegion = BuildNoteRegion(
                sourceModel, footnoteIds,
                endnoteIds,
                marginLeft, marginRight, contentWidth, isEndnoteBox);

            // Carve the note region out of the fixed page content area instead of appending it below
            // a full-height body -- the same thing Print/Print Preview/PDF do by growing
            // PagePadding.Bottom (see PrintPreviewWindow.ApplyFootnoteBodyReserve and
            // PaginationEngine.ComputeMaxPerPageFootnoteReserveDip) so the page stays a fixed size.
            // Measuring the actual region here (rather than re-deriving the pagination-time reserve
            // estimate) guarantees the subtraction matches exactly what row 2 renders, so
            // header+body+notes+footer sums back to the true, footnote-free page height.
            noteRegion.Measure(new Size(pageWidth, double.PositiveInfinity));
            Body.MinHeight = Math.Max(0, Body.MinHeight - noteRegion.DesiredSize.Height);

            Grid.SetRow(noteRegion, 2);
            stack.Children.Add(noteRegion);
            if (!isEndnoteBox && WpfFootnotePlacement.Resolve(sourceModel, page) == FootnotePlacement.BeneathText)
            {
                var shift = new TranslateTransform();
                noteRegion.RenderTransform = shift;
                // Keep the reserved row at the page bottom; move only its drawing after the body lays out.
                var pending = false;
                void UpdatePlacement()
                {
                    pending = false;
                    if (!Body.IsMeasureValid || !_bodyHost.IsArrangeValid || _bodyHost.ActualHeight <= 0)
                        return;
                    var end = Body.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
                    if (end is null)
                        return;
                    var rect = end.GetCharacterRect(LogicalDirection.Backward);
                    if (rect.IsEmpty || !double.IsFinite(rect.Bottom))
                        return;
                    var bottom = Body.TranslatePoint(new Point(0, rect.Bottom), _bodyHost).Y;
                    var rowTop = _bodyHost.ActualHeight;
                    var top = FreeW.App.Presentation.DocumentView.FootnotePlacementPlanner.BandTop(
                        FootnotePlacement.BeneathText, 0, rowTop + noteRegion.DesiredSize.Height,
                        noteRegion.DesiredSize.Height, bottom);
                    if (Math.Abs(shift.Y - (top - rowTop)) > 0.1)
                        shift.Y = top - rowTop;
                }
                void SchedulePlacement()
                {
                    if (pending) return;
                    pending = true;
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(UpdatePlacement));
                }
                RefreshFootnotePlacement = UpdatePlacement;
                Body.Loaded += (_, _) => SchedulePlacement();
                Body.SizeChanged += (_, _) => SchedulePlacement();
                Body.TextChanged += (_, _) => SchedulePlacement();
                noteRegion.SizeChanged += (_, _) => SchedulePlacement();
            }
        }

        // ── Phase 4: footer region (row 3) ───────────────────────────────────────────────────────
        if (sourceModel is not null && FooterSlot is not null)
        {
            FooterSubEditor = BuildHfSubEditor(
                sourceModel, FooterSlotContent, marginLeft, marginRight, isHeader: false, isActivated: false,
                hfPageNumber: pageNumber, hfPageNumberText: _hfPageNumberText, hfPageCount: FieldPageCount,
                hfSectionOrdinal: SectionOrdinal, hfSectionPageCount: SectionPageCount,
                physicalPageIndex: PageNumber - 1, blockPageIndices: _blockPageIndices, blockPageSpans: _blockPageSpans);
            Grid.SetRow(FooterSubEditor, 3);
            stack.Children.Add(FooterSubEditor);
        }
        else
        {
            var footerStrip = BuildStrip(string.Empty, marginLeft, marginRight);
            Grid.SetRow(footerStrip, 3);
            stack.Children.Add(footerStrip);
        }

        _chrome = stack;
        IsRealized = true;
        Child = AddAnchoredLayers(stack, sourceModel, page, new HeaderFooterBandContext(
            pageNumber, _hfPageNumberText, FieldPageCount, SectionOrdinal, SectionPageCount,
            pageNumber - 1, _blockPageIndices, _blockPageSpans));
    }

    /// <summary>
    /// The page's header/footer drawings that are anchored rather than in the text flow -- positioned
    /// legacy VML text boxes (a circled PAGE number in the margin) and DrawingML floating pictures and
    /// shapes -- drawn at their page positions through the same <see cref="HeaderFooterBandRenderer"/>
    /// layout Print / Print Preview / PDF use, behind or in front of the page text as authored. The
    /// fixed-height header/footer sub-editors cannot host them.
    /// </summary>
    internal IReadOnlyList<PageVisualLayerElement> AnchoredHeaderFooterLayers { get; private set; } = [];

    private UIElement AddAnchoredLayers(
        Grid stack,
        TextDocument? sourceModel,
        PageSettings page,
        HeaderFooterBandContext context)
    {
        if (sourceModel is null)
            return stack;

        var layers = new List<HeaderFooterAnchoredLayers>(2);
        if (HeaderSlot is not null
            && HeaderFooterBandRenderer.RenderAnchoredObjects(sourceModel, HeaderSlotContent, isHeader: true, context, page)
                is { } headerLayers)
        {
            layers.Add(headerLayers);
        }

        if (FooterSlot is not null
            && HeaderFooterBandRenderer.RenderAnchoredObjects(sourceModel, FooterSlotContent, isHeader: false, context, page)
                is { } footerLayers)
        {
            layers.Add(footerLayers);
        }

        if (layers.Count == 0)
            return stack;

        var root = new Grid();
        var hosts = new List<PageVisualLayerElement>();
        foreach (var layer in layers)
        {
            if (layer.Behind is { } behind)
                hosts.Add(new PageVisualLayerElement(behind, layer.Retainer));
        }

        foreach (var host in hosts)
            root.Children.Add(host);
        root.Children.Add(stack);
        foreach (var layer in layers)
        {
            if (layer.Front is { } front)
            {
                var host = new PageVisualLayerElement(front, layer.Retainer);
                hosts.Add(host);
                root.Children.Add(host);
            }
        }

        AnchoredHeaderFooterLayers = hosts;
        return root;
    }

    // ── Phase 4: wrapper-document sub-editor builder ──────────────────────────────────────────────

    /// <summary>
    /// Builds a <see cref="DocumentView"/> sub-editor for a header or footer slot, using the same
    /// wrapper-document pattern as the Wave 11 docked pane.  The wrapper is seeded with the main
    /// document's <c>DefaultRun</c> / <c>DefaultParagraph</c> so fonts match; the slot's
    /// <see cref="HeaderFooter.Paragraphs"/> are transferred directly (preserving run formatting).
    ///
    /// <para>
    /// The sub-editor starts dimmed (Opacity 0.45) to signal it is inactive (Word-style).  A
    /// <c>GotFocus</c> handler removes the dim and a <c>LostFocus</c> handler restores it, so only
    /// the active region is fully opaque.
    /// </para>
    ///
    /// <para>
    /// <strong>Live page numbers (W18):</strong> when <paramref name="hfPageNumber"/> is non-zero,
    /// it is injected into <see cref="DocumentView._renderHfPageNumber"/> / <see cref="DocumentView._renderHfPageCount"/>
    /// immediately before <c>LoadModel</c> and cleared immediately after.  This makes PAGE/NUMPAGES fields
    /// in the slot render as the correct page number without mutating the model's field runs.
    /// </para>
    /// </summary>
    internal static DocumentView BuildHfSubEditor(
        TextDocument sourceModel,
        HeaderFooter? slot,
        double marginLeft,
        double marginRight,
        bool isHeader,
        bool isActivated,
        int hfPageNumber = 0,
        string? hfPageNumberText = null,
        int hfPageCount = 0,
        int hfSectionOrdinal = 0,
        int hfSectionPageCount = 0,
        bool inheritSourceStyles = false,
        IReadOnlyList<FreeW.Core.Model.Block>? blocksOverride = null,
        int physicalPageIndex = -1,
        IReadOnlyList<int>? blockPageIndices = null,
        IReadOnlyList<StyleReferencePageSpan>? blockPageSpans = null)
    {
        // Build wrapper document (same pattern as MainWindow.OpenHeaderFooterPane).
        var wrapper = TextDocument.CreateEmpty();
        wrapper.DefaultRun       = sourceModel.DefaultRun;
        wrapper.DefaultParagraph = sourceModel.DefaultParagraph;
        // The cascade-root flags decide whether an omitted w:line means Word's 1.15 application default or the
        // single-line specification default; a wrapper left at the model default (1.15) would space a
        // package-authored header/footer wider than the body that shares its styles.
        wrapper.UseWordApplicationDefaultLineSpacing = sourceModel.UseWordApplicationDefaultLineSpacing;
        wrapper.UseWordApplicationDefaultRunFormatting = sourceModel.UseWordApplicationDefaultRunFormatting;
        wrapper.IsWordPackageImport = sourceModel.IsWordPackageImport;
        if (inheritSourceStyles)
        {
            // Print composition resolves the slot's paragraphs against the real style catalog, so the
            // Header/Footer styles' centre and right tab stops, fonts and spacing apply as in Word.
            foreach (var (styleId, style) in sourceModel.Styles)
                wrapper.Styles[styleId] = style;
            wrapper.Theme = sourceModel.Theme;
            wrapper.ThemeScriptFonts = sourceModel.ThemeScriptFonts;
            wrapper.Page.DefaultTabStopPt = sourceModel.Page.DefaultTabStopPt;
        }
        wrapper.Blocks.Clear();

        if (blocksOverride is not null)
        {
            // Print composition supplies the exact block sequence (see HeaderFooterBandRenderer).
            foreach (var block in blocksOverride)
                wrapper.Blocks.Add(block);
        }
        else if (slot is not null)
        {
            if (slot.Table is { Rows.Count: > 0 } layoutTable)
            {
                // Preserved side-by-side layout table (e.g. Word's classic Left/Center/Right header/footer
                // building block — see HeaderFooter.Table): seed the wrapper with the TABLE block instead
                // of the flattened paragraph list, so the existing, tested Table rendering DocumentView
                // already uses for body tables draws it as a real side-by-side table here too.
                wrapper.Blocks.Add(layoutTable);
            }
            else
            {
                // A positioned legacy text box (e.g. Word's circled PAGE number in the margin) is drawn
                // at its own page position by the page's anchored layer (see AddAnchoredLayers), not as
                // a line of the strip; CommitOneSlot splices those paragraphs back unchanged.
                foreach (var para in slot.Paragraphs)
                {
                    if (para.LegacyTextBoxFrame is null)
                        wrapper.Blocks.Add(para);
                }
            }
        }
        if (wrapper.Blocks.Count == 0)
            wrapper.Blocks.Add(new FreeW.Core.Model.Paragraph());

        var sub = new DocumentView
        {
            FieldEvaluationDocument = sourceModel,
            MinHeight = HeaderHeightDip - 4,
            MaxHeight = HeaderHeightDip - 4,
            Margin    = new Thickness(marginLeft, 2, marginRight, 2),
            // Transparent background so the page-white shows through.
            Background      = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            // Suppress the built-in scrollbars — the strip has a fixed height.
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility   = ScrollBarVisibility.Disabled,
            // Start dimmed (Word-style: header is inactive until clicked).
            Opacity = isActivated ? 1.0 : 0.45,
        };

        // ── Live page-number injection (W18) ──────────────────────────────────────────────────────
        // Set the thread-static context fields so that PAGE/NUMPAGES field runs in this slot render
        // as the actual page number for this box.  Cleared immediately after LoadModel so the context
        // cannot leak into any subsequent render pass on this thread.
        if (hfPageNumber > 0)
        {
            DocumentView._renderHfPageNumber = hfPageNumber;
            DocumentView._renderHfPageNumberText = hfPageNumberText;
            DocumentView._renderHfPageCount  = hfPageCount > 0 ? hfPageCount : 1;
            DocumentView._renderHfSectionOrdinal = hfSectionOrdinal > 0 ? hfSectionOrdinal : 1;
            DocumentView._renderHfSectionPageCount = hfSectionPageCount > 0 ? hfSectionPageCount : 1;
        }
        try
        {
            sub.LoadModel(wrapper);
            DocumentView.ResolveHeaderFooterStyleReferences(sub.Document, sourceModel, physicalPageIndex, blockPageIndices, blockPageSpans);
            if (isHeader)
                sub.ApplyWordHeaderInlineImageRasterHeights();
        }
        finally
        {
            DocumentView._renderHfPageNumber = 0;
            DocumentView._renderHfPageNumberText = null;
            DocumentView._renderHfPageCount  = 0;
            DocumentView._renderHfSectionOrdinal = 0;
            DocumentView._renderHfSectionPageCount = 0;
        }

        // Dim/undim on focus changes (Word-style activation).
        sub.GotFocus  += (_, _) => sub.Opacity = 1.0;
        sub.LostFocus += (_, _) => sub.Opacity = 0.45;

        return sub;
    }

    // ── Phase 4: commit header/footer sub-editors back to model slots ─────────────────────────────

    /// <summary>
    /// Commits the header sub-editor back to the appropriate slot on <paramref name="hf"/> -- the real
    /// owning section's <see cref="SectionHeadersFooters"/> (<see cref="OwnerSectionHf"/>), not
    /// necessarily this page's own section.  Mirrors the <c>CloseHeaderFooterPane</c> commit pattern.
    /// Called by <see cref="PaginatedCommitCoordinator"/> during panel exit.
    ///
    /// <para>Only the <em>first</em> page box that owns a given (section, slot) pair should call this;
    /// the panel coordinator ensures that only one page box per owning section+slot triggers the
    /// commit.</para>
    /// </summary>
    internal void CommitHeaderSlot(
        DocumentView helper,
        SectionHeadersFooters hf,
        Action<SectionHeadersFooters, HeaderFooterSlotKind, HeaderFooter>? apply = null) =>
        CommitOneSlot(HeaderSubEditor, HeaderSlot, HeaderSlotContent, helper, hf, apply);

    /// <summary>
    /// Commits the footer sub-editor back to the appropriate slot on <paramref name="hf"/> -- the real
    /// owning section's <see cref="SectionHeadersFooters"/> (<see cref="FooterOwnerSectionHf"/>), which
    /// may be a different section than the one <see cref="CommitHeaderSlot"/> writes into. See
    /// <see cref="CommitHeaderSlot"/> for the dedup contract.
    /// </summary>
    internal void CommitFooterSlot(
        DocumentView helper,
        SectionHeadersFooters hf,
        Action<SectionHeadersFooters, HeaderFooterSlotKind, HeaderFooter>? apply = null) =>
        CommitOneSlot(FooterSubEditor, FooterSlot, FooterSlotContent, helper, hf, apply);

    private static void CommitOneSlot(
        DocumentView? subEditor,
        HeaderFooterSlotKind? slot,
        HeaderFooter? original,
        DocumentView helper,
        SectionHeadersFooters hf,
        Action<SectionHeadersFooters, HeaderFooterSlotKind, HeaderFooter>? apply)
    {
        if (subEditor is null || slot is null)
            return;

        // Flush sub-editor edits into its wrapper model.
        subEditor.CommitToModel();

        // Build a new HeaderFooter from the wrapper's blocks (same pattern as
        // MainWindow.CloseHeaderFooterPane).
        var hfOut = new HeaderFooter();
        if (subEditor.Model.Blocks.OfType<FreeW.Core.Model.Table>().FirstOrDefault() is { } editedTable)
        {
            // The wrapper held a preserved layout table (see BuildHfSubEditor): keep editing it as a
            // table instead of silently dropping it back to flattened paragraphs. Also rebuild the
            // back-compat flattened Paragraphs list from the SAME cell paragraph instances (shared
            // identity — mirrors DocxReader.EnumerateTableParagraphs) so every existing paragraph-based
            // consumer keeps seeing the edited text.
            hfOut.Table = editedTable;
            foreach (var row in editedTable.Rows)
                foreach (var cell in row.Cells)
                    foreach (var paragraph in cell.Paragraphs)
                        hfOut.Paragraphs.Add(paragraph);
        }
        else
        {
            foreach (var block in subEditor.Model.Blocks.OfType<FreeW.Core.Model.Paragraph>())
                hfOut.Paragraphs.Add(block);
            SpliceLegacyTextBoxParagraphs(original, hfOut.Paragraphs);
        }

        if (apply is not null)
            apply(hf, slot.Value, hfOut);
        else
            HeaderFooterDialogPlanner.SetSlot(hf, slot.Value, hfOut);
    }

    /// <summary>
    /// Puts the positioned legacy text-box paragraphs that <see cref="BuildHfSubEditor"/> kept out of the
    /// strip back into the committed story at their original positions, unchanged. When the slot held
    /// nothing but text boxes, the empty placeholder line the strip needed is dropped again.
    /// </summary>
    internal static void SpliceLegacyTextBoxParagraphs(
        HeaderFooter? original,
        IList<FreeW.Core.Model.Paragraph> committed)
    {
        if (original is null || original.Table is not null
            || !original.Paragraphs.Any(paragraph => paragraph.LegacyTextBoxFrame is not null))
        {
            return;
        }

        if (original.Paragraphs.All(paragraph => paragraph.LegacyTextBoxFrame is not null)
            && committed.Count == 1
            && committed[0].Runs.Count == 0)
        {
            committed.Clear();
        }

        for (var index = 0; index < original.Paragraphs.Count; index++)
        {
            var paragraph = original.Paragraphs[index];
            if (paragraph.LegacyTextBoxFrame is not null)
                committed.Insert(Math.Min(index, committed.Count), paragraph);
        }
    }

    // ── cross-page caret routing ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Intercepts arrow-key presses at the edges of the page box and routes the caret (or
    /// cross-page selection) to the adjacent page box.
    ///
    /// <list type="bullet">
    ///   <item><c>Down</c> or <c>Right</c> at the document end → next box start.</item>
    ///   <item><c>Up</c> or <c>Left</c> at the document start → previous box end.</item>
    ///   <item><c>Shift+Down/Right</c> at the document end → fires
    ///   <see cref="ShiftArrowBoundaryReached"/> so the panel can extend the cross-page
    ///   selection into the next box.</item>
    ///   <item><c>Shift+Up/Left</c> at the document start → same, backwards.</item>
    /// </list>
    ///
    /// All other keys, and arrow keys that are not at an edge, fall through to the native
    /// <see cref="RichTextBox"/> handler.
    /// </summary>
    internal void OnBodyPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // freew-cc-3: block Enter/Backspace/Delete from mutating a locked content control. Typed
        // characters are gated separately in OnBodyPreviewTextInput; navigation keys (arrows, Home/End,
        // ...) stay unblocked below so the user can still move through and select a locked field, matching
        // Word.
        if (e.Key is Key.Enter or Key.Back or Key.Delete && IsLockedAt(Body.Selection.Start))
        {
            e.Handled = true;
            return;
        }

        bool shiftHeld = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        bool ctrlHeld = (Keyboard.Modifiers & ModifierKeys.Control) != 0;

        // A table row split across pages: a cell's text continues in the same cell on the other page.
        if (!shiftHeld && !ctrlHeld && e.Key is Key.Back or Key.Delete or Key.Left or Key.Right
            && Body.Selection.IsEmpty && CellSeamKey?.Invoke(this, e.Key) == true)
        {
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Back when !ctrlHeld && PreviousBox is not null && Body.Selection.IsEmpty && IsCaretAtDocumentStart():
                BoundaryEditRequested?.Invoke(this, backward: true);
                e.Handled = true;
                break;

            case Key.Delete when !ctrlHeld && NextBox is not null && Body.Selection.IsEmpty && IsCaretAtDocumentEnd():
                BoundaryEditRequested?.Invoke(this, backward: false);
                e.Handled = true;
                break;

            case Key.Home when ctrlHeld:
                DocumentNavigationRequested?.Invoke(this, PageNavigationTarget.DocumentStart, shiftHeld);
                e.Handled = true;
                break;

            case Key.End when ctrlHeld:
                DocumentNavigationRequested?.Invoke(this, PageNavigationTarget.DocumentEnd, shiftHeld);
                e.Handled = true;
                break;

            case Key.PageUp when !ctrlHeld:
                DocumentNavigationRequested?.Invoke(this, PageNavigationTarget.PreviousPage, shiftHeld);
                e.Handled = true;
                break;

            case Key.PageDown when !ctrlHeld:
                DocumentNavigationRequested?.Invoke(this, PageNavigationTarget.NextPage, shiftHeld);
                e.Handled = true;
                break;

            case Key.Down:
            case Key.Right:
                if (NextBox is not null && IsCaretAtDocumentEnd())
                {
                    if (shiftHeld)
                    {
                        // Notify the panel: extend selection into next box.
                        ShiftArrowBoundaryReached?.Invoke(this, movingForward: true);
                        e.Handled = true;
                    }
                    else
                    {
                        MoveCaretToBoxStart(NextBox);
                        // The end of this page and the start of a page that continues its line are one
                        // position: Right moves past the next character, as within a line.
                        if (e.Key == Key.Right && NextBox.StartsWithTextSeam)
                            StepCaret(NextBox, LogicalDirection.Forward);
                        e.Handled = true;
                    }
                }
                break;

            case Key.Up:
            case Key.Left:
                if (PreviousBox is not null && IsCaretAtDocumentStart())
                {
                    if (shiftHeld)
                    {
                        // Notify the panel: extend selection into previous box.
                        ShiftArrowBoundaryReached?.Invoke(this, movingForward: false);
                        e.Handled = true;
                    }
                    else
                    {
                        MoveCaretToBoxEnd(PreviousBox);
                        if (e.Key == Key.Left && StartsWithTextSeam)
                            StepCaret(PreviousBox, LogicalDirection.Backward);
                        e.Handled = true;
                    }
                }
                break;
        }
    }

    /// <summary>freew-cc-3: block a typed character from mutating a locked content control.</summary>
    internal void OnBodyPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (IsLockedAt(Body.Selection.Start))
            e.Handled = true;
    }

    /// <summary>
    /// freew-cc-3: native Paste/Cut CanExecute gate, mirroring
    /// <c>DocumentView.OnPreviewCanExecuteClipboardMutation</c> for this plain RichTextBox.
    /// </summary>
    private void OnBodyPreviewCanExecuteClipboardMutation(object sender, CanExecuteRoutedEventArgs e)
    {
        if ((ReferenceEquals(e.Command, ApplicationCommands.Paste) || ReferenceEquals(e.Command, ApplicationCommands.Cut))
            && IsLockedAt(Body.Selection.Start))
        {
            e.CanExecute = false;
            e.Handled = true;
        }
    }

    /// <summary>Execute-boundary backstop for <see cref="OnBodyPreviewCanExecuteClipboardMutation"/>.</summary>
    private void OnBodyPreviewExecutedClipboardMutation(object sender, ExecutedRoutedEventArgs e)
    {
        if ((ReferenceEquals(e.Command, ApplicationCommands.Paste) || ReferenceEquals(e.Command, ApplicationCommands.Cut))
            && IsLockedAt(Body.Selection.Start))
        {
            e.Handled = true;
        }
    }

    /// <summary>Returns whether the caret is positioned at or past the last insertion point of the document.</summary>
    private bool IsCaretAtDocumentEnd()
    {
        try
        {
            var end = Body.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
            if (end is null)
                return false;
            var caret = Body.CaretPosition.GetInsertionPosition(LogicalDirection.Forward);
            if (caret is null)
                return false;
            return caret.CompareTo(end) >= 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Returns whether the caret is positioned at or before the first insertion point of the document.</summary>
    private bool IsCaretAtDocumentStart()
    {
        try
        {
            var start = Body.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
            if (start is null)
                return false;
            var caret = Body.CaretPosition.GetInsertionPosition(LogicalDirection.Forward);
            if (caret is null)
                return false;
            return caret.CompareTo(start) <= 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Routes the caret to the first insertion position in <paramref name="target"/> and focuses it.
    /// Called when Down/Right is pressed at the end of this box.
    /// </summary>
    private static void MoveCaretToBoxStart(PageBox target)
    {
        target.Body.Focus();
        try
        {
            var start = target.Body.Document.ContentStart
                .GetInsertionPosition(LogicalDirection.Forward);
            if (start is not null)
                target.Body.CaretPosition = start;
        }
        catch { /* caret at default location */ }
    }

    private static void StepCaret(PageBox target, LogicalDirection direction)
    {
        try
        {
            if (target.Body.CaretPosition.GetNextInsertionPosition(direction) is { } next)
                target.Body.CaretPosition = next;
        }
        catch { /* caret stays at the page edge */ }
    }

    /// <summary>
    /// Routes the caret to the last insertion position in <paramref name="target"/> and focuses it.
    /// Called when Up/Left is pressed at the start of this box.
    /// </summary>
    private static void MoveCaretToBoxEnd(PageBox target)
    {
        target.Body.Focus();
        try
        {
            var end = target.Body.Document.ContentEnd
                .GetInsertionPosition(LogicalDirection.Backward);
            if (end is not null)
                target.Body.CaretPosition = end;
        }
        catch { /* caret at default location */ }
    }

    // ── helpers ───────────────────────────────────────────────────────────────────────────────────

    private static Border BuildStrip(string text, double padLeft, double padRight)
    {
        var label = new TextBlock
        {
            Text = text,
            Foreground = new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)),
            FontSize = 10,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        return new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF5)),
            Padding = new Thickness(padLeft, 2, padRight, 2),
            Child = label
        };
    }

    // ── Footnote / endnote region builder ─────────────────────────────────────────────────────────

    /// <summary>
    /// Builds the read-only note region displayed at the bottom of a page (above the footer).
    /// For footnotes: a short horizontal separator rule (matching Word's footnote separator) followed
    /// by the footnote texts in smaller type, each prefixed with a superscript number matching the
    /// body reference mark.  For the synthetic endnotes page: a heading "Endnotes" + separator +
    /// numbered endnote texts.
    ///
    /// <para>The region is read-only (not a RichTextBox sub-editor) because footnote content round-
    /// trips through the model, not through the page-box commit path.</para>
    /// </summary>
    private static StackPanel BuildNoteRegion(
        TextDocument model,
        IReadOnlyList<int> footnoteIds,
        IReadOnlyList<int> endnoteIds,
        double marginLeft,
        double marginRight,
        double contentWidth,
        bool isEndnotePage)
    {
        var panel = new StackPanel { Orientation = Orientation.Vertical };
        double textSizePx = FootnoteTextSizePt * (96.0 / 72.0);
        var plan = footnoteIds.Count > 0
            ? DocumentNoteRegionPlanner.BuildFootnoteRegion(model, footnoteIds, pageNumber: 1, contentWidth, WpfNoteTextMeasure.Measure)
            : DocumentNoteRegionPlanner.BuildEndnoteRegion(model, endnoteIds, pageNumber: 1, contentWidth, isEndnotePage, WpfNoteTextMeasure.Measure);

        if (plan.Kind == DocumentNoteRegionKind.Footnotes && plan.Rows.Count > 0)
        {
            // ── Footnote separator rule ────────────────────────────────────────────────────────────
            // Word renders a ~50mm (about 1/3 of the text column) horizontal rule.
            panel.Children.Add(new Border
            {
                Height = FootnoteSeparatorHeight,
                Width = plan.SeparatorWidthDip,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(marginLeft, 4, 0, 2),
                Background = Brushes.Black
            });

            // ── Footnote text entries ──────────────────────────────────────────────────────────────
            foreach (var row in plan.Rows)
            {
                panel.Children.Add(BuildNoteTextBlock(
                    row.Label,
                    row.Text,
                    marginLeft,
                    marginRight,
                    textSizePx));
            }
        }

        if (plan.Kind == DocumentNoteRegionKind.Endnotes && plan.Rows.Count > 0)
        {
            // ── Endnotes page heading + separator ─────────────────────────────────────────────────
            if (isEndnotePage)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = plan.Heading ?? "Endnotes",
                    FontSize = textSizePx + 2,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(marginLeft, 8, marginRight, 2)
                });
            }

            panel.Children.Add(new Border
            {
                Height = FootnoteSeparatorHeight,
                Width = plan.SeparatorWidthDip,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(marginLeft, 2, marginRight, 2),
                Background = Brushes.Black
            });

            // ── Endnote text entries ───────────────────────────────────────────────────────────────
            foreach (var row in plan.Rows)
            {
                panel.Children.Add(BuildNoteTextBlock(
                    row.Label,
                    row.Text,
                    marginLeft,
                    marginRight,
                    textSizePx));
            }
        }

        return panel;
    }

    /// <summary>
    /// Builds one note entry line: a superscript number label followed by the note text.
    /// The number visually matches the in-body reference superscript.
    /// </summary>
    private static TextBlock BuildNoteTextBlock(
        string number,
        string text,
        double marginLeft,
        double marginRight,
        double textSizePx)
    {
        var tb = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(marginLeft, 1, marginRight, 1),
            FontSize = textSizePx
        };

        if (!string.IsNullOrEmpty(number))
        {
            tb.Inlines.Add(new System.Windows.Documents.Run(number)
            {
                BaselineAlignment = BaselineAlignment.Superscript,
                FontSize = textSizePx * 0.75
            });
            tb.Inlines.Add(new System.Windows.Documents.Run(" "));
        }
        else
        {
            tb.Inlines.Add(new System.Windows.Documents.Run("\u200B")
            {
                BaselineAlignment = BaselineAlignment.Superscript,
                FontSize = textSizePx * 0.75
            });
        }

        tb.Inlines.Add(new System.Windows.Documents.Run(text));

        return tb;
    }
}

/// <summary>
/// Hosts a page body. The paginator lets a page's last line overhang its content box into the bottom
/// margin (print draws it there); the body then measures that much taller than the page, and this host
/// lets it overhang into its own bottom margin instead of making the page taller. Only text running
/// past the bottom margin (content the paginator could not place elsewhere) still grows the page.
/// </summary>
internal sealed class PageBodyHost : Panel
{
    /// <summary>How far the body may run past the page's content area without growing the page.</summary>
    internal double BottomOverhang { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = 0.0;
        var height = 0.0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(availableSize);
            var desired = child.DesiredSize;
            var minimum = child is FrameworkElement element ? element.MinHeight : 0;
            var overhang = Math.Min(BottomOverhang, Math.Max(0, desired.Height - minimum));
            width = Math.Max(width, desired.Width);
            height = Math.Max(height, desired.Height - overhang);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (UIElement child in InternalChildren)
            child.Arrange(new Rect(0, 0, finalSize.Width, Math.Max(finalSize.Height, child.DesiredSize.Height)));
        return finalSize;
    }
}
