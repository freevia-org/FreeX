namespace FreeW.Core.Model;

/// <summary>Controls whether tracked-change metadata survives a document-model clone.</summary>
public enum RevisionClonePolicy
{
    Preserve,
    Strip
}

/// <summary>
/// Deep-clones document body models and their nested content without aliasing mutable payloads.
/// Callers must state whether existing revision metadata belongs in the cloned graph.
/// </summary>
public static class DocumentModelCloner
{
    /// <summary>Copies document defaults, styles, and page geometry without body or story content.</summary>
    public static void CopyShellBase(TextDocument source, TextDocument target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        target.DefaultRun = source.DefaultRun;
        target.DefaultParagraph = source.DefaultParagraph;
        target.Preserved.DocumentDefaults = source.Preserved.DocumentDefaults?.Duplicate();
        target.Preserved.SourceDocxConformance = source.Preserved.SourceDocxConformance;
        target.UseWordApplicationDefaultLineSpacing = source.UseWordApplicationDefaultLineSpacing;
        target.UseWordApplicationDefaultRunFormatting = source.UseWordApplicationDefaultRunFormatting;
        target.DoNotAutoCompressPictures = source.DoNotAutoCompressPictures;
        target.CompatibilityMode = source.CompatibilityMode;
        target.CompatibilityFlags.Clear();
        target.CompatibilityFlags.AddRange(source.CompatibilityFlags);
        target.EmbedSystemFonts = source.EmbedSystemFonts;
        target.SaveSubsetFonts = source.SaveSubsetFonts;
        target.PageBordersDoNotSurroundHeader = source.PageBordersDoNotSurroundHeader;
        target.PageBordersDoNotSurroundFooter = source.PageBordersDoNotSurroundFooter;
        foreach (var (id, style) in source.Styles)
            target.Styles[id] = style;

        target.Page.WidthPt = source.Page.WidthPt;
        target.Page.HeightPt = source.Page.HeightPt;
        target.Page.MarginLeftPt = source.Page.MarginLeftPt;
        target.Page.MarginRightPt = source.Page.MarginRightPt;
        target.Page.MarginTopPt = source.Page.MarginTopPt;
        target.Page.MarginBottomPt = source.Page.MarginBottomPt;
        target.Page.Landscape = source.Page.Landscape;
        target.Page.ColumnCount = source.Page.ColumnCount;
        target.Page.ColumnSpacingPt = source.Page.ColumnSpacingPt;
        target.Page.ColumnsLineBetween = source.Page.ColumnsLineBetween;
        target.Page.ColumnWidthsPt = source.Page.ColumnWidthsPt is null ? null : new List<double>(source.Page.ColumnWidthsPt);
        target.Page.PageBorder = source.Page.PageBorder;
        target.Page.Watermark = source.Page.Watermark;
        target.Page.LineNumberMode = source.Page.LineNumberMode;
        target.Page.LineNumberCountBy = source.Page.LineNumberCountBy;
        target.Page.LineNumberStartAt = source.Page.LineNumberStartAt;
        target.Page.AutoHyphenation = source.Page.AutoHyphenation;
        target.Page.VerticalAlignment = source.Page.VerticalAlignment;
        target.Page.DifferentFirstPage = source.Page.DifferentFirstPage;
    }

    public static IReadOnlyList<Block> CloneBlocks(TextDocument source, RevisionClonePolicy revisionPolicy)
    {
        ArgumentNullException.ThrowIfNull(source);
        var context = new CloneContext(revisionPolicy);
        var clones = new List<Block>(source.Blocks.Count);
        foreach (var block in source.Blocks)
            clones.Add(CloneBlockCore(block, context));
        return clones;
    }

    public static Block CloneBlock(Block source, RevisionClonePolicy revisionPolicy)
    {
        ArgumentNullException.ThrowIfNull(source);
        return CloneBlockCore(source, new CloneContext(revisionPolicy));
    }

