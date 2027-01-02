using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class HeaderFooterSemanticResolutionTests
{
    [Fact]
    public void HeaderMetadataFieldsRefreshWithoutChangingTheirCachedResults()
    {
        var document = TextDocument.CreateEmpty();
        document.Properties.Title = "Current title";
        var context = new HeaderFooterFieldResolutionContext(document, "1", 1, 1, 1);
        var title = Run.ComplexFieldRun("DOCPROPERTY Title \\* Upper", "old title");
        HeaderFooterVisualPlanner.ResolveFieldText(title, context).Should().Be("CURRENT TITLE");
        title.Text.Should().Be("old title");
        var locked = new Run("frozen") { ComplexField = new ComplexField("DOCPROPERTY Title").WithLock(true) };
        HeaderFooterVisualPlanner.ResolveFieldText(locked, context).Should().Be("frozen");
        HeaderFooterVisualPlanner.ResolveFieldText(Run.ComplexFieldRun("DOCVARIABLE missing", "cached"), context)
            .Should().Be("cached");
    }

    [Fact]
    public void HeaderReferencesResolveCurrentBodyTextWithoutMutatingCachedOrLockedFields()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var target = new Paragraph("Current text");
        target.BookmarkNames.Add("target");
        document.Blocks.Add(target);
        var context = new HeaderFooterFieldResolutionContext(document, "1", 2, 1, 2);
        var simple = new Run("cached") { CrossReference = new(CrossRefFieldKind.Ref, "target", CrossRefInsertAs.Text, false) };
        var complex = Run.ComplexFieldRun("REF target", "cached");
        HeaderFooterVisualPlanner.ResolveFieldText(simple, context).Should().Be("Current text");
        HeaderFooterVisualPlanner.ResolveFieldText(complex, context).Should().Be("Current text");
        simple.Text.Should().Be("cached");
        complex.Text.Should().Be("cached");
        simple.FieldLocked = true;
        HeaderFooterVisualPlanner.ResolveFieldText(simple, context).Should().Be("cached");
        HeaderFooterVisualPlanner.ResolveFieldText(Run.ComplexFieldRun("REF target \\p", "position"), context)
            .Should().Be("position");
    }

    [Fact]
    public void UpdateFieldsRefreshesOnlyUnambiguousUnlockedHeaderStyleReferences()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var heading = new Paragraph("Old heading") { StyleId = "Heading1" };
        document.Blocks.Add(heading);
        var headerField = Run.ComplexFieldRun(" STYLEREF 1 ", "Old heading");
        var footerField = Run.ComplexFieldRun(" STYLEREF \"Heading 1\" ", "Old heading");
        var locked = new Run("Locked") { ComplexField = new ComplexField(" STYLEREF 1 ").WithLock(true) };
        var switched = Run.ComplexFieldRun(@" STYLEREF 1 \p ", "above");
        var header = new HeaderFooter();
        header.Paragraphs.Add(new Paragraph { Runs = { headerField, locked, switched } });
        var footer = new HeaderFooter();
        footer.Paragraphs.Add(new Paragraph { Runs = { footerField } });
        document.Header = header;
        document.Footer = footer;
        var session = new DocumentEditingSession();
        session.LoadDocument(document);

        heading.Runs.Clear();
        heading.Runs.Add(new Run("Current heading"));
        session.References.UpdateFields().UpdatedFieldCount.Should().Be(2);
        headerField.Text.Should().Be("Current heading");
        footerField.Text.Should().Be("Current heading");
        locked.Text.Should().Be("Locked");
        switched.Text.Should().Be("above");

        document.Blocks.Add(new Paragraph("Another heading") { StyleId = "Heading1" });
        headerField.Text = "page-specific cache";
        footerField.Text = "footer cache";
        session.References.UpdateFields().UpdatedFieldCount.Should().Be(0);
        headerField.Text.Should().Be("page-specific cache");
        footerField.Text.Should().Be("footer cache");
        var field = headerField.ComplexField!;
        StyleReferencePageResolver.Resolve(document, field, 0, [0, 1], headerField.Text)
            .Should().Be("Current heading");
        StyleReferencePageResolver.Resolve(document, field, 1, [0, 1], headerField.Text)
            .Should().Be("Another heading");
    }

    [Fact]
    public void InsertedPageCrossReferencesRespectResolutionLockAndCodeDisplay()
    {
        var context = new HeaderFooterFieldResolutionContext(
            TextDocument.CreateEmpty(), "1", 3, 1, 3,
            ResolvePageReference: field => ComplexFieldEngine.Argument(field.Instruction) == "target" ? "3" : null);
        var run = new Run("cached")
        {
            CrossReference = new CrossReferenceField(CrossRefFieldKind.PageRef, "target", CrossRefInsertAs.PageNumber, true)
        };
        HeaderFooterVisualPlanner.ResolveFieldText(run, context).Should().Be("3");
        HeaderFooterVisualPlanner.ResolveFieldText(run, context with { ResolvePageReference = null }).Should().Be("cached");
        run.FieldLocked = true;
        HeaderFooterVisualPlanner.ResolveFieldText(run, context).Should().Be("cached");
        run.FieldCodeVisible = true;
        HeaderFooterVisualPlanner.ResolveFieldText(run, context).Should().Contain("PAGEREF target");
        run.Text.Should().Be("cached");
    }

    [Fact]
    public void StyleReferenceUsesPageResolverWithoutChangingLockedOrUnresolvedFields()
    {
        var context = new HeaderFooterFieldResolutionContext(
            TextDocument.CreateEmpty(), "1", 2, 1, 2, ResolveStyleReference: _ => "Current heading");
        var run = Run.ComplexFieldRun(" STYLEREF 1 ", "cached");
        HeaderFooterVisualPlanner.ResolveFieldText(run, context).Should().Be("Current heading");
        run.Text.Should().Be("cached");
        HeaderFooterVisualPlanner.ResolveFieldText(run, context with { ResolveStyleReference = null })
            .Should().Be("cached");
        var locked = new Run("locked") { ComplexField = new ComplexField(" STYLEREF 1 ").WithLock(true) };
        HeaderFooterVisualPlanner.ResolveFieldText(locked, context).Should().Be("locked");
    }

    [Fact]
    public void PagePicturesAndReferencesUseThePageContextWithoutChangingLockedFields()
    {
        var context = new HeaderFooterFieldResolutionContext(
            TextDocument.CreateEmpty(), "iv", 12, 1, 12,
            LogicalPageNumber: 4, ResolvePageReference: _ => "target-page");

        HeaderFooterVisualPlanner.ResolveFieldText(Run.ComplexFieldRun(" PAGE \\* ROMAN ", "old"), context)
            .Should().Be("IV");
        HeaderFooterVisualPlanner.ResolveFieldText(Run.ComplexFieldRun(" NUMPAGES \\* roman ", "old"), context)
            .Should().Be("xii");
        HeaderFooterVisualPlanner.ResolveFieldText(Run.ComplexFieldRun(" PAGEREF target ", "old"), context)
            .Should().Be("target-page");
        var locked = Run.ComplexFieldRun(" PAGEREF target ", "locked",
            sequence: new ComplexFieldSequenceMetadata(IsLocked: true));
        HeaderFooterVisualPlanner.ResolveFieldText(locked, context).Should().Be("locked");
        HeaderFooterVisualPlanner.ResolveFieldText(
            Run.ComplexFieldRun(" PAGEREF missing ", "cached"), context with { ResolvePageReference = null })
            .Should().Be("cached");
    }

    [Theory]
    [InlineData(32, 42)]
    [InlineData(28, 37)]
    [InlineData(36, 48)]
    public void InlineHeaderImageRasterHeightUsesWordsLowerPixelBound(double points, double expectedDip)
    {
        HeaderFooterVisualPlanner.ResolveInlineHeaderImageRasterHeightDip(
                PageLayout.PointsToDip(points))
            .Should().Be(expectedDip);
    }

    [Fact]
    public void ResolveLineTextOwnsSimpleComplexAndPlainRunProjection()
    {
        var document = TextDocument.CreateEmpty();
        document.Properties.Author = "Ada";
        var header = new HeaderFooter();
        var first = new Paragraph();
        first.Runs.Add(new Run("cached page") { FieldKind = RunFieldKind.PageNumber });
        first.Runs.Add(new Run(" of "));
        first.Runs.Add(new Run("cached pages") { FieldKind = RunFieldKind.NumPages });
        var second = new Paragraph();
        second.Runs.Add(Run.ComplexFieldRun(" SECTION \\* ROMAN ", "cached section"));
        second.Runs.Add(new Run(" by "));
        second.Runs.Add(new Run("cached author") { FieldKind = RunFieldKind.Author });
        header.Paragraphs.Add(first);
        header.Paragraphs.Add(second);

        var text = HeaderFooterVisualPlanner.ResolveLineText(
            header,
            new HeaderFooterFieldResolutionContext(
                document,
                PageNumberText: "iv",
                PageCount: 12,
                SectionOrdinal: 4,
                SectionPageCount: 7),
            lineSeparator: " | ");

        text.Should().Be("iv of 12 | IV by Ada");
        HeaderFooterVisualPlanner.ResolveFieldText(
                new Run("plain"),
                new HeaderFooterFieldResolutionContext(document, "1", 1, 1, 1))
            .Should().BeNull();
    }

    /// <summary>
    /// r167. Toggling field codes flipped Run.FieldCodeVisible, but this planner -- which paints the
    /// Avalonia header/footer band -- resolved the live value regardless, so Shift+F9 on a page number
    /// inserted through Insert &gt; Header &amp; Footer &gt; Page Number changed nothing on screen. That is the
    /// exact gesture the finding named, and the model flag alone was not the feature.
    /// </summary>
    [Fact]
    public void ResolveFieldText_ShowsTheFieldCodeForASimpleFieldWhoseCodeIsVisible()
    {
        var document = new TextDocument();
        var context = new HeaderFooterFieldResolutionContext(document, PageNumberText: "7", PageCount: 9, SectionOrdinal: 1, SectionPageCount: 9);

        var showing = new Run("7") { FieldKind = RunFieldKind.PageNumber, FieldCodeVisible = true };
        HeaderFooterVisualPlanner.ResolveFieldText(showing, context)
            .Should().Be(DocumentFieldDisplayPlanner.ResolveCode(RunFieldKind.PageNumber));

        // Sibling/no-regression: with the code hidden the field still resolves to its live value.
        var hidden = new Run("7") { FieldKind = RunFieldKind.PageNumber };
        HeaderFooterVisualPlanner.ResolveFieldText(hidden, context).Should().Be("7");
    }

    // Regression for freew-avalonia-fields F1: a locked header/footer field (Ctrl+F11) must stay frozen
    // at its cached text instead of recomputing to the live value on every re-render. Covers both lock
    // forms -- the simple RunFieldKind.FieldLocked flag and the ComplexField.IsLocked wrapper -- matching
    // the WPF host's BuildFieldRun/ResolveComplexFieldText guards (DocumentView.cs ~12773 and ~12933).
    [Fact]
    public void ResolveFieldTextFreezesLockedSimpleAndComplexFieldsAtCachedText()
    {
        var document = TextDocument.CreateEmpty();
        document.Properties.Author = "Ada";
        var context = new HeaderFooterFieldResolutionContext(
            document,
            PageNumberText: "iv",
            PageCount: 12,
            SectionOrdinal: 4,
            SectionPageCount: 7,
            EvaluatedAt: new DateTime(2026, 8, 28, 9, 0, 0));

        var lockedSimple = new Run("cached author")
        {
            FieldKind = RunFieldKind.Author,
            FieldLocked = true
        };
        HeaderFooterVisualPlanner.ResolveFieldText(lockedSimple, context)
            .Should().Be("cached author", "a locked RunFieldKind field must not recompute from live document state");

        var lockedComplex = new Run("cached section")
        {
            ComplexField = new ComplexField(" SECTION \\* ROMAN ").WithLock(true)
        };
        HeaderFooterVisualPlanner.ResolveFieldText(lockedComplex, context)
            .Should().Be("cached section", "a locked ComplexField must not recompute (SECTION/temporal-picture) from live state");
    }

    // Sibling no-regression: unlocked fields of both forms must still resolve live, matching the
    // existing coverage in ResolveLineTextOwnsSimpleComplexAndPlainRunProjection.
    [Fact]
    public void ResolveFieldTextStillResolvesUnlockedSimpleAndComplexFieldsLive()
    {
        var document = TextDocument.CreateEmpty();
        document.Properties.Author = "Ada";
        var context = new HeaderFooterFieldResolutionContext(
            document,
            PageNumberText: "iv",
            PageCount: 12,
            SectionOrdinal: 4,
            SectionPageCount: 7);

        var unlockedSimple = new Run("cached author") { FieldKind = RunFieldKind.Author };
        HeaderFooterVisualPlanner.ResolveFieldText(unlockedSimple, context).Should().Be("Ada");

        var unlockedComplex = new Run("cached section")
        {
            ComplexField = new ComplexField(" SECTION \\* ROMAN ")
        };
        HeaderFooterVisualPlanner.ResolveFieldText(unlockedComplex, context).Should().Be("IV");
    }
}
