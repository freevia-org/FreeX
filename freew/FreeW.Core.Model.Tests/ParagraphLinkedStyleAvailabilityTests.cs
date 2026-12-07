using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class ParagraphLinkedStyleAvailabilityTests
{
    public static IEnumerable<object[]> PolicyCases
    {
        get
        {
            foreach (var sourceBound in new[] { false, true })
            foreach (var row in new (string Revision, bool Track, bool SkipFormatting, string Style, bool Available)[]
            {
                ("none", true, false, "MissingStyle", true),
                ("known-id", true, false, "MissingStyle", true),
                ("known-null", true, false, "MissingStyle", true),
                ("legacy", true, false, "MissingStyle", false),
                ("legacy", false, false, "MissingStyle", true),
                ("legacy", true, true, "MissingStyle", true),
                ("legacy", false, true, "MissingStyle", true),
                ("legacy", true, false, "Normal", true),
                ("none", false, false, "MissingStyle", true),
                ("none", true, true, "MissingStyle", true),
            })
                yield return [sourceBound, row.Revision, row.Track, row.SkipFormatting, row.Style, row.Available];
        }
    }

    [Theory]
    [MemberData(nameof(PolicyCases))]
    public void PureCapabilityAgreesWithTheActualInitialCommandGuard(bool sourceBound, string revision,
        bool track, bool skipFormatting, string requested, bool available)
    {
        var fixture = Create("body");
        fixture.Document.TrackRevisions = track; fixture.Document.DoNotTrackFormatting = skipFormatting;
        fixture.Source.ParagraphFormatRevision = Revision(fixture.Source, revision);
        var context = new Context(fixture.Document); var bus = new DocumentCommandBus(context);
        var notifications = 0; bus.Changed += () => notifications++;
        var before = Snapshot(fixture);
        AssertPureProbe(fixture, bus, context, () => notifications, requested, available);
        fixture.Document.Styles.Should().NotContainKey("MissingStyle", "a capability query cannot seed a definition");

        IDocumentCommand command = sourceBound
            ? new SourceBoundParagraphFormattingCommand(fixture.Target, fixture.Source.Formatting, requested)
            : new SetParagraphStyleCommand(0, requested);
        Action apply = () => bus.Execute(command);
        if (!available)
        {
            apply.Should().Throw<InvalidOperationException>().WithMessage("*did not capture its prior style*");
            Snapshot(fixture).Should().Be(before);
            bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse(); notifications.Should().Be(0);
            context.AuthorReads.Should().Be(0);
            return;
        }

        apply.Should().NotThrow(); fixture.Source.StyleId.Should().Be(requested);
        var changed = requested != "Normal";
        bus.CanUndo.Should().Be(changed); notifications.Should().Be(changed ? 1 : 0);
        if (changed)
        {
            var accepted = fixture.Source.ParagraphFormatRevision;
            bus.Undo().Should().BeTrue(); Snapshot(fixture).Should().Be(before);
            bus.Redo().Should().BeTrue(); fixture.Source.StyleId.Should().Be(requested);
            fixture.Source.ParagraphFormatRevision.Should().BeSameAs(accepted);
        }
    }

    [Theory]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("footer")]
    public void CanonicalNestedTargetsKeepTheirOwnAvailabilityAndOriginalOwners(string surface)
    {
        var fixture = Create(surface); fixture.Document.TrackRevisions = true;
        var context = new Context(fixture.Document); var bus = new DocumentCommandBus(context);
        var notifications = 0; bus.Changed += () => notifications++;
        fixture.Target.IsCurrent.Should().BeTrue(); fixture.Target.CanFormat.Should().BeTrue();
        AssertPureProbe(fixture, bus, context, () => notifications, "MissingStyle", true);

        fixture.Source.ParagraphFormatRevision = Revision(fixture.Source, "legacy");
        fixture.Target.CanFormat.Should().BeTrue("the existing general formatting capability is unchanged");
        AssertPureProbe(fixture, bus, context, () => notifications, "MissingStyle", false);
        Action refused = () => bus.Execute(new SourceBoundParagraphFormattingCommand(
            fixture.Target, fixture.Source.Formatting, "MissingStyle"));
        refused.Should().Throw<InvalidOperationException>(); notifications.Should().Be(0);

        fixture.Document.DoNotTrackFormatting = true;
        AssertPureProbe(fixture, bus, context, () => notifications, "MissingStyle", true);
        SetLocked(fixture, true);
        fixture.Target.IsCurrent.Should().BeTrue(); fixture.Target.CanFormat.Should().BeFalse();
        AssertPureProbe(fixture, bus, context, () => notifications, "MissingStyle", false);
        refused.Should().Throw<InvalidOperationException>(); notifications.Should().Be(0);
        SetLocked(fixture, false);

        var originalOwnerCommand = new SourceBoundParagraphFormattingCommand(fixture.Target, fixture.Source.Formatting, "MissingStyle");
        ReplaceOwnerWithEqualData(fixture);
        fixture.Target.IsCurrent.Should().BeFalse(); fixture.Target.CanFormat.Should().BeFalse();
        AssertPureProbe(fixture, bus, context, () => notifications, "MissingStyle", false);
        Action retired = () => bus.Execute(originalOwnerCommand);
        retired.Should().Throw<InvalidOperationException>();
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse(); notifications.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BodyCapabilityRefusesLockedOrReplacedOriginalSource(bool replace)
    {
        var fixture = Create("body");
        var context = new Context(fixture.Document); var bus = new DocumentCommandBus(context);
        var command = new SourceBoundParagraphFormattingCommand(fixture.Target, fixture.Source.Formatting, "MissingStyle");
        var notifications = 0; bus.Changed += () => notifications++;
        if (replace) ReplaceOwnerWithEqualData(fixture); else SetLocked(fixture, true);
        fixture.Target.CanFormat.Should().BeFalse();
        AssertPureProbe(fixture, bus, context, () => notifications, "MissingStyle", false);
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse(); notifications.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndexClearAndSourceBoundRetainKeepTheirDistinctNullContracts(bool tracked)
    {
        var fixture = Create("body"); fixture.Document.TrackRevisions = tracked;
        fixture.Source.ParagraphFormatRevision = Revision(fixture.Source, "legacy");
        var context = new Context(fixture.Document); var bus = new DocumentCommandBus(context);
        var original = fixture.Source.ParagraphFormatRevision; var before = Snapshot(fixture);
        Action clear = () => bus.Execute(new SetParagraphStyleCommand(0, null));
        if (tracked)
        {
            clear.Should().Throw<InvalidOperationException>(); Snapshot(fixture).Should().Be(before);
            bus.CanUndo.Should().BeFalse();
        }
        else
        {
            clear.Should().NotThrow(); fixture.Source.StyleId.Should().BeNull();
            fixture.Source.ParagraphFormatRevision.Should().BeSameAs(original);
            bus.Undo().Should().BeTrue(); Snapshot(fixture).Should().Be(before);
        }
        var changed = fixture.Source.Formatting with { Alignment = TextAlignment.Center };
        bus.Execute(new SourceBoundParagraphFormattingCommand(fixture.Target, changed));
        fixture.Source.StyleId.Should().Be("Normal", "null linkedStyleId retains the existing style rather than clearing it");
        fixture.Source.Formatting.Should().BeSameAs(changed);
        fixture.Source.ParagraphFormatRevision.Should().BeSameAs(original);
        bus.Undo().Should().BeTrue(); Snapshot(fixture).Should().Be(before);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void InvalidNamedStyleQueryDoesNotBecomeAStyleClear(string? requested)
    {
        var fixture = Create("body"); var context = new Context(fixture.Document); var bus = new DocumentCommandBus(context);
        AssertPureProbe(fixture, bus, context, () => 0, requested!, false);
    }

    [Theory]
    [InlineData("revision")]
    [InlineData("tracking")]
    [InlineData("lock")]
    public void SuccessfulProbeDoesNotAuthorizeACommandAfterItsPolicyChanges(string changed)
    {
        var fixture = Create("body"); fixture.Document.TrackRevisions = changed == "revision";
        if (changed == "tracking") fixture.Source.ParagraphFormatRevision = Revision(fixture.Source, "legacy");
        var context = new Context(fixture.Document); var bus = new DocumentCommandBus(context);
        var notifications = 0; bus.Changed += () => notifications++;
        AssertPureProbe(fixture, bus, context, () => notifications, "MissingStyle", true);
        var command = new SourceBoundParagraphFormattingCommand(fixture.Target, fixture.Source.Formatting, "MissingStyle");
        if (changed == "revision") fixture.Source.ParagraphFormatRevision = Revision(fixture.Source, "legacy");
        else if (changed == "tracking") fixture.Document.TrackRevisions = true;
        else SetLocked(fixture, true);
        var before = Snapshot(fixture);
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        Snapshot(fixture).Should().Be(before); context.AuthorReads.Should().Be(0);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse(); notifications.Should().Be(0);
        fixture.Document.Styles.Should().NotContainKey("MissingStyle");
    }

    private static void AssertPureProbe(Fixture fixture, DocumentCommandBus bus, Context context,
        Func<int> notifications, string requested, bool expected)
    {
        var before = Snapshot(fixture); var state = bus.GetCommittedState();
        var runs = fixture.Source.Runs.ToArray(); var formatting = fixture.Source.Formatting;
        var revision = fixture.Source.ParagraphFormatRevision; var catalog = fixture.Document.Styles.ToDictionary(pair => pair.Key, pair => pair.Value);
        var blocks = fixture.Document.Blocks.ToArray(); var count = notifications();
        var current = fixture.Target.IsCurrent; var canFormat = fixture.Target.CanFormat;
        for (var index = 0; index < 3; index++)
        {
            bool? actual = null; Action probe = () => actual = fixture.Target.CanApplyLinkedStyle(requested);
            probe.Should().NotThrow(); actual.Should().Be(expected);
        }
        Snapshot(fixture).Should().Be(before); fixture.Source.Formatting.Should().BeSameAs(formatting);
        fixture.Source.ParagraphFormatRevision.Should().BeSameAs(revision);
        fixture.Source.Runs.Zip(runs).Should().OnlyContain(pair => ReferenceEquals(pair.First, pair.Second));
        fixture.Source.Runs.Count.Should().Be(runs.Length);
        fixture.Document.Blocks.Zip(blocks).Should().OnlyContain(pair => ReferenceEquals(pair.First, pair.Second));
        fixture.Document.Blocks.Count.Should().Be(blocks.Length);
        fixture.Document.Styles.Keys.Should().BeEquivalentTo(catalog.Keys);
        foreach (var entry in catalog) fixture.Document.Styles[entry.Key].Should().BeSameAs(entry.Value);
        fixture.Target.IsCurrent.Should().Be(current); fixture.Target.CanFormat.Should().Be(canFormat);
        bus.GetCommittedState().Should().Be(state); bus.CanUndo.Should().BeFalse();
        notifications().Should().Be(count); context.AuthorReads.Should().Be(0);
    }

    private static ParagraphFormatRevision? Revision(Paragraph source, string kind)
    {
        if (kind == "none") return null;
        var revision = new ParagraphFormatRevision(source.Formatting with { SpaceAfterPt = 2 }, "Earlier reviewer", "2026-01-02T03:04:05Z");
        return kind switch { "known-id" => revision with { PreviousStyle = new("EarlierStyle") },
            "known-null" => revision with { PreviousStyle = new(null) }, _ => revision };
    }

    private static Fixture Create(string surface)
    {
        var document = new TextDocument();
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal" };
        document.Styles["EarlierStyle"] = new DocumentStyle { Id = "EarlierStyle", Name = "Earlier style" };
        document.Styles["Emphasis"] = new DocumentStyle { Id = "Emphasis", Name = "Emphasis", Type = StyleType.Character };
        var source = new Paragraph { StyleId = "Normal", Formatting = ParagraphFormatting.Default with { SpaceAfterPt = 6, SpaceAfterIsSet = true } };
        source.Runs.Add(new Run("unchanged literal", RunFormatting.Default with { Italic = true }) { StyleId = "Emphasis" });
        if (surface == "body")
        { document.Blocks.Add(source); return new(document, source, ParagraphFormattingTarget.ForBody(document, 0, source), surface); }
        document.Blocks.Add(new Paragraph("unrelated body"));
        if (surface == "cell")
        {
            var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(source); document.Blocks.Add(table);
            return new(document, source, ParagraphFormattingTarget.ForCell(document, 1, 0, 0, 0, source), surface);
        }
        var story = new HeaderFooter { Paragraphs = { source } };
        if (surface == "header") document.Header = story; else document.Footer = story;
        return new(document, source, ParagraphFormattingTarget.ForHeaderFooter(document, 0, true, surface == "header" ? 0 : 1, 0, source), surface);
    }

    private static void SetLocked(Fixture fixture, bool locked)
    {
        fixture.Source.Runs[0].Control = locked
            ? new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked) : null;
    }

    private static void ReplaceOwnerWithEqualData(Fixture fixture)
    {
        if (fixture.Surface == "body") fixture.Document.Blocks[0] = DocumentModelCloner.CloneParagraph(fixture.Source, RevisionClonePolicy.Preserve);
        else if (fixture.Surface == "cell")
        {
            var replacement = Table.Create(1, 1); replacement.Rows[0].Cells[0].Paragraphs.Clear();
            replacement.Rows[0].Cells[0].Paragraphs.Add(fixture.Source); fixture.Document.Blocks[1] = replacement;
        }
        else
        {
            var replacement = new HeaderFooter { Paragraphs = { fixture.Source } };
            if (fixture.Surface == "header") fixture.Document.Header = replacement; else fixture.Document.Footer = replacement;
        }
    }

    private static string Snapshot(Fixture fixture) => JsonSerializer.Serialize(new
    {
        fixture.Document.TrackRevisions, fixture.Document.DoNotTrackFormatting, fixture.Source.StyleId,
        fixture.Source.Formatting, fixture.Source.ParagraphFormatRevision,
        runs = fixture.Source.Runs.Select(run => new { run.Text, run.StyleId, run.Formatting, run.FormatRevision, run.Control }).ToArray(),
        styles = fixture.Document.Styles.OrderBy(pair => pair.Key).ToArray(),
    });
    private sealed record Fixture(TextDocument Document, Paragraph Source, ParagraphFormattingTarget Target, string Surface);
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
        public int AuthorReads { get; private set; }
        public string RevisionAuthor { get { AuthorReads++; return "Current reviewer"; } }
    }
}