    public static Paragraph CloneParagraph(Paragraph source, RevisionClonePolicy revisionPolicy)
    {
        ArgumentNullException.ThrowIfNull(source);
        return CloneParagraphCore(source, new CloneContext(revisionPolicy));
    }

    /// <summary>
    /// Deep-clones a paragraph text range while retaining paragraph metadata and run payloads. By default,
    /// only the normalized range is returned. Set <paramref name="preserveUnselectedText"/> to keep the
    /// complete paragraph and apply <paramref name="selectedFormatting"/> only to the selected fragments.
    /// </summary>
    public static Paragraph CloneParagraphTextRange(
        Paragraph source,
        int start,
        int end,
        RevisionClonePolicy revisionPolicy,
        Func<RunFormatting, RunFormatting>? selectedFormatting = null,
        bool preserveUnselectedText = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        var context = new CloneContext(revisionPolicy);
        var clone = CloneParagraphCore(source, context);
        var bookmarkPositions = BookmarkBoundaryMapper.Capture(source);
        clone.Runs.Clear();

        var lo = Math.Clamp(Math.Min(start, end), 0, source.PlainText.Length);
        var hi = Math.Clamp(Math.Max(start, end), lo, source.PlainText.Length);
        var position = 0;
        foreach (var sourceRun in source.Runs)
        {
            var length = sourceRun.Text.Length;
            var runStart = position;
            var runEnd = runStart + length;
            position = runEnd;

            if (preserveUnselectedText)
            {
                if (length == 0 || runEnd <= lo || runStart >= hi)
                {
                    clone.Runs.Add(CloneRunWithTextCore(sourceRun, sourceRun.Text, context));
                    continue;
                }

                var selectedStart = Math.Max(lo, runStart);
                var selectedEnd = Math.Min(hi, runEnd);
                if (selectedStart > runStart)
                {
                    clone.Runs.Add(CloneRunWithTextCore(
                        sourceRun,
                        sourceRun.Text[..(selectedStart - runStart)],
                        context));
                }

                var selected = CloneRunWithTextCore(
                    sourceRun,
                    sourceRun.Text[(selectedStart - runStart)..(selectedEnd - runStart)],
                    context);
                if (selectedFormatting is not null)
                    selected.Formatting = selectedFormatting(sourceRun.Formatting);
                clone.Runs.Add(selected);

                if (selectedEnd < runEnd)
                {
                    clone.Runs.Add(CloneRunWithTextCore(
                        sourceRun,
                        sourceRun.Text[(selectedEnd - runStart)..],
                        context));
                }
                continue;
            }

            if (length == 0)
            {
                if (runStart >= lo && (runStart < hi || runStart == hi && hi == source.PlainText.Length))
                    clone.Runs.Add(CloneRunWithTextCore(sourceRun, sourceRun.Text, context));
                continue;
            }

            var overlapStart = Math.Max(lo, runStart);
            var overlapEnd = Math.Min(hi, runEnd);
            if (overlapEnd <= overlapStart)
                continue;

            var fragment = CloneRunWithTextCore(
                sourceRun,
                sourceRun.Text[(overlapStart - runStart)..(overlapEnd - runStart)],
                context);
            if (selectedFormatting is not null)
                fragment.Formatting = selectedFormatting(sourceRun.Formatting);
            clone.Runs.Add(fragment);
        }

        if (clone.Runs.Count == 0)
        {
            clone.Runs.Add(new Run(
                string.Empty,
                source.Runs.FirstOrDefault()?.Formatting ?? RunFormatting.Default));
        }

        clone.BookmarkBoundaries.Clear();
        BookmarkBoundaryMapper.Restore(
            clone,
            bookmarkPositions,
            preserveUnselectedText
                ? null
                : offset => Math.Clamp(offset - lo, 0, hi - lo));
        return clone;
    }

    public static Run CloneRun(Run source, RevisionClonePolicy revisionPolicy)
    {
        ArgumentNullException.ThrowIfNull(source);
        return CloneRunCore(source, new CloneContext(revisionPolicy));
    }

