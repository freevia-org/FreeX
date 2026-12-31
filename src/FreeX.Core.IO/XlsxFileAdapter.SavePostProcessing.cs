using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

public sealed partial class XlsxFileAdapter
{
    internal static void ApplyPackagePostProcessing(
        Workbook workbook,
        Stream packageStream,
        string? currentModelFingerprint = null,
        bool removeSourceCalcChain = false,
        bool preserveVbaProject = true,
        Action<Stream>? finishPackage = null)
    {
        PrepareOleObjectClones(workbook);
        var featurePlan = XlsxPostProcessingFeaturePlan.Create(workbook);
        XlsxWorkbookWorksheetPathMap? worksheetPathMap = null;
        SourceDrawingSaveMetadata? sourceDrawingSaveMetadata = null;
        var sourceDrawingMetadataFields = SourceDrawingMetadataFields.None;
        if (featurePlan.HasBackgroundImages)
            sourceDrawingMetadataFields |= SourceDrawingMetadataFields.MediaEntryNames;
        if (featurePlan.HasSupportedCharts)
            sourceDrawingMetadataFields |= SourceDrawingMetadataFields.DrawingPaths | SourceDrawingMetadataFields.ChartHyperlinks;
        if (featurePlan.HasSupportedDrawingObjects)
        {
            sourceDrawingMetadataFields |=
                SourceDrawingMetadataFields.DrawingPaths |
                SourceDrawingMetadataFields.ObjectHyperlinks |
                SourceDrawingMetadataFields.MaxPictureIndex;
        }
        XlsxWorkbookWorksheetPathMap? GetWorksheetPathMap()
        {
            if (worksheetPathMap is not null)
                return worksheetPathMap;

            packageStream.Position = 0;
            using var archive = new ZipArchive(packageStream, ZipArchiveMode.Read, leaveOpen: true);
            worksheetPathMap = XlsxWorkbookWorksheetPathMap.TryCreate(archive);
            return worksheetPathMap;
        }

        SourceDrawingSaveMetadata GetSourceDrawingSaveMetadata() =>
            sourceDrawingSaveMetadata ??= ReadSourceDrawingSaveMetadata(workbook, sourceDrawingMetadataFields);

        if (featurePlan.HasWorkbookPostProcessingMetadata)
        {
            packageStream.Position = 0;
            XlsxWorkbookMetadataWriter.SavePostProcessingMetadata(packageStream, workbook);
        }

        // R62-io-defined-name-print-6-2: also run SaveToPackage when any sheet has a live
        // AutoFilter, even if the workbook has zero ordinary named ranges/formulas. SaveToPackage
        // (via CreateDefinedNameEntries) is the ONLY code path that emits/keeps in sync the
        // built-in _xlnm._FilterDatabase name for a sheet's AutoFilter (XlsxNamedRangeMapper.cs
        // documents this as "actively managed... on every save"), so gating the whole call solely
        // on NamedRanges/NamedFormulas being non-empty silently skipped _FilterDatabase for any
        // workbook whose ONLY defined-name-worthy content is an AutoFilter (e.g. every first save
        // of a brand-new workbook that only has an AutoFilter applied). The AutoFilter check itself
        // is batched into featurePlan.HasLiveAutoFilter (computed once in the sheet-feature-detection
        // pass) rather than re-scanning workbook.Sheets here.
        if (workbook.NamedRanges.Count > 0 ||
            workbook.NamedFormulas.Count > 0 ||
            workbook.ScopedNamedRanges.Count > 0 ||
            workbook.ScopedNamedFormulas.Count > 0 ||
            featurePlan.HasLiveAutoFilter)
        {
            packageStream.Position = 0;
            XlsxNamedRangeMapper.SaveToPackage(workbook, packageStream);
        }

        if (XlsxPrintTitlesAbsoluteWriter.HasPrintTitles(workbook))
        {
            packageStream.Position = 0;
            XlsxPrintTitlesAbsoluteWriter.Save(packageStream);
        }

        if (featurePlan.HasNonDefaultDimensions)
        {
            packageStream.Position = 0;
            XlsxWorksheetDimensionDefaultsWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        // ClosedXML's Column.Width setter inflates the stored width (e.g. 2.0 -> 2.71) on save; rewrite
        // each worksheet's <cols> with the modelled exact widths so column widths round-trip.
        if (featurePlan.HasColumnWidths)
        {
            packageStream.Position = 0;
            XlsxWorksheetColumnWidthWriter.Save(packageStream, workbook);
        }

        if (featurePlan.HasStyleOnlyCells)
        {
            packageStream.Position = 0;
            XlsxStyleOnlyCellWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        // BX1: ClosedXML emits <color rgb="00000000"/> (transparent black) as a sentinel for
        // CellRunColorKind.Auto, which it cannot express as <color auto="1"/>.  Rewrite the
        // shared-strings part so every rgb="00000000" becomes auto="1", restoring correct
        // round-trip semantics.  Transparent black (alpha=0) is never written by Excel for a
        // real color, so this substitution is safe and unambiguous.
        if (featurePlan.HasRichAutoColorRuns)
        {
            packageStream.Position = 0;
            FixRichAutoColorRunsInSharedStrings(packageStream);
        }

        if (featurePlan.HasFullCalculationOnLoad)
        {
            packageStream.Position = 0;
            XlsxWorksheetCalculationPropertyMapper.Save(packageStream, workbook);
        }

        if (featurePlan.HasModeledPrinterAttributes)
        {
            packageStream.Position = 0;
            XlsxWorksheetPageSetupMetadataWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        // R55-io-hyperlink-round-trip-5-1: strip ClosedXML's fabricated "<Sheet>!" prefix off a
        // bang-less defined-name hyperlink's saved "location" attribute. Must run on every FULL
        // save regardless of hasSourcePackage -- worksheet XML content always comes straight from
        // ClosedXML's own SaveAs output; PreserveSourcePackageParts (below, on the source-package
        // path) never restores worksheet parts wholesale, so this fixup is the only place that ever
        // sees (and can correct) the fabricated value.
        if (featurePlan.HasBareInternalHyperlinkBookmarks)
        {
            packageStream.Position = 0;
            FixFabricatedDefinedNameHyperlinkLocations(packageStream, workbook, GetWorksheetPathMap());
        }

        // R96-io-hyperlink-external-bookmark: backfill the "location" sub-address ClosedXML's
        // XLHyperlink can never write alongside an r:id relationship for the same <hyperlink>
        // element (its writer branches exclusively on IsExternal -- see CreateXlsxHyperlink and
        // FixExternalHyperlinkBookmarkLocations for the full explanation). Must run on every FULL
        // save for the same reason as the fixup above: worksheet XML always comes straight from
        // ClosedXML's own SaveAs output.
        if (featurePlan.HasExternalHyperlinkBookmarks)
        {
            packageStream.Position = 0;
            FixExternalHyperlinkBookmarkLocations(packageStream, workbook, GetWorksheetPathMap());
        }

        if (featurePlan.HasPhoneticProperties)
        {
            packageStream.Position = 0;
            XlsxWorksheetPhoneticPropertyMapper.Save(packageStream, workbook);
        }

        if (featurePlan.HasAllowEditRanges)
        {
            packageStream.Position = 0;
            XlsxAllowEditRangeMapper.Save(packageStream, workbook);
        }

        if (featurePlan.HasAdvancedConditionalFormats)
        {
            packageStream.Position = 0;
            XlsxAdvancedConditionalFormatWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        if (XlsxConditionalFormatExplicitOffWriter.HasExplicitOffToggles(workbook))
        {
            packageStream.Position = 0;
            XlsxConditionalFormatExplicitOffWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        if (featurePlan.HasX14DataValidations)
        {
            packageStream.Position = 0;
            XlsxX14DataValidationWriter.Save(packageStream, workbook);
        }

        if (featurePlan.HasSparklines)
        {
            packageStream.Position = 0;
            XlsxSparklineMapper.Save(packageStream, workbook);
        }

        if (featurePlan.HasThreadedComments)
        {
            // R87-io-comments-notes-5-1: pass along each person's ORIGINAL userId/providerId/extLst
            // (read from the source package's xl/persons/person.xml) so WritePersonsPart preserves
            // them instead of always defaulting sourcePersonRecordsById to null and re-emitting bare
            // displayName+id records -- see XlsxWorksheetThreadedCommentMapper.ReadPersonRecords/
            // BuildPersonElement, whose R74 preservation support was previously never reached from
            // this, the sole production call site.
            IReadOnlyDictionary<string, PersonRecord>? sourcePersonRecordsById = null;
            if (SourcePackages.TryGetValue(workbook, out var threadedCommentSourcePackage))
            {
                using var sourceStream = threadedCommentSourcePackage.OpenRead();
                using var sourceArchive = new ZipArchive(sourceStream, ZipArchiveMode.Read);
                sourcePersonRecordsById = XlsxWorksheetThreadedCommentMapper.ReadPersonRecords(sourceArchive);
            }

            packageStream.Position = 0;
            XlsxWorksheetThreadedCommentMapper.Save(
                packageStream,
                workbook,
                GetWorksheetPathMap(),
                sourcePersonRecordsById);
        }

        if (featurePlan.HasBackgroundImages)
        {
            var sourceDrawingMetadata = GetSourceDrawingSaveMetadata();
            packageStream.Position = 0;
            XlsxWorksheetBackgroundReaderWriter.Save(
                packageStream,
                workbook,
                sourceDrawingMetadata.MediaEntryNames);
        }

        if (featurePlan.HasHeaderFooterPictures)
        {
            IReadOnlySet<string>? sheetsToPreserve = null;
            IReadOnlySet<int>? reservedHeaderFooterVmlIndices = null;
            if (SourcePackages.TryGetValue(workbook, out var headerFooterSourcePackage))
            {
                using var sourceStream = headerFooterSourcePackage.OpenRead();
                sheetsToPreserve = XlsxHeaderFooterPictureReaderWriter.FindSheetsWithUnchangedSourcePictures(
                    sourceStream,
                    workbook);

                // R112-io-hf-vml-path-collision: learn which "freexHeaderFooterN.vml" indices the
                // sheets we are ABOUT to skip (sheetsToPreserve) still reference in the SOURCE
                // package, so the Save() call below never restarts its own counter onto one of
                // those numbers and overwrites a picture the preservation pass further down this
                // method (XlsxWorksheetVmlReferencePreserver, via PreserveSourcePackageParts) is
                // about to copy into the SAME path.
                if (sheetsToPreserve.Count > 0)
                {
                    sourceStream.Position = 0;
                    reservedHeaderFooterVmlIndices = XlsxHeaderFooterPictureReaderWriter.GetPreservedVmlIndices(
                        sourceStream,
                        workbook,
                        sheetsToPreserve);
                }
            }

            packageStream.Position = 0;
            XlsxHeaderFooterPictureReaderWriter.Save(packageStream, workbook, sheetsToPreserve, reservedHeaderFooterVmlIndices);
        }

        if (featurePlan.HasPersistableViewState)
        {
            packageStream.Position = 0;
            XlsxWorksheetViewWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        if (featurePlan.HasCodeNames)
        {
            packageStream.Position = 0;
            XlsxWorksheetCodeNameWriter.Save(packageStream, workbook);
        }

        if (featurePlan.HasIgnoredFormulaErrors)
        {
            packageStream.Position = 0;
            XlsxWorksheetDiagnosticsMapper.SaveIgnoredErrors(packageStream, workbook, GetWorksheetPathMap());
        }

        // Persist cached values onto formula cells so FreeX's own ClosedXML reload never recomputes
        // them. ClosedXML's calc engine cannot evaluate modern dynamic-array functions (throws
        // "Array formulas not implemented") and produces spurious cycle errors on incomplete caches —
        // see XlsxWorksheetFormulaCachedValueWriter. (This call handles the no-source-package /
        // ClosedXML-authored path; the source-package path re-applies after part preservation.)
        if (featurePlan.HasCellFormulas)
        {
            packageStream.Position = 0;
            XlsxWorksheetFormulaCachedValueWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        // Excel stores a What-If Data Table as one <f t="dataTable"> plus cached values. A table
        // opened from a file holds only values, so this runs whether or not any formula exists.
        if (featurePlan.HasDataTables)
        {
            packageStream.Position = 0;
            XlsxWorksheetDataTableWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        if (workbook.WatchedCells.Count > 0)
        {
            packageStream.Position = 0;
            XlsxWorksheetDiagnosticsMapper.SaveCellWatches(packageStream, workbook);
        }

        if (workbook.Scenarios.Count > 0)
        {
            packageStream.Position = 0;
            XlsxWorksheetScenarioMapper.Save(packageStream, workbook);
        }

        if (workbook.CustomViews.Count > 0)
        {
            packageStream.Position = 0;
            XlsxCustomViewMapper.Save(packageStream, workbook);
        }

        if (featurePlan.HasCustomProperties)
        {
            packageStream.Position = 0;
            XlsxWorksheetCustomPropertyMapper.Save(packageStream, workbook);
        }

        if (featurePlan.HasWorksheetElementMetadata)
        {
            packageStream.Position = 0;
            XlsxWorksheetPostProcessingMetadataBatchWriter.SaveWorksheetElementMetadata(
                packageStream,
                workbook,
                GetWorksheetPathMap());
        }

        packageStream.Position = 0;
        XlsxWorkbookThemeWriter.Save(packageStream, workbook.Theme);

        if (workbook.IndexedColors.Colors.Count > 0)
        {
            packageStream.Position = 0;
            XlsxIndexedColorPaletteMapper.Save(packageStream, workbook);
        }

        // drawing-zorder-share-part (residual-gap closure): drawing parts the chart writer allocates
        // FRESH for a sheet (a sheet with no source drawing part of its own -- every sheet of a
        // never-saved workbook, a brand-new or duplicated sheet, ...). A worksheet can reference only
        // ONE drawing part, so the drawing-object writer must write this sheet's pictures/shapes/text
        // boxes into that same part rather than allocating a second one and repointing the worksheet at
        // it, which orphaned the charts. The sheets NOT listed here (those reusing their own source
        // drawing part) stay on the existing chart-shadow + XlsxWorksheetDrawingPartMerger route.
        var chartDrawingPathsBySheet = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (featurePlan.HasSupportedCharts)
        {
            var sourceDrawingMetadata = GetSourceDrawingSaveMetadata();
            packageStream.Position = 0;
            XlsxWorksheetChartWriter.Save(
                packageStream,
                workbook,
                XlsxChartXmlWriter.IsSupportedXlsxChart,
                XlsxChartXmlWriter.ToChartXml,
                XlsxChartXmlWriter.GetContentType,
                XlsxChartXmlWriter.GetRelationshipType,
                sourceDrawingMetadata.DrawingPathsBySheet,
                sourceDrawingMetadata.ChartHyperlinksBySheet,
                chartDrawingPathsBySheet);
        }

        if (featurePlan.HasSupportedDrawingObjects)
        {
            var sourceDrawingMetadata = GetSourceDrawingSaveMetadata();
            packageStream.Position = 0;
            XlsxWorksheetDrawingObjectWriter.Save(
                packageStream,
                workbook,
                sourceDrawingMetadata.DrawingPathsBySheet,
                startPictureIndex: sourceDrawingMetadata.MaxPictureIndex + 1,
                sourceObjectHyperlinksBySheet: sourceDrawingMetadata.ObjectHyperlinksBySheet,
                chartDrawingPathsBySheet: chartDrawingPathsBySheet);
        }

        if (featurePlan.HasStructuredTables)
        {
            packageStream.Position = 0;
            XlsxStructuredTableWriter.Save(packageStream, workbook);
        }

        if (workbook.PivotTableStyles.Count > 0)
        {
            packageStream.Position = 0;
            XlsxSlicerTimelineWriter.SavePivotTableStyles(packageStream, workbook);
        }

        if (workbook.StructuredTableStyles.Count > 0)
        {
            packageStream.Position = 0;
            XlsxStructuredTableStyleMetadataWriter.Save(packageStream, workbook);
        }

        PivotNumberFormatIdMap numberFormatIdMap = PivotNumberFormatIdMap.Empty;
        if (workbook.NumberFormatCatalog.Count > 0 ||
            featurePlan.HasPivotCustomNumberFormats)
        {
            packageStream.Position = 0;
            numberFormatIdMap = XlsxNumberFormatCatalogWriter.Save(packageStream, workbook);
        }

        var hasSourcePackage = SourcePackages.TryGetValue(workbook, out var sourcePackage);
        if (!hasSourcePackage &&
            workbook.PivotCaches.Count > 0 &&
            featurePlan.HasPivotTables)
        {
            packageStream.Position = 0;
            XlsxPivotTableWriter.Save(packageStream, workbook, numberFormatIdMap);
        }

        if (!hasSourcePackage &&
            (workbook.Slicers.Count > 0 || workbook.Timelines.Count > 0))
        {
            packageStream.Position = 0;
            XlsxSlicerTimelineWriter.SaveSlicerTimelines(packageStream, workbook);
        }

        // Normalize VML <x:Visible/> for fresh (no source package) workbooks so that
        // ClosedXML's generated VML correctly reflects the ShownComments model state.
        // Must run before the early-return path below; has no effect when hasSourcePackage is true
        // because the Preserve() path handles that case via ApplyVisibleFlag.
        if (!hasSourcePackage && featurePlan.HasLegacyNotes)
        {
            packageStream.Position = 0;
            XlsxLegacyCommentVisibilityNormalizer.NormalizePackage(packageStream, workbook);
        }

        // R78-selfreg-twin-sweep-1: no source package exists at all, so there is no
        // XlsxSharedStringMetadataPreserver.PreserveRichTextAndPhonetics pass (called from inside
        // PreserveSourcePackageParts, further down -- unreachable on this fresh-workbook path) to
        // fall back on; this is the only chance to re-emit a cell's phonetic guide before the
        // package is final. Must run before the early-return path below, like the legacy-comment
        // normalizer immediately above.
        if (!hasSourcePackage && featurePlan.HasCellPhoneticGuides)
        {
            packageStream.Position = 0;
            XlsxWorksheetCellPhoneticGuideWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        if (!hasSourcePackage && featurePlan.HasFormControls)
        {
            packageStream.Position = 0;
            XlsxWorksheetFormControlWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        if (!hasSourcePackage && featurePlan.HasNewOleObjects)
        {
            packageStream.Position = 0;
            XlsxWorksheetOleObjectWriter.Save(packageStream, workbook, GetWorksheetPathMap(), sourcePackageCaptured: false);
        }

        if (!hasSourcePackage)
        {
            SaveSourcePackageIndependentPostProcessingMetadata();
            // R96-io-external-link-writer-1: a brand-new (never-loaded-from-.xlsx) workbook has no
            // source package for XlsxExternalLinkAuthoringWriter's sibling call (inside
            // PreserveSourcePackageParts) to ever run against, so a freshly typed bracketed
            // external-workbook reference needs its own call here on this path.
            if (featurePlan.HasCellFormulas)
            {
                packageStream.Position = 0;
                XlsxExternalLinkAuthoringWriter.Save(packageStream, workbook);
            }
            XlsxDefaultCellStyleWriter.Save(packageStream, workbook.GetStyle(StyleId.Default));
            XlsxNamedCellStyleCodec.Save(packageStream, workbook);
            XlsxCellParentStyleRewriter.Save(packageStream, workbook, GetWorksheetPathMap);
            XlsxDefaultCellFormatNormalizer.Normalize(packageStream);
            NormalizeStylesheetForSchema();
            // shared-document-properties F2: this brand-new workbook has no source package for
            // XlsxDocumentPropertiesPreserver.Preserve (inside PreserveSourcePackageParts,
            // unreachable on this path) to carry a docProps/core.xml part forward from, and
            // ClosedXML's own SaveAs never writes one on its own -- so without this call the
            // package would carry no dcterms:created/dcterms:modified for the life of the file.
            // Must run before NormalizeDocumentPropertiesPackageGraph so its root-relationship
            // wiring sees the newly-created part and adds the _rels/.rels relationship for it.
            packageStream.Position = 0;
            CreateCorePropertiesForFreshWorkbook(packageStream, DateTimeOffset.UtcNow);
            NormalizeDocumentPropertiesPackageGraph();

            // r313: this path returns early, so the normalizer at the end of the method never runs
            // for a brand-new workbook -- which is precisely the case that gets a randomly-generated
            // root relationship id and so saves differently every time. It sits before
            // NormalizeWorkbookForSchema (which rewrites xl/workbook.xml, not the root rels, so the
            // order does not matter here) to keep that call adjacent to the return, which
            // SavePostProcessing_UsesSourcePackageReplayOnlyForLoadedWorkbooks anchors on.
            packageStream.Position = 0;
            XlsxRootRelationshipIdNormalizer.Normalize(packageStream);
            packageStream.Position = 0;
            XlsxCellGradientStyleRewriter.Save(packageStream, workbook, GetWorksheetPathMap, () => null);
            if (featurePlan.HasPlainExtendedErrors)
            {
                packageStream.Position = 0;
                XlsxExtendedErrorValues.Save(packageStream, workbook, GetWorksheetPathMap());
            }
            if (finishPackage is not null)
            {
                packageStream.Position = 0;
                finishPackage(packageStream);
            }
            NormalizeWorkbookForSchema();
            return;
        }

        packageStream.Position = 0;
        var sourceParts = PreserveSourcePackageParts(workbook, packageStream, preserveVbaProject);

        if (featurePlan.HasPlainExtendedErrors)
        {
            packageStream.Position = 0;
            XlsxExtendedErrorValues.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        // Bind gradients to the actual emitted cell/row/column XFs after all source metadata merges.
        packageStream.Position = 0;
        XlsxCellGradientStyleRewriter.Save(packageStream, workbook, GetWorksheetPathMap, () =>
        {
            if (!SourcePackages.TryGetValue(workbook, out var sourcePackage))
                return null;
            using var sourceStream = sourcePackage.OpenRead();
            using var sourceArchive = new ZipArchive(sourceStream, ZipArchiveMode.Read);
            return sourceArchive.GetEntry("xl/styles.xml") is { } entry
                ? XlsxPackageXmlEditor.LoadXml(entry)
                : null;
        });

        // R78-selfreg-twin-sweep-1: run AFTER source-part preservation (specifically after
        // XlsxSharedStringMetadataPreserver.PreserveRichTextAndPhonetics, called from inside
        // PreserveSourcePackageParts above) so that mechanism -- which restores a guide that came
        // verbatim from the SOURCE package by patching the shared-string entry in place, keeping an
        // untouched cell's t="s" encoding byte-stable -- gets first chance to fix an already-correct
        // cell. This writer's own already-has-markup checks then see that fix and skip it, only
        // converting a cell that STILL has no phonetic guide -- e.g. one whose guide only exists in
        // the CURRENT in-memory model (a brand-new cell, copy/pasted, that never had ANY content at
        // this address in the source, so PreserveRichTextAndPhonetics has nothing to cross-check it
        // against).
        if (featurePlan.HasCellPhoneticGuides)
        {
            packageStream.Position = 0;
            XlsxWorksheetCellPhoneticGuideWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        // Re-apply x14 data validations after source-part preservation. The source package
        // restores the original worksheet XML (which may carry an x14 DV extLst block); we
        // overwrite it with the current model state so edits to x14 DV rules survive save.
        if (featurePlan.HasX14DataValidations)
        {
            packageStream.Position = 0;
            XlsxX14DataValidationWriter.Save(packageStream, workbook);
        }

        // Source-package preservation reattaches controls that were already in the file. Run the
        // authoring writer afterwards so controls added to the in-memory model receive their own
        // independent ctrlProp/VML package graph without disturbing the preserved controls.
        if (featurePlan.HasFormControls)
        {
            packageStream.Position = 0;
            XlsxWorksheetFormControlWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        if (featurePlan.HasNewOleObjects)
        {
            packageStream.Position = 0;
            XlsxWorksheetOleObjectWriter.Save(packageStream, workbook, GetWorksheetPathMap(), sourcePackageCaptured: true);
        }

        // Re-apply after source-part preservation: PreserveSourcePackageParts restores Excel's
        // original worksheet XML, which can carry formulas (notably dynamic arrays stored as
        // <f t="array" ca="1">) WITHOUT a cached <v>. FreeX's own ClosedXML reload would then
        // recompute and throw. Inject the cached value the model holds so the reload never recomputes.
        // (The earlier pre-preservation call handles the no-source-package / ClosedXML-authored path.)
        if (featurePlan.HasCellFormulas)
        {
            packageStream.Position = 0;
            XlsxWorksheetFormulaCachedValueWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        // Excel stores a What-If Data Table as one <f t="dataTable"> plus cached values. A table
        // opened from a file holds only values, so this runs whether or not any formula exists.
        if (featurePlan.HasDataTables)
        {
            packageStream.Position = 0;
            XlsxWorksheetDataTableWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        // F15: source-loaded drawing objects (pictures/shapes/text boxes originally loaded from the
        // .xlsx) are never emitted by XlsxWorksheetDrawingObjectWriter — it gates every object behind
        // !IsSourceLoaded — so their drawing part above was just PRESERVED verbatim (copied from the
        // source package), replaying the ORIGINAL anchor geometry. Rewrite that copied part's anchors
        // in place so a resize/move applied to the in-memory model (Width/Height/AnchorOffsetX/Y) is
        // not silently discarded. Must run after PreserveSourcePackageParts (the part must already be
        // at its final path) and is a no-op when no sheet has a source-loaded drawing object.
        if (featurePlan.HasSourceLoadedDrawingObjects)
        {
            packageStream.Position = 0;
            XlsxSourceDrawingGeometryRewriter.Save(packageStream, workbook, GetWorksheetPathMap());

            // round-176-drawing-hyperlink-persist: the same verbatim-preservation gap, for the same
            // objects, one field over. A source-loaded object's a:hlinkClick (and the drawing-rels
            // entry behind it) is replayed from the source package exactly like its anchor geometry
            // was, so a DrawingObjectHyperlink rewritten on the model by a command that leaves
            // IsSourceLoaded alone -- the row/column shift (freex-hyperlinks F1), Rename/Delete Sheet
            // (R107) -- reached the model and never the saved file.
            packageStream.Position = 0;
            XlsxSourceDrawingHyperlinkRewriter.Save(packageStream, workbook, GetWorksheetPathMap());
            packageStream.Position = 0;
            XlsxSourceDrawingLockRewriter.Save(packageStream, workbook, GetWorksheetPathMap());
            packageStream.Position = 0;
            XlsxSourceDrawingGeometryRewriter.SavePictureNames(packageStream, workbook, GetWorksheetPathMap());
        }

        // R118-io-drawing-zorder-1: Bring Forward/Send Backward/Selection Pane commands only ever
        // mutate Sheet.DrawingObjectZOrder, never IsSourceLoaded. XlsxWorksheetDrawingObjectWriter's own
        // z-order-aware anchor loop and XlsxWorksheetDrawingPartMerger's own reorder pass both require
        // the WRITER to have touched the sheet at all; a sheet where every object is still source-loaded
        // (the ordinary result of a plain reorder with no other edit) never reaches either -- its ENTIRE
        // drawing part is instead carried forward untouched by the generic unknown-part passthrough. Must
        // run after PreserveSourcePackageParts (every sheet's drawing part is at its final path by then,
        // whichever mechanism produced it) and is a no-op when no sheet has an explicit z-order recorded.
        if (featurePlan.HasExplicitDrawingZOrder)
        {
            packageStream.Position = 0;
            XlsxWorksheetDrawingZOrderRewriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        // P8 (R44-io-pivot-filter-page-3-1): on this source-package path, XlsxPivotTableWriter.Save --
        // the only code that regenerates <pivotFields>/<items> hidden flags and <pageFields> from the
        // current PivotTableModel -- is gated behind !hasSourcePackage above, so it never runs here. The
        // pivotTableDefinition part(s) PreserveSourcePackageParts (and the generic unknown-part
        // passthrough it drives) just restored are the workbook's ORIGINAL, pre-edit XML, copied
        // verbatim. Rewrite ONLY the page/report-filter selection and the manual item-filter (per-item
        // hidden flags) on those preserved parts in place from the model, so an in-app edit to either
        // survives save; mirrors the P7 slicer/timeline selection rewrite immediately below. Must run
        // after PreserveSourcePackageParts (the parts must already be at their final path).
        if (featurePlan.HasPivotTables)
        {
            packageStream.Position = 0;
            RewritePreservedPivotTableDefinitions(packageStream, workbook, numberFormatIdMap);

            // R117-io-pivotcache-sharedItems-growth: sibling of the two rewrites above, but for the
            // PRESERVED pivotCacheDefinitionN.xml part rather than pivotTableDefinitionN.xml.
            // PivotTableRefreshService.ReconcileCacheFields (R115/R116) appends newly-discovered
            // distinct values onto cache.Fields[].SharedItems in memory on an ordinary refresh, but
            // XlsxPivotTableWriter.Save (the only code that would otherwise regenerate a cacheField's
            // <sharedItems> from the current model) is gated behind !hasSourcePackage, so on THIS save
            // path the preserved <sharedItems> list stays frozen at whatever it was when the file was
            // last saved. Without this, a pivot-bound slicer's newly APPENDED CacheItems entry (see
            // ExtendBoundSlicerCacheItems) points at an index past the end of the reloaded
            // PivotCacheFieldModel.SharedItems list -- SlicerItemResolver.ResolvePivotCacheItems then
            // silently skips it (index >= sharedItems.Count) -- so the new value would still be invisible
            // after a save + reload, just for a different reason than before this fix.
            packageStream.Position = 0;
            RewritePivotCacheSharedItems(packageStream, workbook);

            // A refresh that gave a cache other fields makes the kept parts unusable; write them again.
            packageStream.Position = 0;
            XlsxPivotTableWriter.RewriteRestructuredPreservedCaches(packageStream, workbook, numberFormatIdMap);
        }

        // P7: slicer/timeline selection/range/level lives in preserved native parts. PreserveSourcePackageParts
        // restored the ORIGINAL slicer/timeline/slicerCache/timelineCache XML, replaying the original selection
        // state; rewrite ONLY those selection/range/level values in place from the model so an in-app change to a
        // slicer's selected items or a timeline's selected range/level survives save. Must run after
        // PreserveSourcePackageParts (the parts must already be at their final path) and is a strict no-op when a
        // control's model state is empty and the preserved part carries none — keeping selection-free source
        // slicer/timeline parts byte-stable. It never re-emits or reorders parts, so the critical package graph
        // is untouched.
        if (XlsxSlicerTimelineStateRewriter.HasSlicerTimelineState(workbook))
        {
            packageStream.Position = 0;
            XlsxSlicerTimelineStateRewriter.Save(packageStream, workbook);
        }

        if (sourceParts.HasDrawings)
        {
            packageStream.Position = 0;
            XlsxHeaderFooterPictureReaderWriter.RemoveClearedPictures(packageStream, workbook);
        }

        if (workbook.IndexedColors.Colors.Count > 0)
        {
            packageStream.Position = 0;
            XlsxIndexedColorPaletteMapper.Save(packageStream, workbook);
        }

        if (featurePlan.HasWorkbookReplayMetadata)
        {
            packageStream.Position = 0;
            XlsxWorkbookMetadataWriter.SaveSourcePackageReplayMetadata(packageStream, workbook);
        }

        SaveSourcePackageIndependentPostProcessingMetadata();

        if (featurePlan.HasReplayMetadata)
        {
            packageStream.Position = 0;
            XlsxWorksheetPostProcessingMetadataBatchWriter.Save(packageStream, workbook, GetWorksheetPathMap());
        }

        if (featurePlan.HasThreadedComments)
        {
            packageStream.Position = 0;
            XlsxWorksheetThreadedCommentMapper.NormalizePackageGraph(packageStream, workbook, GetWorksheetPathMap());
        }

        if (numberFormatIdMap.Any(pair => pair.Key != pair.Value))
        {
            packageStream.Position = 0;
            XlsxNumberFormatCatalogWriter.RemapPivotTableNumberFormats(packageStream, numberFormatIdMap);
        }

        XlsxNamedCellStyleCodec.Save(packageStream, workbook);
        XlsxCellParentStyleRewriter.Save(packageStream, workbook, GetWorksheetPathMap);
        XlsxDefaultCellFormatNormalizer.Normalize(packageStream);
        NormalizeStylesheetForSchema();
        XlsxCustomViewNativeMetadata? customViewMetadata = null;
        if (workbook.CustomViews.Count > 0 && sourcePackage?.SourceSheetIdsByLocalId is { } sourceSheetIds)
        {
            using var source = sourcePackage.OpenRead();
            customViewMetadata = XlsxCustomViewNativeMetadata.Capture(source, sourceSheetIds);
        }
        NormalizeSourcePackageForExcelCompatibility();
        // Compatibility normalization removes source custom views, which can contain
        // malformed Excel-incompatible window state. Re-author the current model after
        // that pass so saved edits and deletions are not silently discarded.
        if (workbook.CustomViews.Count > 0)
        {
            packageStream.Position = 0;
            XlsxCustomViewMapper.Save(packageStream, workbook);
            if (customViewMetadata is not null)
            {
                packageStream.Position = 0;
                customViewMetadata.Apply(packageStream, workbook);
            }
        }
        NormalizeDocumentPropertiesPackageGraph();
        NormalizeWorkbookForSchema();

        // r313: last, and on every path, so the captured source package below sees the same bytes the
        // user gets. The packaging layer gives the root officeDocument relationship a RANDOM id, so
        // without this two saves of an unchanged workbook differ.
        packageStream.Position = 0;
        XlsxRootRelationshipIdNormalizer.Normalize(packageStream);
        if (featurePlan.HasNewOleObjects && sourcePackage is not null)
            RestoreCloneSharedOleVmlRelationships(workbook, packageStream, sourcePackage);

        // Keep deletion tombstones until all package processing succeeds. A failed
        // save must still remove the objects on the next attempt.
        if (featurePlan.HasNewOleObjects)
        {
            foreach (var sheet in workbook.Sheets)
            {
                sheet.DeletedOleObjectShapeIds.Clear();
                sheet.DeletedOleObjects.Clear();
                foreach (var item in sheet.OleObjects)
                {
                    item.IsAnchorDirty = false;
                    item.IsVisibilityDirty = false;
                    item.IsNameDirty = false;
                    item.SourceXlsxPrintObject = item.PrintObject;
                    if (item.IsSourceLoaded)
                        item.SourceObjectForClone = null;
                }
            }
        }

        foreach (var sheet in workbook.Sheets)
        {
            foreach (var picture in sheet.Pictures)
                XlsxPictureSnapshotSourceState.Capture(picture);
            XlsxLoadedSheetLayout.RebaseLoadedRows(sheet);
        }

        // The saver's last touches (dynamic-array markers, formula text ClosedXML could not parse,
        // defined names) go in before the snapshot is taken: the next save patches this snapshot, so
        // anything added after it was lost on that save -- a spilling formula moved by a row insert
        // came back as a legacy CSE array.
        if (finishPackage is not null)
        {
            packageStream.Position = 0;
            finishPackage(packageStream);
        }

        packageStream.Position = 0;
        SourcePackages.Remove(workbook);
        SourcePackages.Add(workbook, XlsxSourcePackage.Capture(
            packageStream,
            workbook,
            featurePlan.HasNewOleObjects ? CreateSourceModelFingerprint(workbook) : currentModelFingerprint,
            sourcePackage?.WorksheetsWithPreservableSourceMetadata,
            sourcePackage?.HasUnsupportedConditionalFormatting) with
            {
                SourceNeedsPackageGraphNormalization = false
            });
        RememberOleSourceLocations(workbook, packageStream);
        XlsxWorksheetDrawingPartMerger.CommitRetiredAnchors(workbook, sourcePackage is null ? null : sourcePackage.OpenRead);

        void SaveSourcePackageIndependentPostProcessingMetadata()
        {
            if (featurePlan.HasSourceIndependentMetadata)
            {
                packageStream.Position = 0;
                XlsxWorksheetSourceIndependentMetadataBatchWriter.Save(packageStream, workbook, GetWorksheetPathMap());
            }
        }

        void NormalizeStylesheetForSchema()
        {
            packageStream.Position = 0;
            XlsxStylesheetSchemaNormalizer.Normalize(packageStream);
        }

        void NormalizeSourcePackageForExcelCompatibility()
        {
            packageStream.Position = 0;
            var normalizationPlan =
                CreateExcelCompatibilityNormalizationPlan(sourcePackage, sourceParts, featurePlan) with
                {
                    RemoveCalcChain = removeSourceCalcChain
                };
            XlsxExcelCompatibilityNormalizer.NormalizeSourcePackageSave(
                packageStream,
                normalizationPlan);
        }

        void NormalizeDocumentPropertiesPackageGraph()
        {
            packageStream.Position = 0;
            XlsxDocumentPropertiesPreserver.NormalizePackageGraph(packageStream);
        }

        void NormalizeWorkbookForSchema()
        {
            // Excel refuses a plain cached #SPILL!/#CALC! (and the other newer codes): store them as
            // Excel does, #VALUE! bound to an _error rich value.
            packageStream.Position = 0;
            XlsxRichErrorValueWriter.Save(packageStream);
            // A calculation chain that names a cell without a formula makes Excel repair the file.
            packageStream.Position = 0;
            XlsxCalcChainValidator.Validate(packageStream);
            packageStream.Position = 0;
            XlsxWorkbookSchemaNormalizer.Normalize(packageStream);
            packageStream.Position = 0;
            XlsxDrawingSchemaNormalizer.NormalizePackage(packageStream);
        }
    }

    // Rewrites every model-backed concern in each preserved pivotTableDefinition in one archive pass.
    // Axis membership must be applied first because it can replace pageFields; filter selection then
    // patches that current container, and layout settings are independent. Keeping the ordering within
    // one loaded XDocument avoids opening the package three times and parsing/replacing the same part up
    // to three times per save while preserving the original byte-stable no-change behavior.
    private static void RewritePreservedPivotTableDefinitions(
        Stream packageStream,
        Workbook workbook,
        PivotNumberFormatIdMap numberFormatIdMap)
    {
        XNamespace workbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);

        var cachesById = new Dictionary<int, PivotCacheModel>();
        foreach (var cache in workbook.PivotCaches)
        {
            if (cache.CacheId > 0)
                cachesById[cache.CacheId] = cache;
        }

        // Grouping changed in FreeX (levels, Group Selection) goes back into the preserved cache first, so the
        // pivotFields below can be lined up with the cache's new field list.
        var regroupedCaches = XlsxPreservedPivotGroupingRewriter.RewriteCaches(archive, workbook);

        foreach (var sheet in workbook.Sheets)
        {
            foreach (var pivot in sheet.PivotTables)
            {
                if (string.IsNullOrWhiteSpace(pivot.PackagePart))
                    continue;

                var pivotPath = XlsxPackagePath.NormalizePackagePath(pivot.PackagePart);
                var entry = archive.GetEntry(pivotPath);
                if (entry is null)
                    continue;

                var pivotXml = XlsxPackageXmlEditor.LoadXml(entry);
                var root = pivotXml.Root;
                if (root is null || root.Name != workbookNs + "pivotTableDefinition")
                    continue;

                cachesById.TryGetValue(pivot.CacheId, out var cache);
                using var fileFieldIndexes = XlsxPreservedPivotFieldIndexTranslation.Apply(
                    workbook, pivot, cache, ReadPreservedCacheDefinitionRoot(archive, cache, workbookNs));
                var fieldMetadata = PreservedPivotFieldMetadata.Create(pivot);

                var changed = cache is not null && regroupedCaches.TryGetValue(pivot.CacheId, out var regrouped) &&
                    XlsxPreservedPivotGroupingRewriter.RewritePivotFields(root, pivot, cache, regrouped);
                changed |= RewritePreservedPivotFieldAxes(root, pivot, cache, fieldMetadata, workbookNs);
                changed |= RewritePreservedPivotFieldItemFilters(root, cache, fieldMetadata, workbookNs);
                changed |= RewritePreservedPivotFieldItemExpansion(root, cache, fieldMetadata, workbookNs);
                changed |= RewritePreservedPivotPageFieldSelections(root, cache, fieldMetadata, workbookNs);
                changed |= RewritePreservedPivotValueAndLabelFilters(root, pivot, workbookNs);
                changed |= RewritePreservedPivotGrandTotals(root, pivot);
                changed |= RewritePreservedPivotCaptions(root, pivot);
                changed |= RewritePreservedPivotReportLayout(root, pivot, workbookNs);
                changed |= RewritePreservedPivotLocation(root, pivot, workbookNs);
                changed |= RewritePreservedPivotDataFieldSummaries(
                    root,
                    pivot,
                    cache ?? workbook.PivotCaches.FirstOrDefault(candidate => candidate.CacheId == pivot.CacheId),
                    workbookNs,
                    numberFormatIdMap);
                if (changed)
                    XlsxPackageXmlEditor.ReplaceXml(archive, pivotPath, pivotXml);
            }
        }
    }

    private static XElement? ReadPreservedCacheDefinitionRoot(ZipArchive archive, PivotCacheModel? cache, XNamespace workbookNs)
    {
        if (cache is null || string.IsNullOrWhiteSpace(cache.PackagePart) ||
            archive.GetEntry(XlsxPackagePath.NormalizePackagePath(cache.PackagePart)) is not { } entry)
        {
            return null;
        }

        var root = XlsxPackageXmlEditor.LoadXml(entry).Root;
        return root?.Name == workbookNs + "pivotCacheDefinition" ? root : null;
    }

    /// <summary>
    /// A report FreeX redrew (after a refresh that added a row, or a layout change) covers a different
    /// range than the file's own &lt;location&gt;. Write the drawn range and its header/data offsets so
    /// Excel places the report where its cells are.
    /// </summary>
    private static bool RewritePreservedPivotLocation(XElement root, PivotTableModel pivot, XNamespace workbookNs)
    {
        if (root.Element(workbookNs + "location") is not { } location)
            return false;
        if (PivotHeaderLayout.IsEmptyReport(pivot))
            return RewritePreservedEmptyPivot(root, location, pivot, workbookNs);
        if (pivot.LastRenderedRange is null)
            return false;

        var desired = XlsxPivotTableWriter.ToPivotLocationXml(pivot, workbookNs);
        var changed = false;
        foreach (var name in new[] { "ref", "firstHeaderRow", "firstDataRow", "firstDataCol" })
        {
            var value = desired.Attribute(name)?.Value;
            if (value is null || string.Equals(location.Attribute(name)?.Value, value, StringComparison.Ordinal))
                continue;
            location.SetAttributeValue(name, value);
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// A report Clear All emptied: Excel saves it with no row, column, filter or value fields, no
    /// item rows or columns, every item visible again, and its three-by-eighteen placeholder as the
    /// location. Leaving the old items or data fields behind would show the old report when Excel
    /// opens the file.
    /// </summary>
    private static bool RewritePreservedEmptyPivot(XElement root, XElement location, PivotTableModel pivot, XNamespace workbookNs)
    {
        var changed = false;
        foreach (var name in new[] { "rowItems", "colItems", "dataFields", "rowFields", "colFields", "pageFields", "formats", "conditionalFormats", "chartFormats", "filters" })
        {
            if (root.Element(workbookNs + name) is { } element)
            {
                element.Remove();
                changed = true;
            }
        }

        if (root.Element(workbookNs + "pivotFields") is { } pivotFields)
        {
            foreach (var field in pivotFields.Elements(workbookNs + "pivotField"))
            {
                foreach (var name in new[] { "axis", "dataField" })
                {
                    if (field.Attribute(name) is { } attribute)
                    {
                        attribute.Remove();
                        changed = true;
                    }
                }

                foreach (var item in field.Elements(workbookNs + "items").Elements(workbookNs + "item"))
                {
                    if (item.Attribute("h") is { } hidden)
                    {
                        hidden.Remove();
                        changed = true;
                    }
                }
            }
        }

        if (root.Attribute("dataPosition") is { } dataPosition)
        {
            dataPosition.Remove();
            changed = true;
        }

        var desired = XlsxPivotTableWriter.ToPivotLocationXml(pivot, workbookNs);
        foreach (var name in new[] { "rowPageCount", "colPageCount" })
        {
            if (location.Attribute(name) is { } attribute)
            {
                attribute.Remove();
                changed = true;
            }
        }

        foreach (var name in new[] { "ref", "firstHeaderRow", "firstDataRow", "firstDataCol" })
        {
            var value = desired.Attribute(name)!.Value;
            if (!string.Equals(location.Attribute(name)?.Value, value, StringComparison.Ordinal))
            {
                location.SetAttributeValue(name, value);
                changed = true;
            }
        }

        return changed;
    }

    // The preserved-part rewrites below all need the same field membership/lookup facts. Build them
    // once per pivot definition rather than rescanning the row, column, and page lists for every
    // native <pivotField>. The maps deliberately encode the pre-existing lookup precedence:
    // axis attributes prefer row over column over page, while filter data uses the last matching
    // model field across row -> column -> page (and page selection uses the last page field).
    private sealed class PreservedPivotFieldMetadata(
        IReadOnlyList<int> desiredRowIndexes,
        IReadOnlyList<int> desiredColumnIndexes,
        IReadOnlyList<int> desiredPageIndexes,
        IReadOnlyDictionary<int, string> axisBySourceFieldIndex,
        IReadOnlyDictionary<int, PivotFieldModel> fieldBySourceFieldIndex,
        IReadOnlyDictionary<int, PivotFieldModel> pageFieldBySourceFieldIndex)
    {
        public IReadOnlyList<int> DesiredRowIndexes { get; } = desiredRowIndexes;
        public IReadOnlyList<int> DesiredColumnIndexes { get; } = desiredColumnIndexes;
        public IReadOnlyList<int> DesiredPageIndexes { get; } = desiredPageIndexes;
        public IReadOnlyDictionary<int, string> AxisBySourceFieldIndex { get; } = axisBySourceFieldIndex;
        public IReadOnlyDictionary<int, PivotFieldModel> FieldBySourceFieldIndex { get; } = fieldBySourceFieldIndex;
        public IReadOnlyDictionary<int, PivotFieldModel> PageFieldBySourceFieldIndex { get; } = pageFieldBySourceFieldIndex;

        public static PreservedPivotFieldMetadata Create(PivotTableModel pivot)
        {
            var desiredRowIndexes = new List<int>(pivot.RowFields.Count);
            var desiredColumnIndexes = new List<int>(pivot.ColumnFields.Count);
            var desiredPageIndexes = new List<int>(pivot.PageFields.Count);
            var axisBySourceFieldIndex = new Dictionary<int, string>();
            var fieldBySourceFieldIndex = new Dictionary<int, PivotFieldModel>();
            var pageFieldBySourceFieldIndex = new Dictionary<int, PivotFieldModel>();

            foreach (var field in pivot.RowFields)
            {
                desiredRowIndexes.Add(field.SourceFieldIndex);
                axisBySourceFieldIndex.TryAdd(field.SourceFieldIndex, "axisRow");
                fieldBySourceFieldIndex[field.SourceFieldIndex] = field;
            }

            foreach (var field in pivot.ColumnFields)
            {
                desiredColumnIndexes.Add(field.SourceFieldIndex);
                axisBySourceFieldIndex.TryAdd(field.SourceFieldIndex, "axisCol");
                fieldBySourceFieldIndex[field.SourceFieldIndex] = field;
            }

            foreach (var field in pivot.PageFields)
            {
                desiredPageIndexes.Add(field.SourceFieldIndex);
                axisBySourceFieldIndex.TryAdd(field.SourceFieldIndex, "axisPage");
                fieldBySourceFieldIndex[field.SourceFieldIndex] = field;
                pageFieldBySourceFieldIndex[field.SourceFieldIndex] = field;
            }

            return new PreservedPivotFieldMetadata(
                desiredRowIndexes,
                desiredColumnIndexes,
                desiredPageIndexes,
                axisBySourceFieldIndex,
                fieldBySourceFieldIndex,
                pageFieldBySourceFieldIndex);
        }
    }

    // Reads the SourceFieldIndex list a preserved <rowFields>/<colFields> container currently encodes,
    // skipping the x="-2" "Σ Values" pseudo-field marker (PivotTableModel never represents that marker as
    // a real field -- see XlsxPivotTableReader.Fields.cs's ReadPivotFieldIndexes for the matching read
    // path), so this compares like-for-like against PivotFieldModel.SourceFieldIndex.
    private static List<int> ReadPreservedPivotFieldCollectionIndexes(XElement? fieldsElement, XNamespace workbookNs) =>
        fieldsElement?
            .Elements(workbookNs + "field")
            .Select(field => XlsxXmlAttributeReader.ReadIntAttribute(field, "x"))
            .Where(index => index is not null && index.Value != -2)
            .Select(index => index!.Value)
            .ToList()
        ?? [];

    // Sibling of ReadPreservedPivotFieldCollectionIndexes, for the preserved <pageFields> container.
    private static List<int> ReadPreservedPivotPageFieldIndexes(XElement? fieldsElement, XNamespace workbookNs) =>
        fieldsElement?
            .Elements(workbookNs + "pageField")
            .Select(field => XlsxXmlAttributeReader.ReadIntAttribute(field, "fld"))
            .Where(index => index is not null)
            .Select(index => index!.Value)
            .ToList()
        ?? [];

    // Rewrites, in place, ONLY what actually differs from the preserved XML: each affected <pivotField>'s
    // own axis attribute, plus a wholesale regeneration of the <rowFields>/<colFields>/<pageFields>
    // containers themselves (membership AND order both matter, so there is no cheaper in-place patch that
    // preserves byte-stability the way the item-filter/page-selection rewrites above do). Fields whose
    // SourceFieldIndex is beyond the preserved part's existing <pivotFields> range are left untouched --
    // that only happens for a field newly introduced to an axis that never had ANY field in the original
    // file, which needs the same full regeneration a brand-new pivot table does, not a patch.
    private static bool RewritePreservedPivotFieldAxes(
        XElement root,
        PivotTableModel pivot,
        PivotCacheModel? cache,
        PreservedPivotFieldMetadata fieldMetadata,
        XNamespace workbookNs)
    {
        var existingRowIndexes = ReadPreservedPivotFieldCollectionIndexes(root.Element(workbookNs + "rowFields"), workbookNs);
        var existingColumnIndexes = ReadPreservedPivotFieldCollectionIndexes(root.Element(workbookNs + "colFields"), workbookNs);
        var existingPageIndexes = ReadPreservedPivotPageFieldIndexes(root.Element(workbookNs + "pageFields"), workbookNs);

        if (existingRowIndexes.SequenceEqual(fieldMetadata.DesiredRowIndexes) &&
            existingColumnIndexes.SequenceEqual(fieldMetadata.DesiredColumnIndexes) &&
            existingPageIndexes.SequenceEqual(fieldMetadata.DesiredPageIndexes))
        {
            return false;
        }

        var pivotFieldsElement = root.Element(workbookNs + "pivotFields");
        if (pivotFieldsElement is not null)
        {
            var pivotFieldElements = pivotFieldsElement.Elements(workbookNs + "pivotField").ToList();
            for (var index = 0; index < pivotFieldElements.Count; index++)
            {
                fieldMetadata.AxisBySourceFieldIndex.TryGetValue(index, out var desiredAxis);

                var element = pivotFieldElements[index];
                if (string.Equals(element.Attribute("axis")?.Value, desiredAxis, StringComparison.Ordinal))
                    continue;

                if (desiredAxis is null)
                    element.Attribute("axis")?.Remove();
                else
                    element.SetAttributeValue("axis", desiredAxis);
            }
        }

        ReplacePreservedPivotFieldContainer(root, workbookNs, "rowFields", XlsxPivotTableWriter.ToPivotFieldCollectionXml("rowFields", pivot.RowFields, workbookNs));
        ReplacePreservedPivotFieldContainer(root, workbookNs, "colFields", XlsxPivotTableWriter.ToPivotFieldCollectionXml("colFields", pivot.ColumnFields, workbookNs));
        ReplacePreservedPivotFieldContainer(root, workbookNs, "pageFields", XlsxPivotTableWriter.ToPivotPageFieldsXml(pivot.PageFields, cache, workbookNs));

        return true;
    }

    // Canonical CT_pivotTableDefinition child order for the rowFields/colFields/pageFields containers and
    // everything that can legitimately follow them in a part this codebase writes or preserves -- used to
    // find the correct insertion point when a container needs to be newly added (or removed) because a
    // field moved onto (or off of) an axis that had no field on it at all in the original file.
    // R83-meta-1: pivotTableStyleInfo comes BEFORE filters (and the invented valueFilters/labelFilters/
    // pivotSorts elements), matching the real CT_pivotTableDefinition child sequence XlsxPivotTableWriter
    // itself emits (see the R82-io-pivot-layout-5-2 comment on ToPivotTableDefinitionXml) -- the old order
    // here had it backwards, which anchored a newly-inserted pageFields/rowFields/colFields container
    // AFTER pivotTableStyleInfo (near the very end of the element sequence) whenever the part already had
    // a native <filters> element, instead of near the front where it belongs.
    // R116-io-pivot-calcitem-part: "calculatedItems" removed -- it was never a real
    // CT_pivotTableDefinition child (CT_CalculatedItem's real home is CT_PivotCacheDefinition; see
    // XlsxPivotTableWriter.Cache.cs's ToPivotCacheCalculatedItemsXml). Listing it here only taught this
    // anchor search to treat a stale, schema-invalid leftover element (from a file an earlier, buggy
    // FreeX version saved) as a legitimate positional sibling of dataFields/pivotTableStyleInfo.
    private static readonly string[] PivotFieldContainerCanonicalOrder =
    [
        "rowFields", "colFields", "pageFields", "dataFields",
        "pivotTableStyleInfo", "valueFilters", "labelFilters", "filters", "pivotSorts", "extLst",
    ];

    private static void ReplacePreservedPivotFieldContainer(XElement root, XNamespace workbookNs, string elementName, XElement? newElement)
    {
        var existing = root.Element(workbookNs + elementName);
        if (newElement is null)
        {
            existing?.Remove();
            return;
        }

        if (existing is not null)
        {
            existing.ReplaceWith(newElement);
            return;
        }

        var startIndex = Array.IndexOf(PivotFieldContainerCanonicalOrder, elementName) + 1;
        XElement? anchor = null;
        for (var i = startIndex; i < PivotFieldContainerCanonicalOrder.Length; i++)
        {
            anchor = root.Element(workbookNs + PivotFieldContainerCanonicalOrder[i]);
            if (anchor is not null)
                break;
        }

        if (anchor is not null)
            anchor.AddBeforeSelf(newElement);
        else
            root.Add(newElement);
    }

    /// <summary>
    /// R117-io-pivotcache-sharedItems-growth: appends a native <c>&lt;s&gt;</c>/<c>&lt;n&gt;</c>/
    /// <c>&lt;d&gt;</c>/<c>&lt;b&gt;</c> element to a preserved pivotCacheDefinition part's
    /// <c>&lt;sharedItems&gt;</c> for every index in <see cref="PivotCacheFieldModel.SharedItems"/> that
    /// the preserved XML does not yet represent, matched purely by ELEMENT COUNT/POSITION (the same
    /// append-only, index-stable contract <see cref="PivotCacheFieldFactory.MergeFromSourceData"/>
    /// already guarantees the in-memory list itself never renumbers). Only APPENDS: an untouched field
    /// (no growth since last save) leaves the preserved XML byte-identical, and no existing element's
    /// value/position is ever modified. Deliberately does not touch the <c>&lt;sharedItems&gt;</c>
    /// element's own summary attributes (containsString/minValue/maxValue/etc.) -- those stay exactly as
    /// preserved; a genuinely new value can make them slightly stale until the next full rebuild, a
    /// narrower and safer scope than also renormalizing header attributes on every incidental save.
    /// </summary>
    /// <summary>
    /// An insert or delete inside a pivot's source moves its range (RowColumnShiftHelpers shifts
    /// <see cref="PivotCacheModel.SourceReference"/>); Excel writes the moved range into the cache's
    /// worksheetSource even before the pivot is refreshed. Only a plain sheet range is rewritten: a
    /// named source (a table or defined name) follows its name.
    /// </summary>
    private static bool RewritePreservedCacheSourceReference(XElement root, PivotCacheModel cache, XNamespace workbookNs)
    {
        var cacheSource = root.Element(workbookNs + "cacheSource");
        if (cacheSource?.Element(workbookNs + "worksheetSource") is not { } worksheetSource ||
            worksheetSource.Attribute("name") is not null ||
            worksheetSource.Attribute("ref") is not { } reference ||
            string.IsNullOrWhiteSpace(cache.SourceReference) ||
            cache.SourceReference.Contains('!', StringComparison.Ordinal) ||
            !string.Equals(worksheetSource.Attribute("sheet")?.Value, cache.SourceSheetName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(reference.Value, cache.SourceReference, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        reference.Value = cache.SourceReference;
        return true;
    }

    private static void RewritePivotCacheSharedItems(Stream packageStream, Workbook workbook)
    {
        if (workbook.PivotCaches.Count == 0)
            return;

        XNamespace workbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);

        foreach (var cache in workbook.PivotCaches)
        {
            if (string.IsNullOrWhiteSpace(cache.PackagePart))
                continue;

            var cachePath = XlsxPackagePath.NormalizePackagePath(cache.PackagePart);
            var entry = archive.GetEntry(cachePath);
            if (entry is null)
                continue;

            var cacheXml = XlsxPackageXmlEditor.LoadXml(entry);
            var root = cacheXml.Root;
            if (root is null || root.Name != workbookNs + "pivotCacheDefinition")
                continue;

            var cacheFieldElements = root
                .Element(workbookNs + "cacheFields")?
                .Elements(workbookNs + "cacheField")
                .ToList();
            if (cacheFieldElements is null)
                continue;

            var changed = RewritePreservedCacheSourceReference(root, cache, workbookNs);
            for (var index = 0; index < cacheFieldElements.Count && index < cache.Fields.Count; index++)
            {
                var fieldElement = cacheFieldElements[index];
                var field = cache.Fields[index];
                if (!string.Equals(fieldElement.Attribute("name")?.Value, field.Name, StringComparison.Ordinal))
                    continue; // Positions drifted from the model (a column was inserted/removed some
                              // other way) -- safer to leave this field's preserved XML untouched than
                              // guess which model field it corresponds to.

                if (field.SharedItems is not { Count: > 0 } sharedItems)
                    continue;

                var sharedItemsElement = fieldElement.Element(workbookNs + "sharedItems");
                if (sharedItemsElement is null)
                    continue;

                var existingCount = sharedItemsElement
                    .Elements()
                    .Count(element => element.Name == workbookNs + "s" ||
                                       element.Name == workbookNs + "n" ||
                                       element.Name == workbookNs + "d" ||
                                       element.Name == workbookNs + "b" ||
                                       element.Name == workbookNs + "m");
                if (existingCount >= sharedItems.Count)
                    continue;

                var kinds = field.SharedItemKinds;
                for (var itemIndex = existingCount; itemIndex < sharedItems.Count; itemIndex++)
                {
                    var kind = kinds is not null && itemIndex < kinds.Count ? kinds[itemIndex] : InferSharedItemKind(field);
                    sharedItemsElement.Add(new XElement(workbookNs + kind.ToString(), new XAttribute("v", sharedItems[itemIndex])));
                    changed = true;
                }

                // The count attribute must match the items written; a stale count="3" over four items
                // is a cache Excel has to repair.
                if (sharedItemsElement.Attribute("count") is not null)
                    sharedItemsElement.SetAttributeValue("count", sharedItems.Count.ToString(CultureInfo.InvariantCulture));
            }

            // After a refresh, the preserved records are the data as it was when the file was opened, so
            // a pivot refreshed over an added row would save a cache without that row. Write the live
            // records (values inline, so they don't depend on sharedItems order) and their count.
            if (cache.RefreshedSinceLoad &&
                RewritePreservedPivotCacheRecords(archive, cachePath, cache, workbook, root, workbookNs))
            {
                changed = true;
            }

            if (changed)
                XlsxPackageXmlEditor.ReplaceXml(archive, cachePath, cacheXml);
        }
    }

    private static bool RewritePreservedPivotCacheRecords(
        ZipArchive archive,
        string cachePath,
        PivotCacheModel cache,
        Workbook workbook,
        XElement cacheRoot,
        XNamespace workbookNs)
    {
        if (cache.SourceType is not (PivotCacheSourceType.Table or PivotCacheSourceType.WorksheetRange) ||
            !string.IsNullOrEmpty(cache.RawRecordsXml) ||
            cache.Fields.Any(field => !field.IsDatabaseField) ||
            cacheRoot.Attribute("saveData") is { Value: "0" or "false" })
        {
            return false;
        }

        var relsEntry = archive.GetEntry(XlsxPackagePath.GetRelationshipPartPath(cachePath));
        if (relsEntry is null)
            return false;

        XNamespace packageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        var recordsRelationship = XlsxPackageXmlEditor.LoadXml(relsEntry).Root?
            .Elements(packageRelNs + "Relationship")
            .FirstOrDefault(relationship =>
                string.Equals(
                    relationship.Attribute("Type")?.Value,
                    "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotCacheRecords",
                    StringComparison.OrdinalIgnoreCase) &&
                relationship.Attribute("TargetMode") is null);
        var target = recordsRelationship?.Attribute("Target")?.Value;
        if (string.IsNullOrWhiteSpace(target))
            return false;

        var recordsPath = XlsxPackagePath.ResolveRelationshipTarget(cachePath, target);
        if (archive.GetEntry(recordsPath) is null)
            return false;

        var (records, recordCount) = XlsxPivotTableWriter.ToPivotCacheRecordsXml(cache, workbook, workbookNs);
        if (recordCount == 0)
            return false;

        XlsxPackageXmlEditor.ReplaceXml(archive, recordsPath, records);
        cacheRoot.SetAttributeValue("recordCount", recordCount.ToString(CultureInfo.InvariantCulture));
        return true;
    }

    // Falls back to inferring a shared item's native element name from the field's type flags when
    // SharedItemKinds wasn't recorded for it (e.g. a field built without per-item kind tracking) --
    // mirrors PivotCacheFieldFactory.BuildFromSourceData's own type-detection precedence.
    private static char InferSharedItemKind(PivotCacheFieldModel field) =>
        field.ContainsDate ? 'd' : field.ContainsNumber ? 'n' : 's';

    // OOXML CT_pivotTableDefinition spells grand-total visibility as rowGrandTotals/colGrandTotals, both
    // defaulting to true when omitted (mirrors XlsxPivotTableReader.cs's ReadGrandTotal).
    // Captions renamed in FreeX (by typing over them, or in PivotTable Options) go back into a part
    // read from a file; a caption back at its default drops the attribute, as Excel writes it.
    private static bool RewritePreservedPivotCaptions(XElement root, PivotTableModel pivot)
    {
        var changed = SetPreservedOptionalAttribute(root, "grandTotalCaption", NullIfBlank(pivot.GrandTotalCaption));
        changed |= SetPreservedOptionalAttribute(root, "rowHeaderCaption", NullIfBlank(pivot.RowHeaderCaption));
        changed |= SetPreservedOptionalAttribute(root, "colHeaderCaption", NullIfBlank(pivot.ColumnHeaderCaption));
        return changed;

        static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static bool RewritePreservedPivotGrandTotals(XElement root, PivotTableModel pivot)
    {
        // rowGrandTotals is the bottom Grand Total row, colGrandTotals the right-hand column (see XlsxPivotTableWriter).
        var changed = SetPreservedBoolAttribute(root, "rowGrandTotals", pivot.ShowColumnGrandTotals, defaultValue: true);
        changed |= SetPreservedBoolAttribute(root, "colGrandTotals", pivot.ShowRowGrandTotals, defaultValue: true);
        return changed;
    }

    // OOXML CT_pivotTableDefinition's compact/compactData default to true, outline/outlineData default to
    // false, when omitted (see XlsxPivotTableWriter.Converters.cs's PivotReportLayoutAttributes, which this
    // reuses for a fresh save). gridDropZones is Excel's separate "Classic PivotTable Layout" checkbox
    // (driven by ShowClassicLayout, not ReportLayout) and is intentionally left untouched here.
    private static readonly Dictionary<string, bool> PivotReportLayoutRootAttributeDefaults = new(StringComparer.Ordinal)
    {
        ["compact"] = true,
        ["compactData"] = true,
        ["outline"] = false,
        ["outlineData"] = false,
    };

    private static bool RewritePreservedPivotReportLayout(XElement root, PivotTableModel pivot, XNamespace workbookNs)
    {
        var rootChanged = false;
        foreach (var attribute in XlsxPivotTableWriter.PivotReportLayoutAttributes(pivot.ReportLayout))
        {
            var name = attribute.Name.LocalName;
            if (!PivotReportLayoutRootAttributeDefaults.TryGetValue(name, out var defaultValue))
                continue; // gridDropZones: not part of ReportLayout, left untouched.

            if (SetPreservedBoolAttribute(root, name, attribute.Value == "1", defaultValue))
                rootChanged = true;
        }

        // The table-wide report layout is unchanged from what the preserved part already encodes -- leave
        // any existing per-field compact/outline settings (which may be genuinely distinct per field, e.g.
        // set via a real Excel per-field Layout dialog) untouched rather than risk normalizing them away on
        // every save that merely happens to touch this pivot table for an unrelated reason.
        if (!rootChanged)
            return false;

        // R52-io-pivot-layout-3-4: CT_PivotField's OWN compact/outline attributes are what a real Excel
        // client actually renders -- the root attributes above are only the defaults Excel seeds onto
        // newly-added fields, not a live override of an existing field's own attributes. The table-wide
        // report layout genuinely changed, so mirror what clicking Excel's PivotTable Layout ribbon command
        // does: re-apply the newly-chosen form to EVERY existing row/column axis field, not just the
        // table-level defaults future fields will inherit.
        var pivotFieldsElement = root.Element(workbookNs + "pivotFields");
        if (pivotFieldsElement is not null)
        {
            foreach (var fieldElement in pivotFieldsElement.Elements(workbookNs + "pivotField"))
            {
                if (fieldElement.Attribute("axis")?.Value is not ("axisRow" or "axisCol"))
                    continue;

                SetPreservedBoolAttribute(fieldElement, "compact", pivot.ReportLayout == PivotReportLayout.Compact, defaultValue: true);
                SetPreservedBoolAttribute(fieldElement, "outline", pivot.ReportLayout != PivotReportLayout.Tabular, defaultValue: false);
            }
        }

        return true;
    }

    // Sets a boolean attribute to its OOXML "1"/"0" wire form, but ONLY when the attribute's CURRENT
    // effective value (an absent attribute takes on <paramref name="defaultValue"/> per schema) actually
    // differs from the desired value -- keeps an untouched pivot's preserved definition byte-stable rather
    // than adding a redundant explicit attribute every save.
    private static bool SetPreservedBoolAttribute(XElement element, string name, bool value, bool defaultValue)
    {
        var existing = element.Attribute(name)?.Value;
        var effective = existing is null
            ? defaultValue
            : existing == "1" || string.Equals(existing, "true", StringComparison.OrdinalIgnoreCase);
        if (effective == value)
            return false;

        element.SetAttributeValue(name, value ? "1" : "0");
        return true;
    }

    // R75-io-pivottable-layout-4-1: rewrites each preserved <dataField>'s summary function (subtotal),
    // number format (numFmtId, remapped through the same numberFormatIdMap a fresh save applies), and
    // showDataAs from the corresponding PivotDataFieldModel. Matched purely by position -- the same order
    // XlsxPivotTableWriter.ToPivotDataFieldsXml emits them in and XlsxPivotTableReader.Fields.cs's
    // ReadPivotDataFields reads them back in.
    private static bool RewritePreservedPivotDataFieldSummaries(
        XElement root,
        PivotTableModel pivot,
        PivotCacheModel? cache,
        XNamespace workbookNs,
        PivotNumberFormatIdMap numberFormatIdMap)
    {
        var dataFieldsElement = root.Element(workbookNs + "dataFields");
        var pivotFieldsElement = root.Element(workbookNs + "pivotFields");
        if (dataFieldsElement is null || pivot.DataFields.Count == 0)
            return false;

        var dataFieldElements = dataFieldsElement.Elements(workbookNs + "dataField").ToList();
        var changed = false;
        for (var index = 0; index < dataFieldElements.Count && index < pivot.DataFields.Count; index++)
        {
            var model = pivot.DataFields[index];
            var element = dataFieldElements[index];

            if (!string.IsNullOrWhiteSpace(model.Name) &&
                !string.Equals(element.Attribute("name")?.Value, model.Name, StringComparison.Ordinal))
            {
                element.SetAttributeValue("name", model.Name);
                changed = true;
            }

            var desiredSubtotal = string.IsNullOrWhiteSpace(model.SummaryFunction) ? "sum" : model.SummaryFunction;
            if (SetPreservedStringAttribute(element, "subtotal", desiredSubtotal, defaultValue: "sum"))
                changed = true;

            var desiredShowDataAs = XlsxPivotTableWriter.ToPivotShowDataAsAttributeText(model.ShowValuesAs);
            if (SetPreservedOptionalAttribute(element, "showDataAs", desiredShowDataAs))
                changed = true;
            if (SetPreservedX14PivotShowAs(element, workbookNs, XlsxPivotTableWriter.ToX14PivotShowAsText(model.ShowValuesAs)))
                changed = true;
            if (SetPreservedOptionalAttribute(
                    element,
                    "baseField",
                    XlsxPivotTableWriter.ToPivotBaseFieldAttribute(model)?.Value))
                changed = true;

            // baseItem is an index into the base field's items. Leave the file's index alone while it
            // still names the model's base item; rewrite it only when the base item was changed.
            var existingBaseItem = XlsxPivotBaseItem.FromAttributeText(
                element.Attribute("baseItem")?.Value,
                model.ShowValuesAs,
                model.BaseFieldIndex,
                pivotFieldsElement,
                workbookNs,
                cache);
            // When the new name has no index FreeX can be sure of, the file's index stays.
            if (!string.Equals(existingBaseItem?.Trim(), model.BaseItem?.Trim(), StringComparison.Ordinal) &&
                (string.IsNullOrWhiteSpace(model.BaseItem)
                    ? element.Attribute("baseItem") is { } staleBaseItem && RemoveAttribute(staleBaseItem)
                    : XlsxPivotBaseItem.ToAttributeText(model, cache, pivotFieldsElement, workbookNs) is { } baseItemText &&
                      SetPreservedOptionalAttribute(element, "baseItem", baseItemText)))
            {
                changed = true;
            }

            string? desiredNumFmtId = null;
            if (model.NumberFormatId is { } numberFormatId)
            {
                // R118-io-numfmt-pivot-sentinel-collision: resolve by (id, code), not id alone -- see
                // XlsxPivotTableWriter.ToPivotNumberFormatAttribute for why a plain id lookup silently
                // collapses two differently-formatted data fields onto the same final numFmtId.
                var mappedId = numberFormatIdMap.ResolveDataFieldNumberFormatId(numberFormatId, model.NumberFormatCode);
                desiredNumFmtId = mappedId.ToString(CultureInfo.InvariantCulture);
            }

            if (SetPreservedOptionalAttribute(element, "numFmtId", desiredNumFmtId))
                changed = true;
        }

        return changed;
    }

    // Keeps a preserved <dataField>'s x14 extension (<x14:dataField pivotShowAs="..."/>) in step with the
    // model: Excel stores % of Parent / % Running Total In / Rank there, never in showDataAs. Other x14
    // dataField attributes (sourceField, uniqueName) and unrelated ext blocks are left alone.
    private static bool SetPreservedX14PivotShowAs(XElement dataField, XNamespace workbookNs, string? pivotShowAs)
    {
        var ext = dataField.Element(workbookNs + "extLst")?
            .Elements(workbookNs + "ext")
            .FirstOrDefault(candidate => string.Equals(
                candidate.Attribute("uri")?.Value,
                XlsxPivotTableWriter.X14DataFieldExtensionUri,
                StringComparison.OrdinalIgnoreCase));
        var x14DataField = ext?.Element(XlsxPivotTableWriter.X14Namespace + "dataField");
        var existing = x14DataField?.Attribute("pivotShowAs")?.Value;
        if (string.Equals(existing, pivotShowAs, StringComparison.Ordinal))
            return false;

        if (pivotShowAs is null)
        {
            x14DataField!.Attribute("pivotShowAs")!.Remove();
            if (!x14DataField.HasAttributes && !x14DataField.HasElements)
            {
                ext!.Remove();
                var extLst = dataField.Element(workbookNs + "extLst");
                if (extLst is not null && !extLst.HasElements)
                    extLst.Remove();
            }

            return true;
        }

        if (x14DataField is null)
        {
            var extension = XlsxPivotTableWriter.ToX14DataFieldExtension(
                pivotShowAs switch
                {
                    "percentOfParent" => PivotShowValuesAs.PercentOfParentTotal,
                    "percentOfParentRow" => PivotShowValuesAs.PercentOfParentRowTotal,
                    "percentOfParentCol" => PivotShowValuesAs.PercentOfParentColumnTotal,
                    "percentOfRunningTotal" => PivotShowValuesAs.PercentOfRunningTotalIn,
                    "rankAscending" => PivotShowValuesAs.RankSmallest,
                    _ => PivotShowValuesAs.RankLargest
                },
                workbookNs)!;
            if (dataField.Element(workbookNs + "extLst") is { } existingExtLst)
                existingExtLst.Add(extension.Elements());
            else
                dataField.Add(extension);
            return true;
        }

        x14DataField.SetAttributeValue("pivotShowAs", pivotShowAs);
        return true;
    }

    // Sets attributeName to value when non-null, or removes it when null; returns true only when the XML
    // actually changed. Mirrors XlsxSlicerTimelineStateRewriter.cs's SetOptionalAttribute.
    private static bool RemoveAttribute(XAttribute attribute)
    {
        attribute.Remove();
        return true;
    }

    private static bool SetPreservedOptionalAttribute(XElement element, string attributeName, string? value)
    {
        var attribute = element.Attribute(attributeName);
        if (value is null)
        {
            if (attribute is null)
                return false;
            attribute.Remove();
            return true;
        }

        if (attribute is not null && string.Equals(attribute.Value, value, StringComparison.Ordinal))
            return false;

        element.SetAttributeValue(attributeName, value);
        return true;
    }

    // Like SetPreservedOptionalAttribute, but for a required-with-schema-default string attribute (e.g.
    // CT_DataField's "subtotal", schema default "sum"): an absent attribute is treated as already carrying
    // defaultValue, so writing exactly the default leaves an untouched part's omitted attribute omitted.
    private static bool SetPreservedStringAttribute(XElement element, string attributeName, string value, string defaultValue)
    {
        var existing = element.Attribute(attributeName)?.Value ?? defaultValue;
        if (string.Equals(existing, value, StringComparison.Ordinal))
            return false;

        element.SetAttributeValue(attributeName, value);
        return true;
    }

    // Rewrites each preserved <pageFields>/<pageField>'s item/name selection from the corresponding
    // PivotFieldModel.SelectedItem. Field matching is by @fld (source field index); a pageField with no
    // corresponding model entry (e.g. removed from the Filters axis) is left untouched -- axis
    // reassignment is out of scope for this patch-style rewrite.
    private static bool RewritePreservedPivotPageFieldSelections(
        XElement pivotTableDefinitionRoot,
        PivotCacheModel? cache,
        PreservedPivotFieldMetadata fieldMetadata,
        XNamespace workbookNs)
    {
        var pageFieldsElement = pivotTableDefinitionRoot.Element(workbookNs + "pageFields");
        if (pageFieldsElement is null)
            return false;

        var changed = false;
        foreach (var pageFieldElement in pageFieldsElement.Elements(workbookNs + "pageField"))
        {
            var fieldIndex = XlsxXmlAttributeReader.ReadIntAttribute(pageFieldElement, "fld");
            if (fieldIndex is null)
                continue;

            if (!fieldMetadata.PageFieldBySourceFieldIndex.TryGetValue(fieldIndex.Value, out var model))
                continue;

            if (RewritePreservedPageFieldSelection(pageFieldElement, model, cache))
                changed = true;
        }

        return changed;
    }

    private static bool RewritePreservedPageFieldSelection(
        XElement pageFieldElement,
        PivotFieldModel model,
        PivotCacheModel? cache)
    {
        var existingItem = pageFieldElement.Attribute("item")?.Value;
        var existingName = pageFieldElement.Attribute("name")?.Value;
        var ns = pageFieldElement.Name.Namespace;
        var pivotFieldElement = XlsxXmlAttributeReader.ReadIntAttribute(pageFieldElement, "fld") is { } fld
            ? pageFieldElement.Parent?.Parent?.Element(ns + "pivotFields")?.Elements(ns + "pivotField").ElementAtOrDefault(fld)
            : null;

        // Excel's "Select Multiple Items": the checked items are the unhidden ones and pageField@item is off.
        var multi = XlsxPivotTableWriter.IsMultiItemPageField(model);
        var flagChanged = false;
        if (pivotFieldElement?.Attribute("axis")?.Value == "axisPage" &&
            XlsxXmlAttributeReader.ReadBoolAttribute(pivotFieldElement, "multipleItemSelectionAllowed") != multi)
        {
            if (multi)
                pivotFieldElement.SetAttributeValue("multipleItemSelectionAllowed", "1");
            else
                pivotFieldElement.Attribute("multipleItemSelectionAllowed")?.Remove();
            flagChanged = true;
        }

        if (multi)
        {
            if (existingItem is null && existingName is null)
                return flagChanged;

            pageFieldElement.Attribute("item")?.Remove();
            pageFieldElement.Attribute("name")?.Remove();
            return true;
        }

        if (string.IsNullOrWhiteSpace(model.SelectedItem) && model.SelectedItems is { Count: 1 } onlyItem)
            model = model with { SelectedItem = onlyItem[0] };

        if (string.IsNullOrWhiteSpace(model.SelectedItem))
        {
            if (existingItem is null && existingName is null)
                return flagChanged;

            pageFieldElement.Attribute("item")?.Remove();
            pageFieldElement.Attribute("name")?.Remove();
            return true;
        }

        var resolvedIndex = ResolvePreservedPageFieldItemIndex(model, cache);
        if (resolvedIndex is { } index)
        {
            // pageField@item indexes the pivotField's <items> list, which Excel orders by the field's sort.
            index = ResolvePreservedPivotItemPosition(pivotFieldElement, model, cache, index) ?? index;
            var desiredItem = index.ToString(CultureInfo.InvariantCulture);
            if (existingItem == desiredItem && existingName is null)
                return flagChanged;

            pageFieldElement.SetAttributeValue("item", desiredItem);
            pageFieldElement.Attribute("name")?.Remove();
            return true;
        }

        if (existingName == model.SelectedItem && existingItem is null)
            return flagChanged;

        pageFieldElement.SetAttributeValue("name", model.SelectedItem);
        pageFieldElement.Attribute("item")?.Remove();
        return true;
    }

    // Maps a materialized shared-item index to its position in the pivotField's <items> list (by @x, across
    // any dropped <m/> blank items). Null when the list can't be mapped, in which case the caller keeps the
    // shared index (the shape FreeX's own writer produces, where both orders agree).
    private static int? ResolvePreservedPivotItemPosition(
        XElement? pivotFieldElement,
        PivotFieldModel model,
        PivotCacheModel? cache,
        int materializedIndex)
    {
        if (pivotFieldElement is null || cache is null ||
            model.SourceFieldIndex < 0 || model.SourceFieldIndex >= cache.Fields.Count ||
            cache.Fields[model.SourceFieldIndex].SharedItems is not { Count: > 0 } sharedItems)
        {
            return null;
        }

        var ns = pivotFieldElement.Name.Namespace;
        var itemElements = pivotFieldElement.Element(ns + "items")?.Elements(ns + "item").ToList();
        if (itemElements is not { Count: > 0 })
            return null;

        var rawToMaterialized = ResolvePreservedRawToMaterializedIndexMap(
            itemElements, cache.Fields[model.SourceFieldIndex].SharedItemCount, sharedItems.Count);
        if (rawToMaterialized is null)
            return null;

        for (var position = 0; position < itemElements.Count; position++)
        {
            if (XlsxXmlAttributeReader.ReadIntAttribute(itemElements[position], "x") is { } raw &&
                rawToMaterialized.TryGetValue(raw, out var materialized) &&
                materialized == materializedIndex)
            {
                return position;
            }
        }

        return null;
    }

    // Mirrors XlsxPivotTableWriter's ResolvePivotPageFieldSelectedItemIndex: resolves the model's
    // selected item TEXT to its position in the pivot cache field's materialized SharedItems list, so
    // the native @item index attribute (Excel's preferred form) can be written instead of @name.
    private static int? ResolvePreservedPageFieldItemIndex(PivotFieldModel field, PivotCacheModel? cache)
    {
        if (string.IsNullOrWhiteSpace(field.SelectedItem) ||
            cache is null ||
            field.SourceFieldIndex < 0 ||
            field.SourceFieldIndex >= cache.Fields.Count ||
            cache.Fields[field.SourceFieldIndex].SharedItems is not { Count: > 0 } sharedItems)
        {
            return null;
        }

        for (var index = 0; index < sharedItems.Count; index++)
        {
            if (string.Equals(sharedItems[index], field.SelectedItem, StringComparison.Ordinal))
                return index;
        }

        return null;
    }

    // Rewrites each preserved <pivotField>'s <items><item hidden="..."/></items> flags from the
    // corresponding PivotFieldModel.SelectedItems (the manual item-filter's visible-item list), for any
    // row/column/page field the model records an explicit selection for. A field with SelectedItems ==
    // null has no explicit selection recorded (the user never touched its item filter) and is left
    // completely untouched, preserving whatever the source file originally carried.
    private static bool RewritePreservedPivotFieldItemFilters(
        XElement pivotTableDefinitionRoot,
        PivotCacheModel? cache,
        PreservedPivotFieldMetadata fieldMetadata,
        XNamespace workbookNs)
    {
        if (cache is null)
            return false;

        var pivotFieldsElement = pivotTableDefinitionRoot.Element(workbookNs + "pivotFields");
        if (pivotFieldsElement is null)
            return false;

        var pivotFieldElements = pivotFieldsElement.Elements(workbookNs + "pivotField").ToList();
        var changed = false;
        for (var fieldIndex = 0; fieldIndex < pivotFieldElements.Count && fieldIndex < cache.Fields.Count; fieldIndex++)
        {
            if (!fieldMetadata.FieldBySourceFieldIndex.TryGetValue(fieldIndex, out var model) ||
                model.SelectedItems is not { } selectedItems)
                continue;

            var cacheField = cache.Fields[fieldIndex];
            if (cacheField.SharedItems is not { Count: > 0 } sharedItems)
                continue;

            // A grouped field's items index its group labels, not its shared items.
            if (cacheField.Grouping != PivotFieldGrouping.None || cacheField.IsGroupingField)
                continue;

            // A single report-filter pick (no "Select Multiple Items") hides nothing: pageField@item selects it.
            if (pivotFieldElements[fieldIndex].Attribute("axis")?.Value == "axisPage" &&
                fieldMetadata.PageFieldBySourceFieldIndex.TryGetValue(fieldIndex, out var pageModel) &&
                !XlsxPivotTableWriter.IsMultiItemPageField(pageModel))
            {
                selectedItems = sharedItems;
            }

            var itemsElement = pivotFieldElements[fieldIndex].Element(workbookNs + "items");
            if (itemsElement is null)
                continue;

            var itemElements = itemsElement.Elements(workbookNs + "item").ToList();
            var rawToMaterialized = ResolvePreservedRawToMaterializedIndexMap(
                itemElements, cacheField.SharedItemCount, sharedItems.Count);
            if (rawToMaterialized is null)
                continue;

            var selectedSet = new HashSet<string>(selectedItems, StringComparer.Ordinal);
            foreach (var itemElement in itemElements)
            {
                var rawIndex = XlsxXmlAttributeReader.ReadIntAttribute(itemElement, "x");
                if (rawIndex is null || !rawToMaterialized.TryGetValue(rawIndex.Value, out var materializedIndex))
                    continue;

                var value = sharedItems[materializedIndex];
                var shouldBeHidden = !selectedSet.Contains(value);
                var isHidden = XlsxXmlAttributeReader.ReadPivotItemHidden(itemElement);
                if (shouldBeHidden == isHidden && itemElement.Attribute("hidden") is null)
                    continue;

                // ECMA-376 CT_Item's hidden flag is "h"; drop the non-schema "hidden" older FreeX builds wrote.
                itemElement.Attribute("hidden")?.Remove();
                if (shouldBeHidden)
                    itemElement.SetAttributeValue("h", "1");
                else
                    itemElement.Attribute("h")?.Remove();
                changed = true;
            }
        }

        return changed;
    }

    private static bool RewritePreservedPivotFieldItemExpansion(
        XElement pivotTableDefinitionRoot,
        PivotCacheModel? cache,
        PreservedPivotFieldMetadata fieldMetadata,
        XNamespace workbookNs)
    {
        var pivotFieldsElement = pivotTableDefinitionRoot.Element(workbookNs + "pivotFields");
        if (pivotFieldsElement is null)
            return false;

        var pivotFieldElements = pivotFieldsElement.Elements(workbookNs + "pivotField").ToList();
        var changed = false;
        for (var fieldIndex = 0; fieldIndex < pivotFieldElements.Count; fieldIndex++)
        {
            if (!fieldMetadata.FieldBySourceFieldIndex.TryGetValue(fieldIndex, out var model))
                continue;

            var states = model.ItemStates ?? [];
            var stateByIndex = states
                .Where(state => state.ItemIndex >= 0)
                .GroupBy(state => state.ItemIndex)
                .ToDictionary(group => group.Key, group => group.Last());
            changed |= ListItemsForRenamedField(pivotFieldElements[fieldIndex], states, cache, fieldIndex, workbookNs);
            var items = pivotFieldElements[fieldIndex]
                .Element(workbookNs + "items")?
                .Elements(workbookNs + "item") ?? [];
            foreach (var item in items)
            {
                var rawIndex = XlsxXmlAttributeReader.ReadIntAttribute(item, "x");
                if (rawIndex is not { } index)
                    continue;

                // An item renamed in FreeX (or renamed back) carries its new name as n.
                stateByIndex.TryGetValue(index, out var itemState);
                changed |= SetPreservedOptionalAttribute(
                    item, "n", string.IsNullOrEmpty(itemState?.Caption) ? null : itemState.Caption);
                if (itemState is not { } state)
                    continue;

                changed |= RewriteOptionalBoolAttribute(item, "d", state.Expanded);
                changed |= RewriteOptionalBoolAttribute(item, "sd", state.HideDetails);
            }
        }

        return changed;
    }

    // A field saved with only its default item (as FreeX writes a field nothing was set on) has no
    // item for a new name to go on: list the cache's items first, as Excel lists them.
    private static bool ListItemsForRenamedField(
        XElement pivotField,
        IReadOnlyList<PivotFieldItemState> states,
        PivotCacheModel? cache,
        int fieldIndex,
        XNamespace workbookNs)
    {
        if (!states.Any(state => !string.IsNullOrEmpty(state.Caption)) ||
            cache is null || fieldIndex >= cache.Fields.Count ||
            cache.Fields[fieldIndex].SharedItems is not { Count: > 0 } sharedItems)
        {
            return false;
        }

        var itemsElement = pivotField.Element(workbookNs + "items");
        if (itemsElement?.Elements(workbookNs + "item").Any(item => item.Attribute("x") is not null) == true)
            return false;

        var items = new List<XElement>(sharedItems.Count + 1);
        for (var index = 0; index < sharedItems.Count; index++)
            items.Add(new XElement(workbookNs + "item", new XAttribute("x", index.ToString(CultureInfo.InvariantCulture))));
        items.Add(new XElement(workbookNs + "item", new XAttribute("t", "default")));
        var listed = new XElement(
            workbookNs + "items",
            new XAttribute("count", items.Count.ToString(CultureInfo.InvariantCulture)),
            items);
        if (itemsElement is null)
            pivotField.AddFirst(listed);
        else
            itemsElement.ReplaceWith(listed);
        return true;
    }

    private static bool RewriteOptionalBoolAttribute(XElement element, string name, bool? value)
    {
        var attribute = element.Attribute(name);
        if (value is null)
        {
            if (attribute is null)
                return false;
            attribute.Remove();
            return true;
        }

        if (attribute is not null)
        {
            var current = attribute.Value is "1" || string.Equals(attribute.Value, "true", StringComparison.OrdinalIgnoreCase);
            if (current == value.Value)
                return false;
        }

        var text = value.Value ? "1" : "0";
        element.SetAttributeValue(name, text);
        return true;
    }

    // Maps each raw OOXML shared-item index (the pivotField item's own "x" attribute, which includes any
    // dropped <m/> blank entries) to its materialized FreeX.Core.Model SharedItems index. When the
    // field's declared sharedItems count matches (or there is none), the mapping is the identity.
    // Otherwise reconstructs it purely from the preserved <items> list's own "m" (missing) flags --
    // mirroring XlsxPivotTableReader.Fields.cs's TryResolveHiddenIndexesAcrossMissingSharedItems -- and
    // returns null (decline to rewrite this field at all) when that reconstruction is ambiguous.
    private static Dictionary<int, int>? ResolvePreservedRawToMaterializedIndexMap(
        List<XElement> itemElements,
        int? declaredCount,
        int materializedCount)
    {
        if (declaredCount is not { } declared || declared <= materializedCount)
        {
            var identity = new Dictionary<int, int>();
            for (var index = 0; index < materializedCount; index++)
                identity[index] = index;
            return identity;
        }

        var seenRawIndexes = new HashSet<int>();
        var realRawIndexes = new List<int>();
        var missingRawIndexCount = 0;
        foreach (var itemElement in itemElements)
        {
            var rawIndex = XlsxXmlAttributeReader.ReadIntAttribute(itemElement, "x");
            if (rawIndex is not { } index)
                continue;

            if (index < 0 || index >= declared || !seenRawIndexes.Add(index))
                return null;

            if (XlsxXmlAttributeReader.ReadBoolAttribute(itemElement, "m"))
                missingRawIndexCount++;
            else
                realRawIndexes.Add(index);
        }

        if (seenRawIndexes.Count != declared ||
            realRawIndexes.Count != materializedCount ||
            missingRawIndexCount != declared - materializedCount)
        {
            return null;
        }

        realRawIndexes.Sort();
        var map = new Dictionary<int, int>(realRawIndexes.Count);
        for (var rank = 0; rank < realRawIndexes.Count; rank++)
            map[realRawIndexes[rank]] = rank;

        return map;
    }

    // R54-io-pivot-filter-3-1: value/label/top-N pivot filter edits (add/change/clear) made to the
    // loaded PivotTableModel after Load() were silently dropped on save, because nothing on this
    // preserved-part path ever wrote pivot.ValueFilters/LabelFilters back -- XlsxPivotTableWriter.Save
    // (the only code that emits <valueFilters>/native <filters> XML) is gated behind
    // !hasSourcePackage and never runs here. Rewrite the preserved part's filter state from the model,
    // but ONLY when it actually differs from what is currently encoded there (decoded via the same
    // native-token/invented-token mappings XlsxPivotTableReader uses) -- this keeps a file the user never
    // touched byte-stable, rather than unconditionally converting a perfectly valid, Excel-authored
    // native <filters> element into FreeX's own non-schema <valueFilters>/<labelFilters> elements on
    // every single save.
    // R83-order-guard-invented-sweep-1: mirrors XlsxPivotTableWriter's own fresh-part fix
    // (R82-io-pivot-layout-5-2) -- only AboveAverage/BelowAverage value filters (which have no real
    // ST_PivotFilterType token, see XlsxPivotFilterKindCodec.EncodeValue) still go through the invented
    // <valueFilters> shape; every other value-filter kind, plus every label-filter kind, now goes
    // through the real CT_PivotFilters <filters> shape via ToPivotFiltersXml instead of the invented
    // <labelFilters> element, which is never written by this path any more.
    private static bool RewritePreservedPivotValueAndLabelFilters(
        XElement pivotTableDefinitionRoot,
        PivotTableModel pivot,
        XNamespace workbookNs)
    {
        var existingValueFilters = ReadPreservedPivotValueFilters(pivotTableDefinitionRoot, workbookNs);
        var existingLabelFilters = ReadPreservedPivotLabelFilters(pivotTableDefinitionRoot, workbookNs);

        var valueFiltersChanged = !existingValueFilters.SequenceEqual(pivot.ValueFilters);
        var labelFiltersChanged = !existingLabelFilters.SequenceEqual(pivot.LabelFilters);
        if (!valueFiltersChanged && !labelFiltersChanged)
            return false;

        // Remove every previously-preserved representation (the real native <filters> element AND any
        // earlier FreeX-authored invented <valueFilters>/<labelFilters> elements) so re-adding below can't
        // create duplicates that XlsxPivotTableReader would concatenate back together on the next Load().
        pivotTableDefinitionRoot.Element(workbookNs + "filters")?.Remove();
        pivotTableDefinitionRoot.Element(workbookNs + "valueFilters")?.Remove();
        pivotTableDefinitionRoot.Element(workbookNs + "labelFilters")?.Remove();

        var newValueFilters = XlsxPivotTableWriter.ToPivotValueFiltersXml(
            pivot.ValueFilters.Where(filter => filter.Kind is PivotValueFilterKind.AboveAverage or PivotValueFilterKind.BelowAverage).ToList(),
            workbookNs);
        var newFilters = XlsxPivotTableWriter.ToPivotFiltersXml(pivot.ValueFilters, pivot.LabelFilters, workbookNs);

        // Mirror XlsxPivotTableWriter's own element order for a fresh part: valueFilters, then the real
        // <filters>, both AFTER pivotTableStyleInfo (required and always present) -- see R82-io-pivot-
        // layout-5-2 / R83-meta-1 for why pivotTableStyleInfo now precedes these elements instead of
        // following them. AddBeforeSelf places each newly-inserted element immediately before the
        // anchor, so the LAST call ends up closest to the anchor and thus last in document order:
        // insert newValueFilters first (pushed earlier) and newFilters second (ends up right before
        // the anchor) so the final order is valueFilters-then-filters, matching
        // XlsxPivotTableWriter.cs's own emission order for a fresh part.
        var anchor = pivotTableDefinitionRoot.Element(workbookNs + "pivotSorts")
            ?? pivotTableDefinitionRoot.Element(workbookNs + "extLst");
        InsertBeforeAnchorOrAppend(pivotTableDefinitionRoot, anchor, newValueFilters);
        InsertBeforeAnchorOrAppend(pivotTableDefinitionRoot, anchor, newFilters);

        return true;
    }

    private static void InsertBeforeAnchorOrAppend(XElement root, XElement? anchor, XElement? element)
    {
        if (element is null)
            return;

        if (anchor is not null)
            anchor.AddBeforeSelf(element);
        else
            root.Add(element);
    }

    // Decodes the CURRENTLY preserved value filters (both FreeX's invented <valueFilters> element and
    // the real native <filters> element), combined in the exact same order XlsxPivotTableReader.Load
    // combines them (invented first, then native), purely so RewritePreservedPivotValueAndLabelFilters
    // above can tell whether the model has actually changed since load.
    private static List<PivotValueFilterModel> ReadPreservedPivotValueFilters(XElement root, XNamespace workbookNs)
    {
        var invented = root.Element(workbookNs + "valueFilters")?
            .Elements(workbookNs + "valueFilter")
            .Select(filter => new PivotValueFilterModel(
                XlsxXmlAttributeReader.ReadIntAttribute(filter, "dataField") ?? -1,
                DecodeInventedPivotValueFilterKind(filter.Attribute("type")?.Value),
                XlsxXmlAttributeReader.ReadIntAttribute(filter, "count") ?? 0,
                XlsxXmlAttributeReader.ReadDoubleAttribute(filter, "comparisonValue"),
                XlsxXmlAttributeReader.ReadDoubleAttribute(filter, "comparisonValue2"),
                XlsxXmlAttributeReader.ReadIntAttribute(filter, "field")))
            .Where(filter => filter.DataFieldIndex >= 0 &&
                             (filter.Count > 0 ||
                              filter.ComparisonValue is not null ||
                              filter.Kind is PivotValueFilterKind.AboveAverage or PivotValueFilterKind.BelowAverage))
            .ToList()
            ?? [];

        var nativeFiltersElement = root.Element(workbookNs + "filters");
        var native = nativeFiltersElement?
            .Elements(workbookNs + "filter")
            .Select(filter =>
            {
                var kind = XlsxPivotFilterKindCodec.DecodeValue(filter, workbookNs);
                if (kind is null)
                    return null;

                return new PivotValueFilterModel(
                    XlsxXmlAttributeReader.ReadIntAttribute(filter, "iMeasureFld") ?? XlsxXmlAttributeReader.ReadIntAttribute(filter, "dataField") ?? 0,
                    kind.Value,
                    XlsxPivotFilterKindCodec.ReadTopBottomUnit(filter) != PivotTopBottomFilterUnit.Items ? 0 :
                    XlsxXmlAttributeReader.ReadIntAttribute(filter, "count") ?? XlsxXmlAttributeReader.ReadIntAttribute(filter, "val") ?? (kind.Value is PivotValueFilterKind.Top or PivotValueFilterKind.Bottom ? 10 : 0),
                    ReadNativePivotFilterDoubleValueLocal(filter, "stringValue1", "value1", "val"),
                    ReadNativePivotFilterDoubleValueLocal(filter, "stringValue2", "value2"),
                    XlsxXmlAttributeReader.ReadIntAttribute(filter, "fld") ?? XlsxXmlAttributeReader.ReadIntAttribute(filter, "field"),
                    XlsxPivotFilterKindCodec.ReadTopBottomUnit(filter),
                    XlsxPivotFilterKindCodec.ReadTopBottomValue(filter, workbookNs));
            })
            .Where(filter => filter is not null)
            .Select(filter => filter!)
            .ToList()
            ?? [];

        return invented.Concat(native).ToList();
    }

    // Sibling of ReadPreservedPivotValueFilters, for label filters.
    private static List<PivotLabelFilterModel> ReadPreservedPivotLabelFilters(XElement root, XNamespace workbookNs)
    {
        var invented = root.Element(workbookNs + "labelFilters")?
            .Elements(workbookNs + "labelFilter")
            .Select(filter => new PivotLabelFilterModel(
                XlsxXmlAttributeReader.ReadIntAttribute(filter, "field") ?? -1,
                DecodeInventedPivotLabelFilterKind(filter.Attribute("type")?.Value),
                filter.Attribute("value")?.Value ?? "",
                filter.Attribute("value2")?.Value))
            .Where(filter => filter.SourceFieldIndex >= 0 && !string.IsNullOrEmpty(filter.Value))
            .ToList()
            ?? [];

        var nativeFiltersElement = root.Element(workbookNs + "filters");
        var native = nativeFiltersElement?
            .Elements(workbookNs + "filter")
            .Select(filter =>
            {
                var kind = XlsxPivotFilterKindCodec.DecodeLabel(filter.Attribute("type")?.Value);
                if (kind is null)
                    return null;

                var value = ReadNativePivotFilterTextValueLocal(filter, "stringValue1", "value1", "val");
                if (string.IsNullOrEmpty(value) && !XlsxPivotFilterKindCodec.AllowsEmptyLabelValue(kind.Value))
                    return null;

                return new PivotLabelFilterModel(
                    XlsxXmlAttributeReader.ReadIntAttribute(filter, "fld") ?? XlsxXmlAttributeReader.ReadIntAttribute(filter, "field") ?? -1,
                    kind.Value,
                    value ?? "",
                    ReadNativePivotFilterTextValueLocal(filter, "stringValue2", "value2"));
            })
            .Where(filter => filter is not null && filter.SourceFieldIndex >= 0)
            .Select(filter => filter!)
            .ToList()
            ?? [];

        return invented.Concat(native).ToList();
    }

    // Mirrors XlsxPivotTableReader.Converters.cs's ReadPivotValueFilterKind (the invented-format token
    // decode) -- duplicated locally because that method is private to XlsxPivotTableReader.
    private static PivotValueFilterKind DecodeInventedPivotValueFilterKind(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "bottom" => PivotValueFilterKind.Bottom,
            "greaterthan" or "greater_than" => PivotValueFilterKind.GreaterThan,
            "greaterthanorequal" or "greater_than_or_equal" => PivotValueFilterKind.GreaterThanOrEqual,
            "lessthan" or "less_than" => PivotValueFilterKind.LessThan,
            "lessthanorequal" or "less_than_or_equal" => PivotValueFilterKind.LessThanOrEqual,
            "equals" or "equal" => PivotValueFilterKind.Equals,
            "doesnotequal" or "not_equal" => PivotValueFilterKind.DoesNotEqual,
            "between" => PivotValueFilterKind.Between,
            "notbetween" or "not_between" => PivotValueFilterKind.NotBetween,
            "aboveaverage" or "above_average" => PivotValueFilterKind.AboveAverage,
            "belowaverage" or "below_average" => PivotValueFilterKind.BelowAverage,
            _ => PivotValueFilterKind.Top
        };

    // Mirrors XlsxPivotTableReader.Converters.cs's ReadPivotLabelFilterKind.
    private static PivotLabelFilterKind DecodeInventedPivotLabelFilterKind(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "doesnotequal" or "not_equal" => PivotLabelFilterKind.DoesNotEqual,
            "beginswith" or "begins_with" => PivotLabelFilterKind.BeginsWith,
            "endswith" or "ends_with" => PivotLabelFilterKind.EndsWith,
            "contains" => PivotLabelFilterKind.Contains,
            "doesnotcontain" or "does_not_contain" => PivotLabelFilterKind.DoesNotContain,
            "greaterthan" or "greater_than" => PivotLabelFilterKind.GreaterThan,
            "greaterthanorequal" or "greater_than_or_equal" => PivotLabelFilterKind.GreaterThanOrEqual,
            "lessthan" or "less_than" => PivotLabelFilterKind.LessThan,
            "lessthanorequal" or "less_than_or_equal" => PivotLabelFilterKind.LessThanOrEqual,
            "between" => PivotLabelFilterKind.Between,
            _ => PivotLabelFilterKind.Equals
        };

    private static string? ReadNativePivotFilterTextValueLocal(XElement filter, params string[] attributeNames)
    {
        foreach (var attributeName in attributeNames)
        {
            var value = filter.Attribute(attributeName)?.Value;
            if (!string.IsNullOrEmpty(value))
                return value;
        }

        return null;
    }

    private static double? ReadNativePivotFilterDoubleValueLocal(XElement filter, params string[] attributeNames)
    {
        foreach (var attributeName in attributeNames)
        {
            if (double.TryParse(filter.Attribute(attributeName)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                return value;
        }

        return null;
    }

    private static XlsxExcelCompatibilityNormalizationPlan CreateExcelCompatibilityNormalizationPlan(
        XlsxSourcePackage? sourcePackage,
        SourcePackagePartSummary sourceParts,
        XlsxPostProcessingFeaturePlan featurePlan)
    {
        var shouldScanSourceWorksheetMetadata =
            sourcePackage?.WorksheetsWithPreservableSourceMetadata is null ||
            sourcePackage.WorksheetsWithPreservableSourceMetadata.Count > 0;

        return new XlsxExcelCompatibilityNormalizationPlan(
            ScanWorksheetCustomViews: shouldScanSourceWorksheetMetadata || featurePlan.HasCustomViews,
            ScanWorksheetFormulaText: featurePlan.HasCellFormulas,
            ScanWorksheetDrawingTargets:
                sourceParts.HasDrawings ||
                featurePlan.HasSupportedCharts ||
                featurePlan.HasSupportedDrawingObjects);
    }

    private static SourceDrawingSaveMetadata ReadSourceDrawingSaveMetadata(
        Workbook workbook,
        SourceDrawingMetadataFields fields)
    {
        if (!SourcePackages.TryGetValue(workbook, out var sourcePackage))
            return SourceDrawingSaveMetadata.Empty;

        try
        {
            using var sourceStream = sourcePackage.OpenRead();
            using var sourceArchive = new ZipArchive(sourceStream, ZipArchiveMode.Read);

            IReadOnlyDictionary<string, string> drawingPathsBySheet = EmptyDrawingPathsBySheet;
            if ((fields & SourceDrawingMetadataFields.DrawingPaths) != 0)
            {
                try
                {
                    drawingPathsBySheet = ReadSourceDrawingPathsBySheet(sourceArchive);
                }
                catch
                {
                    drawingPathsBySheet = EmptyDrawingPathsBySheet;
                }
            }

            var chartHyperlinksBySheet =
                (fields & SourceDrawingMetadataFields.ChartHyperlinks) != 0
                    ? ReadSourceChartHyperlinksBySheet(sourceArchive, drawingPathsBySheet)
                    : EmptyChartHyperlinksBySheet;
            var objectHyperlinksBySheet =
                (fields & SourceDrawingMetadataFields.ObjectHyperlinks) != 0
                    ? ReadSourceDrawingObjectHyperlinksBySheet(sourceArchive, drawingPathsBySheet)
                    : EmptyDrawingObjectHyperlinksBySheet;
            IReadOnlySet<string> mediaEntryNames = EmptyMediaEntryNames;
            var maxPictureIndex = 0;
            if ((fields & (SourceDrawingMetadataFields.MediaEntryNames | SourceDrawingMetadataFields.MaxPictureIndex)) != 0)
            {
                ReadSourceMediaMetadata(
                    sourceArchive,
                    includeEntryNames: (fields & SourceDrawingMetadataFields.MediaEntryNames) != 0,
                    includeMaxPictureIndex: (fields & SourceDrawingMetadataFields.MaxPictureIndex) != 0,
                    out mediaEntryNames,
                    out maxPictureIndex);
            }

            return new SourceDrawingSaveMetadata(
                drawingPathsBySheet,
                chartHyperlinksBySheet,
                objectHyperlinksBySheet,
                mediaEntryNames,
                maxPictureIndex);
        }
        catch
        {
            return SourceDrawingSaveMetadata.Empty;
        }
    }

    // Maps each source-package sheet to the drawing part it owns. The rebuilt chart writer reuses a chart
    // sheet's own drawing part and avoids every other sheet's drawing, which source preservation restores.
    private static IReadOnlyDictionary<string, string> ReadSourceDrawingPathsBySheet(ZipArchive sourceArchive)
    {
        XNamespace workbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace packageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

        var workbookEntry = sourceArchive.GetEntry("xl/workbook.xml");
        if (workbookEntry is null)
            return EmptyDrawingPathsBySheet;

        var workbookXml = XlsxPackageXmlEditor.LoadXml(workbookEntry);
        var workbookRels = XlsxRelationshipReader.LoadTargets(
            sourceArchive, "xl/_rels/workbook.xml.rels", "xl/workbook.xml", packageRelNs);

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (sheetName, worksheetPath) in
                 XlsxWorkbookSheetPathReader.GetWorkbookSheetPaths(workbookXml, workbookRels, workbookNs, relNs))
        {
            if (result.ContainsKey(sheetName))
                continue;

            var worksheetEntry = sourceArchive.GetEntry(worksheetPath);
            if (worksheetEntry is null)
                continue;

            var worksheetXml = XlsxPackageXmlEditor.LoadXml(worksheetEntry);
            var drawingRelId = worksheetXml.Root?
                .Element(workbookNs + "drawing")?
                .Attribute(relNs + "id")?
                .Value;
            if (string.IsNullOrWhiteSpace(drawingRelId))
                continue;

            var worksheetRels = XlsxRelationshipReader.LoadTargets(
                sourceArchive, XlsxPackagePath.GetRelationshipPartPath(worksheetPath), worksheetPath, packageRelNs);
            if (worksheetRels.TryGetValue(drawingRelId, out var drawingPath))
                result[sheetName] = XlsxPackagePath.NormalizePackagePath(drawingPath);
        }

        return result;
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, ChartHyperlinkPair>> ReadSourceChartHyperlinksBySheet(
        ZipArchive sourceArchive,
        IReadOnlyDictionary<string, string> drawingPathsBySheet)
    {
        if (drawingPathsBySheet.Count == 0)
            return EmptyChartHyperlinksBySheet;

        try
        {
            XNamespace spreadsheetDrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
            XNamespace drawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
            XNamespace chartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
            XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            XNamespace packageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

            var result = new Dictionary<string, IReadOnlyDictionary<string, ChartHyperlinkPair>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (sheetName, drawingPath) in drawingPathsBySheet)
            {
                var hyperlinks = XlsxWorksheetChartWriter.ReadSourceChartHyperlinks(
                    sourceArchive, drawingPath, spreadsheetDrawingNs, drawingNs, chartNs, relNs, packageRelNs);
                if (hyperlinks.Count > 0)
                    result[sheetName] = hyperlinks;
            }

            return result;
        }
        catch
        {
            return EmptyChartHyperlinksBySheet;
        }
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string Target, string? TargetMode)>> ReadSourceDrawingObjectHyperlinksBySheet(
        ZipArchive sourceArchive,
        IReadOnlyDictionary<string, string> drawingPathsBySheet)
    {
        if (drawingPathsBySheet.Count == 0)
            return EmptyDrawingObjectHyperlinksBySheet;

        try
        {
            XNamespace spreadsheetDrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
            XNamespace drawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
            XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            XNamespace packageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

            var result = new Dictionary<string, IReadOnlyDictionary<string, (string, string?)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (sheetName, drawingPath) in drawingPathsBySheet)
            {
                var drawingRelsPath = XlsxPackagePath.GetRelationshipPartPath(drawingPath);
                var hyperlinksByName = XlsxWorksheetDrawingObjectWriter.ReadOldDrawingObjectHyperlinksByName(
                    sourceArchive, drawingPath, drawingRelsPath, spreadsheetDrawingNs, drawingNs, relNs, packageRelNs);
                if (hyperlinksByName.Count > 0)
                    result[sheetName] = hyperlinksByName;
            }

            return result;
        }
        catch
        {
            return EmptyDrawingObjectHyperlinksBySheet;
        }
    }

    private static void ReadSourceMediaMetadata(
        ZipArchive sourceArchive,
        bool includeEntryNames,
        bool includeMaxPictureIndex,
        out IReadOnlySet<string> mediaEntryNames,
        out int maxPictureIndex)
    {
        const string mediaPrefix = "xl/media/";
        const string picturePrefix = "xl/media/freexPicture";
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var max = 0;

        try
        {
            foreach (var entry in sourceArchive.Entries)
            {
                var name = entry.FullName;
                if (!name.StartsWith(mediaPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (includeEntryNames)
                    names.Add(name);
                if (!includeMaxPictureIndex ||
                    !name.StartsWith(picturePrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                var afterPrefix = name.AsSpan(picturePrefix.Length);
                var dotIndex = afterPrefix.IndexOf('.');
                if (dotIndex > 0 && int.TryParse(afterPrefix[..dotIndex], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) && index > max)
                    max = index;
            }

            mediaEntryNames = names;
            maxPictureIndex = max;
        }
        catch
        {
            mediaEntryNames = EmptyMediaEntryNames;
            maxPictureIndex = 0;
        }
    }

    private sealed record SourceDrawingSaveMetadata(
        IReadOnlyDictionary<string, string> DrawingPathsBySheet,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, ChartHyperlinkPair>> ChartHyperlinksBySheet,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string Target, string? TargetMode)>> ObjectHyperlinksBySheet,
        IReadOnlySet<string> MediaEntryNames,
        int MaxPictureIndex)
    {
        public static SourceDrawingSaveMetadata Empty { get; } = new(
            EmptyDrawingPathsBySheet,
            EmptyChartHyperlinksBySheet,
            EmptyDrawingObjectHyperlinksBySheet,
            EmptyMediaEntryNames,
            0);
    }

    [Flags]
    private enum SourceDrawingMetadataFields
    {
        None = 0,
        DrawingPaths = 1 << 0,
        ChartHyperlinks = 1 << 1,
        ObjectHyperlinks = 1 << 2,
        MediaEntryNames = 1 << 3,
        MaxPictureIndex = 1 << 4,
    }

    private static readonly IReadOnlyDictionary<string, string> EmptyDrawingPathsBySheet =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, ChartHyperlinkPair>> EmptyChartHyperlinksBySheet =
        new Dictionary<string, IReadOnlyDictionary<string, ChartHyperlinkPair>>(StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string Target, string? TargetMode)>> EmptyDrawingObjectHyperlinksBySheet =
        new Dictionary<string, IReadOnlyDictionary<string, (string, string?)>>(StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlySet<string> EmptyMediaEntryNames =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns true when <paramref name="sheet"/> has at least one rich-text run whose color kind
    /// is <see cref="CellRunColorKind.Auto"/>.  Used to gate the BX1 shared-strings post-processing
    /// pass so workbooks without Auto-color runs pay no cost.
    /// </summary>
    private static bool HasRichTextAutoColorRuns(Sheet sheet)
    {
        foreach (var runs in sheet.RichTextRuns.Values)
        {
            foreach (var run in runs)
            {
                if (run.FontColor is { Kind: CellRunColorKind.Auto })
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Rewrites the <c>xl/sharedStrings.xml</c> part in the package stream, replacing every
    /// <c>&lt;color rgb="00000000"/&gt;</c> (the transparent-black sentinel emitted by the
    /// full-save path for <see cref="CellRunColorKind.Auto"/>) with <c>&lt;color auto="1"/&gt;</c>.
    /// </summary>
    /// <remarks>
    /// ClosedXML cannot emit <c>&lt;color auto="1"/&gt;</c> for rich-text runs, so
    /// <see cref="MapRunColorToXLColor"/> uses the sentinel <c>XLColor.FromArgb(0,0,0,0)</c>
    /// (transparent black, <c>rgb="00000000"</c>).  That value is impossible in a real Excel
    /// file — Excel always writes alpha=FF for opaque colors — so the substitution is safe.
    /// The reader (<see cref="XlsxRichRunReader.TryReadRunColor"/>) already handles
    /// <c>auto="1"</c> and returns <see cref="CellRunColor.Auto()"/>.
    /// </remarks>
    private static void FixRichAutoColorRunsInSharedStrings(Stream packageStream)
    {
        const string sharedStringsPath = "xl/sharedStrings.xml";

        packageStream.Position = 0;
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
        var entry = archive.GetEntry(sharedStringsPath);
        if (entry is null)
            return;

        XDocument doc;
        doc = OpcXml.LoadXml(entry, LoadOptions.PreserveWhitespace);

        var root = doc.Root;
        if (root is null)
            return;

        XNamespace ns = root.Name.Namespace;
        var modified = false;

        // Walk every <color rgb="00000000"> in the shared strings and replace with <color auto="1"/>.
        // These arise only from the full-save sentinel for Auto run colors.
        foreach (var colorEl in root.Descendants(ns + "color").ToList())
        {
            var rgbAttr = colorEl.Attribute("rgb");
            if (rgbAttr is null)
                continue;
            if (!string.Equals(rgbAttr.Value, "00000000", StringComparison.OrdinalIgnoreCase))
                continue;

            // Replace <color rgb="00000000"/> with <color auto="1"/>
            rgbAttr.Remove();
            colorEl.SetAttributeValue("auto", "1");
            modified = true;
        }

        if (!modified)
            return;

        // Rewrite the shared strings entry.
        entry.Delete();
        var newEntry = archive.CreateEntry(sharedStringsPath);
        using var outStream = newEntry.Open();
        doc.Save(outStream);
    }

    private static bool HasIgnoredFormulaErrors(Sheet sheet)
    {
        foreach (var pair in sheet.GetOccupiedCellMap())
        {
            if (pair.Value.IgnoreFormulaError)
                return true;
        }

        return false;
    }

    private static bool HasPivotCustomNumberFormats(Sheet sheet)
    {
        foreach (var pivot in sheet.PivotTables)
        {
            foreach (var field in pivot.DataFields)
            {
                if (field.NumberFormatId is >= 164 &&
                    !string.IsNullOrWhiteSpace(field.NumberFormatCode))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasSupportedXlsxCharts(Sheet sheet)
    {
        foreach (var chart in sheet.Charts)
        {
            if (XlsxChartXmlWriter.IsSupportedXlsxChart(chart))
                return true;
        }

        return false;
    }

    private struct XlsxPostProcessingFeaturePlan
    {
        public bool HasNonDefaultDimensions;
        public bool HasColumnWidths;
        public bool HasFullCalculationOnLoad;
        public bool HasModeledPrinterAttributes;
        public bool HasPhoneticProperties;
        /// <summary>
        /// True when any sheet has at least one cell with a preserved phonetic guide (furigana).
        /// Gates <see cref="XlsxWorksheetCellPhoneticGuideWriter"/> (R78-selfreg-twin-sweep-1),
        /// which re-emits a cell's <c>&lt;rPh&gt;</c>/<c>&lt;phoneticPr&gt;</c> markup after the
        /// full-save (ClosedXML) rich-text write above -- ApplyRichTextRuns' IXLRichText API has
        /// no way to express a phonetic guide, so it would otherwise be silently dropped.
        /// </summary>
        public bool HasCellPhoneticGuides;
        public bool HasAllowEditRanges;
        public bool HasAdvancedConditionalFormats;
        public bool HasX14DataValidations;
        public bool HasSparklines;
        public bool HasThreadedComments;
        public bool HasBackgroundImages;
        public bool HasHeaderFooterPictures;
        public bool HasPersistableViewState;
        public bool HasCodeNames;
        public bool HasIgnoredFormulaErrors;
        public bool HasCustomProperties;
        public bool HasWorksheetElementMetadata;
        public bool HasSupportedCharts;
        public bool HasSupportedDrawingObjects;
        /// <summary>
        /// True when any sheet has a live AutoFilter. <see cref="XlsxNamedRangeMapper.SaveToPackage"/>
        /// is the ONLY code path that emits/keeps in sync the built-in <c>_xlnm._FilterDatabase</c>
        /// name for a sheet's AutoFilter (R62-io-defined-name-print-6-2), so the SaveToPackage gate
        /// must run whenever this is true even when the workbook has zero ordinary named
        /// ranges/formulas.
        /// </summary>
        public bool HasLiveAutoFilter;
        /// <summary>
        /// True when any sheet has at least one source-loaded picture/text box/shape. Gates the F15
        /// anchor-geometry rewrite (<see cref="XlsxSourceDrawingGeometryRewriter"/>) that keeps a
        /// resize/move of a source-loaded drawing object from being discarded on save, and its
        /// object-hyperlink sibling <see cref="XlsxSourceDrawingHyperlinkRewriter"/>
        /// (round-176-drawing-hyperlink-persist), which does the same for
        /// <see cref="DrawingObjectHyperlink"/>.
        /// </summary>
        public bool HasSourceLoadedDrawingObjects;
        /// <summary>
        /// True when any sheet has an explicit <see cref="Sheet.DrawingObjectZOrder"/> recorded (i.e. a
        /// Bring Forward/Send Backward/Selection Pane reorder command has run on it at least once). Gates
        /// <see cref="XlsxWorksheetDrawingZOrderRewriter"/> (R118-io-drawing-zorder-1), which re-applies
        /// that z-order to the sheet's FINAL drawing part -- needed because a sheet where every object is
        /// still source-loaded never reaches <see cref="XlsxWorksheetDrawingObjectWriter"/> or
        /// <see cref="XlsxWorksheetDrawingPartMerger"/>'s own z-order handling at all; its drawing part is
        /// instead carried forward untouched by the generic unknown-part passthrough.
        /// </summary>
        public bool HasExplicitDrawingZOrder;
        public bool HasStructuredTables;
        public bool HasPivotTables;
        public bool HasPivotCustomNumberFormats;
        public bool HasWorkbookPostProcessingMetadata;
        public bool HasWorkbookReplayMetadata;
        public bool HasReplayMetadata;
        public bool HasSourceIndependentMetadata;
        public bool HasStyleOnlyCells;
        public bool HasCustomViews;
        public bool HasCellFormulas;
        /// <summary>Any sheet holds a What-If Data Table (see <see cref="XlsxWorksheetDataTableWriter"/>).</summary>
        public bool HasDataTables;
        public bool HasPlainExtendedErrors;
        public bool HasLegacyNotes;
        public bool HasFormControls;
        public bool HasNewOleObjects;
        /// <summary>
        /// True when any sheet has a rich-text run with <see cref="CellRunColorKind.Auto"/> color.
        /// The full-save (ClosedXML) path cannot emit <c>&lt;color auto="1"/&gt;</c> directly;
        /// instead it emits the sentinel <c>rgb="00000000"</c> (transparent black, never a real color),
        /// which the post-processing pass replaces with <c>auto="1"</c> in the shared-strings part.
        /// </summary>
        public bool HasRichAutoColorRuns;
        /// <summary>
        /// True when any sheet has an internal hyperlink whose Bookmark targets a bang-less defined
        /// name. Gates <see cref="FixFabricatedDefinedNameHyperlinkLocations"/> (R55-io-hyperlink-
        /// round-trip-5-1), the FULL-save counterpart of the PATCH-save R38-io-hyperlink-2-1 fix.
        /// </summary>
        public bool HasBareInternalHyperlinkBookmarks;
        /// <summary>
        /// True when any sheet has an EXTERNAL hyperlink (Existing File/Web Page, not
        /// PlaceInThisDocument) whose <see cref="HyperlinkMetadata.Bookmark"/> ("location" sub-
        /// address) is non-empty -- Excel's "Existing File &gt; Bookmark..." feature. Gates
        /// <see cref="FixExternalHyperlinkBookmarkLocations"/> (R96-io-hyperlink-external-bookmark),
        /// which backfills the "location" attribute ClosedXML's XLHyperlink can never emit alongside
        /// an r:id on the same element (its writer is mutually exclusive on IsExternal).
        /// </summary>
        public bool HasExternalHyperlinkBookmarks;

        public static XlsxPostProcessingFeaturePlan Create(Workbook workbook)
        {
            var plan = new XlsxPostProcessingFeaturePlan();
            plan.HasWorkbookPostProcessingMetadata = XlsxWorkbookMetadataWriter.HasPostProcessingMetadata(workbook);
            plan.HasWorkbookReplayMetadata = XlsxWorkbookMetadataWriter.HasSourcePackageReplayMetadata(workbook);
            plan.HasCustomViews = workbook.CustomViews.Count > 0;
            // Mirrors XlsxWorksheetSourceIndependentMetadataBatchWriter.Save's own workbook-level gate:
            // sheetView/@tabSelected must be kept in lockstep with bookViews/@activeTab (written
            // whenever workbook.ActiveSheetIndex is set) on every save, even for a workbook with no
            // other native worksheet metadata at all (e.g. any brand-new/never-loaded-from-xlsx
            // workbook).
            plan.HasSourceIndependentMetadata |= workbook.ActiveSheetIndex is not null;
            foreach (var sheet in workbook.Sheets)
                plan.Include(sheet);

            return plan;
        }

        private void Include(Sheet sheet)
        {
            HasDataTables |= sheet.HasDataTableRanges;
            HasNonDefaultDimensions |= XlsxWorksheetDimensionDefaultsWriter.HasNonDefaultDimensions(sheet);
            HasColumnWidths |= sheet.ColumnWidths.Count > 0 || sheet.ColOutlineLevels.Count > 0 || sheet.HiddenCols.Count > 0;
            HasFullCalculationOnLoad |= sheet.FullCalculationOnLoad;
            HasModeledPrinterAttributes |= XlsxWorksheetPageSetupMetadataWriter.HasModeledPrinterAttributes(sheet);
            HasPhoneticProperties |= sheet.PhoneticProperties is not null;
            HasCellPhoneticGuides |= sheet.CellPhoneticGuides.Count > 0;
            HasAllowEditRanges |= sheet.AllowEditRanges.Count > 0;
            HasAdvancedConditionalFormats |= XlsxAdvancedConditionalFormatWriter.HasAdvancedConditionalFormats(sheet);
            HasX14DataValidations |= XlsxX14DataValidationWriter.HasX14DataValidations(sheet);
            HasSparklines |= sheet.Sparklines.Count > 0;
            HasThreadedComments |= XlsxWorksheetThreadedCommentMapper.HasThreadedComments(sheet);
            HasBackgroundImages |= sheet.BackgroundImage is not null;
            HasHeaderFooterPictures |= XlsxHeaderFooterPictureReaderWriter.HasPictures(sheet);
            HasPersistableViewState |= XlsxWorksheetViewWriter.HasPersistableViewState(sheet);
            HasCodeNames |= !string.IsNullOrWhiteSpace(sheet.CodeName);
            IncludeCellFeatures(sheet);
            HasCustomProperties |= sheet.CustomProperties.Count > 0;
            HasWorksheetElementMetadata |= XlsxWorksheetPostProcessingMetadataBatchWriter.HasWorksheetElementMetadata(sheet);
            if (!HasSupportedCharts)
                HasSupportedCharts = HasSupportedXlsxCharts(sheet);
            // R121-io-drawing-delete-1: a sheet where every remaining picture/text box/shape is still
            // IsSourceLoaded (untouched) but that HAS a tombstoned deletion still needs
            // XlsxWorksheetDrawingObjectWriter.Save to run for it -- otherwise the writer's own
            // per-sheet early-exit (nothing "supported" left to emit) leaves that sheet's drawing part
            // untouched by the writer, and XlsxPackageMetadataMerger.CopyUnknownPackageParts (which
            // only copies a source part when the TARGET doesn't already have an entry at that path)
            // blindly copies the stale, unfiltered source drawing part back in wholesale -- resurrecting
            // the deleted object even though XlsxWorksheetDrawingPartMerger's own supersededSourceNames
            // check would otherwise have kept it out.
            HasSupportedDrawingObjects |= XlsxWorksheetDrawingObjectWriter.HasSupportedObjects(sheet) ||
                sheet.HasDeletedSourceDrawingObjects;
            HasLiveAutoFilter |= !string.IsNullOrWhiteSpace(
                XlsxWorksheetAutoFilterXmlMapper.GetEffectiveReference(sheet.AutoFilter));
            HasSourceLoadedDrawingObjects |= XlsxSourceDrawingGeometryRewriter.HasSourceLoadedDrawingObjects(sheet);
            HasExplicitDrawingZOrder |= XlsxWorksheetDrawingZOrderRewriter.HasExplicitDrawingZOrder(sheet);
            HasStructuredTables |= sheet.StructuredTables.Count > 0;
            HasPivotTables |= sheet.PivotTables.Count > 0;
            if (!HasPivotCustomNumberFormats)
                HasPivotCustomNumberFormats = HasPivotCustomNumberFormats(sheet);
            HasReplayMetadata |= XlsxWorksheetPostProcessingMetadataBatchWriter.HasReplayMetadata(sheet);
            HasSourceIndependentMetadata |= XlsxWorksheetSourceIndependentMetadataBatchWriter.HasMetadata(sheet);
            HasLegacyNotes |= sheet.Comments.Count > 0;
            HasFormControls |= XlsxWorksheetFormControlWriter.HasPersistableControls(sheet.FormControls);
            HasNewOleObjects |= sheet.OleObjects.Any(item => !item.IsSourceLoaded || item.IsAnchorDirty || item.IsVisibilityDirty || item.IsNameDirty || item.SourceXlsxPrintObject != item.PrintObject) ||
                sheet.DeletedOleObjectShapeIds.Count > 0;
            HasStyleOnlyCells |= sheet.HasStyleOnlyCells;
            if (!HasRichAutoColorRuns)
                HasRichAutoColorRuns = HasRichTextAutoColorRuns(sheet);
            HasBareInternalHyperlinkBookmarks |= HasBareInternalHyperlinkBookmarks(sheet);
            HasExternalHyperlinkBookmarks |= HasExternalHyperlinkBookmarks(sheet);
        }

        private void IncludeCellFeatures(Sheet sheet)
        {
            foreach (var pair in sheet.GetOccupiedCellMap())
            {
                HasIgnoredFormulaErrors |= pair.Value.IgnoreFormulaError;
                HasCellFormulas |= pair.Value.HasFormula;
                HasPlainExtendedErrors |= !pair.Value.HasFormula && pair.Value.Value is ErrorValue error &&
                    XlsxExtendedErrorValues.IsSupported(error.Code);
                if (HasIgnoredFormulaErrors && HasCellFormulas && HasPlainExtendedErrors)
                    return;
            }
        }
    }
}
