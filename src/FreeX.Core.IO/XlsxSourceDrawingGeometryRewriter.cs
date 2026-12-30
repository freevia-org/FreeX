using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// F15 fix: source-loaded drawing objects (pictures/shapes/text boxes originally loaded from the .xlsx)
/// are never emitted by <see cref="XlsxWorksheetDrawingObjectWriter"/> — it gates every object behind
/// <c>!IsSourceLoaded</c> — because their drawing part is instead PRESERVED verbatim by copying the
/// original drawing XML from the source package (see <see cref="XlsxFileAdapter"/>'s
/// <c>PreserveSourcePackageParts</c>/<c>XlsxWorksheetDrawingPartMerger</c>). That verbatim copy replays the
/// ORIGINAL anchor geometry, so a resize/move applied to the in-memory model (<see cref="PictureModel.Width"/>/
/// <see cref="PictureModel.Height"/>/<c>AnchorOffsetX</c>/<c>AnchorOffsetY</c>, and the equivalents on
/// <see cref="TextBoxModel"/>/<see cref="DrawingShapeModel"/>) was silently discarded even on a full save.
/// <para>
/// This rewriter runs AFTER the source drawing parts have been copied/merged into the generated package
/// (so it edits the part at its final path) and rewrites each anchor's sub-cell offset and size/`to`-marker
/// to match the current in-memory model, using the same EMU/pixel math and marker math as the reader
/// (<see cref="XlsxWorksheetDrawingPartReader"/>) and the model writer (<see cref="XlsxWorksheetChartWriter"/>),
/// so a save-then-reload round-trips the new geometry within the ±1px tolerance the reader itself uses.
/// </para>
/// </summary>
internal static class XlsxSourceDrawingGeometryRewriter
{
    private static readonly XNamespace SpreadsheetDrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace MarkupCompatNs = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    /// <summary>True when any sheet has at least one source-loaded picture/text box/shape, i.e. this
    /// rewriter has anything to do. Cheap gate for <see cref="XlsxFileAdapter"/>'s feature plan.</summary>
    public static bool HasSourceLoadedDrawingObjects(Sheet sheet) =>
        sheet.Pictures.Any(picture => picture.IsSourceLoaded) ||
        sheet.TextBoxes.Any(textBox => textBox.IsSourceLoaded) ||
        sheet.DrawingShapes.Any(shape => shape.IsSourceLoaded);

    public static void Save(Stream packageStream, Workbook workbook, XlsxWorkbookWorksheetPathMap? worksheetPathMap)
    {
        packageStream.Position = 0;
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);