    /// <summary>Deep-clones a footnote's content paragraphs.</summary>
    public static Footnote CloneFootnote(Footnote source, RevisionClonePolicy revisionPolicy)
    {
        ArgumentNullException.ThrowIfNull(source);
        var context = new CloneContext(revisionPolicy);
        source.EnsureValidStructure();
        var clone = source.HasOrderedBlocks
            ? Footnote.FromOrderedBlocks(source.Id, CloneNoteRoots(source.OrderedBlocks!, context))
            : new Footnote(source.Id);
        clone.HasAutomaticReferenceMark = source.HasAutomaticReferenceMark;
        if (!source.HasOrderedBlocks)
            foreach (var paragraph in source.Content) clone.Content.Add(CloneParagraphCore(paragraph, context));
        return clone;
    }

    /// <summary>Deep-clones an endnote's content paragraphs.</summary>
    public static Endnote CloneEndnote(Endnote source, RevisionClonePolicy revisionPolicy)
    {
        ArgumentNullException.ThrowIfNull(source);
        var context = new CloneContext(revisionPolicy);
        source.EnsureValidStructure();
        var clone = source.HasOrderedBlocks
            ? Endnote.FromOrderedBlocks(source.Id, CloneNoteRoots(source.OrderedBlocks!, context))
            : new Endnote(source.Id);
        clone.HasAutomaticReferenceMark = source.HasAutomaticReferenceMark;
        if (!source.HasOrderedBlocks)
            foreach (var paragraph in source.Content) clone.Content.Add(CloneParagraphCore(paragraph, context));
        return clone;
    }

    private static IReadOnlyList<Block> CloneNoteRoots(IReadOnlyList<Block> source, CloneContext context)
    {
        var roots = source.Select(block => CloneBlockCore(block, context)).ToArray();
        var controls = new Dictionary<BlockContentControl, BlockContentControl>(ReferenceEqualityComparer.Instance);
        var custom = new Dictionary<BlockCustomXml, BlockCustomXml>(ReferenceEqualityComparer.Instance);
        foreach (var block in Walk(roots))
        {
            if (block.BlockContentControl is { } control)
            {
                if (!controls.TryGetValue(control, out var clone)) controls.Add(control, clone = control with { });
                block.BlockContentControl = clone;
            }
            if (block.BlockCustomXml is { } xml)
            {
                if (!custom.TryGetValue(xml, out var clone)) custom.Add(xml, clone = xml with { });
                block.BlockCustomXml = clone;
            }
        }
        return roots;

        static IEnumerable<Block> Walk(IEnumerable<Block> blocks)
        {
            foreach (var block in blocks)
            {
                yield return block;
                if (block is not Table table) continue;
                foreach (var cell in table.Rows.SelectMany(row => row.Cells))
                {
                    foreach (var paragraph in cell.Paragraphs) yield return paragraph;
                    foreach (var nested in Walk(cell.NestedTables)) yield return nested;
                }
            }
        }
    }

    /// <summary>Deep-clones a header/footer's canonical or legacy graph and paragraph aliases, or returns null when <paramref name="source"/> is null.</summary>
    public static HeaderFooter? CloneHeaderFooter(HeaderFooter? source, RevisionClonePolicy revisionPolicy) =>
        source is null ? null : CloneHeaderFooter(source, new CloneContext(revisionPolicy));

    /// <summary>Deep-clones a section's default/even/first header and footer slots.</summary>
    public static SectionHeadersFooters CloneSectionHeadersFooters(SectionHeadersFooters source, RevisionClonePolicy revisionPolicy)
    {
        ArgumentNullException.ThrowIfNull(source);
        return CloneSectionHeadersFooters(source, new CloneContext(revisionPolicy));
    }

    // Explicit operation scope: independent public calls never share rendered/model story objects.
    internal sealed class CloneContext(RevisionClonePolicy policy)
    {
        internal bool PreserveRevisions { get; } = ShouldPreserveRevisions(policy);
        internal Dictionary<HeaderFooter, HeaderFooter> OrderedStories { get; } = new(ReferenceEqualityComparer.Instance);
        internal Dictionary<object, object> TableControlOwners { get; } = new(ReferenceEqualityComparer.Instance);
        internal Dictionary<TableContentControl, (object SourceOwner, object CloneOwner, TableContentControl Clone)> TableControls { get; } = new(ReferenceEqualityComparer.Instance);
    }

