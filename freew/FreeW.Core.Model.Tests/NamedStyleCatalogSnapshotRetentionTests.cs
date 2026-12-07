using System.Runtime.CompilerServices;
using System.Text.Json;
using Xunit.Abstractions;

namespace FreeW.Core.Model.Tests;

/// <summary>Public snapshot and typed-input contracts only. These controls do not depend on a
/// proposed cache/token shape or infer real retained memory from history EstimatedBytes.</summary>
public sealed class NamedStyleCatalogSnapshotRetentionTests(ITestOutputHelper output)
{
    private const int Repeats = 64;
    private const long GenerousCatalogGrowthAllowance = 2L * 1024 * 1024;
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
    private sealed record Batch<T>(T[] Witnesses, long AllocatedBytes);

    [Fact]
    public void WarmedUnchangedSnapshotAllocationDoesNotCopyTheLargeCatalogPerCapture()
    {
        var small = Catalog(4); var large = Catalog(1000);
        _ = new NamedStyleInputCatalogSnapshot(small); _ = new NamedStyleInputCatalogSnapshot(large);
        _ = Measure(2, () => new NamedStyleInputCatalogSnapshot(small));
        _ = Measure(2, () => new NamedStyleInputCatalogSnapshot(large));
        var smallBatch = Measure(Repeats, () => new NamedStyleInputCatalogSnapshot(small));
        var largeBatch = Measure(Repeats, () => new NamedStyleInputCatalogSnapshot(large));
        output.WriteLine($"Retained snapshot captures={Repeats}; catalog4 bytes={smallBatch.AllocatedBytes}; catalog1000 bytes={largeBatch.AllocatedBytes}; extra allowance={GenerousCatalogGrowthAllowance}");
        smallBatch.Witnesses.Should().HaveCount(Repeats).And.OnlyContain(witness => witness.IsCurrent);
        largeBatch.Witnesses.Should().HaveCount(Repeats).And.OnlyContain(witness => witness.IsCurrent);
        GC.KeepAlive(smallBatch); GC.KeepAlive(largeBatch);
        largeBatch.AllocatedBytes.Should().BeLessThan(smallBatch.AllocatedBytes + GenerousCatalogGrowthAllowance,
            "64 warmed unchanged witnesses may allocate wrappers, but not another thousand-style policy graph per capture; this is a byte bound, not a timing test");
    }

    [Fact]
    public void WarmedCapturesAfterEqualParagraphReplacementDoNotKeepCopyingLargePolicies()
    {
        var small = Catalog(4); var large = Catalog(1000);
        var oldSmall = new NamedStyleInputCatalogSnapshot(small); var oldLarge = new NamedStyleInputCatalogSnapshot(large);
        var smallOwners = small.Styles.ToArray(); var largeOwners = large.Styles.ToArray();
        var smallParagraphs = smallOwners.ToDictionary(pair => pair.Key, pair => pair.Value.Paragraph);
        var largeParagraphs = largeOwners.ToDictionary(pair => pair.Key, pair => pair.Value.Paragraph);
        var smallBody = small.Blocks[0]; var largeBody = large.Blocks[0];
        foreach (var style in small.Styles.Values.Concat(large.Styles.Values))
            style.Paragraph = style.Paragraph with { TabStops = style.Paragraph.TabStops.Select(tab => tab with { }).ToArray() };
        void AssertOwners(TextDocument document, KeyValuePair<string, DocumentStyle>[] owners,
            Dictionary<string, ParagraphFormatting> paragraphs)
        {
            document.Styles.Should().HaveCount(owners.Length);
            foreach (var pair in owners)
            {
                document.Styles[pair.Key].Should().BeSameAs(pair.Value);
                pair.Value.Paragraph.Should().NotBeSameAs(paragraphs[pair.Key]);
                pair.Value.Paragraph.TabStops.Should().NotBeSameAs(paragraphs[pair.Key].TabStops);
            }
        }
        AssertOwners(small, smallOwners, smallParagraphs); AssertOwners(large, largeOwners, largeParagraphs);
        oldSmall.IsCurrent.Should().BeTrue(); oldLarge.IsCurrent.Should().BeTrue();
        // Observe the restored/equal source explicitly. Repeated captures after that observation
        // must not stay on an allocating semantic fallback just because the older witness lives.
        var observedSmall = new NamedStyleInputCatalogSnapshot(small); var observedLarge = new NamedStyleInputCatalogSnapshot(large);
        observedSmall.IsCurrent.Should().BeTrue(); observedLarge.IsCurrent.Should().BeTrue();
        _ = Measure(2, () => new NamedStyleInputCatalogSnapshot(small));
        _ = Measure(2, () => new NamedStyleInputCatalogSnapshot(large));
        var smallBatch = Measure(Repeats, () => new NamedStyleInputCatalogSnapshot(small));
        var largeBatch = Measure(Repeats, () => new NamedStyleInputCatalogSnapshot(large));
        output.WriteLine($"Retained post-equal-record captures={Repeats}; catalog4 bytes={smallBatch.AllocatedBytes}; catalog1000 bytes={largeBatch.AllocatedBytes}; extra allowance={GenerousCatalogGrowthAllowance}");
        smallBatch.Witnesses.Should().HaveCount(Repeats).And.OnlyContain(witness => witness.IsCurrent);
        largeBatch.Witnesses.Should().HaveCount(Repeats).And.OnlyContain(witness => witness.IsCurrent);
        oldSmall.IsCurrent.Should().BeTrue(); oldLarge.IsCurrent.Should().BeTrue();
        observedSmall.IsCurrent.Should().BeTrue(); observedLarge.IsCurrent.Should().BeTrue();
        AssertOwners(small, smallOwners, smallParagraphs); AssertOwners(large, largeOwners, largeParagraphs);
        small.Blocks[0].Should().BeSameAs(smallBody); large.Blocks[0].Should().BeSameAs(largeBody);
        ((Paragraph)smallBody).PlainText.Should().Be("BASE"); ((Paragraph)largeBody).PlainText.Should().Be("BASE");
        GC.KeepAlive(oldSmall); GC.KeepAlive(oldLarge); GC.KeepAlive(observedSmall); GC.KeepAlive(observedLarge);
        GC.KeepAlive(smallBatch); GC.KeepAlive(largeBatch);
        largeBatch.AllocatedBytes.Should().BeLessThan(smallBatch.AllocatedBytes + GenerousCatalogGrowthAllowance,
            "one observation of equal new immutable records may rebuild policy once, but subsequent warmed captures must not copy a paragraph policy for each style");
    }