        foreach (var sheet in workbook.Sheets)
        {
            if (!HasSourceLoadedDrawingObjects(sheet))
                continue;

            var worksheetPath = worksheetPathMap?.SheetPathsByName.GetValueOrDefault(sheet.Name);
            if (string.IsNullOrWhiteSpace(worksheetPath))
                continue;

            var drawingPath = XlsxWorksheetDrawingPartMerger.GetWorksheetDrawingPath(
                archive,
                worksheetPath,
                XNamespace.Get("http://schemas.openxmlformats.org/spreadsheetml/2006/main"),
                XNamespace.Get("http://schemas.openxmlformats.org/officeDocument/2006/relationships"),
                OpcRelationships.Namespace);
            if (string.IsNullOrWhiteSpace(drawingPath))
                continue;

            var drawingEntry = archive.GetEntry(drawingPath);
            if (drawingEntry is null)
                continue;

            var drawingXml = XlsxPackageXmlEditor.LoadXml(drawingEntry);
            if (drawingXml.Root is null)
                continue;

            var separator = drawingPath.LastIndexOf('/');
            var relsPath = drawingPath[..(separator + 1)] + "_rels/" + drawingPath[(separator + 1)..] + ".rels";
            var relsEntry = archive.GetEntry(relsPath);
            var rels = relsEntry is null ? new XDocument(new XElement(OpcRelationships.Namespace + "Relationships")) : XlsxPackageXmlEditor.LoadXml(relsEntry);
            var relationshipsChanged = false;
            string BindTextHyperlink(DrawingObjectHyperlink hyperlink)
            {
                const string hyperlinkType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink";
                var existingRelationship = rels.Root!.Elements(OpcRelationships.Namespace + "Relationship").FirstOrDefault(element =>
                    (string?)element.Attribute("Type") == hyperlinkType && (string?)element.Attribute("Target") == hyperlink.Target &&
                    (string?)element.Attribute("TargetMode") == hyperlink.TargetMode);
                if (existingRelationship?.Attribute("Id") is { } existingId) return existingId.Value;
                var id = XlsxPackageXmlEditor.NextRelationshipId(rels, OpcRelationships.Namespace);
                rels.Root!.Add(new XElement(OpcRelationships.Namespace + "Relationship",
                    new XAttribute("Id", id),
                    new XAttribute("Type", hyperlinkType),
                    new XAttribute("Target", hyperlink.Target),
                    string.IsNullOrWhiteSpace(hyperlink.TargetMode) ? null : new XAttribute("TargetMode", hyperlink.TargetMode)));
                relationshipsChanged = true;
                return id;
            }
            bool TextRelationshipsMatch(DrawingShapeTextDocument document) => XlsxShapeTextDocumentCodec.SourceRelationships(document).All(pair =>
                rels.Root!.Elements(OpcRelationships.Namespace + "Relationship").Any(element =>
                    (string?)element.Attribute("Id") == pair.Key && (string?)element.Attribute("Target") == pair.Value.Target &&
                    (string?)element.Attribute("TargetMode") == pair.Value.TargetMode &&
                    (string?)element.Attribute("Type") == "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink"));
            if (RewriteDrawingGeometry(drawingXml.Root, sheet, BindTextHyperlink, TextRelationshipsMatch))
                XlsxPackageXmlEditor.ReplaceXml(archive, drawingPath, drawingXml);
            if (relationshipsChanged) XlsxPackageXmlEditor.ReplaceXml(archive, relsPath, rels);
        }
    }

    // Run after the other source rewriters, which still address anchors by their original names.
    public static void SavePictureNames(Stream packageStream, Workbook workbook, XlsxWorkbookWorksheetPathMap? paths)
    {
        packageStream.Position = 0;
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
        foreach (var sheet in workbook.Sheets)
        {
            var renamed = sheet.Pictures.Where(p => XlsxPictureSnapshotSourceState.IsPreserved(p) &&
                p.SourceXlsxName != p.Name).ToArray();
            if (renamed.Length == 0) continue;

            var worksheetPath = paths?.SheetPathsByName.GetValueOrDefault(sheet.Name);
            var drawingPath = string.IsNullOrWhiteSpace(worksheetPath) ? null :
                XlsxWorksheetDrawingPartMerger.GetWorksheetDrawingPath(archive, worksheetPath,
                    XNamespace.Get("http://schemas.openxmlformats.org/spreadsheetml/2006/main"),
                    XNamespace.Get("http://schemas.openxmlformats.org/officeDocument/2006/relationships"), OpcRelationships.Namespace);
            if (string.IsNullOrWhiteSpace(drawingPath) || archive.GetEntry(drawingPath) is not { } entry)
                throw new InvalidOperationException("Cannot locate the drawing for a renamed source picture.");

            var drawing = XlsxPackageXmlEditor.LoadXml(entry);
            var properties = drawing.Descendants(SpreadsheetDrawingNs + "cNvPr").ToArray();
            var updates = new List<(XElement Property, string Name)>();
            var destinations = new HashSet<string>(StringComparer.Ordinal);
            foreach (var picture in renamed)
            {
                var matches = properties.Where(p => (string?)p.Attribute("name") == picture.SourceXlsxName).ToArray();
                if (string.IsNullOrEmpty(picture.SourceXlsxName) || string.IsNullOrEmpty(picture.Name) ||
                    matches.Length != 1 || matches[0].Parent?.Name != SpreadsheetDrawingNs + "nvPicPr" ||
                    properties.Any(p => (string?)p.Attribute("name") == picture.Name) || !destinations.Add(picture.Name))
                    throw new InvalidOperationException("Cannot safely rename an ambiguous source picture.");
                updates.Add((matches[0], picture.Name));
            }
            foreach (var (property, name) in updates)
                property.SetAttributeValue("name", name);
            XlsxPackageXmlEditor.ReplaceXml(archive, drawingPath, drawing);
        }
    }

    /// <summary>
    /// Walks the drawing's anchors in the same document order the reader uses
    /// (<see cref="XlsxWorksheetDrawingPartReader"/>: all &lt;xdr:pic&gt; in order; &lt;xdr:sp&gt; and
    /// &lt;xdr:cxnSp&gt; classified into text boxes vs. shapes/connectors via a SINGLE combined
    /// document-order pass, exactly mirroring <c>XlsxWorksheetDrawingParts.ReadShapeAndTextBoxParts</c>'s
    /// own R78-io-shape-geometry-5-2 fix -- see the R81-io-drawing-shape-cxnsp-order comment below for why
    /// this must NOT be two separate per-element-name passes).
    /// <para>
    /// <see cref="XlsxWorksheetDrawingObjectWriter"/> only ever emits NEW (non-source-loaded) objects, and
    /// always writes them BEFORE <see cref="XlsxWorksheetDrawingPartMerger"/> appends the untouched
    /// source-loaded anchors after them (it only ever appends, never reorders/interleaves relative to the
    /// writer's anchors). So within each element-kind stream (pic / classified-sp / cxnSp), the source-loaded
    /// anchors are always the trailing block, in their original source document order — the same order
    /// <see cref="Sheet.Pictures"/>/<see cref="Sheet.TextBoxes"/>/<see cref="Sheet.DrawingShapes"/> were
    /// populated in for source-loaded objects. A NEW object appended to a model list after load has no
    /// anchor of its own in that trailing block, so it must never be matched against one: doing so (matching
    /// every model in list order, source-loaded or not, against every anchor in document order) is exactly
    /// how geometry silently swapped between a new and a source-loaded object before this fix. Instead, only
    /// source-loaded models are matched, only against that trailing block, in order.
    /// </para>
    /// Returns true when at least one anchor was rewritten.
    /// </summary>
    private static bool RewriteDrawingGeometry(XElement drawingRoot, Sheet sheet, Func<DrawingObjectHyperlink, string> bindTextRelationship,
        Func<DrawingShapeTextDocument, bool> textRelationshipsMatch)
    {
        var changed = false;
        var groupChildren = new List<GroupChildGeometry>();

        XNamespace drawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";

        var sourcePictures = sheet.Pictures.Where(XlsxPictureSnapshotSourceState.IsPreserved).ToList();
        // R78-io-drawing-grpsp-move: group children stay in the candidate pool now (matched by
        // identity in MatchPictureElementsToModels, same as any other picture) -- they are routed to
        // RewriteGroupChildGeometry below instead of being excluded outright, so a moved/resized
        // grouped picture's edit is no longer silently dropped on save.
        var pictureElements = drawingRoot.Descendants(SpreadsheetDrawingNs + "pic").ToList();
        foreach (var (pictureElement, picture) in MatchPictureElementsToModels(pictureElements, sourcePictures))
        {
            if (IsWithinGroupShape(pictureElement))
            {
                groupChildren.Add(new(pictureElement, picture.Anchor, picture.Width, picture.Height, picture.AnchorOffsetX, picture.AnchorOffsetY));
            }
            else
            {
                var anchor = FindNearestAnchorElement(pictureElement);
                if (anchor is not null &&
                    RewriteAnchorGeometry(
                        anchor, sheet, picture.Anchor, picture.Width, picture.Height, picture.AnchorOffsetX, picture.AnchorOffsetY,
                        picture.SourceLoadedWidthPixels, picture.SourceLoadedHeightPixels, picture))
                {
                    changed = true;
                }
            }

            if (RewritePictureVisualProperties(pictureElement, picture, drawingNs))
                changed = true;
        }

        var sourceTextBoxes = sheet.TextBoxes.Where(textBox => textBox.IsSourceLoaded).ToList();
        var sourceShapes = sheet.DrawingShapes.Where(shape => shape.IsSourceLoaded).ToList();

        var textBoxElements = new List<XElement>();
        var shapeElements = new List<XElement>();
        // R81-io-drawing-shape-cxnsp-order fix: walk <xdr:sp> and <xdr:cxnSp> together in a SINGLE
        // document-order pass, exactly mirroring XlsxWorksheetDrawingParts.ReadShapeAndTextBoxParts's own
        // R78-io-shape-geometry-5-2 fix. Two SEPARATE Descendants() passes (every <xdr:sp> first, THEN
        // every <xdr:cxnSp>) silently reordered shapeElements relative to sourceShapes -- which the reader
        // builds via that single combined pass, preserving the drawing's true authored order -- whenever a
        // drawing part mixed shapes and connectors in any order other than "every sp before every cxnSp"
        // (e.g. a connector authored before a later shape). That desynchronized the positional Zip
        // alignment below: a resize applied to one shape's model got silently written onto a completely
        // different shape/connector's XML element (and vice versa) on save.
        foreach (var shapeElement in drawingRoot.Descendants())
        {
            if (shapeElement.Name == SpreadsheetDrawingNs + "sp")
            {
                if (shapeElement.Ancestors(MarkupCompatNs + "Fallback").Any())
                    continue;

                // R72-io-drawing-anchors-4-1/R78-io-drawing-grpsp-move: a shape nested inside an xdr:grpSp
                // is positioned relative to the group's own xdr:xfrm, not by its own top-level anchor --
                // it stays in this candidate list (for positional Zip alignment against sourceShapes
                // below, which includes group children too) but is routed to RewriteGroupChildGeometry
                // rather than ever being matched against the group's shared anchor.
                var isTextBox = shapeElement
                    .Element(SpreadsheetDrawingNs + "nvSpPr")?
                    .Element(SpreadsheetDrawingNs + "cNvSpPr")?
                    .Attribute("txBox")?.Value == "1";

                // R62-io-drawing-textbox-6-3: mirror XlsxWorksheetDrawingParts.ReadSpElement's identical
                // gate -- route purely on the txBox="1" marker, not on non-empty text, so an emptied
                // (text-deleted) text box still zips up against sheet.TextBoxes here instead of shifting
                // into shapeElements and desynchronizing the index-based Zip alignment below.
                if (isTextBox)
                {
                    textBoxElements.Add(shapeElement);
                    continue;
                }

                var preset = shapeElement
                    .Element(SpreadsheetDrawingNs + "spPr")?
                    .Element(drawingNs + "prstGeom")?
                    .Attribute("prst")?
                    .Value;
                if (DrawingMlPresetGeometryMap.TryGetShapeKind(preset, out _))
                    shapeElements.Add(shapeElement);
            }
            else if (shapeElement.Name == SpreadsheetDrawingNs + "cxnSp")
            {
                if (shapeElement.Ancestors(MarkupCompatNs + "Fallback").Any())
                    continue;

                shapeElements.Add(shapeElement);
            }
        }

        var textBoxAnchors = textBoxElements.Skip(Math.Max(0, textBoxElements.Count - sourceTextBoxes.Count));
        foreach (var (textBoxElement, textBox) in MatchByIdOrPosition(textBoxElements, textBoxAnchors, sourceTextBoxes,
                     textBox => textBox.SourceXlsxObjectId, textBox => textBox.SourceXlsxName ?? textBox.Name))
        {
            if (IsWithinGroupShape(textBoxElement))
            {
                groupChildren.Add(new(textBoxElement, textBox.Anchor, textBox.Width, textBox.Height, textBox.AnchorOffsetX, textBox.AnchorOffsetY));
            }
            else
            {
                var anchor = FindNearestAnchorElement(textBoxElement);
                if (anchor is not null &&
                    RewriteAnchorGeometry(
                        anchor, sheet, textBox.Anchor, textBox.Width, textBox.Height, textBox.AnchorOffsetX, textBox.AnchorOffsetY,
                        textBox.SourceLoadedWidthPixels, textBox.SourceLoadedHeightPixels, textBox))
                {
                    changed = true;
                }
            }

            if (RewriteTextBoxVisualProperties(textBoxElement, textBox, drawingNs, bindTextRelationship, textRelationshipsMatch))
                changed = true;
        }

        var shapeAnchors = shapeElements.Skip(Math.Max(0, shapeElements.Count - sourceShapes.Count));
        foreach (var (shapeElement, shape) in MatchByIdOrPosition(shapeElements, shapeAnchors, sourceShapes,
                     shape => shape.SourceDrawingObjectId, shape => shape.SourceXlsxName ?? shape.Name))
        {
            if (IsWithinGroupShape(shapeElement))
            {
                groupChildren.Add(new(shapeElement, shape.Anchor, shape.Width, shape.Height, shape.AnchorOffsetX, shape.AnchorOffsetY));
            }
            else
            {
                var anchor = FindNearestAnchorElement(shapeElement);
                if (anchor is not null &&
                    RewriteAnchorGeometry(
                        anchor, sheet, shape.Anchor, shape.Width, shape.Height, shape.AnchorOffsetX, shape.AnchorOffsetY,
                        shape.SourceLoadedWidthPixels, shape.SourceLoadedHeightPixels, shape))
                {
                    changed = true;
                }

                if (RewriteShapeXfrmExtent(shapeElement, shape, drawingNs))
                    changed = true;
            }

            if (RewriteShapeAltTextAndTitle(shapeElement, shape.AltText, shape.Title))
                changed = true;
            if (shapeElement.Name == SpreadsheetDrawingNs + "cxnSp" && (shape.HasShapeText || shape.ShapeTextInsets is not null))
                throw new InvalidOperationException("Connector shapes cannot contain text or text insets in XLSX.");
            if (shapeElement.Name != SpreadsheetDrawingNs + "cxnSp" && (shape.ShapeTextDocument is { } rich
                    ? RewriteShapeRichText(shapeElement, rich, shape.OriginalSourceShapeTextDocument, drawingNs, bindTextRelationship, textRelationshipsMatch)
                    : RewriteDrawingTextBody(shapeElement, shape.ShapeText ?? "", drawingNs, forceRewrite: true)))
                changed = true;
            if (shapeElement.Name != SpreadsheetDrawingNs + "cxnSp" && RewriteShapeTextInsets(shapeElement, shape.ShapeTextInsets, drawingNs))
                changed = true;
        }

        if (RewriteGroupChildren(groupChildren, sheet, drawingNs))
            changed = true;

        return changed;
    }

    private sealed record GroupChildGeometry(
        XElement Element, CellAddress Anchor, double Width, double Height, double OffsetX, double OffsetY);

    /// <summary>
    /// Every child of a group is loaded with the group anchor's from-cell as its own anchor cell.
    /// Checked in Excel: a row or column inserted or deleted before a group moves the whole group,
    /// which shows up here as every child's cell having moved by the same rows and columns; the
    /// group's shared anchor then moves by that amount. A child moved on its own (to another cell)
    /// leaves the group where it is, and its position is measured from the group's from-cell
    /// through the column widths and row heights between the two cells, so it lands at its new
    /// cell without moving its siblings.
    /// </summary>
    private static bool RewriteGroupChildren(List<GroupChildGeometry> children, Sheet sheet, XNamespace drawingNs)
    {
        var changed = false;
        foreach (var group in children.GroupBy(child => FindNearestAnchorElement(child.Element)))
        {
            var anchor = group.Key;
            var from = anchor?.Element(SpreadsheetDrawingNs + "from");
            var hasCells = anchor is not null && anchor.Name.LocalName != "absoluteAnchor" &&
                TryReadMarkerCell(from, out _, out _);
            if (hasCells && anchor!.Attribute("editAs")?.Value == "absolute")
            {
                // "Don't move or size with cells": each child keeps its place on the sheet (the shift
                // helpers re-anchor each one by itself), so the group's frame has to follow them.
                changed |= ReanchorAbsoluteGroup(anchor, group.ToList(), sheet, drawingNs);
            }
            else if (hasCells)
            {
                TryReadMarkerCell(from, out var fromCol, out var fromRow);
                var deltas = group
                    .Select(child => ((long)child.Anchor.Col - 1 - fromCol, (long)child.Anchor.Row - 1 - fromRow))
                    .Distinct()
                    .ToList();
                if (deltas.Count == 1 && deltas[0] != (0, 0))
                    changed |= MoveGroupAnchor(anchor!, deltas[0].Item1, deltas[0].Item2);
            }

            foreach (var child in group)
            {
                var offsetX = child.OffsetX;
                var offsetY = child.OffsetY;
                if (hasCells)
                {
                    TryReadMarkerCell(from, out var groupCol, out var groupRow);
                    var childCol = (long)child.Anchor.Col - 1;
                    var childRow = (long)child.Anchor.Row - 1;
                    if (childCol != groupCol)
                        offsetX += SignedColumnSpan(sheet, groupCol, childCol);
                    if (childRow != groupRow)
                        offsetY += SignedRowSpan(sheet, groupRow, childRow);
                }

                if (RewriteGroupChildGeometry(child.Element, child.Width, child.Height, offsetX, offsetY, drawingNs))
                    changed = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// Checked in Excel: a row or column inserted or deleted before a group placed "Don't move or
    /// size with cells" leaves the group, and every shape in it, where it was on the sheet; only its
    /// anchor cells change. The model keeps each child's place on the sheet, so this works out where
    /// the group's frame must be for every child to keep its own position inside the group, and
    /// moves the group's anchor there (its size kept). When the children disagree (one was moved on
    /// its own) the group stays where it is, as for a group that moves with cells.
    /// </summary>
    private static bool ReanchorAbsoluteGroup(XElement anchor, IReadOnlyList<GroupChildGeometry> children, Sheet sheet, XNamespace drawingNs)
    {
        var from = anchor.Element(SpreadsheetDrawingNs + "from");
        var groupExt = anchor.Element(SpreadsheetDrawingNs + "grpSp")?.Element(SpreadsheetDrawingNs + "grpSpPr")?
            .Element(drawingNs + "xfrm")?.Element(drawingNs + "ext");
        if (!TryReadMarkerCell(from, out var fromCol, out var fromRow) ||
            !TryReadAnchorBaseOffset(anchor, out var baseXEmu, out var baseYEmu) ||
            groupExt is null ||
            !TryParseEmuAttribute(groupExt, "cx", out var groupCxEmu) ||
            !TryParseEmuAttribute(groupExt, "cy", out var groupCyEmu))
        {
            return false;
        }

        // Where, in pixels from the sheet's top-left corner, each child puts the group's top-left
        // corner: the child's own place on the sheet less its (unchanged) place inside the group.
        var implied = new List<(double X, double Y)>(children.Count);
        foreach (var child in children)
        {
            var off = child.Element.Element(SpreadsheetDrawingNs + "spPr")?.Element(drawingNs + "xfrm")?.Element(drawingNs + "off");
            if (off is null || !TryParseEmuAttribute(off, "x", out var localX) || !TryParseEmuAttribute(off, "y", out var localY))
                return false;

            var transform = XlsxWorksheetDrawingPartReader.ComputeGroupTransform(child.Element, SpreadsheetDrawingNs, drawingNs);
            var (originX, originY) = XlsxWorksheetDrawingPartReader.ReadOutermostGroupOrigin(child.Element, SpreadsheetDrawingNs, drawingNs);
            var insideX = transform.MatrixA * localX + transform.MatrixB * localY + transform.OffsetXEmu - originX;
            var insideY = transform.MatrixC * localX + transform.MatrixD * localY + transform.OffsetYEmu - originY;
            implied.Add((
                WorksheetMetricSpanCalculator.SumColumnPixels(sheet, 1, child.Anchor.Col - 1) + child.OffsetX - DrawingMlCoordinateUnits.EmuToPixels(insideX),
                WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, child.Anchor.Row - 1) + child.OffsetY - DrawingMlCoordinateUnits.EmuToPixels(insideY)));
        }

        const double Tolerance = 0.5;
        var (left, top) = implied[0];
        if (implied.Any(point => Math.Abs(point.X - left) > Tolerance || Math.Abs(point.Y - top) > Tolerance))
            return false;

        var currentLeft = WorksheetMetricSpanCalculator.SumColumnPixels(sheet, 1, (uint)fromCol) + DrawingMlCoordinateUnits.EmuToPixels(baseXEmu);
        var currentTop = WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, (uint)fromRow) + DrawingMlCoordinateUnits.EmuToPixels(baseYEmu);
        if (Math.Abs(currentLeft - left) <= Tolerance && Math.Abs(currentTop - top) <= Tolerance)
            return false;

        var (column, columnOffset) = LocateColumn(sheet, Math.Max(0, left));
        var (row, rowOffset) = LocateRow(sheet, Math.Max(0, top));
        return RewriteAnchorGeometry(
            anchor, sheet, new CellAddress(sheet.Id, row, column),
            DrawingMlCoordinateUnits.EmuToPixels(groupCxEmu), DrawingMlCoordinateUnits.EmuToPixels(groupCyEmu),
            columnOffset, rowOffset);
    }

    // The 1-based column holding the point `pixels` from the sheet's left edge, and the point's
    // offset into it.
    private static (uint Column, double Offset) LocateColumn(Sheet sheet, double pixels)
    {
        uint column = 1;
        double left = 0;
        while (column < MaxColumnIndex + 1)
        {
            var width = WorksheetMetricSpanCalculator.SumColumnPixels(sheet, column, 1);
            if (left + width > pixels)
                break;
            left += width;
            column++;
        }

        return (column, pixels - left);
    }

    private static (uint Row, double Offset) LocateRow(Sheet sheet, double pixels)
    {
        uint row = 1;
        double top = 0;
        while (row < MaxRowIndex + 1)
        {
            var height = WorksheetMetricSpanCalculator.SumRowPixels(sheet, row, 1);
            if (top + height > pixels)
                break;
            top += height;
            row++;
        }

        return (row, pixels - top);
    }

    // Pixels from the left of 0-based column `from` to the left of 0-based column `to` (negative
    // when `to` is to the left), measured the way the rest of this rewriter measures cells.
    private static double SignedColumnSpan(Sheet sheet, long from, long to) =>
        WorksheetMetricSpanCalculator.SumColumnPixels(sheet, 1, (uint)Math.Max(0, to)) -
        WorksheetMetricSpanCalculator.SumColumnPixels(sheet, 1, (uint)Math.Max(0, from));

    private static double SignedRowSpan(Sheet sheet, long from, long to) =>
        WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, (uint)Math.Max(0, to)) -
        WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, (uint)Math.Max(0, from));

    /// <summary>
    /// Backlog "shape-xfrm-ext-stale" fix: a source-loaded shape's own
    /// <c>&lt;xdr:spPr&gt;&lt;a:xfrm&gt;&lt;a:ext cx cy/&gt;</c> holds its (pre-rotation) size, and the loader
    /// (<see cref="XlsxDrawingAnchorApplier.ApplyToShape"/>) PREFERS that xfrm extent over the anchor's
    /// cell-span-derived size when both are present (the anchor is the ROTATED bounding box, not the shape's
    /// own unrotated dimensions). Until this fix, <see cref="RewriteDrawingGeometry"/>'s shape loop only
    /// rewrote the anchor's <c>to</c> marker (via <see cref="RewriteAnchorGeometry"/>) and left this internal
    /// <c>ext</c> stale, so a resized shape reverted to its ORIGINAL size after a single save+reload: the
    /// next load read the stale, still-positive <c>ext</c> back and it took priority over the correctly
    /// rewritten anchor. This patches the <c>ext</c> cx/cy to the model's current Width/Height so the anchor
    /// bounding box and the internal xfrm stay consistent, mirroring how
    /// <see cref="RewritePictureVisualProperties"/>/<see cref="SetPictureTransform"/> patch a picture's xfrm.
    /// <para>
    /// Only an <c>ext</c> that is already present is touched: an absent xfrm means the loader used the
    /// anchor-derived size, which <see cref="RewriteAnchorGeometry"/> already handles. And an individual axis
    /// is rewritten ONLY when its SOURCE value is already positive -- this both mirrors <c>ApplyToShape</c>'s
    /// trust condition (it copies the xfrm size into the model only for a positive axis) and protects the
    /// intentional zero axis of a line-like shape (a horizontal Line/ElbowConnector/CurvedConnector has
    /// cy=0, a vertical one cx=0): the zero axis is never faithfully captured in the model (the shape keeps
    /// its default Width/Height there -- see <see cref="DrawingShapeModel"/>), so rewriting it from the model
    /// would clobber that intentional zero with a bogus default-derived size. Returns true when modified.
    /// </para>
    /// </summary>
    private static bool RewriteShapeXfrmExtent(XElement shapeElement, DrawingShapeModel shape, XNamespace drawingNs)
    {
        var ext = shapeElement
            .Element(SpreadsheetDrawingNs + "spPr")?
            .Element(drawingNs + "xfrm")?
            .Element(drawingNs + "ext");
        if (ext is null)
            return false;

        var changed = false;
        if (ParsesPositive(ext.Attribute("cx")))
            changed |= SetExtentAttribute(ext, "cx", shape.Width);
        if (ParsesPositive(ext.Attribute("cy")))
            changed |= SetExtentAttribute(ext, "cy", shape.Height);
        return changed;
    }

    private static bool ParsesPositive(XAttribute? attribute) =>
        attribute is not null &&
        double.TryParse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
        double.IsFinite(value) &&
        value > 0;

    /// <summary>
    /// R65-io-image-drawing-6-2 fix: pairs each SOURCE-LOADED <see cref="PictureModel"/> with its
    /// correct physical <c>&lt;xdr:pic&gt;</c> element by IDENTITY (matching the <c>cNvPr@name</c> the
    /// reader stamped onto <see cref="PictureModel.Name"/> when it was loaded — see
    /// <c>XlsxWorksheetDrawingParts.ReadNonVisualProperties</c>/<c>ReadPictureParts</c>), rather than a
    /// positional <c>Skip(pictureElements.Count - sourcePictures.Count).Zip(...)</c> that silently
    /// assumed every UNMODELED <c>&lt;xdr:pic&gt;</c> element (e.g. a "Link to File" picture the reader
    /// could not — before R65-io-image-drawing-6-1 — materialize, or any other element skipped for a
    /// different reason, such as a picture whose relationship or image part is missing) sorts BEFORE
    /// every modeled one in document order. When an unmodeled element instead sits in the middle (or
    /// after) the modeled ones, that positional assumption pairs the wrong physical element with a
    /// model, and an edit to one picture gets written onto a completely different picture's XML.
    /// <para>
    /// Falls back to positional pairing, in document order, ONLY among the elements/models left over
    /// after every name match is resolved (covers a picture with no name, or more than one picture
    /// sharing the same name — Excel does not guarantee uniqueness) so every source-loaded model still
    /// gets a best-effort match instead of being silently skipped.
    /// </para>
    /// </summary>
    /// <summary>
    /// Pairs source-loaded text boxes or shapes with their elements by the cNvPr id (and name) they were
    /// loaded with, when every one of them can be paired that way: an object written again with its
    /// loaded id (one of two same-named objects that was renamed or edited) need not come before the
    /// kept anchors, so the trailing-block pairing would put one object's geometry on another.
    /// Otherwise pairs them by position in the trailing block, as before.
    /// </summary>
    private static IEnumerable<(XElement Element, T Model)> MatchByIdOrPosition<T>(
        List<XElement> elements,
        IEnumerable<XElement> trailingElements,
        IReadOnlyList<T> models,
        Func<T, int?> idOf,
        Func<T, string?> nameOf)
    {
        var elementsById = new Dictionary<int, XElement?>();
        foreach (var element in elements)
        {
            var properties = element.Elements().FirstOrDefault()?.Element(SpreadsheetDrawingNs + "cNvPr");
            if (int.TryParse(properties?.Attribute("id")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                elementsById[id] = elementsById.ContainsKey(id) ? null : element;
        }

        var byId = new List<(XElement, T)>();
        var used = new HashSet<XElement>();
        foreach (var model in models)
        {
            if (idOf(model) is not { } id || !elementsById.TryGetValue(id, out var element) || element is null ||
                (string?)element.Elements().FirstOrDefault()?.Element(SpreadsheetDrawingNs + "cNvPr")?.Attribute("name") != nameOf(model) ||
                !used.Add(element))
            {
                return trailingElements.Zip(models);
            }

            byId.Add((element, model));
        }

        return byId;
    }

    private static IEnumerable<(XElement Element, PictureModel Picture)> MatchPictureElementsToModels(
        List<XElement> pictureElements,
        IReadOnlyList<PictureModel> sourcePictures)
    {
        // First by the anchor's cNvPr id the picture was loaded with, which tells apart two pictures
        // with the same name.
        var matches = new List<(XElement, PictureModel)>();
        var elementsById = new Dictionary<int, XElement>();
        foreach (var element in pictureElements)
        {
            if (int.TryParse(element.Element(SpreadsheetDrawingNs + "nvPicPr")?.Element(SpreadsheetDrawingNs + "cNvPr")?.Attribute("id")?.Value,
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                elementsById.TryAdd(id, element);
        }

        var unmatchedPictures = new List<PictureModel>();
        var matchedElements = new HashSet<XElement>();
        foreach (var picture in sourcePictures)
        {
            if (picture.SourceXlsxObjectId is { } id && elementsById.TryGetValue(id, out var element) &&
                ReadPictureCNvPrName(element) == (picture.SourceXlsxName ?? picture.Name) && matchedElements.Add(element))
            {
                matches.Add((element, picture));
            }
            else
            {
                unmatchedPictures.Add(picture);
            }
        }

        sourcePictures = unmatchedPictures;
        pictureElements = pictureElements.Where(element => !matchedElements.Contains(element)).ToList();

        var elementsByName = new Dictionary<string, Queue<XElement>>(StringComparer.Ordinal);
        var leftoverElements = new List<XElement>();
        foreach (var element in pictureElements)
        {
            var name = ReadPictureCNvPrName(element);
            if (string.IsNullOrEmpty(name))
            {
                leftoverElements.Add(element);
                continue;
            }

            if (!elementsByName.TryGetValue(name, out var queue))
            {
                queue = new Queue<XElement>();
                elementsByName[name] = queue;
            }

            queue.Enqueue(element);
        }

        var leftoverPictures = new List<PictureModel>();
        foreach (var picture in sourcePictures)
        {
            var sourceName = picture.SourceXlsxName ?? picture.Name;
            if (!string.IsNullOrEmpty(sourceName) &&
                elementsByName.TryGetValue(sourceName, out var queue) &&
                queue.Count > 0)
            {
                matches.Add((queue.Dequeue(), picture));
            }
            else
            {
                leftoverPictures.Add(picture);
            }
        }

        // Any elements whose name queue still has entries (more physical elements sharing a name than
        // models claimed it, or a name no source-loaded model carries at all — e.g. the unmodeled
        // linked-picture element) are also leftovers.
        foreach (var queue in elementsByName.Values)
        {
            while (queue.Count > 0)
                leftoverElements.Add(queue.Dequeue());
        }

        // Restore document order among the leftovers: draining per-name queues and the initial
        // unnamed-element pass does not preserve their original interleaving.
        leftoverElements = leftoverElements.OrderBy(pictureElements.IndexOf).ToList();

        foreach (var pair in leftoverElements.Zip(leftoverPictures))
            matches.Add(pair);

        return matches;
    }

    private static string? ReadPictureCNvPrName(XElement pictureElement) =>
        pictureElement
            .Element(SpreadsheetDrawingNs + "nvPicPr")?
            .Element(SpreadsheetDrawingNs + "cNvPr")?
            .Attribute("name")?.Value;

    /// <summary>
    /// R17 fix: beyond anchor geometry, an edited source-loaded text box's body text
    /// (<c>SetTextBoxTextCommand</c> mutates <see cref="TextBoxModel.Text"/> without clearing
    /// <see cref="TextBoxModel.IsSourceLoaded"/>) and its alt text/title (<c>cNvPr@descr</c>/
    /// <c>@title</c>) must be patched into the preserved drawing XML the same way
    /// <see cref="RewritePictureVisualProperties"/> already does for pictures, so a save-then-reload
    /// keeps the edit instead of silently replaying the original source text. Returns true when the
    /// XML was modified.
    /// </summary>
    private static bool RewriteTextBoxVisualProperties(XElement textBoxElement, TextBoxModel textBox, XNamespace drawingNs,
        Func<DrawingObjectHyperlink, string> bindTextHyperlink, Func<DrawingShapeTextDocument, bool> textRelationshipsMatch)
    {
        var changed = RewriteShapeAltTextAndTitle(textBoxElement, textBox.AltText, textBox.Title);

        if (textBox.SourceTextDocument is { } source
            ? RewriteShapeRichText(textBoxElement, source, source, drawingNs, bindTextHyperlink, textRelationshipsMatch,
                textBox.Text ?? "", textBox.SourceTextEdits)
            : RewriteDrawingTextBody(textBoxElement, textBox.Text ?? "", drawingNs)) changed = true;
        return changed;
    }

    private static bool RewriteDrawingTextBody(XElement shapeElement, string newText, XNamespace drawingNs, bool forceRewrite = false)
    {
        var changed = false;
        var txBody = shapeElement.Element(SpreadsheetDrawingNs + "txBody");
        if ((!forceRewrite || txBody is null) && string.Equals(XlsxWorksheetDrawingPartReader.ReadShapeTextBodyPlainText(txBody, drawingNs), newText, StringComparison.Ordinal))
            return false;
        if (forceRewrite || !string.Equals(XlsxWorksheetDrawingPartReader.ReadShapeTextBodyPlainText(txBody, drawingNs), newText, StringComparison.Ordinal))
        {
            if (txBody is null)
            {
                txBody = new XElement(SpreadsheetDrawingNs + "txBody", new XElement(drawingNs + "bodyPr"),
                    new XElement(drawingNs + "lstStyle"), new XElement(drawingNs + "p"));
                var extensionList = shapeElement.Element(SpreadsheetDrawingNs + "extLst");
                if (extensionList is null) shapeElement.Add(txBody);
                else extensionList.AddBeforeSelf(txBody);
                changed = true;
            }
            if (RewriteTextBodyPlainText(txBody, newText, drawingNs)) changed = true;
        }

        return changed;
    }

    private static bool RewriteShapeTextInsets(XElement shapeElement, DrawingShapeTextInsets? insets, XNamespace drawingNs)
    {
        var txBody = shapeElement.Element(SpreadsheetDrawingNs + "txBody");
        var original = XlsxWorksheetDrawingPartReader.ReadShapeTextInsets(txBody, drawingNs);
        if (Equals(original, insets)) return false;
        var body = txBody?.Element(drawingNs + "bodyPr");
        if (body is null && insets is null) return false;
        var changed = false;
        if (txBody is null)
        {
            txBody = new XElement(SpreadsheetDrawingNs + "txBody", new XElement(drawingNs + "bodyPr"),
                new XElement(drawingNs + "lstStyle"), new XElement(drawingNs + "p"));
            var extensionList = shapeElement.Element(SpreadsheetDrawingNs + "extLst");
            if (extensionList is null) shapeElement.Add(txBody); else extensionList.AddBeforeSelf(txBody);
            changed = true;
        }
        if (body is null)
        {
            body = txBody.Element(drawingNs + "bodyPr");
            if (body is null) { body = new XElement(drawingNs + "bodyPr"); txBody.AddFirst(body); }
            changed = true;
        }
        Set("lIns", original?.Left, insets?.Left);
        Set("rIns", original?.Right, insets?.Right);
        Set("tIns", original?.Top, insets?.Top);
        Set("bIns", original?.Bottom, insets?.Bottom);
        return changed;

        void Set(string name, long? previous, long? value)
        {
            if (previous == value) return;
            var old = body.Attribute(name)?.Value;
            var next = value?.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (old == next) return;
            body.SetAttributeValue(name, next);
            changed = true;
        }
    }

    private static bool RewriteShapeRichText(XElement shapeElement, DrawingShapeTextDocument document, DrawingShapeTextDocument? originalDocument, XNamespace drawingNs,
        Func<DrawingObjectHyperlink, string> bindTextRelationship, Func<DrawingShapeTextDocument, bool> textRelationshipsMatch,
        string? editedPlainText = null, IReadOnlyList<string>? textEdits = null)
    {
        var existing = shapeElement.Element(SpreadsheetDrawingNs + "txBody");
        var candidate = CreateCandidate(allowSourceRelationships: true);
        // Insets can have changed on a previous save while the immutable rich-text source
        // snapshot still reflects the original body. The current body properties belong to
        // the live drawing, not the paragraph snapshot.
        if (existing?.Element(drawingNs + "bodyPr") is { } currentProperties &&
            candidate.Element(drawingNs + "bodyPr") is { } candidateProperties)
            candidateProperties.ReplaceWith(new XElement(currentProperties));
        XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        static XElement WithoutRelationshipAttributes(XElement element, XNamespace ns)
        {
            var clone = new XElement(element);
            foreach (var attribute in clone.DescendantsAndSelf().Attributes().Where(a => a.Name.Namespace == ns || a.IsNamespaceDeclaration).ToArray()) attribute.Remove();
            return clone;
        }
        if (existing is not null && ReferenceEquals(document, originalDocument))
        {
            // The package merger may renumber relationships while preserving their targets.
            // When the original immutable document is otherwise unchanged, retain the merged
            // body and its opaque IDs instead of trying to interpret unknown extensions.
            if (XNode.DeepEquals(WithoutRelationshipAttributes(existing, relNs), WithoutRelationshipAttributes(candidate, relNs))) return false;
        }
        // Equal r:id text does not prove equal targets after copying across drawing parts.
        if (existing is not null && XNode.DeepEquals(existing, candidate) && textRelationshipsMatch(document) &&
            (!XlsxShapeTextDocumentCodec.HasOpaqueRelationships(document) || ReferenceEquals(document, originalDocument))) return false;
        // Relationship IDs are owned by a drawing part; copying them from a different body can bind
        // to the wrong target. Retain an identical source body above, but reject unsafe replacement.
        var sameSource = existing is not null && originalDocument is not null && document.SourceOwnershipId == originalDocument.SourceOwnershipId &&
            XNode.DeepEquals(WithoutRelationshipAttributes(existing, relNs), WithoutRelationshipAttributes(candidate, relNs));
        Dictionary<int, string>? opaqueRelationshipValues = null;
        if (sameSource)
        {
            // The package merge can renumber opaque IDs. Retain their values from the current
            // drawing, not the original snapshot; known text hyperlinks are rebound below.
            var currentAttributes = existing!.DescendantsAndSelf().Attributes().Where(a => a.Name.Namespace == relNs).ToArray();
            var candidateAttributes = candidate.DescendantsAndSelf().Attributes().Where(a => a.Name.Namespace == relNs).ToArray();
            var known = XlsxShapeTextDocumentCodec.SourceRelationships(document);
            if (currentAttributes.Length != candidateAttributes.Length || currentAttributes.Where((attribute, index) =>
                attribute.Name != candidateAttributes[index].Name || attribute.Parent?.Name != candidateAttributes[index].Parent?.Name).Any())
                sameSource = false;
            else
                for (var index = 0; index < candidateAttributes.Length; index++)
                    if (candidateAttributes[index].Name != relNs + "id" || candidateAttributes[index].Parent?.Name != drawingNs + "hlinkClick" ||
                        !known.ContainsKey(candidateAttributes[index].Value))
                        (opaqueRelationshipValues ??= [])[index] = currentAttributes[index].Value;
        }
        candidate = CreateCandidate(allowSourceRelationships: false, preserveOpaqueRelationships: sameSource);
        if (existing?.Element(drawingNs + "bodyPr") is { } properties &&
            candidate.Element(drawingNs + "bodyPr") is { } replacementProperties)
            replacementProperties.ReplaceWith(new XElement(properties));
        if (opaqueRelationshipValues is not null)
        {
            var attributes = candidate.DescendantsAndSelf().Attributes().Where(a => a.Name.Namespace == relNs).ToArray();
            foreach (var (index, value) in opaqueRelationshipValues) attributes[index].Value = value;
        }
        if (existing is not null) existing.ReplaceWith(candidate);
        else if (shapeElement.Element(SpreadsheetDrawingNs + "extLst") is { } extension) extension.AddBeforeSelf(candidate);
        else shapeElement.Add(candidate);
        return true;

        XElement CreateCandidate(bool allowSourceRelationships, bool preserveOpaqueRelationships = false)
        {
            var body = XlsxShapeTextDocumentCodec.Write(document, allowSourceRelationships,
                bindTextRelationship, preserveOpaqueRelationships);
            // Replay the actual edits against the authored body. The immutable edit list
            // is restored by undo and survives package rebasing after a save.
            if (textEdits is not null)
                foreach (var edit in textEdits)
                    RewriteTextBodyPlainText(body, edit, drawingNs);
            if (editedPlainText is not null &&
                !string.Equals(XlsxWorksheetDrawingPartReader.ReadShapeTextBodyPlainText(body, drawingNs), editedPlainText, StringComparison.Ordinal))
                RewriteTextBodyPlainText(body, editedPlainText, drawingNs);
            return body;
        }
    }

    /// <summary>
    /// R17-drawing-hyperlink-name-3 fix: patches <c>cNvPr@descr</c>/<c>@title</c> for a shape,
    /// connector (<c>xdr:cxnSp</c>), or text box element — <see cref="RewritePictureVisualProperties"/>
    /// already did this for pictures, but the shape/text-box loops never patched it, silently
    /// dropping an alt-text/title edit on a source-loaded shape or text box. Uses
    /// <c>Descendants</c> (not a fixed <c>nvSpPr</c>/<c>nvCxnSpPr</c> element chain) so it finds the
    /// <c>cNvPr</c> regardless of which non-visual-properties wrapper the element uses, mirroring
    /// <c>XlsxWorksheetDrawingParts.ReadFirstNonVisualAttribute</c>. Returns true when the XML was
    /// modified.
    /// </summary>
    private static bool RewriteShapeAltTextAndTitle(XElement element, string? altText, string? title)
    {
        var cNvPr = element.Descendants(SpreadsheetDrawingNs + "cNvPr").FirstOrDefault();
        if (cNvPr is null)
            return false;

        var changed = false;
        changed |= SetOrRemoveAttribute(cNvPr, "descr", string.IsNullOrWhiteSpace(altText) ? null : altText);
        changed |= SetOrRemoveAttribute(cNvPr, "title", string.IsNullOrWhiteSpace(title) ? null : title);
        return changed;
    }

    /// <summary>
    /// Patches a preserved <c>&lt;xdr:txBody&gt;</c>'s <c>&lt;a:t&gt;</c> run text so it matches
    /// <paramref name="newText"/> (the in-memory <see cref="TextBoxModel.Text"/>, which uses
    /// <c>\n</c> as its paragraph separator — see
    /// <c>XlsxWorksheetDrawingParts.ReadShapeTextBodyPlainText</c>), while leaving each paragraph's
    /// run/formatting elements (<c>rPr</c> etc.) untouched. Only the FIRST run (or field) in each
    /// paragraph receives the new text; any additional runs/fields/line-breaks in that paragraph are
    /// removed, mirroring the "one run per line" simplification the reader/writer already use for
    /// shape/text-box text (<c>ReadShapeTextBodyPlainText</c> / <c>ToShapeTxBody</c>). When the new
    /// text has more or fewer lines than the preserved body has paragraphs, trailing paragraphs are
    /// cloned from (or trimmed down from) the last existing paragraph so formatting still carries
    /// over onto newly-added lines. Returns true when the XML was modified.
    /// </summary>
    internal static bool RewriteTextBodyPlainText(XElement txBody, string newText, XNamespace drawingNs)
    {
        var paragraphs = txBody.Elements(drawingNs + "p").ToList();
        var changed = false;
        if (paragraphs.Count == 0)
        {
            var paragraph = new XElement(drawingNs + "p");
            txBody.Add(paragraph);
            paragraphs.Add(paragraph);
            changed = true;
        }

        var lines = newText.Split('\n');

        // Grow: clone the last paragraph as a formatting template for any extra new lines.
        var template = paragraphs[^1];
        while (paragraphs.Count < lines.Length)
        {
            var clone = new XElement(template);
            template.AddAfterSelf(clone);
            paragraphs.Add(clone);
            template = clone;
            changed = true;
        }

        // Shrink: drop trailing paragraphs beyond what the new text needs.
        while (paragraphs.Count > lines.Length)
        {
            paragraphs[^1].Remove();
            paragraphs.RemoveAt(paragraphs.Count - 1);
            changed = true;
        }

        for (var i = 0; i < lines.Length; i++)
        {
            if (SetParagraphPlainText(paragraphs[i], lines[i], drawingNs))
                changed = true;
        }

        return changed;
    }

    /// <summary>
    /// Sets a single paragraph's text, preserving unchanged rich runs where possible.
    /// </summary>
    private static bool SetParagraphPlainText(XElement paragraph, string text, XNamespace drawingNs)
    {
        // Plain-text editing must not flatten unaffected rich runs. Handle suffix edits
        // directly, retaining fields and their identities in the unchanged prefix.
        // More general replacements still use the existing plain-text rewrite below.
        if (TrySetParagraphTextBySuffixEdit(paragraph, text, drawingNs, out var suffixChanged))
            return suffixChanged;
        if (TrySetParagraphTextByRangeEdit(paragraph, text, drawingNs))
            return true;

        var changed = false;
        var contentNodes = paragraph.Elements()
            .Where(e => e.Name == drawingNs + "r" || e.Name == drawingNs + "fld")
            .ToList();

        XElement firstRun;
        if (contentNodes.Count > 0)
        {
            firstRun = contentNodes[0];
            if (firstRun.Name == drawingNs + "fld")
            {
                var replacement = new XElement(drawingNs + "r",
                    firstRun.Element(drawingNs + "rPr") is { } formatting ? new XElement(formatting) : null,
                    new XElement(drawingNs + "t", text));
                firstRun.ReplaceWith(replacement);
                firstRun = replacement;
                changed = true;
            }
            for (var i = 1; i < contentNodes.Count; i++)
            {
                contentNodes[i].Remove();
                changed = true;
            }
        }
        else
        {
            foreach (var lineBreak in paragraph.Elements(drawingNs + "br").ToList())
                lineBreak.Remove();
            firstRun = new XElement(drawingNs + "r", new XElement(drawingNs + "t", text));
            var endFormatting = paragraph.Element(drawingNs + "endParaRPr");
            if (endFormatting is null) paragraph.Add(firstRun);
            else endFormatting.AddBeforeSelf(firstRun);
            return true;
        }

        foreach (var lineBreak in paragraph.Elements(drawingNs + "br").ToList())
        {
            lineBreak.Remove();
            changed = true;
        }

        var t = firstRun.Element(drawingNs + "t");
        if (t is null)
        {
            t = new XElement(drawingNs + "t");
            firstRun.Add(t);
            changed = true;
        }

        if (!string.Equals(t.Value, text, StringComparison.Ordinal))
        {
            t.Value = text;
            changed = true;
        }

        return changed;
    }

    private static bool TrySetParagraphTextByRangeEdit(XElement paragraph, string text, XNamespace drawingNs)
    {
        if (paragraph.Elements().Any(element =>
                element.Name != drawingNs + "pPr" && element.Name != drawingNs + "endParaRPr" &&
                element.Name != drawingNs + "r" && element.Name != drawingNs + "fld"))
            return false;

        var runs = paragraph.Elements()
            .Where(element => element.Name == drawingNs + "r" || element.Name == drawingNs + "fld")
            .ToList();
        if (runs.Count == 0 || runs.Any(run => run.Element(drawingNs + "t") is null))
            return false;

        var runTexts = runs.Select(run => run.Element(drawingNs + "t")!.Value).ToArray();
        var oldText = string.Concat(runTexts);
        var prefix = 0;
        while (prefix < oldText.Length && prefix < text.Length && oldText[prefix] == text[prefix])
            prefix++;
        if (prefix == oldText.Length && prefix == text.Length)
            return false;
        if (SplitsSurrogate(oldText, prefix) || SplitsSurrogate(text, prefix))
            prefix--;

        var suffix = 0;
        while (suffix < oldText.Length - prefix && suffix < text.Length - prefix &&
               oldText[oldText.Length - suffix - 1] == text[text.Length - suffix - 1])
            suffix++;
        if (SplitsSurrogate(oldText, oldText.Length - suffix) || SplitsSurrogate(text, text.Length - suffix))
            suffix--;

        var replacement = new List<XElement>();
        AddSlice(0, prefix);
        var inserted = text.Substring(prefix, text.Length - prefix - suffix);
        if (inserted.Length > 0)
        {
            // Replacement text inherits the run at the edit point. A field is never
            // duplicated as a field when its displayed text is edited.
            var offset = 0;
            var styleRun = runs[^1];
            for (var i = 0; i < runs.Count; i++)
            {
                if (prefix < offset + runTexts[i].Length || (prefix == offset && i == 0))
                {
                    styleRun = runs[i];
                    break;
                }
                offset += runTexts[i].Length;
            }
            replacement.Add(PlainRun(styleRun, inserted));
        }
        AddSlice(oldText.Length - suffix, oldText.Length);

        var first = runs[0];
        foreach (var run in replacement)
            first.AddBeforeSelf(run);
        foreach (var run in runs)
            run.Remove();
        return true;

        void AddSlice(int start, int end)
        {
            var offset = 0;
            for (var i = 0; i < runs.Count; i++)
            {
                var next = offset + runTexts[i].Length;
                var sliceStart = Math.Max(start, offset);
                var sliceEnd = Math.Min(end, next);
                if (sliceStart < sliceEnd)
                {
                    replacement.Add(sliceStart == offset && sliceEnd == next
                        ? new XElement(runs[i])
                        : PlainRun(runs[i], runTexts[i][(sliceStart - offset)..(sliceEnd - offset)]));
                }
                offset = next;
            }
        }

        XElement PlainRun(XElement source, string value) =>
            new(drawingNs + "r",
                source.Element(drawingNs + "rPr") is { } properties ? new XElement(properties) : null,
                new XElement(drawingNs + "t", value));

        static bool SplitsSurrogate(string value, int index) =>
            index > 0 && index < value.Length &&
            char.IsHighSurrogate(value[index - 1]) && char.IsLowSurrogate(value[index]);
    }

    private static bool TrySetParagraphTextBySuffixEdit(
        XElement paragraph, string text, XNamespace drawingNs, out bool changed)
    {
        changed = false;
        // Breaks and unknown inline elements need the existing general rewrite path.
        if (paragraph.Elements().Any(element =>
                element.Name != drawingNs + "pPr" && element.Name != drawingNs + "endParaRPr" &&
                element.Name != drawingNs + "r" && element.Name != drawingNs + "fld"))
            return false;

        var runs = paragraph.Elements()
            .Where(element => element.Name == drawingNs + "r" || element.Name == drawingNs + "fld")
            .ToList();
        if (runs.Count == 0 || runs.Any(run => run.Element(drawingNs + "t") is null))
            return false;

        var oldText = string.Concat(runs.Select(run => run.Element(drawingNs + "t")!.Value));
        if (string.Equals(oldText, text, StringComparison.Ordinal))
            return true;

        if (text.StartsWith(oldText, StringComparison.Ordinal))
        {
            var last = runs[^1];
            var suffix = text[oldText.Length..];
            if (last.Name == drawingNs + "r")
                last.Element(drawingNs + "t")!.Value += suffix;
            else
            {
                // A field has its own identity and computed text. Do not edit or
                // duplicate it when the user types after it.
                var added = new XElement(drawingNs + "r",
                    last.Element(drawingNs + "rPr") is { } properties ? new XElement(properties) : null,
                    new XElement(drawingNs + "t", suffix));
                last.AddAfterSelf(added);
            }
            changed = true;
            return true;
        }

        if (!oldText.StartsWith(text, StringComparison.Ordinal))
            return false;

        var retained = text.Length;
        // A suffix deletion may remove ordinary runs, but never partially rewrite
        // or remove a field through this fast path.
        foreach (var run in runs)
        {
            var length = run.Element(drawingNs + "t")!.Value.Length;
            if (run.Name == drawingNs + "fld" && retained < length)
                return false;
            retained = Math.Max(0, retained - length);
        }

        retained = text.Length;
        foreach (var run in runs)
        {
            var runText = run.Element(drawingNs + "t")!;
            if (retained >= runText.Value.Length)
            {
                retained -= runText.Value.Length;
                continue;
            }
            if (retained == 0)
                run.Remove();
            else
            {
                runText.Value = runText.Value[..retained];
                retained = 0;
            }
        }
        changed = true;
        return true;
    }

    private static XElement? FindNearestAnchorElement(XElement element)
    {
        foreach (var candidate in element.Ancestors())
        {
            if (IsSpreadsheetDrawingAnchor(candidate))
                return candidate;
        }

        return null;
    }

    private static bool IsSpreadsheetDrawingAnchor(XElement element) =>
        element.Name == SpreadsheetDrawingNs + "twoCellAnchor" ||
        element.Name == SpreadsheetDrawingNs + "oneCellAnchor" ||
        element.Name == SpreadsheetDrawingNs + "absoluteAnchor";

    /// <summary>
    /// R72-io-drawing-anchors-4-1 fix: true when <paramref name="element"/> sits inside an
    /// <c>xdr:grpSp</c> group. A grouped pic/sp/cxnSp's geometry is expressed relative to the group's
    /// own <c>xdr:xfrm</c> (chOff/chExt vs. off/ext), not by an anchor of its own -- ascending past the
    /// group to the shared anchor (as <see cref="FindNearestAnchorElement"/> does with no boundary
    /// check) and rewriting that anchor from a single child's model geometry would silently move/resize
    /// the WHOLE group from one child's edit, and the next matched child would then overwrite it again.
    /// Elements nested in a group must never be matched against the group's shared anchor -- see
    /// <see cref="RewriteGroupChildGeometry"/> (R78-io-drawing-grpsp-move) for the path that instead
    /// rewrites the element's OWN local off/ext.
    /// </summary>
    private static bool IsWithinGroupShape(XElement element) =>
        element.Ancestors(SpreadsheetDrawingNs + "grpSp").Any();

    /// <summary>
    /// R78-io-drawing-grpsp-move fix: a pic/sp/cxnSp nested inside one or more <c>xdr:grpSp</c> groups
    /// has no anchor of its own -- its position/size are its own local <c>&lt;a:xfrm&gt;&lt;a:off&gt;</c>/
    /// <c>&lt;a:ext&gt;</c>, expressed in the immediately enclosing group's <c>chOff</c>/<c>chExt</c>
    /// child coordinate space. The reader (<see cref="XlsxWorksheetDrawingPartReader.ComputeGroupTransform"/>)
    /// composes that space, across every nesting level, into the absolute worksheet position/size this
    /// method is handed as <paramref name="widthPixels"/>/<paramref name="heightPixels"/>/
    /// <paramref name="offsetXPixels"/>/<paramref name="offsetYPixels"/> (the model's current, possibly
    /// user-edited, geometry). R72-io-drawing-anchors-4-1 made the rewriter skip such elements entirely
    /// to avoid corrupting the group's SHARED anchor -- correct, but it traded "group corruption" for
    /// "silently discarding the edit on every save" (the bug this fixes). This inverts the exact same
    /// composed transform to translate the edited absolute position/size back into the element's own
    /// local off/ext, and rewrites ONLY that local element -- the group's own shared anchor/xfrm is
    /// never touched.
    /// <para>
    /// Returns false (no rewrite -- the previous silent no-op) when the group's transform can't be
    /// inverted (a degenerate/malformed group xfrm, e.g. a zero chExt) or the element carries no local
    /// <c>&lt;a:xfrm&gt;&lt;a:off&gt;</c>/<c>&lt;a:ext&gt;</c> to rewrite, rather than guessing.
    /// </para>
    /// </summary>
    private static bool RewriteGroupChildGeometry(
        XElement element,
        double widthPixels,
        double heightPixels,
        double offsetXPixels,
        double offsetYPixels,
        XNamespace drawingNs)
    {
        var groupTransform = XlsxWorksheetDrawingPartReader.ComputeGroupTransform(element, SpreadsheetDrawingNs, drawingNs);
        var determinant = groupTransform.MatrixA * groupTransform.MatrixD - groupTransform.MatrixB * groupTransform.MatrixC;
        if (determinant == 0 || groupTransform.ScaleX == 0 || groupTransform.ScaleY == 0)
            return false;

        if (!TryReadAnchorBaseOffset(FindNearestAnchorElement(element), out var baseXEmu, out var baseYEmu))
            return false;

        // The reader maps local off through the composed affine (including its translation) and
        // subtracts the outermost group's origin; invert exactly that.
        var (groupOriginXEmu, groupOriginYEmu) =
            XlsxWorksheetDrawingPartReader.ReadOutermostGroupOrigin(element, SpreadsheetDrawingNs, drawingNs);
        var worldDeltaXEmu = DrawingMlCoordinateUnits.PixelsToEmuSigned(offsetXPixels) - baseXEmu + groupOriginXEmu - groupTransform.OffsetXEmu;
        var worldDeltaYEmu = DrawingMlCoordinateUnits.PixelsToEmuSigned(offsetYPixels) - baseYEmu + groupOriginYEmu - groupTransform.OffsetYEmu;

        // Invert the composed 2x2 affine (matrixA..D) the reader used to map this element's own local
        // <a:off> (in its innermost group's child space) all the way out to the worksheet anchor space
        // -- this recovers exactly the local (x, y) that maps forward to the edited absolute position.
        var localOffXEmu = (groupTransform.MatrixD * worldDeltaXEmu - groupTransform.MatrixB * worldDeltaYEmu) / determinant;
        var localOffYEmu = (-groupTransform.MatrixC * worldDeltaXEmu + groupTransform.MatrixA * worldDeltaYEmu) / determinant;

        var xfrm = element.Element(SpreadsheetDrawingNs + "spPr")?.Element(drawingNs + "xfrm");
        var off = xfrm?.Element(drawingNs + "off");
        var ext = xfrm?.Element(drawingNs + "ext");

        var changed = false;
        if (off is not null)
        {
            changed |= SetSignedEmuAttribute(off, "x", localOffXEmu);
            changed |= SetSignedEmuAttribute(off, "y", localOffYEmu);
        }

        if (ext is not null)
        {
            // ScaleX/ScaleY are the plain magnitude-only chOff/chExt-to-off/ext scale product (see
            // DrawingGroupTransform) -- exactly what ReadDrawingXfrmExtent multiplied by to produce the
            // model's Width/Height, so dividing by it here recovers the element's own pre-scale local size.
            //
            // R81-io-drawing-grpsp-lineflat fix: mirror RewriteShapeXfrmExtent's ParsesPositive guard --
            // only rewrite an axis whose SOURCE ext value is already positive. A grouped line-like
            // connector (a horizontal/vertical straight connector) can legitimately carry an intentional
            // zero on one axis (see DrawingShapeKindSupport.IsLineLike); ComputeGroupTransform's caller
            // (ReadDrawingXfrmExtent) reports that axis to ApplyToShape, which -- because the axis is
            // exactly zero -- never overwrites the model's default (non-zero) Width/Height there (it can't
            // faithfully round-trip an intentional zero through the model). Without this guard, rewriting
            // both axes unconditionally from the model clobbered that intentional zero with the model's
            // bogus default-derived size on every save, turning a flat line diagonal.
            if (ParsesPositive(ext.Attribute("cx")))
            {
                var localCxEmu = DrawingMlCoordinateUnits.PixelsToEmu(widthPixels) / groupTransform.ScaleX;
                changed |= SetExtentAttribute(ext, "cx", DrawingMlCoordinateUnits.EmuToPixels(localCxEmu));
            }

            if (ParsesPositive(ext.Attribute("cy")))
            {
                var localCyEmu = DrawingMlCoordinateUnits.PixelsToEmu(heightPixels) / groupTransform.ScaleY;
                changed |= SetExtentAttribute(ext, "cy", DrawingMlCoordinateUnits.EmuToPixels(localCyEmu));
            }
        }

        return changed;
    }

    /// <summary>Moves a group's from and to markers by the same rows and columns (its size kept).</summary>
    private static bool MoveGroupAnchor(XElement anchor, long columnDelta, long rowDelta)
    {
        var changed = false;
        foreach (var marker in new[] { anchor.Element(SpreadsheetDrawingNs + "from"), anchor.Element(SpreadsheetDrawingNs + "to") })
        {
            if (!TryReadMarkerCell(marker, out var col, out var row))
                continue;
            marker!.Element(SpreadsheetDrawingNs + "col")!.Value = Math.Max(0, col + columnDelta).ToString(CultureInfo.InvariantCulture);
            marker.Element(SpreadsheetDrawingNs + "row")!.Value = Math.Max(0, row + rowDelta).ToString(CultureInfo.InvariantCulture);
            changed = true;
        }

        return changed;
    }

    private static bool TryReadMarkerCell(XElement? marker, out long col, out long row)
    {
        row = 0;
        col = 0;
        return marker is not null &&
            long.TryParse(marker.Element(SpreadsheetDrawingNs + "col")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out col) &&
            long.TryParse(marker.Element(SpreadsheetDrawingNs + "row")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out row);
    }

    /// <summary>
    /// Reads the group's SHARED worksheet anchor's base position in EMU -- the <c>xdr:from</c> cell's
    /// <c>colOff</c>/<c>rowOff</c> for a one/twoCellAnchor, or <c>xdr:pos</c> x/y for an absoluteAnchor
    /// -- which <see cref="RewriteGroupChildGeometry"/> subtracts from the model's edited absolute
    /// offset to recover the world-space DELTA that the composed group transform maps to/from. This
    /// anchor is read-only here: it is never rewritten for a grouped element (see
    /// <see cref="IsWithinGroupShape"/>).
    /// </summary>
    private static bool TryReadAnchorBaseOffset(XElement? anchor, out double baseXEmu, out double baseYEmu)
    {
        baseXEmu = 0;
        baseYEmu = 0;
        if (anchor is null)
            return false;

        if (anchor.Name == SpreadsheetDrawingNs + "absoluteAnchor")
        {
            var pos = anchor.Element(SpreadsheetDrawingNs + "pos");
            return pos is not null &&
                   TryParseEmuAttribute(pos, "x", out baseXEmu) &&
                   TryParseEmuAttribute(pos, "y", out baseYEmu);
        }

        var from = anchor.Element(SpreadsheetDrawingNs + "from");
        if (from is null)
            return false;

        var colOffOk = TryParseEmuElementValue(from.Element(SpreadsheetDrawingNs + "colOff"), out baseXEmu);
        var rowOffOk = TryParseEmuElementValue(from.Element(SpreadsheetDrawingNs + "rowOff"), out baseYEmu);
        return colOffOk && rowOffOk;
    }

    private static bool TryParseEmuAttribute(XElement element, string attributeName, out double value) =>
        double.TryParse(element.Attribute(attributeName)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static bool TryParseEmuElementValue(XElement? element, out double value)
    {
        value = 0;
        return element is not null &&
               double.TryParse(element.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Like <see cref="SetOffsetElement"/> but writes a raw (already-computed) EMU value directly to an
    /// ATTRIBUTE rather than converting pixels to EMU -- used for a group child's own local
    /// <c>&lt;a:off&gt;</c> x/y, which are genuinely signed (a child can legitimately sit left of/above
    /// its group's <c>chOff</c> origin) and are computed once via matrix inversion rather than per-axis
    /// clamping. Returns true when the XML was modified.
    /// </summary>
    private static bool SetSignedEmuAttribute(XElement element, string attributeName, double emuValue)
    {
        var attribute = element.Attribute(attributeName);
        if (attribute is null)
            return false;

        var rounded = ((long)Math.Round(emuValue)).ToString(CultureInfo.InvariantCulture);
        if (string.Equals(attribute.Value, rounded, StringComparison.Ordinal))
            return false;

        attribute.Value = rounded;
        return true;
    }

    /// <summary>
    /// Rewrites one anchor's <c>from</c> sub-cell offset and size (<c>ext</c> for oneCell/absolute anchors,
    /// or the <c>to</c> marker for twoCell anchors) to match the current model geometry. The <c>from</c>
    /// cell itself is left untouched — a change of anchor CELL already fails the patch-safe geometry check
    /// and is out of scope here; only the sub-cell offset and size are rewritten. Returns true when the XML
    /// was modified.
    /// </summary>
    /// <param name="sourceLoadedWidthPixels">
    /// R94 fix: the object's <c>Width</c> as it was at LOAD time (<c>PictureModel.SourceLoadedWidthPixels</c>
    /// and its TextBoxModel/DrawingShapeModel equivalents) -- <see langword="null"/> when unknown/degenerate.
    /// The twoCellAnchor <c>to</c>-marker walk below is evaluated against the CURRENT sheet's column pixel
    /// sizes (it must be, to place the marker correctly under whatever the sheet looks like now), but that
    /// walk only needs to run at all when the object's OWN geometry genuinely changed since load. Without
    /// this baseline, hiding/resizing some unrelated row/column between load and save -- with this object
    /// never touched -- silently shifts its `to` marker to a different cell than the source file had,
    /// because the walk would skip that now-hidden/resized cell's pixel contribution that the ORIGINAL
    /// marker (implicitly) accounted for. See XlsxSourceDrawingGeometryRewriterTests' R94_* tests.
    /// </param>
    /// <param name="sourceLoadedHeightPixels">The same baseline for <paramref name="heightPixels"/>.</param>
    /// <param name="hiddenEdge">
    /// How many hidden columns (rows) at the object's right (bottom) edge it spans, so a measured
    /// to-marker lands past those and before any other hidden ones after them, as Excel's does. Null
    /// puts it past every hidden one there.
    /// </param>
    internal static bool RewriteAnchorGeometry(
        XElement anchor,
        Sheet sheet,
        CellAddress anchorCell,
        double widthPixels,
        double heightPixels,
        double offsetXPixels,
        double offsetYPixels,
        double? sourceLoadedWidthPixels = null,
        double? sourceLoadedHeightPixels = null,
        IDrawingHiddenEdgeSpan? hiddenEdge = null)
    {
        // A shape or picture turned 45 to 135 degrees is anchored by its box turned a quarter (DrawingQuarterTurn),
        // so its markers are measured from that box; the load turned it the other way.
        var rotation = hiddenEdge switch
        {
            DrawingShapeModel shape => shape.RotationDegrees,
            PictureModel picture => picture.RotationDegrees,
            _ => 0,
        };
        if (DrawingQuarterTurn.Applies(rotation) &&
            widthPixels > 0 && heightPixels > 0)
        {
            if (anchor.Name == SpreadsheetDrawingNs + "absoluteAnchor")
                (offsetXPixels, offsetYPixels, widthPixels, heightPixels) = DrawingQuarterTurn.TurnAbsolute(offsetXPixels, offsetYPixels, widthPixels, heightPixels);
            else
                (anchorCell, offsetXPixels, offsetYPixels, widthPixels, heightPixels) = DrawingQuarterTurn.Turn(sheet, anchorCell, offsetXPixels, offsetYPixels, widthPixels, heightPixels);
            (sourceLoadedWidthPixels, sourceLoadedHeightPixels) = (sourceLoadedHeightPixels, sourceLoadedWidthPixels);
        }

        // A shape's size comes from its xfrm extent, which may not match its markers; its markers'
        // span on load is what a kept size is checked against.
        var markerWidthAtLoad = (hiddenEdge as DrawingShapeModel)?.SourceLoadedMarkerWidthPixels;
        var markerHeightAtLoad = (hiddenEdge as DrawingShapeModel)?.SourceLoadedMarkerHeightPixels;

        // R72-io-drawing-anchors-4-2: an absoluteAnchor has xdr:pos/xdr:ext, never xdr:from/xdr:to, so it
        // must be handled independently of (and before) the from-null guard below -- that guard is only
        // meaningful for the twoCellAnchor path, which genuinely needs from/to markers.
        // An absoluteAnchor is also the one kind whose anchorCell carries no information: the loader
        // resolves it to the sheet origin for every such object (see XlsxDrawingAnchorApplier's doc
        // comment), and RowColumnShiftHelpers.TryShiftAnchoredDrawingObject deliberately never moves it.
        if (anchor.Name == SpreadsheetDrawingNs + "absoluteAnchor")
            return RewriteAbsoluteAnchorGeometry(anchor, widthPixels, heightPixels, offsetXPixels, offsetYPixels);

        var from = anchor.Element(SpreadsheetDrawingNs + "from");
        if (from is null)
            return false;

        var changed = false;

        // round-177-drawing-anchor-cell-persist: move the from-marker to the model's CURRENT anchor
        // cell. Everything else in this method rewrote only the sub-cell offset and the size, so a
        // source-loaded object that changed WHICH CELL it hangs off -- the row/column insert/delete
        // shift is the way that happens (RowColumnShiftHelpers.ShiftPictures/ShiftDrawingShapes/
        // ShiftTextBoxes assign a shifted Anchor) -- had that move silently discarded, replaying the
        // pre-shift marker from the preserved source anchor. The load side sets Anchor to
        // FromRow/ColumnZeroBased + 1, so for an untouched object the desired value below equals what
        // is already in the file and SetIndexElement is a no-op -- an ordinary save stays byte-stable.
        var desiredFromCol = ToZeroBasedIndex(anchorCell.Col, MaxColumnIndex);
        var desiredFromRow = ToZeroBasedIndex(anchorCell.Row, MaxRowIndex);
        var colDelta = TryGetIndexElement(from, "col", out var previousFromCol)
            ? (long)desiredFromCol - previousFromCol
            : 0;
        var rowDelta = TryGetIndexElement(from, "row", out var previousFromRow)
            ? (long)desiredFromRow - previousFromRow
            : 0;
        changed |= SetIndexElement(from, "col", desiredFromCol);
        changed |= SetIndexElement(from, "row", desiredFromRow);

        // Moved inside its first cell by more than rounding (a pixel's EMU round trip is not exact).
        var colOffsetChanged = OffsetMoves(from, "colOff", offsetXPixels);
        var rowOffsetChanged = OffsetMoves(from, "rowOff", offsetYPixels);
        changed |= SetOffsetElement(from, "colOff", offsetXPixels);
        changed |= SetOffsetElement(from, "rowOff", offsetYPixels);

        if (anchor.Name == SpreadsheetDrawingNs + "oneCellAnchor")
        {
            var ext = anchor.Element(SpreadsheetDrawingNs + "ext");
            if (ext is not null)
            {
                changed |= SetExtentAttribute(ext, "cx", widthPixels);
                changed |= SetExtentAttribute(ext, "cy", heightPixels);
            }

            return changed;
        }

        if (anchor.Name == SpreadsheetDrawingNs + "twoCellAnchor")
        {
            var to = anchor.Element(SpreadsheetDrawingNs + "to");
            if (to is null)
                return changed;

            if (!uint.TryParse(from.Element(SpreadsheetDrawingNs + "col")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fromCol) ||
                !uint.TryParse(from.Element(SpreadsheetDrawingNs + "row")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fromRow))
            {
                return changed;
            }

            // R94 fix: only recompute the to-marker when the object's OWN Width/Height genuinely diverges
            // from what was true at load time. The walk below is intentionally evaluated against the
            // CURRENT sheet layout (a real resize must land on the right cell under today's column/row
            // sizes), but running it unconditionally -- as before this fix -- means an untouched object's
            // marker gets silently rewritten to a DIFFERENT cell whenever some unrelated row/column was
            // hidden or resized between load and save, because the walk then skips that cell's pixel
            // contribution while the original file's marker (authored under the old layout) did not.
            // Real Excel never rewrites `to` for a twoCellAnchor absent an explicit user move/resize.
            //
            // Each axis is decided on its own, so a change on one axis never re-measures the other
            // (whose walk can differ from the authored marker by a few pixels):
            // * round-177-drawing-anchor-cell-persist: an object MOVED by whole cells but not resized
            //   on this axis has its to-marker moved by the same delta, keeping the spanned cell count
            //   exactly as authored; otherwise it would stretch from its new top-left to its old
            //   bottom-right.
            // * A resize, or a move inside its first cell (a row or column delete moves it to the start
            //   of the band, with no offset), is measured again from the new from-marker, so the object
            //   keeps the size the model gives it.
            // * Checked in Excel: a "don't move or size with cells" object (editAs="absolute") keeps
            //   its pixels when rows or columns of other sizes shift under it, so once its from-marker
            //   has moved on an axis, that axis's to-marker is measured again.
            var absolute = anchor.Attribute("editAs")?.Value == "absolute";
            var measureColumns = !(sourceLoadedWidthPixels is { } baselineWidth && ApproximatelyEqualsPixels(baselineWidth, widthPixels)) ||
                colOffsetChanged || (absolute && colDelta != 0);
            var measureRows = !(sourceLoadedHeightPixels is { } baselineHeight && ApproximatelyEqualsPixels(baselineHeight, heightPixels)) ||
                rowOffsetChanged || (absolute && rowDelta != 0);

            // An object the same size as on load can still be on other cells: a delete or insert
            // under it changed which of its cells are shown (say its hidden first row was deleted and
            // a row inserted inside it). Its to-marker moved by the from-marker's delta then no longer
            // spans its size, so it is measured again. Up to a pixel and a half apart still counts as
            // the same: Excel sizes objects in points over rows it draws in whole pixels.
            measureColumns |= !measureColumns && !TranslatedSpanFits(to, "col", colDelta, MaxColumnIndex, desiredFromCol, offsetXPixels, markerWidthAtLoad is > 0 ? markerWidthAtLoad.Value : widthPixels,
                (first, count) => WorksheetMetricSpanCalculator.SumColumnPixels(sheet, first, count));
            measureRows |= !measureRows && !TranslatedSpanFits(to, "row", rowDelta, MaxRowIndex, desiredFromRow, offsetYPixels, markerHeightAtLoad is > 0 ? markerHeightAtLoad.Value : heightPixels,
                (first, count) => WorksheetMetricSpanCalculator.SumRowPixels(sheet, first, count));

            if (!measureColumns)
                changed |= TranslateMarkerIndex(to, "col", colDelta, MaxColumnIndex);
            else
            {
                // Recompute the to-marker from the from-cell's absolute pixel position plus the new
                // width, using the same column-width walk the model writer uses for charts
                // (XlsxWorksheetChartWriter.ToAnchorMarker) so a save-then-reload measures the resize
                // identically to how XlsxDrawingAnchorApplier/GetAnchorSize measured it on load.
                // The walk starts at the from cell, so hidden columns before it (it may be one of
                // them) are not taken for the object's own.
                var (toCol, toColOffset) = ToMarkerIndex(
                    offsetXPixels + widthPixels,
                    ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.DefaultColumnWidth),
                    MaxColumnIndex,
                    column => sheet.IsColEffectivelyHidden(column),
                    column => ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(column, sheet.DefaultColumnWidth)),
                    hiddenEdge?.HiddenColumnsAtRightEdge,
                    fromCol);
                changed |= SetIndexElement(to, "col", toCol);
                changed |= SetOffsetElement(to, "colOff", toColOffset);
            }

            if (!measureRows)
                changed |= TranslateMarkerIndex(to, "row", rowDelta, MaxRowIndex);
            else
            {
                var (toRow, toRowOffset) = ToMarkerIndex(
                    offsetYPixels + heightPixels,
                    sheet.DefaultRowHeight,
                    MaxRowIndex,
                    row => sheet.IsRowEffectivelyHidden(row),
                    row => sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight),
                    hiddenEdge?.HiddenRowsAtBottomEdge,
                    fromRow);
                changed |= SetIndexElement(to, "row", toRow);
                changed |= SetOffsetElement(to, "rowOff", toRowOffset);
            }
        }

        return changed;
    }

    /// <summary>
    /// R72-io-drawing-anchors-4-2 fix: an <c>xdr:absoluteAnchor</c> positions and sizes its child purely
    /// via <c>xdr:pos</c> (absolute x/y in EMU) and <c>xdr:ext</c> (cx/cy in EMU) -- it has no
    /// <c>xdr:from</c>/<c>xdr:to</c> markers at all, so it must be rewritten independently of the
    /// from/to-marker math <see cref="RewriteAnchorGeometry"/> uses for the other anchor kinds. Returns
    /// true when the XML was modified.
    /// </summary>
    private static bool RewriteAbsoluteAnchorGeometry(
        XElement anchor,
        double widthPixels,
        double heightPixels,
        double offsetXPixels,
        double offsetYPixels)
    {
        var changed = false;

        // R74-units-mismatch-sweep-1 fix: absoluteAnchor's xdr:pos x/y is CT_Point2D
        // (ST_AdjCoordinate/ST_Coordinate), which is genuinely signed -- a picture positioned to the
        // left of/above the sheet origin has a negative EMU pos. SetExtentAttribute clamps to
        // Math.Max(0, pixels), which would silently snap such a picture back to the origin on every
        // save. Use the signed pixel->EMU conversion here (matching XlsxWorksheetChartWriter's
        // absoluteAnchor pos handling), while ext (a size) still legitimately clamps to non-negative.
        var pos = anchor.Element(SpreadsheetDrawingNs + "pos");
        if (pos is not null)
        {
            changed |= SetSignedExtentAttribute(pos, "x", offsetXPixels);
            changed |= SetSignedExtentAttribute(pos, "y", offsetYPixels);
        }

        var ext = anchor.Element(SpreadsheetDrawingNs + "ext");
        if (ext is not null)
        {
            changed |= SetExtentAttribute(ext, "cx", widthPixels);
            changed |= SetExtentAttribute(ext, "cy", heightPixels);
        }

        return changed;
    }

    /// <summary>
    /// R14-image-media-1 fix: beyond anchor geometry, a source-loaded picture's crop (<c>a:srcRect</c>),
    /// rotation/flip (<c>a:xfrm</c> <c>rot</c>/<c>flipH</c>/<c>flipV</c>), and alt text
    /// (<c>xdr:cNvPr</c> <c>descr</c>) must also be patched into the preserved drawing XML, using the same
    /// EMU/percent math as the writer (<see cref="XlsxWorksheetDrawingObjectWriter"/>) so a save-then-reload
    /// round-trips the edit exactly like a freshly-written picture. Returns true when the XML was modified.
    /// </summary>
    private static bool RewritePictureVisualProperties(XElement pictureElement, PictureModel picture, XNamespace drawingNs)
    {
        var changed = false;

        var spPr = pictureElement.Element(SpreadsheetDrawingNs + "spPr");
        var xfrm = spPr?.Element(drawingNs + "xfrm");
        if (xfrm is null && spPr is not null &&
            (NormalizeRotation(picture.RotationDegrees) != 0 || picture.FlipHorizontal || picture.FlipVertical))
        {
            // CT_ShapeProperties requires xfrm (when present) to be the first child of spPr.
            xfrm = new XElement(drawingNs + "xfrm");
            spPr.AddFirst(xfrm);
            changed = true;
        }

        if (xfrm is not null)
            changed |= SetPictureTransform(xfrm, picture);

        var blipFill = pictureElement.Element(SpreadsheetDrawingNs + "blipFill");
        if (blipFill is not null)
            changed |= SetSourceRectangle(blipFill, drawingNs, picture);

        var cNvPr = pictureElement
            .Element(SpreadsheetDrawingNs + "nvPicPr")?
            .Element(SpreadsheetDrawingNs + "cNvPr");
        if (cNvPr is not null)
        {
            changed |= SetOrRemoveAttribute(cNvPr, "descr", string.IsNullOrWhiteSpace(picture.AltText) ? null : picture.AltText);

            // r316/r317: alt text was patched here but its two neighbours were not, so editing a
            // picture's Title or marking it decorative was kept for a picture FreeX authored and
            // silently dropped for one loaded from a file. The shape path
            // (RewriteShapeAltTextAndTitle) has always patched title; this is the picture path
            // catching up with both it and the fresh writer.
            changed |= SetOrRemoveAttribute(cNvPr, "title", string.IsNullOrWhiteSpace(picture.Title) ? null : picture.Title);
            changed |= SetOrRemoveAttribute(cNvPr, "hidden", picture.IsVisible ? null : "1");
            changed |= SetDecorative(cNvPr, drawingNs, picture.IsDecorative);
        }

        return changed;
    }

    /// <summary>
    /// Adds or removes the "Mark as decorative" extension on a preserved <c>cNvPr</c>, mirroring
    /// <c>XlsxWorksheetDrawingObjectWriter.ToDecorativeExtLst</c>.
    ///
    /// <para>CT_NonVisualDrawingProps orders its children hlinkClick?, hlinkHover?, extLst?, so a new
    /// extLst is appended last. An existing extLst is reused rather than replaced: ECMA-376 permits
    /// only one, and it may already carry the linked-picture-snapshot extension.</para>
    /// </summary>
    private static bool SetDecorative(XElement cNvPr, XNamespace drawingNs, bool isDecorative)
    {
        XNamespace decorativeNs = "http://schemas.microsoft.com/office/drawing/2017/decorative";
        var extLst = cNvPr.Element(drawingNs + "extLst");
        var existing = extLst?
            .Elements(drawingNs + "ext")
            .FirstOrDefault(ext => string.Equals(
                ext.Attribute("uri")?.Value,
                XlsxWorksheetDrawingPartReader.DrawingMlDecorativeExtensionUri,
                StringComparison.OrdinalIgnoreCase));

        if (!isDecorative)
        {
            if (existing is null)
                return false;

            existing.Remove();
            if (extLst is not null && !extLst.HasElements)
                extLst.Remove();
            return true;
        }

        if (existing is not null)
            return false;

        extLst ??= AppendExtensionList(cNvPr, drawingNs);
        extLst.Add(new XElement(
            drawingNs + "ext",
            new XAttribute("uri", XlsxWorksheetDrawingPartReader.DrawingMlDecorativeExtensionUri),
            new XElement(
                decorativeNs + "decorative",
                new XAttribute(XNamespace.Xmlns + "adec", decorativeNs.NamespaceName),
                new XAttribute("val", "1"))));
        return true;
    }

    private static XElement AppendExtensionList(XElement cNvPr, XNamespace drawingNs)
    {
        var extLst = new XElement(drawingNs + "extLst");
        cNvPr.Add(extLst);
        return extLst;
    }

    private static bool SetPictureTransform(XElement xfrm, PictureModel picture)
    {
        var rotation = NormalizeRotation(picture.RotationDegrees);
        var rotEmu = rotation == 0 ? null : ((long)Math.Round(rotation * 60000)).ToString(CultureInfo.InvariantCulture);

        var changed = false;
        changed |= SetOrRemoveAttribute(xfrm, "rot", rotEmu);
        changed |= SetOrRemoveAttribute(xfrm, "flipH", picture.FlipHorizontal ? "1" : null);
        changed |= SetOrRemoveAttribute(xfrm, "flipV", picture.FlipVertical ? "1" : null);
        return changed;
    }

    private static double NormalizeRotation(double rotationDegrees)
    {
        if (!double.IsFinite(rotationDegrees))
            return 0;
        var normalized = rotationDegrees % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }

    private static bool HasPictureCrop(PictureModel picture) =>
        // R80-io-drawing-image-5-2: a NEGATIVE crop inset (Excel's "crop past the image edge"
        // outward padding) is also a real crop that must be patched in -- checking only "> 0" treated a
        // negative-only crop as "no crop" and silently dropped the whole srcRect on save.
        picture.CropLeft != 0 ||
        picture.CropTop != 0 ||
        picture.CropRight != 0 ||
        picture.CropBottom != 0;

    private static bool SetSourceRectangle(XElement blipFill, XNamespace drawingNs, PictureModel picture)
    {
        var srcRect = blipFill.Element(drawingNs + "srcRect");
        if (!HasPictureCrop(picture))
        {
            if (srcRect is null)
                return false;

            srcRect.Remove();
            return true;
        }

        var left = XlsxSourceRectangleRatioCodec.Format(picture.CropLeft);
        var top = XlsxSourceRectangleRatioCodec.Format(picture.CropTop);
        var right = XlsxSourceRectangleRatioCodec.Format(picture.CropRight);
        var bottom = XlsxSourceRectangleRatioCodec.Format(picture.CropBottom);

        if (srcRect is not null)
        {
            var changed = false;
            changed |= SetOrRemoveAttribute(srcRect, "l", left);
            changed |= SetOrRemoveAttribute(srcRect, "t", top);
            changed |= SetOrRemoveAttribute(srcRect, "r", right);
            changed |= SetOrRemoveAttribute(srcRect, "b", bottom);
            return changed;
        }

        // CT_BlipFillProperties requires srcRect (when present) immediately after blip and before the
        // fill-mode element (stretch/tile); insert right after blip rather than appending at the end.
        var newSrcRect = new XElement(drawingNs + "srcRect",
            new XAttribute("l", left),
            new XAttribute("t", top),
            new XAttribute("r", right),
            new XAttribute("b", bottom));
        var blip = blipFill.Element(drawingNs + "blip");
        if (blip is not null)
            blip.AddAfterSelf(newSrcRect);
        else
            blipFill.AddFirst(newSrcRect);

        return true;
    }

    private static bool SetOrRemoveAttribute(XElement element, string attributeName, string? value)
    {
        var existing = element.Attribute(attributeName);
        if (value is null)
        {
            if (existing is null)
                return false;

            existing.Remove();
            return true;
        }

        if (existing is not null && string.Equals(existing.Value, value, StringComparison.Ordinal))
            return false;

        element.SetAttributeValue(attributeName, value);
        return true;
    }

    // R94 fix: tolerance for comparing a live Width/Height pixel value against the load-time baseline
    // captured in *.SourceLoadedWidthPixels/HeightPixels -- generous enough to absorb harmless
    // floating-point drift from a save/reload round trip, but far tighter than a single pixel so any
    // genuine (even sub-pixel-visible) user resize is still detected as a change.
    private static bool ApproximatelyEqualsPixels(double a, double b) => Math.Abs(a - b) < 0.01;

    private static bool OffsetMoves(XElement marker, string elementName, double pixels) =>
        long.TryParse(marker.Element(SpreadsheetDrawingNs + elementName)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var emu) &&
        Math.Abs(emu - DrawingMlCoordinateUnits.PixelsToEmu(Math.Max(0, pixels))) > DrawingMlCoordinateUnits.PixelsToEmu(0.5);

    private static bool SetOffsetElement(XElement marker, string elementName, double pixels)
    {
        var element = marker.Element(SpreadsheetDrawingNs + elementName);
        if (element is null)
            return false;

        var emu = DrawingMlCoordinateUnits.PixelsToEmu(Math.Max(0, pixels)).ToString(CultureInfo.InvariantCulture);
        if (string.Equals(element.Value, emu, StringComparison.Ordinal))
            return false;

        element.Value = emu;
        return true;
    }

    /// <summary>
    /// round-177-drawing-anchor-cell-persist: the model's 1-based <see cref="CellAddress"/> component as
    /// the 0-based index DrawingML markers use, clamped to the same ceiling the rest of this file and
    /// <c>XlsxWorksheetChartWriter</c> already clamp to. A 0 (never a valid 1-based address) maps to 0
    /// rather than underflowing.
    /// </summary>
    private static uint ToZeroBasedIndex(uint oneBased, uint maxIndex) =>
        oneBased <= 1 ? 0 : Math.Min(oneBased - 1, maxIndex - 1);

    private static bool TryGetIndexElement(XElement marker, string elementName, out long index)
    {
        index = 0;
        return marker.Element(SpreadsheetDrawingNs + elementName)?.Value is { } value &&
            long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out index);
    }

    /// <summary>
    /// round-177-drawing-anchor-cell-persist: shifts one marker component by <paramref name="delta"/>,
    /// clamped into range. Used to carry a twoCellAnchor's to-marker along with a from-marker that moved
    /// without the object being resized. A zero delta (the overwhelmingly common case -- nothing moved)
    /// short-circuits so an untouched anchor is not even parsed.
    /// </summary>
    // Whether the to-marker, moved by `delta`, spans `extent` pixels from a from-marker at `fromIndex`
    // (zero-based) and `fromOffset` under the sheet's current sizes.
    private static bool TranslatedSpanFits(
        XElement to, string elementName, long delta, uint maxIndex, uint fromIndex, double fromOffset, double extent,
        Func<uint, uint, double> sumPixels)
    {
        if (!TryGetIndexElement(to, elementName, out var current))
            return true;

        var toIndex = (uint)Math.Clamp(current + delta, 0, maxIndex - 1);
        if (toIndex < fromIndex)
            return true;

        var offsetElement = to.Element(SpreadsheetDrawingNs + (elementName == "col" ? "colOff" : "rowOff"));
        if (!long.TryParse(offsetElement?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var toOffsetEmu))
            return true;

        // Every cell it spans up to its last one is hidden: the sheet says nothing about its size,
        // so the marker stays.
        var cellsBeforeLast = sumPixels(fromIndex + 1, toIndex - fromIndex);
        if (cellsBeforeLast == 0 && toIndex > fromIndex)
            return true;

        var span = cellsBeforeLast + toOffsetEmu / 9525.0 - fromOffset;
        return Math.Abs(span - extent) <= 1.5;
    }

    private static bool TranslateMarkerIndex(XElement marker, string elementName, long delta, uint maxIndex)
    {
        if (delta == 0 || !TryGetIndexElement(marker, elementName, out var current))
            return false;

        var translated = Math.Clamp(current + delta, 0, maxIndex - 1);
        return SetIndexElement(marker, elementName, (uint)translated);
    }

    private static bool SetIndexElement(XElement marker, string elementName, uint index)
    {
        var element = marker.Element(SpreadsheetDrawingNs + elementName);
        if (element is null)
            return false;

        var value = index.ToString(CultureInfo.InvariantCulture);
        if (string.Equals(element.Value, value, StringComparison.Ordinal))
            return false;

        element.Value = value;
        return true;
    }

    private static bool SetExtentAttribute(XElement ext, string attributeName, double pixels)
    {
        var attribute = ext.Attribute(attributeName);
        if (attribute is null)
            return false;

        var emu = DrawingMlCoordinateUnits.PixelsToEmu(Math.Max(0, pixels)).ToString(CultureInfo.InvariantCulture);
        if (string.Equals(attribute.Value, emu, StringComparison.Ordinal))
            return false;

        attribute.Value = emu;
        return true;
    }

    /// <summary>
    /// R74-units-mismatch-sweep-1 fix: like <see cref="SetExtentAttribute"/> but preserves negative
    /// values, for the absoluteAnchor xdr:pos x/y attributes -- the only coordinates this rewriter
    /// touches that are genuinely signed in the OOXML schema (see
    /// <see cref="DrawingMlCoordinateUnits.PixelsToEmuSigned"/>).
    /// </summary>
    private static bool SetSignedExtentAttribute(XElement pos, string attributeName, double pixels)
    {
        var attribute = pos.Attribute(attributeName);
        if (attribute is null)
            return false;

        var emu = DrawingMlCoordinateUnits.PixelsToEmuSigned(pixels).ToString(CultureInfo.InvariantCulture);
        if (string.Equals(attribute.Value, emu, StringComparison.Ordinal))
            return false;

        attribute.Value = emu;
        return true;
    }

    // Excel's real ceilings: 16,384 columns (XFD) vs. 1,048,576 rows.
    private const uint MaxColumnIndex = 16384;
    private const uint MaxRowIndex = 1048576;

    // Mirrors XlsxWorksheetChartWriter.ToMarkerIndex: walks columns/rows from index 0 accumulating pixel
    // sizes (skipping hidden/zero-size ones) until the remaining distance fits within the next column/row,
    // returning its zero-based index and the leftover sub-cell offset in pixels.
    private const double HiddenEdgeTolerancePixels = 0.01;

    private static (uint Index, double Offset) ToMarkerIndex(
        double pixels,
        double defaultSize,
        uint maxIndex,
        Func<uint, bool> isHidden,
        Func<uint, double> getSize,
        uint? hiddenAtEnd = null,
        uint? startIndex = null)
    {
        // With a start index, `pixels` runs from that cell's start, and the hidden cells from there
        // on are counted even for a zero size (an object on hidden cells only).
        var remaining = Math.Max(0, pixels);
        var index = startIndex ?? 0u;
        var hiddenTakenAtEnd = 0u;
        while (index < maxIndex)
        {
            var oneBasedIndex = index + 1;
            var size = isHidden(oneBasedIndex) ? 0 : Math.Max(0, getSize(oneBasedIndex));
            if (size <= 0)
            {
                // Reached the far edge exactly: the hidden cells after it belong to the object only
                // as far as it spans them.
                if (hiddenAtEnd is { } spanned && remaining <= HiddenEdgeTolerancePixels && (pixels > 0 || startIndex is not null))
                {
                    if (hiddenTakenAtEnd >= spanned)
                        return (index, 0);
                    hiddenTakenAtEnd++;
                }

                index++;
                continue;
            }

            if (remaining < size)
                return (index, remaining);

            remaining -= size;
            index++;
        }

        // R110: the walk exhausted every column/row (e.g. because most of the sheet is hidden,
        // so remaining pixel distance never fit within a visible column/row). `index` is now
        // `maxIndex`, one past Excel's real zero-based ceiling (16383 columns / 1048575 rows) --
        // matching XlsxDrawingAnchorApplier's read-side MaxColumnIndexZeroBased/MaxRowIndexZeroBased.
        // Clamp so we never write an out-of-range <xdr:col>/<xdr:row> that Excel would reject/repair.
        return (maxIndex - 1, Math.Min(remaining, Math.Max(0, defaultSize)));
    }

}