    internal static Block CloneBlock(Block source, CloneContext context) => CloneBlockCore(source, context);

    private static bool ShouldPreserveRevisions(RevisionClonePolicy revisionPolicy) => revisionPolicy switch
    {
        RevisionClonePolicy.Preserve => true,
        RevisionClonePolicy.Strip => false,
        _ => throw new ArgumentOutOfRangeException(nameof(revisionPolicy), revisionPolicy, null)
    };

    private static Block CloneBlockCore(Block source, CloneContext context) => source switch
    {
        Paragraph paragraph => CloneParagraphCore(paragraph, context),
        Table table => CloneTable(table, context),
        AltChunkBlock altChunk => new AltChunkBlock(altChunk.PreservedPartName)
        {
            BlockContentControl = altChunk.BlockContentControl,
            BlockCustomXml = altChunk.BlockCustomXml
        },
        _ => source
    };

    private static Paragraph CloneParagraphCore(Paragraph source, CloneContext context)
    {
        var clone = new Paragraph
        {
            BlockContentControl = source.BlockContentControl,
            BlockCustomXml = source.BlockCustomXml,
            Formatting = source.Formatting,
            StyleId = source.StyleId,
            SpanningFieldStart = source.SpanningFieldStart,
            SpanningFieldOwner = source.SpanningFieldOwner,
            EndsSpanningField = source.EndsSpanningField,
            DropCap = source.DropCap,
            FrameHorizontalAlignment = source.FrameHorizontalAlignment,
            Frame = source.Frame,
            LegacyTextBoxFrame = source.LegacyTextBoxFrame,
            SectionBreak = source.SectionBreak is { } section
                ? CloneSection(section, context)
                : null,
            PreservedNumbering = source.PreservedNumbering,
            ParagraphFormatRevision = context.PreserveRevisions ? source.ParagraphFormatRevision : null,
            MarkRevision = context.PreserveRevisions ? source.MarkRevision : RevisionKind.None,
            MarkRevisionAuthor = context.PreserveRevisions ? source.MarkRevisionAuthor : null,
            MarkRevisionDateXml = context.PreserveRevisions ? source.MarkRevisionDateXml : null,
            // Direct formatting, not a tracked change — copies unconditionally like Formatting above,
            // regardless of revision policy.
            MarkFormatting = source.MarkFormatting
        };
        clone.BookmarkNames.AddRange(source.BookmarkNames);
        clone.BookmarkBoundaries.AddRange(source.BookmarkBoundaries);
        foreach (var run in source.Runs)
            clone.Runs.Add(CloneRunCore(run, context));
        return clone;
    }