    [Fact]
    public void WarmedExistingStyleCommandPreparationDoesNotCopyTheLargeCatalogPerInput()
    {
        var small = Catalog(4); var large = Catalog(1000);
        NamedStyleTextInputCommand Create(TextDocument document) =>
            NamedStyleTextInputCommand.ForBody(document, 0, 4, "X", RunFormatting.Default with { Bold = true }, "Strong")!;
        _ = Measure(2, () => Create(small)); _ = Measure(2, () => Create(large));
        var smallBefore = new NamedStyleInputCatalogSnapshot(small); var largeBefore = new NamedStyleInputCatalogSnapshot(large);
        var smallBatch = Measure(Repeats, () => Create(small)); var largeBatch = Measure(Repeats, () => Create(large));
        output.WriteLine($"Retained prepared inputs={Repeats}; catalog4 bytes={smallBatch.AllocatedBytes}; catalog1000 bytes={largeBatch.AllocatedBytes}; extra allowance={GenerousCatalogGrowthAllowance}");
        foreach (var command in smallBatch.Witnesses.Concat(largeBatch.Witnesses))
        { command.Should().NotBeNull(); command.Receipt.Should().BeNull("preparation has not applied or published an edit"); }
        smallBefore.IsCurrent.Should().BeTrue(); largeBefore.IsCurrent.Should().BeTrue();
        ((Paragraph)small.Blocks[0]).PlainText.Should().Be("BASE"); ((Paragraph)large.Blocks[0]).PlainText.Should().Be("BASE");
        GC.KeepAlive(smallBatch); GC.KeepAlive(largeBatch);
        largeBatch.AllocatedBytes.Should().BeLessThan(smallBatch.AllocatedBytes + GenerousCatalogGrowthAllowance,
            "existing-style preparation must retain its full guard without repeated whole-catalog planning and policy copies");
    }

    [Theory]
    [InlineData("add")]
    [InlineData("remove")]
    [InlineData("key-swap")]
    [InlineData("same-value-instance")]
    [InlineData("run-value")]
    [InlineData("paragraph-value")]
    [InlineData("mutable-tabs")]
    [InlineData("numbering-value")]
    public void OldPublicWitnessRejectsRawCatalogChangesAndRecoversOnlyTheExactOriginalState(string change)
    {
        var document = Catalog(4); var before = new NamedStyleInputCatalogSnapshot(document);
        before.IsCurrent.Should().BeTrue(); var restore = Change(document, change);
        before.IsCurrent.Should().BeFalse("currentness must inspect raw source, including unrelated entries, without a bus/version notification");
        var changed = new NamedStyleInputCatalogSnapshot(document); changed.IsCurrent.Should().BeTrue();
        before.IsCurrent.Should().BeFalse("a fresh observation must not overwrite an older witness's policy");
        restore(); before.IsCurrent.Should().BeTrue(); changed.IsCurrent.Should().BeFalse();
        new NamedStyleInputCatalogSnapshot(document).IsCurrent.Should().BeTrue(); before.IsCurrent.Should().BeTrue();
    }

