using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // DOCX is the independent resource/opaque-payload base, not an in-memory rendering-policy
    // oracle. Reopening materializes defaults, inherited cell properties and native chart settings.
    // Restore exact source policy only onto structurally matched, independently owned counterparts.
    private static TextDocument CreateDrawingPreviewSnapshot(TextDocument source) =>
        CreateDrawingPreviewSnapshot(source, out _);

    private static TextDocument CreateDrawingPreviewSnapshot(TextDocument source, out DrawingPreviewPolicyMap mapping,
        Paragraph? emptyCompositionParagraph = null)
    {
        var snapshot = DocxSnapshotCodec.Clone(source);
        mapping = new DrawingPreviewPolicyMap(emptyCompositionParagraph);
        mapping.Blocks(source.Blocks, snapshot.Blocks);
        var sourceSections = source.Sections;
        var targetSections = snapshot.Sections;
        mapping.Require(sourceSections.Count == targetSections.Count);
        for (var index = 0; index < sourceSections.Count; index++)
        {
            CopyPreviewPagePolicy(sourceSections[index].Page, targetSections[index].Page);
            var from = sourceSections[index].HeadersFooters;
            var to = targetSections[index].HeadersFooters;
            mapping.Header(from.Header, to.Header); mapping.Header(from.Footer, to.Footer);
            mapping.Header(from.FirstHeader, to.FirstHeader); mapping.Header(from.FirstFooter, to.FirstFooter);
            mapping.Header(from.EvenHeader, to.EvenHeader); mapping.Header(from.EvenFooter, to.EvenFooter);
        }
        mapping.Require(source.Footnotes.Keys.ToHashSet().SetEquals(snapshot.Footnotes.Keys));
        foreach (var (id, note) in source.Footnotes)
        {
            var to = snapshot.Footnotes[id]; mapping.Require(note.HasOrderedBlocks == to.HasOrderedBlocks);
            if (note.HasOrderedBlocks) mapping.Blocks(note.OrderedBlocks!, to.OrderedBlocks!);
            else mapping.Paragraphs(note.Content, to.Content);
        }
        mapping.Require(source.Endnotes.Keys.ToHashSet().SetEquals(snapshot.Endnotes.Keys));
        foreach (var (id, note) in source.Endnotes)
        {
            var to = snapshot.Endnotes[id]; mapping.Require(note.HasOrderedBlocks == to.HasOrderedBlocks);
            if (note.HasOrderedBlocks) mapping.Blocks(note.OrderedBlocks!, to.OrderedBlocks!);
            else mapping.Paragraphs(note.Content, to.Content);
        }
        mapping.Require(source.Comments.Keys.ToHashSet().SetEquals(snapshot.Comments.Keys));
        foreach (var (id, comment) in source.Comments) mapping.Comment(comment, snapshot.Comments[id]);

        snapshot.DefaultRun = source.DefaultRun;
        snapshot.DefaultParagraph = CopyPreviewParagraphPolicy(source.DefaultParagraph);
        snapshot.UseWordApplicationDefaultLineSpacing = source.UseWordApplicationDefaultLineSpacing;
        snapshot.UseWordApplicationDefaultRunFormatting = source.UseWordApplicationDefaultRunFormatting;
        snapshot.CompatibilityMode = source.CompatibilityMode;
        snapshot.CompatibilityFlags.Clear(); snapshot.CompatibilityFlags.AddRange(source.CompatibilityFlags);
        snapshot.PageBordersDoNotSurroundHeader = source.PageBordersDoNotSurroundHeader;
        snapshot.PageBordersDoNotSurroundFooter = source.PageBordersDoNotSurroundFooter;
        snapshot.Preserved.DocumentDefaults = source.Preserved.DocumentDefaults?.Duplicate();
        snapshot.Theme = source.Theme with { NativeResources = source.Theme.NativeResources };
        var independentNumbering = snapshot.Styles.ToDictionary(pair => pair.Key, pair => pair.Value.PreservedNumbering);
        snapshot.Styles.Clear();
        foreach (var (id, style) in source.Styles)
        {
            mapping.Require(style.PreservedNumbering is null || independentNumbering.GetValueOrDefault(id) is not null);
            snapshot.Styles[id] = new DocumentStyle(style)
            {
                Paragraph = CopyPreviewParagraphPolicy(style.Paragraph),
                // The record/strings are immutable, but the preserved native numbering object belongs
                // to the independently read snapshot rather than the mutable source catalog.
                PreservedNumbering = style.PreservedNumbering is null ? null : independentNumbering[id]
            };
        }
        return snapshot;
    }

    private static ParagraphFormatting CopyPreviewParagraphPolicy(ParagraphFormatting source) =>
        source with { TabStops = source.TabStops.ToArray() };

    private sealed class DrawingPreviewPolicyMap
    {
        private readonly Paragraph? _emptyCompositionParagraph;
        public DrawingPreviewPolicyMap() { }
        public DrawingPreviewPolicyMap(Paragraph? emptyCompositionParagraph) =>
            _emptyCompositionParagraph = emptyCompositionParagraph;
        private readonly Dictionary<object, object> _mapped = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<object, object> _reverseMapped = new(ReferenceEqualityComparer.Instance);
        private int _depth;
        public Paragraph? ParagraphCounterpart(Paragraph source) =>
            _mapped.TryGetValue(source, out var target) ? target as Paragraph : null;
        public void Require(bool condition)
        {
            if (!condition) throw new NotSupportedException("The preview snapshot cannot preserve this source path.");
        }
        private bool Enter(object source, object target)
        {
            Require(!ReferenceEquals(source, target));
            if (_mapped.TryGetValue(source, out var previous))
            {
                Require(ReferenceEquals(previous, target));
                return false;
            }
            Require(!_reverseMapped.ContainsKey(target));
            Require(++_depth <= 128);
            _mapped.Add(source, target);
            _reverseMapped.Add(target, source);
            return true;
        }
        private void Leave() => _depth--;

        public void Blocks(IReadOnlyList<Block> source, IReadOnlyList<Block> target)
        {
            Require(source.Count == target.Count);
            for (var index = 0; index < source.Count; index++)
                switch (source[index], target[index])
                {
                    case (Paragraph from, Paragraph to): Paragraph(from, to); break;
                    case (Table from, Table to): Table(from, to); break;
                    case (AltChunkBlock from, AltChunkBlock to): Require(from.PreservedPartName == to.PreservedPartName); break;
                    default: throw new NotSupportedException("No preview mapping exists for this block kind.");
                }
        }
        public void Paragraphs(IReadOnlyList<Paragraph> source, IReadOnlyList<Paragraph> target)
        {
            Require(source.Count == target.Count);
            for (var index = 0; index < source.Count; index++) Paragraph(source[index], target[index]);
        }
        private void Paragraph(Paragraph source, Paragraph target)
        {
            if (!Enter(source, target)) return;
            try
            {
                // The preedit caller supplies only its currently admitted literal paragraph.
                // Repair the codec's known empty-text omission on the independently read graph;
                // every other preview path still requires exact source/decoded run counts.
                if (ReferenceEquals(source, _emptyCompositionParagraph) && source.Runs.Count == 1
                    && source.Runs[0].Text.Length == 0 && target.Runs.Count == 0)
                    target.Runs.Add(DocumentModelCloner.CloneRun(source.Runs[0], RevisionClonePolicy.Preserve));
                Require(source.Runs.Count == target.Runs.Count);
                target.Formatting = CopyPreviewParagraphPolicy(source.Formatting);
                target.StyleId = source.StyleId;
                target.MarkFormatting = source.MarkFormatting;
                for (var index = 0; index < source.Runs.Count; index++) Run(source.Runs[index], target.Runs[index]);
            }
            finally { Leave(); }
        }
        private void Run(Run source, Run target)
        {
            if (!Enter(source, target)) return;
            try
            {
                Require(source.Text == target.Text && Kind(source) == Kind(target));
                target.Formatting = source.Formatting;
                target.StyleId = source.StyleId;
                if (source.Chart is { } chart) Chart(chart, target.Chart!);
                if (source.SmartArt is { } art) SmartArt(art, target.SmartArt!);
                if (source.Shape is { } shape) Shape(shape, target.Shape!);
                if (source.DrawingGroup is { } group) Group(group, target.DrawingGroup!);
                // Controls, complex fields and preserved previews stay on the independent snapshot.
                // No retained mutable payload from DocumentModelCloner is installed into this graph.
            }
            finally { Leave(); }
        }
        private static string Kind(Run run) => string.Join("/", new[]
        {
            run.Image is not null, run.Equation is not null, run.Shape is not null, run.WordArt is not null,
            run.Chart is not null, run.SmartArt is not null, run.DrawingGroup is not null,
            run.EmbeddedObject is not null, run.Ruby is not null, run.Control is not null,
            run.ComplexField is not null, run.PreservedDrawing is not null
        }.Select(value => value ? "1" : "0"));
        private void Table(Table source, Table target)
        {
            if (!Enter(source, target)) return;
            try
            {
                Require(source.Rows.Count == target.Rows.Count);
                target.Formatting = source.Formatting; target.TableStyleId = source.TableStyleId;
                target.Borders = source.Borders; target.PreferredWidthPt = source.PreferredWidthPt;
                target.PreferredWidthPercent = source.PreferredWidthPercent;
                target.Alignment = source.Alignment; target.IndentFromLeftPt = source.IndentFromLeftPt;
                target.FloatingPosition = source.FloatingPosition; target.FloatingTableAllowsOverlap = source.FloatingTableAllowsOverlap;
                target.RightToLeft = source.RightToLeft; target.DefaultCellMargins = source.DefaultCellMargins;
                target.CellSpacingPt = source.CellSpacingPt; target.AutoFit = source.AutoFit;
                target.ColumnWidthsPt.Clear(); target.ColumnWidthsPt.AddRange(source.ColumnWidthsPt);
                for (var rowIndex = 0; rowIndex < source.Rows.Count; rowIndex++)
                {
                    var row = source.Rows[rowIndex]; var to = target.Rows[rowIndex];
                    Require(row.Cells.Count == to.Cells.Count && row.GridBefore == to.GridBefore && row.GridAfter == to.GridAfter);
                    to.HeightPt = row.HeightPt; to.HeightRule = row.HeightRule;
                    to.AllowBreakAcrossPages = row.AllowBreakAcrossPages; to.IsRepeatingHeader = row.IsRepeatingHeader;
                    for (var index = 0; index < row.Cells.Count; index++)
                    {
                        var cell = row.Cells[index]; var dest = to.Cells[index];
                        Require(cell.GridSpan == dest.GridSpan && cell.VerticalMerge == dest.VerticalMerge
                            && cell.NestedTables.Count == dest.NestedTables.Count
                            && cell.NestedTableParagraphOffsets.SequenceEqual(dest.NestedTableParagraphOffsets));
                        dest.ShadingColorHex = cell.ShadingColorHex; dest.PreferredWidth = cell.PreferredWidth;
                        dest.VerticalAlignment = cell.VerticalAlignment; dest.Margins = cell.Margins;
                        dest.Borders = cell.Borders; dest.TextDirection = cell.TextDirection;
                        dest.WrapText = cell.WrapText; dest.FitText = cell.FitText;
                        Paragraphs(cell.Paragraphs, dest.Paragraphs);
                        for (var nested = 0; nested < cell.NestedTables.Count; nested++) Table(cell.NestedTables[nested], dest.NestedTables[nested]);
                    }
                }
            }
            finally { Leave(); }
        }
        public void Header(HeaderFooter? source, HeaderFooter? target)
        {
            Require((source is null) == (target is null));
            if (source is null || target is null || !Enter(source, target)) return;
            try
            {
                Require(source.HasOrderedBlocks == target.HasOrderedBlocks);
                if (source.HasOrderedBlocks) Blocks(source.OrderedBlocks!, target.OrderedBlocks!);
                else
                {
                    Require((source.Table is null) == (target.Table is null));
                    if (source.Table is { } table) Table(table, target.Table!);
                    Paragraphs(source.Paragraphs, target.Paragraphs);
                }
            }
            finally { Leave(); }
        }
        public void Comment(Comment source, Comment target)
        {
            if (!Enter(source, target)) return;
            try
            {
                Require(source.Id == target.Id && source.Replies.Count == target.Replies.Count);
                Paragraphs(source.Content, target.Content);
                for (var index = 0; index < source.Replies.Count; index++) Comment(source.Replies[index], target.Replies[index]);
            }
            finally { Leave(); }
        }
        private void Chart(Chart source, Chart target)
        {
            // All three are init-only value records: preserve original authored nulls AND imported
            // nonnull settings, leaving independent mutable data/series/resource payloads intact.
            target.NativeVisualSettings = source.NativeVisualSettings;
            target.NativeTextSizes = source.NativeTextSizes;
            target.AuthoredTextSizes = source.AuthoredTextSizes;
            target.StyleId = source.StyleId; target.ColorSchemeId = source.ColorSchemeId; target.QuickLayoutId = source.QuickLayoutId;
            target.WidthPt = source.WidthPt; target.HeightPt = source.HeightPt;
            target.Placement = source.Placement?.Clone();
        }
        private void SmartArt(SmartArt source, SmartArt target)
        {
            target.StyleId = source.StyleId; target.ColorSchemeId = source.ColorSchemeId;
            target.WidthPt = source.WidthPt; target.HeightPt = source.HeightPt;
            target.Placement = source.Placement?.Clone();
        }
        private void Shape(Shape source, Shape target) => Paragraphs(source.TextParagraphs, target.TextParagraphs);
        private void Group(global::FreeW.Core.Model.DrawingGroup source, global::FreeW.Core.Model.DrawingGroup target)
        {
            if (!Enter(source, target)) return;
            try
            {
                Require(source.Children.Count == target.Children.Count);
                for (var index = 0; index < source.Children.Count; index++)
                    switch (source.Children[index], target.Children[index])
                    {
                        case (Chart from, Chart to): Chart(from, to); break;
                        case (SmartArt from, SmartArt to): SmartArt(from, to); break;
                        case (Shape from, Shape to): Shape(from, to); break;
                        case (global::FreeW.Core.Model.DrawingGroup from, global::FreeW.Core.Model.DrawingGroup to): Group(from, to); break;
                        case (InlineImage, InlineImage): break;
                        case (WordArt, WordArt): break;
                        default: throw new NotSupportedException("No preview mapping exists for this drawing child.");
                    }
            }
            finally { Leave(); }
        }
    }

    private static void CopyPreviewPagePolicy(PageSettings source, PageSettings target)
    {
        var detached = source.Clone();
        target.WidthPt = detached.WidthPt;
        target.HeightPt = detached.HeightPt;
        target.MarginLeftPt = detached.MarginLeftPt;
        target.MarginRightPt = detached.MarginRightPt;
        target.MarginTopPt = detached.MarginTopPt;
        target.MarginBottomPt = detached.MarginBottomPt;
        target.Landscape = detached.Landscape;
        target.GutterPt = detached.GutterPt;
        target.HeaderDistancePt = detached.HeaderDistancePt;
        target.FooterDistancePt = detached.FooterDistancePt;
        target.MirrorMargins = detached.MirrorMargins;
        target.GutterAtTop = detached.GutterAtTop;
        target.ColumnCount = detached.ColumnCount;
        target.ColumnSpacingPt = detached.ColumnSpacingPt;
        target.ColumnsLineBetween = detached.ColumnsLineBetween;
        target.ColumnWidthsPt = detached.ColumnWidthsPt;
        target.PageBorder = detached.PageBorder;
        target.Watermark = detached.Watermark;
        target.WatermarkOptions = detached.WatermarkOptions;
        target.LineNumberMode = detached.LineNumberMode;
        target.LineNumberCountBy = detached.LineNumberCountBy;
        target.LineNumberStartAt = detached.LineNumberStartAt;
        target.PageNumberFormat = detached.PageNumberFormat;
        target.PageNumberStartAt = detached.PageNumberStartAt;
        target.PageNumberChapterStyleLevel = detached.PageNumberChapterStyleLevel;
        target.PageNumberChapterSeparator = detached.PageNumberChapterSeparator;
        target.AutoHyphenation = detached.AutoHyphenation;
        target.HyphenationZonePt = detached.HyphenationZonePt;
        target.ConsecutiveHyphenLimit = detached.ConsecutiveHyphenLimit;
        target.DoNotHyphenateCaps = detached.DoNotHyphenateCaps;
        target.DefaultTabStopPt = detached.DefaultTabStopPt;
        target.VerticalAlignment = detached.VerticalAlignment;
        target.DifferentFirstPage = detached.DifferentFirstPage;
        target.DifferentOddEvenPages = detached.DifferentOddEvenPages;
        target.BackgroundColorHex = detached.BackgroundColorHex;
    }
}