    private static Run CloneRunCore(Run source, CloneContext context) => new(source.Text, source.Formatting)
    {
        Image = source.Image?.Clone(),
        Equation = source.Equation?.Clone(),
        Shape = source.Shape is { } shape ? CloneShape(shape, context) : null,
        WordArt = source.WordArt?.Clone(),
        SmartArt = source.SmartArt is { } smartArt ? SmartArtCommandCopy.Clone(smartArt) : null,
        Chart = source.Chart?.Clone(),
        EmbeddedObject = source.EmbeddedObject?.Clone(),
        Ruby = source.Ruby?.Clone(),
        PreservedDrawing = source.PreservedDrawing?.Duplicate(),
        PreservedDrawingPreview = source.PreservedDrawingPreview,
        DrawingGroup = source.DrawingGroup is { } drawingGroup
            ? CloneDrawingGroup(drawingGroup, context)
            : null,
        HyperlinkUrl = source.HyperlinkUrl,
        HyperlinkAnchor = source.HyperlinkAnchor,
        HyperlinkTooltip = source.HyperlinkTooltip,
        SubDocument = source.SubDocument,
        FieldKind = source.FieldKind,
        FieldLocked = source.FieldLocked,
        FieldCodeVisible = source.FieldCodeVisible,
        TableFormula = source.TableFormula,
        FootnoteId = source.FootnoteId,
        EndnoteId = source.EndnoteId,
        NoteReferenceMark = source.NoteReferenceMark,
        CommentId = source.CommentId,
        IsCommentReference = source.IsCommentReference,
        IsPageBreak = source.IsPageBreak,
        IsColumnBreak = source.IsColumnBreak,
        Revision = context.PreserveRevisions ? source.Revision : RevisionKind.None,
        Control = source.Control,
        Citation = source.Citation,
        CrossReference = source.CrossReference,
        ComplexField = source.ComplexField,
        StyleId = source.StyleId,
        RevisionAuthor = context.PreserveRevisions ? source.RevisionAuthor : null,
        RevisionDateXml = context.PreserveRevisions ? source.RevisionDateXml : null,
        NestedRevision = context.PreserveRevisions ? source.NestedRevision : null,
        MoveRevisionId = context.PreserveRevisions ? source.MoveRevisionId : null,
        FormatRevision = context.PreserveRevisions ? source.FormatRevision : null
    };

    private static Run CloneRunWithTextCore(Run source, string text, CloneContext context)
    {
        var clone = CloneRunCore(source, context);
        clone.Text = text;
        if (!string.Equals(text, source.Text, StringComparison.Ordinal))
            clone.Ruby = null;
        return clone;
    }

    private static Shape CloneShape(Shape source, CloneContext context)
    {
        var clone = new Shape
        {
            Kind = source.Kind,
            WidthPt = source.WidthPt,
            HeightPt = source.HeightPt,
            FillColorHex = source.FillColorHex,
            OutlineColorHex = source.OutlineColorHex,
            OutlineWidthPt = source.OutlineWidthPt,
            OutlineDash = source.OutlineDash,
            OutlineCompound = source.OutlineCompound,
            AltText = source.AltText,
            NonVisualNames = source.NonVisualNames,
            TextBodyProperties = source.TextBodyProperties,
            TextDirection = source.TextDirection,
            Placement = source.Placement?.Clone(),
            ExtendedFill = source.ExtendedFill is { } fill ? CloneShapeFill(fill) : null,
            Effects = source.Effects is { } effects ? CloneShapeEffects(effects) : null,
            CustomGeometry = source.CustomGeometry is { } geometry ? CloneCustomGeometry(geometry) : null,
            RotationAngle = source.RotationAngle,
            FlipH = source.FlipH,
            FlipV = source.FlipV,
            PresetName = source.PresetName,
            PresetOutlineSignature = source.PresetOutlineSignature,
            HeadEnd = source.HeadEnd,
            TailEnd = source.TailEnd
        };
        clone.PresetAdjustments.AddRange(source.PresetAdjustments);
        foreach (var paragraph in source.TextParagraphs)
            clone.TextParagraphs.Add(CloneParagraphCore(paragraph, context));
        return clone;
    }

    private static ShapeFill CloneShapeFill(ShapeFill source)
    {
        var clone = new ShapeFill
        {
            Kind = source.Kind,
            GradientAngle = source.GradientAngle,
            PatternPreset = source.PatternPreset,
            PatternFgColorHex = source.PatternFgColorHex,
            PatternBgColorHex = source.PatternBgColorHex
        };
        clone.GradientStops.AddRange(source.GradientStops);
        return clone;
    }