    [Fact]
    public void EqualNewImmutableFormattingRecordsAndFreshEqualTabsPreserveValueSemantics()
    {
        var document = Catalog(4); var style = document.Styles["Synthetic0001"];
        var before = new NamedStyleInputCatalogSnapshot(document); var oldRun = style.Run; var oldParagraph = style.Paragraph;
        style.Run = oldRun with { };
        style.Paragraph = oldParagraph with { TabStops = oldParagraph.TabStops.Select(tab => tab with { }).ToArray() };
        style.Run.Should().NotBeSameAs(oldRun); style.Paragraph.Should().NotBeSameAs(oldParagraph);
        before.IsCurrent.Should().BeTrue("record identity is not policy identity when the same original style owner has equal scalar and tab values");
        new NamedStyleInputCatalogSnapshot(document).IsCurrent.Should().BeTrue(); before.IsCurrent.Should().BeTrue();
    }

    [Fact]
    public void ObservationsOfEqualDataDocumentsDoNotRetargetAnExistingWitness()
    {
        var first = Catalog(4); var second = Catalog(4);
        var a = new NamedStyleInputCatalogSnapshot(first); var b = new NamedStyleInputCatalogSnapshot(second);
        first.Styles["Synthetic0001"].Should().NotBeSameAs(second.Styles["Synthetic0001"]);
        a.IsCurrent.Should().BeTrue(); b.IsCurrent.Should().BeTrue();
        first.Styles["Synthetic0001"].Run = first.Styles["Synthetic0001"].Run with { Hidden = true };
        a.IsCurrent.Should().BeFalse(); b.IsCurrent.Should().BeTrue();
        new NamedStyleInputCatalogSnapshot(first).IsCurrent.Should().BeTrue(); a.IsCurrent.Should().BeFalse(); b.IsCurrent.Should().BeTrue();
    }

    [Fact]
    public void RecordedInputReplaysAfterObservedCatalogBAndExactOriginalCatalogAReturn()
    {
        var document = Catalog(4); var paragraph = (Paragraph)document.Blocks[0]; var original = document.Styles.ToArray();
        var oldA = new NamedStyleInputCatalogSnapshot(document); var bus = new DocumentCommandBus(new Context(document));
        var saved = bus.GetCommittedState();
        using (var scope = bus.BeginCommandScope())
        {
            bus.Execute(NamedStyleTextInputCommand.ForBody(document, 0, 4, "TYPED", RunFormatting.Default with { Bold = true }, "Strong")!);
            scope.Commit("Typed existing style").Should().BeTrue();
        }
        var typed = Snapshot(document); var typedIdentity = bus.GetCommittedState().Identity; oldA.IsCurrent.Should().BeTrue();
        DocumentStyle? added = null;
        bus.Execute(new StyleCatalogCommand("Temporary catalog B", source =>
            added = StyleManager.CreateStyle(source, "Temporary B", null, RunFormatting.Default, ParagraphFormatting.Default)));
        added.Should().NotBeNull(); var observedB = new NamedStyleInputCatalogSnapshot(document); observedB.IsCurrent.Should().BeTrue(); oldA.IsCurrent.Should().BeFalse();
        bus.Undo().Should().BeTrue();
        document.Styles.Should().HaveCount(original.Length);
        foreach (var pair in original) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
        var newA = new NamedStyleInputCatalogSnapshot(document); newA.IsCurrent.Should().BeTrue(); oldA.IsCurrent.Should().BeTrue(); observedB.IsCurrent.Should().BeFalse();
        bus.GetCommittedState().Identity.Should().Be(typedIdentity);
        bus.Undo().Should().BeTrue(); paragraph.PlainText.Should().Be("BASE"); bus.GetCommittedState().Identity.Should().Be(saved.Identity);
        bus.Redo().Should().BeTrue(); Snapshot(document).Should().Be(typed); bus.GetCommittedState().Identity.Should().Be(typedIdentity);
        bus.Redo().Should().BeTrue(); document.Styles[added!.Id].Should().BeSameAs(added); observedB.IsCurrent.Should().BeTrue();
        bus.Undo().Should().BeTrue(); bus.Undo().Should().BeTrue(); paragraph.PlainText.Should().Be("BASE");
        foreach (var pair in original) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
        GC.KeepAlive(oldA); GC.KeepAlive(newA); GC.KeepAlive(observedB);
    }

