using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>
/// Actual BODY pagination at an inline-table boundary. Heights are literal authored Exact advances,
/// with zero paragraph gaps/cell margins/borders. No production pagination planner supplies expected
/// page numbers or capacity. Oversized rows test bounded fallback, not an invented row-fragment model.
/// </summary>
public sealed class KeepWithNextTablePaginationTests
{
    private const double DipPerPoint = 4d / 3;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("kept-first-row")]
    [InlineData("non-kept")]
    [InlineData("kept-chain")]
    [InlineData("tail-not-reserved")]
    [InlineData("repeated-header")]
    [InlineData("repeated-header-no-keep")]
    [InlineData("huge-splittable")]
    [InlineData("huge-cantsplit")]
    [InlineData("overpage-chain")]
    [InlineData("section-barrier")]
    [InlineData("header-capacity")]
    public Task ActualParagraphAndFirstVisibleTableRowUseOneBoundedKeepReservation(string scenario) => Run(() =>
    {
        if (scenario == "header-capacity") { HeaderCapacity(); return; }
        using var fixture = Create(scenario);
        try
        {
            var actual = Capture(fixture);
            fixture.AssertSource();
            var capacity = fixture.Document.Page.HeightPt - fixture.Document.Page.MarginTopPt - fixture.Document.Page.MarginBottomPt;
            capacity.Should().Be(180, "300pt paper minus two authored60pt margins is an independently known body capacity");
            switch (scenario)
            {
                case "kept-first-row":
                    //100pt prefix leaves80pt:20pt heading fits alone, but heading+80pt row does not.
                    (20d + 80).Should().BeGreaterThan(capacity - 100).And.BeLessThan(capacity);
                    On(actual, "FILL", 0); On(actual, "HEADING", 1); On(actual, "ROW0", 1);
                    Before(actual, "HEADING", "ROW0"); actual.Papers.Should().HaveCount(2);
                    break;
                case "non-kept":
                    On(actual, "FILL", 0); On(actual, "HEADING", 0); On(actual, "ROW0", 1);
                    actual.Papers.Should().HaveCount(2);
                    break;
                case "kept-chain":
                    // Both20pt paragraphs fit in the80pt remainder; their60pt terminal row does not.
                    (20d + 20 + 60).Should().BeGreaterThan(capacity - 100).And.BeLessThan(capacity);
                    On(actual, "HEADING", 1); On(actual, "SUBHEAD", 1); On(actual, "ROW0", 1);
                    Before(actual, "HEADING", "SUBHEAD"); Before(actual, "SUBHEAD", "ROW0");
                    actual.Papers.Should().HaveCount(2);
                    break;
                case "tail-not-reserved":
                    // The whole140pt table fits on a fresh page, but need not move its heading:
                    // heading+first40pt row fits the80pt remainder. Reserving140pt is a regression.
                    (20d + 40).Should().BeLessThan(capacity - 100);
                    (20d + 40 + 50 + 50).Should().BeGreaterThan(capacity - 100).And.BeLessThan(capacity);
                    On(actual, "HEADING", 0); On(actual, "ROW0", 0); On(actual, "ROW1", 1); On(actual, "ROW2", 1);
                    actual.Papers.Should().HaveCount(2);
                    break;
                case "repeated-header":
                    // This header paragraph explicitly keeps with the first BODY row. That is
                    // authored keepNext, NOT an automatic grouping implication of tblHeader.
                    fixture.Table.Rows[0].Cells[0].Paragraphs.Single().Formatting.KeepWithNext.Should().BeTrue();
                    (20d + 30 + 80).Should().BeGreaterThan(capacity - 100).And.BeLessThan(capacity);
                    (20d + 30 + 80 + 80).Should().BeGreaterThan(capacity,
                        "the terminal table must not be reserved whole just to satisfy its leading kept group");
                    On(actual, "HEADING", 1);
                    actual.Markers["ROW0"].Select(point => point.Page).Should().Equal(1, 2);
                    On(actual, "ROW1", 1); On(actual, "ROW2", 2);
                    actual.Papers.Should().HaveCount(3);
                    foreach (var page in new[] { 1, 2 })
                        actual.Markers["ROW0"].Single(point => point.Page == page).Baseline.Y.Should()
                            .BeLessThan(actual.Markers[page == 1 ? "ROW1" : "ROW2"].Single().Baseline.Y);
                    break;
                case "repeated-header-no-keep":
                    // Separate existing repetition-only source contract. Do not infer this
                    // compatibility behavior proves Word/WPF automatically allows orphan headers.
                    fixture.Table.Rows[0].Cells[0].Paragraphs.Single().Formatting.KeepWithNext.Should().BeFalse();
                    (20d + 30).Should().BeLessThan(capacity - 100);
                    On(actual, "HEADING", 0);
                    actual.Markers["ROW0"].Select(point => point.Page).Should().Equal(0, 1, 2);
                    On(actual, "ROW1", 1); On(actual, "ROW2", 2); actual.Papers.Should().HaveCount(3);
                    break;
                case "huge-splittable":
                case "huge-cantsplit":
                    // This source API supplies no certified within-row fragment height. A row
                    // taller than an entire page must not cause repeated keep-driven blank pages.
                    fixture.Table.Rows[0].HeightPt.Should().Be(300);
                    fixture.Table.Rows[0].AllowBreakAcrossPages.Should().Be(scenario == "huge-splittable");
                    (20 + fixture.Table.Rows[0].HeightPt!.Value).Should().BeGreaterThan(capacity);
                    actual.Papers.Length.Should().BeInRange(1, 4);
                    On(actual, "HEADING", 0); Before(actual, "HEADING", "ROW0");
                    using (var ordinary = Create(scenario, keep: false))
                    {
                        var reference = Capture(ordinary);
                        actual.Papers.Should().HaveCount(reference.Papers.Length);
                        SamePosition(actual, reference, "HEADING"); SamePosition(actual, reference, "ROW0");
                        ordinary.AssertSource();
                    }
                    break;
                case "overpage-chain":
                    (10d * 20 + 40).Should().BeGreaterThan(capacity);
                    // OOXML keepNext: an oversized kept set starts on a new page and then flows
                    // with breaks as needed. The preceding unkept FILL is not part of that set.
                    On(actual, "FILL", 0); On(actual, "CHAIN00", 1);
                    actual.Papers.Length.Should().BeInRange(3, 4);
                    var chain = Enumerable.Range(0, 10).Select(index => $"CHAIN{index:D2}").Append("ROW0").ToArray();
                    for (var index = 1; index < chain.Length; index++) Before(actual, chain[index - 1], chain[index]);
                    foreach (var page in Enumerable.Range(0, actual.Papers.Length))
                        actual.Markers.Values.SelectMany(points => points).Should().Contain(point => point.Page == page,
                            "these ordinary chain fixtures have no authored empty-page barrier");
                    break;
                case "section-barrier":
                    fixture.Heading.SectionBreak.Should().NotBeNull();
                    fixture.Heading.SectionBreak!.BreakKind.Should().Be(SectionBreakKind.NextPage);
                    On(actual, "HEADING", 0); On(actual, "ROW0", 1);
                    actual.Papers.Should().HaveCount(2, "keep must not pull the preceding section over its explicit barrier");
                    break;
            }
        }
        finally { fixture.AssertSource(); }
    });

    private static void HeaderCapacity()
    {
        using var shortHeader = Create("header-capacity", headerHeight: 20);
        using var tallHeader = Create("header-capacity", headerHeight: 60);
        try
        {
            var ordinary = Capture(shortHeader); var reserved = Capture(tallHeader);
            // Header starts at10pt. A60pt Exact advance ends at70pt, below the30pt authored
            // margin. No estimated table height or private header-body-area status is consulted.
            var shortCapacity = 300 - 30 - Math.Max(30, 10 + 20);
            var tallCapacity = 300 - 30 - Math.Max(30, 10 + 60);
            shortCapacity.Should().Be(240); tallCapacity.Should().Be(200);
            (20d + 60).Should().BeLessThan(shortCapacity - 130).And.BeGreaterThan(tallCapacity - 130);
            On(ordinary, "HEADING", 0); On(ordinary, "ROW0", 0);
            On(reserved, "HEADING", 1); On(reserved, "ROW0", 1);
            ordinary.Papers.Should().HaveCount(1); reserved.Papers.Should().HaveCount(2);
            var firstBody = reserved.Markers["FILL"].Single();
            var header = reserved.Markers["HEADER"].Single(point => point.Page == 0);
            firstBody.Baseline.Y.Should().BeGreaterThan(header.Baseline.Y,
                "the actual enlarged header, not just its source property, must paint above BODY");
            // Same face/size gives the same baseline offset; the40pt extra occupied header extent
            // is observable as a BODY-origin shift independently of the keep-with-next assertion.
            (firstBody.Baseline.Y - ordinary.Markers["FILL"].Single().Baseline.Y)
                .Should().BeApproximately(40 * DipPerPoint, .05);
        }
        finally { shortHeader.AssertSource(); tallHeader.AssertSource(); }
    }

    private static Fixture Create(string scenario, bool keep = true, double headerHeight = 0)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
        document.Page.WidthPt = 612; document.Page.HeightPt = 300;
        document.Page.MarginTopPt = scenario == "header-capacity" ? 30 : 60;
        document.Page.MarginBottomPt = scenario == "header-capacity" ? 30 : 60;
        document.Page.MarginLeftPt = document.Page.MarginRightPt = 72;
        document.Page.HeaderDistancePt = 10;
        var markers = new Dictionary<string, Color>(StringComparer.Ordinal);
        Paragraph Text(string token, double height, bool kept = false)
        {
            var index = markers.Count + 1;
            var color = Color.FromRgb(64, (byte)(48 + index * 3), (byte)(80 + index * 5));
            markers.Add(token, color);
            return new Paragraph
            {
                Formatting = ParagraphFormatting.Default with
                {
                    LineRule = LineSpacingRule.Exact, LineHeightPt = height, LineSpacingIsSet = true,
                    SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
                    KeepWithNext = kept, KeepWithNextIsSet = true,
                    KeepLinesTogether = false, KeepLinesTogetherIsSet = true,
                    WidowControl = false, WidowControlIsSet = true,
                },
                Runs = { new ModelRun(token, DocumentEmbeddedFontTests.Formatting() with
                    { ColorHex = $"#{color.R:X2}{color.G:X2}{color.B:X2}" }) },
            };
        }

        if (headerHeight > 0) document.Header = HeaderFooter.FromOrderedBlocks([Text("HEADER", headerHeight)]);
        var prefixHeight = scenario is "huge-splittable" or "huge-cantsplit" ? 40
            : scenario == "overpage-chain" ? 20 : scenario == "header-capacity" ? 130 : 100;
        document.Blocks.Add(Text("FILL", prefixHeight));
        Paragraph heading;
        if (scenario == "overpage-chain")
        {
            heading = Text("CHAIN00", 20, keep); document.Blocks.Add(heading);
            for (var index = 1; index < 10; index++) document.Blocks.Add(Text($"CHAIN{index:D2}", 20, keep));
        }
        else
        {
            heading = Text("HEADING", 20, keep && scenario != "non-kept"); document.Blocks.Add(heading);
            if (scenario == "kept-chain") document.Blocks.Add(Text("SUBHEAD", 20, keep));
        }
        if (scenario == "section-barrier") heading.SectionBreak = new Section(document.Page.Clone(), SectionBreakKind.NextPage);
        var heights = scenario switch
        {
            "kept-chain" or "header-capacity" => new[] { 60d },
            "tail-not-reserved" => new[] { 40d, 50, 50 },
            "repeated-header" or "repeated-header-no-keep" => new[] { 30d, 80, 80 },
            "huge-splittable" or "huge-cantsplit" => new[] { 300d },
            "overpage-chain" => new[] { 40d },
            _ => new[] { 80d },
        };
        var table = Table.Create(heights.Length, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 360;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360); table.DefaultCellMargins = new TableCellMargins(0, 0, 0, 0);
        var repeat = scenario is "repeated-header" or "repeated-header-no-keep";
        table.Formatting = table.Formatting with { Borders = false, HeaderRow = false, BandedRows = false, RepeatHeaderRow = repeat };
        for (var row = 0; row < heights.Length; row++)
        {
            table.Rows[row].HeightPt = heights[row]; table.Rows[row].HeightRule = TableRowHeightRule.Exact;
            table.Rows[row].AllowBreakAcrossPages = scenario != "huge-cantsplit";
            table.Rows[row].IsRepeatingHeader = repeat && row == 0;
            var cell = table.Rows[row].Cells[0]; cell.Paragraphs.Clear();
            cell.Paragraphs.Add(Text($"ROW{row}", 20, scenario == "repeated-header" && row == 0));
        }
        document.Blocks.Add(table); HeaderFooter.ValidateOrderedDocumentOwnership(document);
        return new(document, table, heading, markers, repeat);
    }

    private sealed class Fixture : IDisposable
    {
        internal TextDocument Document { get; }
        internal Table Table { get; }
        internal Paragraph Heading { get; }
        internal IReadOnlyDictionary<string, Color> Colors { get; }
        internal bool RepeatingHeader { get; }
        internal DocumentView View { get; }
        private readonly OpenDocumentEditingSession _owner;
        private readonly string _before;
        private readonly DocumentCommittedStateSnapshot _state;
        private readonly Block[] _blocks;
        private readonly TableRow[] _rows;
        private readonly Paragraph[] _paragraphs;
        private readonly ModelRun[][] _runs;
        private readonly IDisposable _observer;
        private readonly List<DocumentCommittedTransition> _receipts = [];
        private int _changed;

        internal Fixture(TextDocument document, Table table, Paragraph heading, IReadOnlyDictionary<string, Color> colors, bool repeatingHeader)
        {
            Document = document; Table = table; Heading = heading; Colors = colors; RepeatingHeader = repeatingHeader;
            _blocks = document.Blocks.ToArray(); _rows = table.Rows.ToArray();
            _paragraphs = document.Blocks.OfType<Paragraph>()
                .Concat(table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs))
                .Concat(document.Header?.Paragraphs ?? []).ToArray();
            _runs = _paragraphs.Select(paragraph => paragraph.Runs.ToArray()).ToArray();
            _before = Snapshot(document); _owner = new OpenDocumentEditingSession(document); _state = _owner.GetCommittedState();
            _owner.Changed += Changed; _observer = _owner.ObserveCommittedTransitions(_receipts.Add, fault => throw fault.Exception);
            View = new DocumentView { ViewMode = DocumentViewMode.PrintLayout }; View.AttachDocument(_owner);
            View.Measure(new Size(900, 12000)); View.Arrange(new Rect(0, 0, 900, 12000));
        }

        internal void AssertSource()
        {
            Snapshot(Document).Should().Be(_before); Document.Blocks.Should().Equal(_blocks); Table.Rows.Should().Equal(_rows);
            for (var index = 0; index < _paragraphs.Length; index++) _paragraphs[index].Runs.Should().Equal(_runs[index]);
            _owner.GetCommittedState().Should().Be(_state); _changed.Should().Be(0); _receipts.Should().BeEmpty();
            View.CanUndo.Should().BeFalse(); View.CanRedo.Should().BeFalse();
        }
        private void Changed() => _changed++;
        public void Dispose() { _observer.Dispose(); _owner.Changed -= Changed; View.Dispose(); _owner.Dispose(); }
    }

    private sealed record Glyph(string Text, Point Baseline, Color Color, string FontHash);
    private sealed record Marker(int Page, Point Baseline);
    private sealed record Paint(Rect[] Papers, IReadOnlyDictionary<string, Marker[]> Markers);

    private static Paint Capture(Fixture fixture)
    {
        var glyphs = new Dictionary<GlyphRunDrawing, Glyph>(ReferenceEqualityComparer.Instance);
        var colors = fixture.Colors.Values.ToHashSet(); var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } run || node.Foreground is not ISolidColorBrush brush || !colors.Contains(brush.Color)) return;
            run.GlyphTypeface.PlatformTypeface.TryGetStream(out var stream).Should().BeTrue();
            using (stream) glyphs[node] = new(run.Characters.Span.ToString(), run.BaselineOrigin, brush.Color,
                Convert.ToHexStringLower(SHA256.HashData(stream!)));
        }))
        { using var context = drawing.Open(); fixture.View.Render(context); }
        var nodes = Drawings(drawing, Matrix.Identity).ToArray();
        var papers = nodes.Where(node => node.Drawing is GeometryDrawing
            { Brush: ISolidColorBrush brush, Geometry: not null } && brush.Color == global::Avalonia.Media.Colors.White)
            .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform))
            .Where(rect => Math.Abs(rect.Width - fixture.Document.Page.WidthPt * DipPerPoint) < .02
                && Math.Abs(rect.Height - fixture.Document.Page.HeightPt * DipPerPoint) < .02)
            .OrderBy(rect => rect.Top).ToArray();
        papers.Should().HaveCount(fixture.View.PageCount).And.NotBeEmpty();
        var actual = nodes.Where(node => node.Drawing is GlyphRunDrawing glyph && glyphs.ContainsKey(glyph))
            .Select(node => glyphs[(GlyphRunDrawing)node.Drawing] with
                { Baseline = glyphs[(GlyphRunDrawing)node.Drawing].Baseline.Transform(node.Transform) }).ToArray();
        actual.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.FontHash ==
            DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(fixture.Document, false)));
        var markers = new Dictionary<string, Marker[]>(StringComparer.Ordinal);
        foreach (var pair in fixture.Colors)
        {
            var parts = actual.Where(glyph => glyph.Color == pair.Value).ToArray();
            parts.Should().NotBeEmpty($"actual native glyphs must reach fixture marker {pair.Key}");
            var occurrences = parts.GroupBy(glyph => Math.Round(glyph.Baseline.Y, 3)).Select(line =>
            {
                string.Concat(line.Select(glyph => glyph.Text)).Should().Be(pair.Key,
                    "these one-word source markers must actually draw whole, with no copied source-text substitute");
                var point = line.First().Baseline;
                var page = Enumerable.Range(0, papers.Length).Should().ContainSingle(index => papers[index].Contains(point)).Which;
                return new Marker(page, point);
            }).OrderBy(marker => marker.Page).ThenBy(marker => marker.Baseline.Y).ToArray();
            if (pair.Key != "HEADER" && !(fixture.RepeatingHeader && pair.Key == "ROW0")) occurrences.Should().ContainSingle();
            markers.Add(pair.Key, occurrences);
        }
        fixture.AssertSource(); return new(papers, markers);
    }

    private static void On(Paint paint, string token, int page) =>
        paint.Markers[token].Should().ContainSingle().Which.Page.Should().Be(page, $"{token} must occupy physical page {page + 1}");
    private static void Before(Paint paint, string first, string second)
    {
        var a = paint.Markers[first].First(); var b = paint.Markers[second].First();
        (a.Page < b.Page || a.Page == b.Page && a.Baseline.Y < b.Baseline.Y).Should().BeTrue($"source order {first} before {second} must remain visible");
    }
    private static void SamePosition(Paint actual, Paint expected, string token)
    {
        var a = actual.Markers[token].Single(); var b = expected.Markers[token].Single(); a.Page.Should().Be(b.Page);
        (a.Baseline.Y - actual.Papers[a.Page].Top).Should().BeApproximately(b.Baseline.Y - expected.Papers[b.Page].Top, .05);
    }
    private static IEnumerable<(Drawing Drawing, Matrix Transform)> Drawings(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var child in group.Children)
            if (child is DrawingGroup nested) foreach (var item in Drawings(nested, transform)) yield return item;
            else yield return (child, transform);
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        document.Blocks, document.FinalSectionHeadersFooters, document.Styles, document.DefaultRun,
        document.DefaultParagraph, document.Page, document.Properties, document.Protection, document.TrackRevisions,
        font = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false)),
    }, new JsonSerializerOptions { IncludeFields = true });
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