    private static ShapeEffectLst CloneShapeEffects(ShapeEffectLst source) => new()
    {
        HasShadow = source.HasShadow,
        ShadowBlurRad = source.ShadowBlurRad,
        ShadowDist = source.ShadowDist,
        ShadowDir = source.ShadowDir,
        ShadowColorHex = source.ShadowColorHex,
        ShadowAlpha = source.ShadowAlpha,
        HasGlow = source.HasGlow,
        GlowRad = source.GlowRad,
        GlowColorHex = source.GlowColorHex,
        GlowAlpha = source.GlowAlpha,
        HasSoftEdge = source.HasSoftEdge,
        SoftEdgeRad = source.SoftEdgeRad,
        HasReflection = source.HasReflection,
        ReflectionBlurRad = source.ReflectionBlurRad,
        ReflectionStartAlpha = source.ReflectionStartAlpha,
        ReflectionStartPosition = source.ReflectionStartPosition,
        ReflectionEndAlpha = source.ReflectionEndAlpha,
        ReflectionEndPosition = source.ReflectionEndPosition,
        ReflectionDir = source.ReflectionDir,
        ReflectionFadeDir = source.ReflectionFadeDir,
        ReflectionScaleX = source.ReflectionScaleX,
        ReflectionScaleY = source.ReflectionScaleY,
        ReflectionSkewX = source.ReflectionSkewX,
        ReflectionSkewY = source.ReflectionSkewY,
        ReflectionAlignment = source.ReflectionAlignment,
        ReflectionRotWithShape = source.ReflectionRotWithShape,
        ReflectionDist = source.ReflectionDist,
        HasBevel = source.HasBevel,
        BevelW = source.BevelW,
        BevelH = source.BevelH,
        BevelPresetType = source.BevelPresetType
    };

    private static CustomGeometry CloneCustomGeometry(CustomGeometry source)
    {
        var clone = new CustomGeometry { Width = source.Width, Height = source.Height };
        clone.Segments.AddRange(source.Segments);
        return clone;
    }

    private static DrawingGroup CloneDrawingGroup(DrawingGroup source, CloneContext context)
    {
        var clone = new DrawingGroup
        {
            Placement = source.Placement.Clone(),
            WidthPt = source.WidthPt,
            HeightPt = source.HeightPt,
            RotationAngle = source.RotationAngle,
            FlipH = source.FlipH,
            FlipV = source.FlipV,
            NonVisualNames = source.NonVisualNames
        };
        foreach (var child in source.Children)
            clone.Children.Add(CloneDrawingGroupChild(child, context));
        clone.ChildOffsets.AddRange(source.ChildOffsets);
        return clone;
    }

    private static object CloneDrawingGroupChild(object source, CloneContext context) => source switch
    {
        InlineImage image => image.Clone(),
        Shape shape => CloneShape(shape, context),
        Chart chart => chart.Clone(),
        SmartArt smartArt => SmartArtCommandCopy.Clone(smartArt),
        WordArt wordArt => wordArt.Clone(),
        DrawingGroup drawingGroup => CloneDrawingGroup(drawingGroup, context),
        _ => source
    };

    private static Table CloneTable(Table source, CloneContext context)
    {
        TableContentControlGroups.Validate(source.Rows, row => row.RowContentControl, source, context.TableControlOwners, "table/rows");
        foreach (var row in source.Rows)
            TableContentControlGroups.Validate(row.Cells, cell => cell.CellContentControl, row, context.TableControlOwners, "table/row/cells");
        var clone = new Table
        {
            BlockContentControl = source.BlockContentControl,
            BlockCustomXml = source.BlockCustomXml,
            Formatting = source.Formatting,
            TableStyleId = source.TableStyleId,
            Borders = source.Borders,
            PreferredWidthPt = source.PreferredWidthPt,
            PreferredWidthPercent = source.PreferredWidthPercent,
            Alignment = source.Alignment,
            IndentFromLeftPt = source.IndentFromLeftPt,
            FloatingPosition = source.FloatingPosition,
            FloatingTableAllowsOverlap = source.FloatingTableAllowsOverlap,
            RightToLeft = source.RightToLeft,
            DefaultCellMargins = source.DefaultCellMargins,
            CellSpacingPt = source.CellSpacingPt,
            AutoFit = source.AutoFit
        };
        clone.ColumnWidthsPt.AddRange(source.ColumnWidthsPt);
        foreach (var row in source.Rows)
        {
            var rowClone = new TableRow
            {
                RowContentControl = CloneTableControl(row.RowContentControl, source, clone, context),
                GridBefore = row.GridBefore,
                GridAfter = row.GridAfter,
                HeightPt = row.HeightPt,
                HeightRule = row.HeightRule,
                AllowBreakAcrossPages = row.AllowBreakAcrossPages,
                IsRepeatingHeader = row.IsRepeatingHeader,
                RowRevision = context.PreserveRevisions ? row.RowRevision : RevisionKind.None,
                RowRevisionAuthor = context.PreserveRevisions ? row.RowRevisionAuthor : null,
                RowRevisionDateXml = context.PreserveRevisions ? row.RowRevisionDateXml : null
            };
            foreach (var cell in row.Cells)
                rowClone.Cells.Add(CloneCell(cell, row, rowClone, context));
            clone.Rows.Add(rowClone);
        }
        return clone;
    }