    [Theory]
    [InlineData("same-value-instance")]
    [InlineData("run-value")]
    [InlineData("mutable-tabs")]
    [InlineData("key-swap")]
    public void UnrelatedCatalogChangesStillRefuseBeforeAnyRecordedSiblingUndo(string change)
    {
        var document = Catalog(4); var paragraph = (Paragraph)document.Blocks[0]; var bus = new DocumentCommandBus(new Context(document));
        using (var scope = bus.BeginCommandScope())
        {
            bus.Execute(NamedStyleTextInputCommand.ForBody(document, 0, 4, "TYPED", RunFormatting.Default with { Bold = true }, "Strong")!);
            bus.Execute(new SourceBoundParagraphFormattingCommand(document, 0, paragraph,
                paragraph.Formatting with { Alignment = TextAlignment.Center }, paragraph.StyleId));
            scope.Commit("Typed and sibling format").Should().BeTrue();
        }
        _ = Change(document, change); var foreign = Snapshot(document);
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(foreign, "the full catalog guard must run before either text/catalog or formatting sibling inverse");
        paragraph.PlainText.Should().Be("BASETYPED"); paragraph.Formatting.Alignment.Should().Be(TextAlignment.Center);
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void OtherwiseUnreachableDocumentAndObservedCommandGraphCanBeCollected()
    {
        var document = ObserveAndAbandon();
        for (var attempt = 0; attempt < 8 && document.IsAlive; attempt++)
        { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        document.IsAlive.Should().BeFalse("a source witness cache may not turn a finished document into a global strong root");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ObserveAndAbandon()
    {
        var document = Catalog(1000); var witnesses = Measure(4, () => new NamedStyleInputCatalogSnapshot(document));
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(NamedStyleTextInputCommand.ForBody(document, 0, 4, "X", RunFormatting.Default with { Bold = true }, "Strong")!);
        witnesses.Witnesses.Should().OnlyContain(witness => witness.IsCurrent);
        var weak = new WeakReference(document); GC.KeepAlive(witnesses); GC.KeepAlive(bus); return weak;
    }
    private static Batch<T> Measure<T>(int count, Func<T> capture)
    {
        var witnesses = new T[count]; var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < count; index++) witnesses[index] = capture();
        return new(witnesses, GC.GetAllocatedBytesForCurrentThread() - before);
    }
    private static Action Change(TextDocument document, string change)
    {
        const string key = "Synthetic0001"; var style = document.Styles[key];
        switch (change)
        {
            case "add":
                document.Styles.Add("Additional", new DocumentStyle(style) { Id = "Additional", Name = "Additional" });
                return () => document.Styles.Remove("Additional");
            case "remove": document.Styles.Remove(key); return () => document.Styles.Add(key, style);
            case "key-swap":
                document.Styles.Remove(key); document.Styles.Add("Alias", style);
                return () => { document.Styles.Remove("Alias"); document.Styles.Add(key, style); };
            case "same-value-instance": document.Styles[key] = new DocumentStyle(style); return () => document.Styles[key] = style;
            case "run-value":
                var run = style.Run; style.Run = run with { Bold = !run.Bold }; return () => style.Run = run;
            case "paragraph-value":
                var paragraph = style.Paragraph; style.Paragraph = paragraph with { SpaceAfterPt = paragraph.SpaceAfterPt + 7 }; return () => style.Paragraph = paragraph;
            case "mutable-tabs":
                var tabs = (TabStop[])style.Paragraph.TabStops; var stop = tabs[0]; tabs[0] = stop with { PositionPt = stop.PositionPt + 7 }; return () => tabs[0] = stop;
            case "numbering-value":
                var numbering = style.PreservedNumbering; style.PreservedNumbering = new PreservedNumbering(37, 2); return () => style.PreservedNumbering = numbering;
            default: throw new ArgumentOutOfRangeException(nameof(change));
        }
    }
    private static TextDocument Catalog(int count)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BASE"));
        var strong = BuiltInStyles.Find("Strong")!.Create();
        strong.Paragraph = strong.Paragraph with { TabStops = new[] { new TabStop(12), new TabStop(36) } };
        document.Styles["Strong"] = strong;
        for (var index = 1; index < count; index++)
        {
            var id = $"Synthetic{index:D4}";
            document.Styles[id] = new DocumentStyle { Id = id, Name = $"Synthetic style {index}", Type = StyleType.Character,
                Run = RunFormatting.Default with { FontFamily = "Carlito", FontSizePt = 11 + index % 3 },
                Paragraph = ParagraphFormatting.Default with { Alignment = TextAlignment.Left,
                    TabStops = new[] { new TabStop(12 + index), new TabStop(36 + index) } } };
        }
        return document;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new {
        Blocks = document.Blocks.Cast<object>().ToArray(), Styles = document.Styles.OrderBy(pair => pair.Key).ToArray() });
}