    private static TableCell CloneCell(TableCell source, TableRow sourceOwner, TableRow cloneOwner, CloneContext context)
    {
        var clone = new TableCell
        {
            CellContentControl = CloneTableControl(source.CellContentControl, sourceOwner, cloneOwner, context),
            ShadingColorHex = source.ShadingColorHex,
            PreferredWidth = source.PreferredWidth,
            GridSpan = source.GridSpan,
            VerticalMerge = source.VerticalMerge,
            VerticalAlignment = source.VerticalAlignment,
            Margins = source.Margins,
            Borders = source.Borders,
            TextDirection = source.TextDirection,
            WrapText = source.WrapText,
            FitText = source.FitText
        };
        foreach (var paragraph in source.Paragraphs)
            clone.Paragraphs.Add(CloneParagraphCore(paragraph, context));
        foreach (var nestedTable in source.NestedTables)
            clone.NestedTables.Add(CloneTable(nestedTable, context));
        clone.NestedTableParagraphOffsets.AddRange(source.NestedTableParagraphOffsets);
        return clone;
    }

    private static TableContentControl? CloneTableControl(TableContentControl? source, object sourceOwner,
        object cloneOwner, CloneContext context)
    {
        if (source is null) return null;
        if (context.TableControls.TryGetValue(source, out var existing))
        {
            if (!ReferenceEquals(existing.SourceOwner, sourceOwner) || !ReferenceEquals(existing.CloneOwner, cloneOwner))
                throw new HeaderFooterIntegrityException("ControlOwnership", "A structural table control cannot own unrelated containers.",
                    "tableContentControl", existing.SourceOwner, sourceOwner, source);
            return existing.Clone;
        }
        var clone = new TableContentControl(source.Properties with { });
        context.TableControls.Add(source, (sourceOwner, cloneOwner, clone));
        return clone;
    }

    private static Section CloneSection(Section source, CloneContext context) =>
        new(source.Page.Clone(), source.BreakKind)
        {
            HeadersFooters = CloneSectionHeadersFooters(source.HeadersFooters, context)
        };

    private static SectionHeadersFooters CloneSectionHeadersFooters(SectionHeadersFooters source, CloneContext context)
    {
        return new()
        {
            Header = CloneHeaderFooter(source.Header, context), Footer = CloneHeaderFooter(source.Footer, context),
            EvenHeader = CloneHeaderFooter(source.EvenHeader, context), EvenFooter = CloneHeaderFooter(source.EvenFooter, context),
            FirstHeader = CloneHeaderFooter(source.FirstHeader, context), FirstFooter = CloneHeaderFooter(source.FirstFooter, context)
        };
    }

    internal static HeaderFooter? CloneHeaderFooter(HeaderFooter? source, CloneContext context)
    {
        if (source is null)
            return null;

        if ((source.HasOrderedBlocks || source.IsReadOnly) && context.OrderedStories.TryGetValue(source, out var existing)) return existing;
        var clone = HeaderFooterCloneGraph.Clone(source, block => CloneBlockCore(block, context));
        if (source.HasOrderedBlocks || source.IsReadOnly) context.OrderedStories.Add(source, clone);
        return clone;
    }
}
