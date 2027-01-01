using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Free.Shared.Drawing;
using Free.Shared.Opc;
using FreeP.Core.Model;
using static Free.Shared.Opc.OpcPathHelper;

namespace FreeP.Core.IO;

/// <summary>
/// Wave 1B: reads a <c>.pptx</c> OPC package and returns a <see cref="Presentation"/> model.
/// Entry point: <see cref="Read(string)"/> or <see cref="Read(Stream)"/>.
/// </summary>
public static class PptxPackageReader
{
    private sealed record ModernCommentAuthor(
        string Id,
        string Name,
        string Initials,
        string UserId,
        string ProviderId,
        SlideCommentNativeAuthor? Native = null);

    // ── OOXML namespaces ─────────────────────────────────────────────────────────
    private static readonly XNamespace P   = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A   = PptxColorReader.A;
    private static readonly XNamespace R   = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Adec = "http://schemas.microsoft.com/office/drawing/2017/decorative";
    private static readonly XNamespace FreePRecording = "https://freex.local/freep/recording/2026";
    private static readonly XNamespace FreePText = "https://freex.local/freep/text/2026";
    private const string AutoNumTemplateExtUri = "{2E2E4D2B-4E4E-4A9E-9B3A-7C2BAA5D1B7C}";
    private const string RecordingMediaArtifactsPath = "ppt/media/recordingArtifacts.xml";

    /// <summary>Shared empty fallback for callers that don't track masters by path (e.g. tests).</summary>
    private static readonly IReadOnlyDictionary<string, SlideMaster> EmptyMastersByPath =
        new Dictionary<string, SlideMaster>(StringComparer.OrdinalIgnoreCase);

    // ── Relationship type constants ───────────────────────────────────────────────
    private const string OfficeDocRelType   = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    private const string SlideRelType       = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide";
    private const string SlideMasterRelType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster";
    private const string SlideLayoutRelType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout";
    private const string ThemeRelType       = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";
    private const string ImageRelType       = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private const string CorePropsRelType     = OpcPackageProperties.CorePropertiesRelationshipType;
    private const string SettingsRelType      = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings";
    private const string TableStylesRelType   = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/tableStyles";
    private const string ChartRelType         = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart";
    private const string NotesSlideRelType    = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesSlide";
    private const string NotesMasterRelType   = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesMaster";
    private const string HandoutMasterRelType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/handoutMaster";
    private const string PresPropsRelType     = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/presProps";
    private const string HyperlinkRelType     = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink";
    private const string SlideHlinkRelType    = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide";
    private const string CommentsRelType      = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/comments";
    private const string CommentAuthorsRelType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/commentAuthors";
    private const string ModernCommentsRelType = "http://schemas.microsoft.com/office/2018/10/relationships/comments";
    private const string ModernAuthorsRelType = "http://schemas.microsoft.com/office/2018/10/relationships/authors";
    private const string VideoRelType         = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/video";
    private const string AudioRelType         = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/audio";
    private const string CaptionRelType       = "http://schemas.microsoft.com/office/2011/relationships/mediaCaption";
    // Microsoft proprietary media rel type used by newer PowerPoint
    private const string MediaRelType         = "http://schemas.microsoft.com/office/2007/relationships/media";

    // p14 section extension + mc:AlternateContent namespace
    private static readonly XNamespace P14  = "http://schemas.microsoft.com/office/powerpoint/2010/main";
    private static readonly XNamespace P15  = "http://schemas.microsoft.com/office/powerpoint/2012/main";
    private static readonly XNamespace P159 = "http://schemas.microsoft.com/office/powerpoint/2015/09/main";
    private static readonly XNamespace P188 = "http://schemas.microsoft.com/office/powerpoint/2018/8/main";
    private static readonly XNamespace MC   = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private const string SectionExtUri = "{521415D9-36F7-43E2-AB2F-B90AF26B5E84}";

    // ── Public API ───────────────────────────────────────────────────────────────

    /// <summary>Opens a .pptx file from disk and returns a populated <see cref="Presentation"/>.</summary>
    public static Presentation Read(string path) => ReadWithWarnings(path).Presentation;

    /// <summary>
    /// r454: opens a .pptx and also reports the parts that could not be read.
    /// </summary>
    /// <remarks>
    /// r448 fixed the case where NOTHING could be read -- the deck opened empty and silently -- but
    /// deliberately left the per-slide recovery alone, because absorbing one bad slide rather than
    /// losing the whole deck is right and matches PowerPoint. What was still wrong is that PowerPoint
    /// TELLS you it repaired the file, while this reader replaced a damaged slide with a blank one
    /// and said nothing: the user sees an empty slide, assumes it was always empty, and saving
    /// discards whatever it held.
    ///
    /// That was recorded as needing a channel the reader did not have. This is that channel, shaped
    /// after FreeX's <c>XlsxLoadResult</c> so the two apps report load damage the same way rather
    /// than each inventing something. <see cref="Read(Stream)"/> still exists and still returns just
    /// the presentation, so every caller that has no way to show a warning is unaffected.
    /// </remarks>
    public static PptxReadResult ReadWithWarnings(string path)
    {
        using var stream = File.OpenRead(path);
        return ReadWithWarnings(stream);
    }

    /// <summary>Reads a .pptx from any stream and returns a populated <see cref="Presentation"/>.</summary>
    public static Presentation Read(Stream stream) => ReadWithWarnings(stream).Presentation;

    /// <summary>
    /// r454: reads a .pptx from any stream, also reporting the parts that could not be read. See
    /// <see cref="ReadWithWarnings(string)"/> for why this exists.
    /// </summary>
    public static PptxReadResult ReadWithWarnings(Stream stream)
    {
        var warnings = new List<string>();
        Presentation presentation;
        try
        {
            presentation = ReadCore(stream, warnings);
        }
        catch (System.Xml.XmlException ex)
        {
            // r599: an XmlException anywhere in the read means the package being OPENED is malformed,
            // and this reader already owns actionable sentences for that -- see the "missing from the
            // package. The file may be corrupt or truncated" throw below. A truncated docProps/core.xml
            // reached the XML parser instead and threw framework text at the caller, so the same
            // damage produced two different errors depending on which part happened to be cut.
            // Nothing here parses FreeP's own output, so the type alone is sufficient evidence --
            // the same reasoning r596 and r598 applied to the xlsx and docx readers.
            throw new InvalidDataException(
                "This presentation could not be read because the file is not a valid .pptx package " +
                "(it may be corrupt or truncated).",
                ex);
        }

        return new PptxReadResult(presentation, warnings.AsReadOnly());
    }

    private static Presentation ReadCore(Stream stream, List<string> warnings)
    {
        // Reject an oversized file before buffering it, the same way the xlsx loader does: check the
        // declared length up front for a seekable stream, then bound the copy itself so a non-seekable
        // (or lying-length) stream can never grow the in-memory buffer past the cap either.
        if (stream.CanSeek)
        {
            var declaredLength = Math.Max(0, stream.Length - stream.Position);
            WorkbookOpenSizeGuard.EnsureFileWithinLimit(declaredLength);
        }

        // Copy to MemoryStream so ZipArchive can seek.
        var ms = new MemoryStream();
        WorkbookOpenSizeGuard.CopyToWithLimit(
            stream,
            ms,
            WorkbookOpenSizeGuard.DefaultMaxFileBytes,
            limit => new WorkbookTooLargeException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The file exceeds the {limit:N0} byte open limit.")));
        ms.Position = 0;

        // Sniff before handing the buffer to ZipArchive, which otherwise throws an opaque
        // InvalidDataException ("End of Central Directory record could not be found") for ANY
        // non-ZIP content -- including a legacy PowerPoint 97-2003 (.ppt, OLE2/CFB) file renamed or
        // misidentified as .pptx. FreeP has no dedicated legacy-binary reader at all (unlike FreeW's
        // LegacyDocFileAdapter / FreeX's LegacyXlsFileAdapter), so give that specific, actionable case
        // its own message instead of letting a raw ZIP-parser exception reach the user.
        EnsureLooksLikePptxPackage(ms);

        using var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        // Reject zip-bomb / oversized packages before any decompression-heavy reads (same guard xlsx uses).
        WorkbookOpenSizeGuard.EnsureArchiveWithinLimits(archive);
        var snapshot = CapturePackageSnapshot(archive);
        var presentation = ReadArchive(archive, warnings);
        presentation.PackageSnapshot = snapshot;
        presentation.PackageKind = DetectPackageKind(snapshot);
        return presentation;
    }

    // ZIP local-file-header signature ("PK") every OOXML package (.pptx/.potx) must start with --
    // same 2-byte sniff FreeX's WorkbookOpenTargetPlanner.LooksLikeZipPackage and the shared
    // AutosaveSnapshotStore.LooksLikeZipArchive use before trusting a buffer to ZipArchive.
    private static readonly byte[] ZipSignature = [0x50, 0x4B];

    // OLE2/Compound File Binary signature every legacy binary Office document (.doc/.xls/.ppt
    // 97-2003) starts with -- the same magic LegacyDocWriter emits on the .doc write side.
    private static readonly byte[] CompoundFileSignature = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    /// <summary>
    /// Throws a clear, actionable <see cref="InvalidDataException"/> before <paramref name="ms"/> is
    /// handed to <see cref="ZipArchive"/> if its content doesn't start with the ZIP signature every
    /// .pptx package must have. Distinguishes a legacy PowerPoint 97-2003 (.ppt, OLE2/CFB) file --
    /// which FreeP cannot read at all -- from any other non-ZIP content, so the user sees a message
    /// naming the problem instead of ZipArchive's raw "End of Central Directory record could not be
    /// found" exception.
    /// </summary>
    private static void EnsureLooksLikePptxPackage(MemoryStream ms)
    {
        var buffer = ms.GetBuffer();
        var length = ms.Length;

        if (length >= ZipSignature.Length && buffer.AsSpan(0, ZipSignature.Length).SequenceEqual(ZipSignature))
            return;

        if (length >= CompoundFileSignature.Length &&
            buffer.AsSpan(0, CompoundFileSignature.Length).SequenceEqual(CompoundFileSignature))
        {
            throw new InvalidDataException(
                "This file is a legacy PowerPoint 97-2003 (.ppt) presentation. FreeP cannot open the " +
                "legacy binary PowerPoint format -- save it as .pptx from PowerPoint first, or open a " +
                "different file.");
        }

        throw new InvalidDataException(
            "The file doesn't look like a valid .pptx presentation. It may have been renamed from a " +
            "different file type, or it may be corrupt.");
    }

    private static PresentationPackageKind DetectPackageKind(PptxPackageSnapshot snapshot)
    {
        if (!snapshot.TryGetEntry("[Content_Types].xml", out var bytes))
            return PresentationPackageKind.Presentation;

        var contentTypes = OpcXml.TryLoadXml(bytes);
        var contentType = contentTypes?.Root?
            .Elements(OpcMediaTypes.ContentTypesNamespace + "Override")
            .FirstOrDefault(overrideElement =>
                string.Equals(overrideElement.Attribute("PartName")?.Value, "/ppt/presentation.xml", StringComparison.OrdinalIgnoreCase))
            ?.Attribute("ContentType")?.Value;

        return contentType switch
        {
            "application/vnd.ms-powerpoint.presentation.macroEnabled.main+xml" => PresentationPackageKind.MacroEnabledPresentation,
            "application/vnd.openxmlformats-officedocument.presentationml.template.main+xml" => PresentationPackageKind.Template,
            "application/vnd.ms-powerpoint.template.macroEnabled.main+xml" => PresentationPackageKind.MacroEnabledTemplate,
            "application/vnd.openxmlformats-officedocument.presentationml.slideshow.main+xml" => PresentationPackageKind.SlideShow,
            "application/vnd.ms-powerpoint.slideshow.macroEnabled.main+xml" => PresentationPackageKind.MacroEnabledSlideShow,
            _ => PresentationPackageKind.Presentation,
        };
    }

    // ── Core archive reading ──────────────────────────────────────────────────────

    private static Presentation ReadArchive(ZipArchive archive, List<string> warnings)
    {
        var presentation = new Presentation();

        // Parse root rels to find presentation.xml path
        var rootRels = OpcRelationships.LoadTargets(archive, "_rels/.rels");
        var presPath = OpcRelationships.FirstTargetByType(rootRels, OfficeDocRelType);
        // round171 F2: a missing/corrupt root officeDocument relationship used to fall through to a
        // silent, empty Presentation() with no exception -- indistinguishable from a genuinely blank
        // deck, and (upstream, in PresentationFileCommandSession.OpenPathCoreAsync) treated as a clean
        // open that a later Save would happily overwrite the damaged original file with. Mirror
        // FreeW's DocxReader.Read, which throws InvalidDataException for the equivalent missing
        // word/document.xml relationship instead of returning an empty TextDocument.
        if (presPath is null)
            throw new InvalidDataException(
                "Not a PowerPoint presentation: the package's root relationships have no officeDocument " +
                "relationship pointing at ppt/presentation.xml. The file may be corrupt or truncated.");

        // Resolve the root relationship's Target as the URI reference it actually is (round173 F1):
        // a leading '/' is stripped, dot segments ("./ppt/presentation.xml") collapse, percent-escaped
        // path segments are decoded, and a trailing URI fragment is dropped -- exactly like every
        // other relationship target in this reader is resolved via ResolveRelationshipTargetZipPath
        // (see e.g. the master/layout/slide resolution below). A bare ToZipEntryPath call here
        // (round171 F2) only stripped a leading slash; round172's ResolveRelativeZipPath call added
        // dot-segment collapsing but not percent-decoding or fragment-stripping -- each stopped short
        // and made an intact package with a spec-legal, differently-spelled target throw "missing
        // from the package". The exact-match GetEntry lookup just below is then given a further,
        // separate case-insensitive fallback via FindEntry, since OPC part-name comparison is
        // case-insensitive even though zip entries are case-sensitive.
        presPath = ResolveRelationshipTargetZipPath(archive, string.Empty, presPath);

        // Core properties
        var corePropsPath = OpcRelationships.FirstTargetByType(rootRels, CorePropsRelType);
        if (corePropsPath is not null)
            OpcDocumentProperties.ReadCoreProperties(
                archive,
                presentation.Properties,
                ToZipEntryPath(corePropsPath));

        // round171 F2: same silent-empty-open failure as the officeDocument-relationship check above,
        // but for the case where the relationship resolves fine while its target part is simply
        // absent from the archive -- the "relationship pointing at nothing" repro this finding is
        // about (a partial/interrupted download or zip-repair tool that dropped one entry). Check
        // this specifically, rather than folding it into the presXml-is-null branch below: a part
        // that IS present but fails the hardened XML load (e.g. Read_PresentationXmlWithDtd_Does-
        // NotApplyParsedPayload's blocked-DTD payload) is a deliberately-tested "quarantine the
        // rejected payload, don't crash" contract that must keep degrading to an empty presentation
        // rather than throw.
        if (FindEntry(archive, presPath) is null)
            throw new InvalidDataException(
                $"Not a PowerPoint presentation: {presPath} is missing from the package. The file may " +
                "be corrupt or truncated.");

        // Parse presentation.xml
        var presXml = TryLoadXmlPart(archive, presPath);
        if (presXml?.Root is null)
        {
            // r599: the r448 contradiction check, applied on THIS path too -- but REPORTED rather than
            // thrown, which is the form that satisfies both contracts at once. That guard -- "slides on
            // disk, none reachable" -- lives after sldIdLst is read, and a presentation.xml that will
            // not PARSE returns here long before reaching it. So the exact end state r448 calls
            // intolerable, and describes in its own words as "a partially written save ... yields
            // ZERO slides and no error at all", was still reachable: truncating ppt/presentation.xml
            // opened the deck as slides=0 with no warning, and saving over it would discard every
            // slide the package still holds.
            //
            // The narrowness that makes r448 safe is preserved exactly: a genuinely slide-less
            // package has no slide parts either, so it still opens silently.
            //
            // Throwing here was the first attempt and it was WRONG: Read_PresentationXmlPartPresent
            // ButFailsHardenedXmlLoad_StillDegradesToEmpty_NotThrow exists precisely to stop the
            // missing-part check being widened into the XML-parse-failure case, because a DTD-poisoned
            // presentation.xml must be QUARANTINED rather than crash the open. That test caught it.
            // A warning satisfies both: the malicious payload still degrades to an empty deck without
            // throwing, and the user is still told that slides on disk went unread before they save
            // over them.
            if (PackageContainsSlideParts(archive))
            {
                warnings.Add(
                    "This presentation appears to be damaged: it contains slides, but none of them " +
                    "could be read. Saving over the original would discard the slides it still holds.");
            }

            return presentation;
        }

        var presRoot = presXml.Root;
        var presDir = GetDirectoryName(presPath);

        if (presRoot.Element(P + "defaultTextStyle") is { } defaultStyle)
        {
            presentation.DefaultTextStyleXml = defaultStyle.ToString(SaveOptions.DisableFormatting);
            if (ParseLongNullable(defaultStyle.Element(A + "defPPr")?.Attribute("defTabSz")?.Value) is > 0 and { } defaultTab)
                presentation.DefaultTabSizeEmu = defaultTab;
            for (int level = 0; level < 9; level++)
            {
                if (ParseLongNullable(defaultStyle.Element(A + $"lvl{level + 1}pPr")?.Attribute("defTabSz")?.Value) is > 0 and { } levelTab)
                    presentation.DefaultTabSizeByLevelEmu[level] = levelTab;
            }
        }

        // Slide size
        var sldSz = presRoot.Element(P + "sldSz");
        if (sldSz is not null)
        {
            if (long.TryParse(sldSz.Attribute("cx")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cx) && cx > 0)
                presentation.SlideSizeCxEmu = cx;
            if (long.TryParse(sldSz.Attribute("cy")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cy) && cy > 0)
                presentation.SlideSizeCyEmu = cy;
        }

        var notesSz = presRoot.Element(P + "notesSz");
        if (notesSz is not null)
        {
            if (long.TryParse(notesSz.Attribute("cx")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cx) && cx > 0)
                presentation.NotesPageSizeCxEmu = cx;
            if (long.TryParse(notesSz.Attribute("cy")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cy) && cy > 0)
                presentation.NotesPageSizeCyEmu = cy;
        }

        // Rels for presentation.xml
        var presRels = OpcRelationships.LoadTargets(archive, GetRelationshipPartPath(presPath));
        presentation.DocumentMathProperties = ReadDocumentMathProperties(archive, presRels, presDir);
        ReadShowProperties(archive, presRels, presDir, presentation);

        // Table styles (keyed by style GUID)
        var tableStyles = new Dictionary<string, TableStyleData>(StringComparer.OrdinalIgnoreCase);
        var tableStylesTarget = OpcRelationships.FirstTargetByType(presRels, TableStylesRelType);
        if (tableStylesTarget is not null)
        {
            var tableStylesPath = ResolveRelationshipTargetZipPath(archive, presDir, tableStylesTarget);
            ReadTableStyles(archive, tableStylesPath, presentation.Theme.ColorScheme, tableStyles);
        }

        // Slide masters → layouts
        var masterRelEntries = presRels.Where(r => r.Type == SlideMasterRelType).ToList();
        bool firstMaster = true;
        // Tracks each master by the normalized zip path it was read from, so an orphaned slide
        // layout (see ResolveOrphanLayout) can be tied back to its real owning master via the
        // layout's own p:sldLayout rels instead of guessing.
        var mastersByPath = new Dictionary<string, SlideMaster>(StringComparer.OrdinalIgnoreCase);
        foreach (var (masterId, _, masterTarget) in masterRelEntries)
        {
            var masterPath = ResolveRelationshipTargetZipPath(archive, presDir, masterTarget);
            var (master, theme) = ReadSlideMaster(archive, masterPath, masterId);
            // MM4: assign the theme to its OWNING master instead of clobbering presentation.Theme.
            // presentation.Theme stays as the first master's theme for backward-compatibility with
            // any consumer that uses it as a fallback (e.g. single-master decks, table styles).
            if (theme is not null)
            {
                master.Theme = theme;
                if (firstMaster)
                    presentation.Theme = theme;
            }
            firstMaster = false;
            presentation.Masters.Add(master);
            mastersByPath[masterPath] = master;

            var masterDir = GetDirectoryName(masterPath);
            var masterRels = OpcRelationships.LoadTargets(archive, GetRelationshipPartPath(masterPath));

            // Use this master's own theme (or fall back to presentation.Theme) for layout parsing.
            var masterEffectiveTheme = master.Theme ?? presentation.Theme;
            var masterColorScheme = masterEffectiveTheme.ColorScheme;
            foreach (var (_, _, layoutTarget) in masterRels.Where(r => r.Type == SlideLayoutRelType))
            {
                var layoutPath = ResolveRelationshipTargetZipPath(archive, masterDir, layoutTarget);
                // round172 F2: key SlideLayout.Id by the layout's own normalized zip PartPath, not
                // the raw relationship id from the OWNING MASTER's .rels file. Every master's
                // .rels is numbered independently starting at "rId1", so in a multi-master deck
                // two different masters' first layouts both got Id=="rId1" -- the 13+ downstream
                // consumers that do presentation.Layouts.Find(l => l.Id == slide.LayoutId) (List.Find
                // returns the FIRST match) then silently resolved every slide attached to the
                // second-or-later master's layout back to the FIRST master's layout instead.
                // layoutPath is a real zip entry path, which is globally unique across the whole
                // package, so this can never collide the way a master-scoped relationship id can.
                // This also matches the convention ResolveOrphanLayout below already uses (it
                // passes layoutPath as the layoutId argument too) -- the normal master-walk loop
                // was the one path in this file that hadn't caught up to it.
                var layout = ReadSlideLayout(archive, layoutPath, layoutPath, master.Id, masterColorScheme, masterEffectiveTheme);
                presentation.Layouts.Add(layout);
            }
        }

        // Slides in order from sldIdLst — two-phase so internal hyperlinks can resolve to Slide.Id.
        // Phase 1: collect ordered (rId, slidePath) pairs and create placeholder Slide objects so we
        //           have a complete allSlides list before parsing shapes.
        // Notes master: retain the native part and expose its placeholder geometry/styles to the
        // shared notes-page planner.  This runs after slide-master themes are loaded so
        // theme-dependent notes styles resolve against the presentation's actual first theme.
        // Re-read show properties after the first master theme is available so a theme-based
        // p:penClr resolves against the authored presentation theme rather than the fallback.
        ReadShowProperties(archive, presRels, presDir, presentation);

        var notesMasterTarget = OpcRelationships.FirstTargetByType(presRels, NotesMasterRelType);
        if (notesMasterTarget is not null)
        {
            var notesMasterPath = ResolveRelationshipTargetZipPath(archive, presDir, notesMasterTarget);
            if (TryReadPackageEntry(archive, notesMasterPath, out var notesMasterBytes))
            {
                presentation.NotesMasterXml = notesMasterBytes;
                var notesMasterXml = OpcXml.TryLoadXml(notesMasterBytes);
                if (notesMasterXml?.Root is { } notesMasterRoot)
                {
                    var notesMasterScheme = presentation.Theme.ColorScheme;
                    var spTree = notesMasterRoot.Element(P + "cSld")?.Element(P + "spTree");
                    if (spTree is not null)
                    {
                        foreach (var shape in ReadShapesFromTree(spTree, archive, notesMasterPath, notesMasterScheme, theme: presentation.Theme))
                            presentation.NotesMasterPlaceholders.Add(shape);
                    }

                    var notesStyle = notesMasterRoot.Element(P + "notesStyle");
                    if (notesStyle is not null)
                    {
                        presentation.NotesMasterTextStyles = new MasterTextStyles();
                        ReadTextStyleLevels(notesStyle, presentation.NotesMasterTextStyles.BodyStyle, notesMasterScheme);
                    }

                    // p:hf — notes/handout header/footer visibility flags. Presentation-wide:
                    // there is no per-notes-slide override in the file format.
                    var notesHfEl = notesMasterRoot.Element(P + "hf");
                    if (notesHfEl is not null)
                    {
                        presentation.NotesHfVisibility = new HfFlags
                        {
                            ShowFooter   = notesHfEl.Attribute("ftr")?.Value    is not "0",
                            ShowDate     = notesHfEl.Attribute("dt")?.Value     is not "0",
                            ShowSlideNum = notesHfEl.Attribute("sldNum")?.Value is not "0",
                            ShowHeader   = notesHfEl.Attribute("hdr")?.Value    is not "0",
                        };
                    }
                }
            }

            var notesMasterRelsPath = GetRelationshipPartPath(notesMasterPath);
            if (TryReadPackageEntry(archive, notesMasterRelsPath, out var notesMasterRelsBytes))
                presentation.NotesMasterRelsXml = notesMasterRelsBytes;
        }

        // Handout master: exposes header/footer/date/slide-number placeholder geometry and text
        // to the handout PDF/print exporter (same pattern as the notes master above). The part is
        // optional — PowerPoint only writes one once the user visits View > Handout Master or sets
        // handout-specific header/footer text.
        var handoutMasterTarget = OpcRelationships.FirstTargetByType(presRels, HandoutMasterRelType);
        if (handoutMasterTarget is not null)
        {
            var handoutMasterPath = ResolveRelationshipTargetZipPath(archive, presDir, handoutMasterTarget);
            if (TryReadPackageEntry(archive, handoutMasterPath, out var handoutMasterBytes))
            {
                // Retained verbatim (before parsing, so an unparseable part is still round-tripped)
                // for PptxPackageWriter to re-emit — see Presentation.HandoutMasterXml.
                presentation.HandoutMasterXml = handoutMasterBytes;
                var handoutMasterXml = OpcXml.TryLoadXml(handoutMasterBytes);
                if (handoutMasterXml?.Root is { } handoutMasterRoot)
                {
                    var handoutMasterScheme = presentation.Theme.ColorScheme;
                    var spTree = handoutMasterRoot.Element(P + "cSld")?.Element(P + "spTree");
                    if (spTree is not null)
                    {
                        foreach (var shape in ReadShapesFromTree(spTree, archive, handoutMasterPath, handoutMasterScheme, theme: presentation.Theme))
                            presentation.HandoutMasterPlaceholders.Add(shape);
                    }

                    // p:hf — handout header/footer visibility flags, independent part from the
                    // notes master's own p:hf even though PowerPoint's UI keeps both in sync.
                    var handoutHfEl = handoutMasterRoot.Element(P + "hf");
                    if (handoutHfEl is not null)
                    {
                        presentation.HandoutHfVisibility = new HfFlags
                        {
                            ShowFooter   = handoutHfEl.Attribute("ftr")?.Value    is not "0",
                            ShowDate     = handoutHfEl.Attribute("dt")?.Value     is not "0",
                            ShowSlideNum = handoutHfEl.Attribute("sldNum")?.Value is not "0",
                            ShowHeader   = handoutHfEl.Attribute("hdr")?.Value    is not "0",
                        };
                    }
                }
            }

            var handoutMasterRelsPath = GetRelationshipPartPath(handoutMasterPath);
            if (TryReadPackageEntry(archive, handoutMasterRelsPath, out var handoutMasterRelsBytes))
                presentation.HandoutMasterRelsXml = handoutMasterRelsBytes;
        }

        var slideRelEntries = presRels.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        var sldIdList = presRoot.Element(P + "sldIdLst")?.Elements(P + "sldId").ToList() ?? new();

        // Build ordered list of (rId, slidePath) for all valid slide entries.
        var slideInfos = new List<(string rId, string slidePath)>();
        var numericIdByRelationshipId = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var sldIdEl in sldIdList)
        {
            var rId = sldIdEl.Attribute(R + "id")?.Value;
            if (string.IsNullOrWhiteSpace(rId))
                continue;

            numericIdByRelationshipId.TryAdd(rId, sldIdEl.Attribute("id")?.Value);
            if (!slideRelEntries.TryGetValue(rId, out var slideRel))
                continue;
            if (slideRel.Type != SlideRelType) continue;
            slideInfos.Add((rId, ResolveRelationshipTargetZipPath(archive, presDir, slideRel.Target)));
        }

        // r448: a package that CARRIES slide parts but resolves none of them is damaged, and must say
        // so instead of opening as an empty deck.
        //
        // Everything above is deliberately tolerant -- missing elements read as absent, and the
        // per-slide catch below keeps one bad slide from costing the whole deck. That tolerance has
        // one intolerable end state: sldIdLst is read with a null-conditional, so a presentation.xml
        // the reader does not recognise (a partially written save, or simply an unexpected namespace)
        // yields ZERO slides and no error at all. The user opens their deck, sees an empty document,
        // and the moment they save, the original is overwritten with nothing.
        //
        // The condition is deliberately narrow. A genuinely slide-less package -- which this writer
        // can produce for an empty Presentation -- has no slide parts either, so it still opens
        // silently. Only the contradiction is rejected: slides on disk, none reachable.
        if (slideInfos.Count == 0 && PackageContainsSlideParts(archive))
        {
            throw new InvalidDataException(
                "This presentation appears to be damaged: it contains slides, but none of them could " +
                "be read. Opening it would show an empty presentation and saving would discard the " +
                "slides it still holds.");
        }

        // Create placeholder slides (with Id set) for the allSlides reference list.
        var allSlides = new List<Slide>(slideInfos.Count);
        foreach (var (rId, _) in slideInfos)
        {
            numericIdByRelationshipId.TryGetValue(rId, out var numericId);
            allSlides.Add(new Slide
            {
                Id = rId,
                NumericId = uint.TryParse(numericId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedId) ? parsedId : null,
            });
        }

        // Build a map from normalized slide part path → Slide.Id (= presentation-level rId).
        // This is used by ResolveHlinkClick to resolve internal slide-jump hyperlinks by part
        // path rather than by filename digit, so reordered decks resolve to the correct slide.
        var slidePartPathToId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rId, slidePath) in slideInfos)
            slidePartPathToId[slidePath] = rId;

        // Phase 2: read each slide, replacing the placeholder with the fully parsed slide.
        for (int si = 0; si < slideInfos.Count; si++)
        {
            var (rId, slidePath) = slideInfos[si];

            Slide slide;
            try
            {
                slide = ReadSlide(archive, slidePath, rId, presentation.Theme.ColorScheme, presentation.Layouts, tableStyles, allSlides, slidePartPathToId, presentation.Theme, mastersByPath,
                    _ => warnings.Add(
                        $"Slide {si + 1} is damaged and was opened blank. Saving over the original " +
                        "would discard whatever it still contains."));
                slide.NumericId = allSlides[si].NumericId;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                // One malformed slide part must not cost the user the whole deck. Keep the
                // placeholder built in phase 1 (correct id, position and numeric id) so the deck
                // still opens with the remaining slides intact and slide-jump hyperlinks resolve.
                slide = allSlides[si];

                // r454: but SAY SO. Recovering silently means the user sees a blank slide, assumes
                // it was always blank, and destroys whatever it held on the next save. PowerPoint
                // recovers too and tells you it did.
                warnings.Add(
                    $"Slide {si + 1} is damaged and was opened blank. Saving over the original would " +
                    "discard whatever it still contains.");
            }

            // Replace the placeholder so hyperlinks referencing this slide still get the same object.
            allSlides[si] = slide;
            presentation.Slides.Add(slide);
        }

        // Build a mapping from sldId integer → rId so we can resolve section membership.
        // sldIdList was built above from p:sldIdLst elements.
        var sldIdToRId = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var sldIdEl in sldIdList)
        {
            var numId = sldIdEl.Attribute("id")?.Value;
            var rId2  = sldIdEl.Attribute(R + "id")?.Value;
            if (!string.IsNullOrWhiteSpace(numId) && !string.IsNullOrWhiteSpace(rId2))
                sldIdToRId[numId] = rId2;
        }

        // Sections from p:extLst / p:ext[@uri="{521415D9-…}"] / p14:sectionLst
        ReadSections(presRoot, sldIdToRId, presentation);
        ReadCustomShows(presRoot, sldIdToRId, presentation);
        ReadRecordingMediaArtifacts(archive, presentation);

        // Comment authors live in a single ppt/commentAuthors.xml part referenced from presRels.
        var cmAuthorsTarget = OpcRelationships.FirstTargetByType(presRels, CommentAuthorsRelType);
        var authorMap = new Dictionary<int, (string name, string initials)>();
        if (cmAuthorsTarget is not null)
        {
            var cmAuthorsPath = ResolveRelationshipTargetZipPath(archive, presDir, cmAuthorsTarget);
            authorMap = ReadCommentAuthors(archive, cmAuthorsPath);
        }

        var modernAuthorsTarget = OpcRelationships.FirstTargetByType(presRels, ModernAuthorsRelType);
        var modernAuthorMap = new Dictionary<string, ModernCommentAuthor>(StringComparer.OrdinalIgnoreCase);
        if (modernAuthorsTarget is not null)
        {
            var modernAuthorsPath = ResolveRelationshipTargetZipPath(archive, presDir, modernAuthorsTarget);
            modernAuthorMap = ReadModernCommentAuthors(archive, modernAuthorsPath);
        }

        // Re-process each slide's comments now that we have the author map.
        // (Comments were NOT parsed in ReadSlide yet — we do it here so authorMap is available.)
        for (int si = 0; si < presentation.Slides.Count; si++)
        {
            var slide = presentation.Slides[si];
            var rId = sldIdList.Count > si ? sldIdList[si].Attribute(R + "id")?.Value : null;
            if (rId is null) continue;
            if (!slideRelEntries.TryGetValue(rId, out var sr)) continue;
            var slidePath2 = ResolveRelationshipTargetZipPath(archive, presDir, sr.Target);
            var slideRels2 = OpcRelationships.LoadTargets(archive, GetRelationshipPartPath(slidePath2));
            var cmTarget = OpcRelationships.FirstTargetByType(slideRels2, CommentsRelType);
            if (cmTarget is not null)
            {
                var cmPath = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(slidePath2), cmTarget);
                ReadSlideComments(archive, cmPath, authorMap, slide.Comments);
            }

            var modernCmTarget = OpcRelationships.FirstTargetByType(slideRels2, ModernCommentsRelType);
            if (modernCmTarget is not null)
            {
                var modernCmPath = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(slidePath2), modernCmTarget);
                ReadModernSlideComments(archive, modernCmPath, modernAuthorMap, slide.Comments);
            }
        }

        return presentation;
    }

    private static void ReadShowProperties(
        ZipArchive archive,
        IReadOnlyList<OpcRelationshipTarget> presentationRelationships,
        string presentationDirectory,
        Presentation presentation)
    {
        var target = OpcRelationships.FirstTargetByType(presentationRelationships, PresPropsRelType);
        if (target is null)
            return;

        var path = ResolveRelationshipTargetZipPath(archive, presentationDirectory, target);
        var document = TryLoadXmlPart(archive, path);
        var showPr = document?.Root?.Element(P + "showPr");
        if (showPr is null)
            return;

        presentation.UseSlideTimings = ReadBooleanOrDefault(showPr.Attribute("useTimings")?.Value, defaultValue: true);
        presentation.ShowWithAnimation = ReadBooleanOrDefault(showPr.Attribute("showAnimation")?.Value, defaultValue: true);
        presentation.ShowWithNarration = ReadBooleanOrDefault(showPr.Attribute("showNarration")?.Value, defaultValue: true);
        presentation.LoopUntilStopped = ReadBooleanOrDefault(showPr.Attribute("loop")?.Value, defaultValue: false);
        presentation.ShowMasterShapes = ReadBooleanOrDefault(showPr.Attribute("showMasterSp")?.Value, defaultValue: true);
        presentation.ShowSpecialPlaceholdersOnTitleSlide = ReadBooleanOrDefault(
            showPr.Attribute("showSpecialPlsOnTitleSld")?.Value,
            defaultValue: false);
        presentation.PresenterPenColor = PptxColorReader.TryReadColor(
            showPr.Element(P + "penClr"),
            presentation.Theme.ColorScheme);
        var browse = showPr.Element(P + "browse");
        var kiosk = showPr.Element(P + "kiosk");
        presentation.ShowType = browse is not null
            ? PresentationShowType.BrowsedByIndividual
            : kiosk is not null
                ? PresentationShowType.BrowsedAtKiosk
                : PresentationShowType.PresentedBySpeaker;
        presentation.ShowBrowseScrollbar = browse is null ||
            ReadBooleanOrDefault(browse.Attribute("showScrollbar")?.Value, defaultValue: true);
        presentation.KioskRestartAfterMilliseconds = kiosk?.Attribute("restart") is { } restart &&
            uint.TryParse(restart.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var restartMinutes)
                ? restartMinutes
                : null;

        var mediaControls = showPr.Element(P14 + "showMediaCtrls")
            ?? showPr.Element(P + "extLst")?
                .Elements(P + "ext")
                .Select(ext => ext.Element(P14 + "showMediaCtrls"))
                .FirstOrDefault(element => element is not null);

        if (mediaControls is not null)
            presentation.ShowMediaControls = ReadBoolean(mediaControls.Attribute("val")?.Value);
    }

    private static bool ReadBooleanOrDefault(string? value, bool defaultValue) =>
        value is null ? defaultValue : ReadBoolean(value);

    /// <summary>
    /// Reads document-level OMML defaults only from a related settings part.
    /// PresentationML normally has no settings relationship; in that normal
    /// case returning null is intentional and preserves Office's authored
    /// source boundary instead of inventing a Cambria Math default.
    /// </summary>
    private static OmmlMathProperties? ReadDocumentMathProperties(
        ZipArchive archive,
        IReadOnlyList<OpcRelationshipTarget> presentationRelationships,
        string presentationDirectory)
    {
        var settingsTarget = presentationRelationships
            .FirstOrDefault(relationship =>
                string.Equals(relationship.Type, SettingsRelType, StringComparison.OrdinalIgnoreCase))
            .Target;
        if (string.IsNullOrWhiteSpace(settingsTarget))
            return null;

        var settingsPath = ResolveRelationshipTargetZipPath(archive, presentationDirectory, settingsTarget);
        var settingsXml = TryLoadXmlPart(archive, settingsPath);
        return settingsXml?.Root is { } root
            ? ReadOmmlMathProperties(root.Element(M + "mathPr"))
            : null;
    }

    private static void ReadRecordingMediaArtifacts(ZipArchive archive, Presentation presentation)
    {
        var document = TryLoadXmlPart(archive, RecordingMediaArtifactsPath);
        if (document?.Root is null || document.Root.Name != FreePRecording + "recordingMediaArtifacts")
        {
            return;
        }

        foreach (var element in document.Root.Elements(FreePRecording + "artifact"))
        {
            if (!Enum.TryParse<PresentationRecordingMediaArtifactKind>(
                    element.Attribute("kind")?.Value,
                    ignoreCase: true,
                    out var kind) ||
                !int.TryParse(element.Attribute("slideIndex")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var slideIndex) ||
                !long.TryParse(element.Attribute("contentLengthBytes")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var length) ||
                !int.TryParse(element.Attribute("durationMs")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var durationMs))
            {
                continue;
            }

            var packagePath = element.Attribute("packagePath")?.Value ?? string.Empty;
            var normalizedPackagePath = ToZipEntryPath(packagePath);
            var payloadBytes = string.IsNullOrWhiteSpace(normalizedPackagePath)
                ? null
                : ReadEntryBytes(archive, normalizedPackagePath);

            presentation.RecordingMediaArtifacts.Add(new PresentationRecordingMediaArtifact(
                kind,
                slideIndex,
                element.Attribute("suggestedFileName")?.Value ?? string.Empty,
                element.Attribute("contentType")?.Value ?? string.Empty,
                normalizedPackagePath,
                length,
                element.Attribute("contentSha256")?.Value ?? string.Empty,
                durationMs,
                element.Attribute("capturedByHost")?.Value ?? string.Empty,
                element.Attribute("statusText")?.Value ?? string.Empty,
                payloadBytes));
        }
    }

    private static PptxPackageSnapshot CapturePackageSnapshot(ZipArchive archive)
    {
        var entries = new List<KeyValuePair<string, byte[]>>();
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrWhiteSpace(entry.FullName) || entry.FullName.EndsWith('/'))
                continue;

            try
            {
                using var source = entry.Open();
                using var ms = new MemoryStream();
                source.CopyTo(ms);
                entries.Add(new KeyValuePair<string, byte[]>(entry.FullName, ms.ToArray()));
            }
            catch
            {
                // Preserve-bag capture should not prevent semantic import.
            }
        }

        return new PptxPackageSnapshot(entries);
    }

    /// <summary>
    /// r448: whether the package physically carries slide parts, independent of whether
    /// presentation.xml manages to reference any. Matched on the conventional path rather than
    /// through relationships, precisely because the relationship graph is what may be damaged.
    /// </summary>
    private static bool PackageContainsSlideParts(ZipArchive archive) =>
        archive.Entries.Any(entry =>
            entry.FullName.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) &&
            entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));

    private static bool TryReadPackageEntry(ZipArchive archive, string path, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        var entry = FindEntry(archive, path);
        if (entry is null)
            return false;

        using var source = entry.Open();
        using var ms = new MemoryStream();
        source.CopyTo(ms);
        bytes = ms.ToArray();
        return bytes.Length > 0;
    }

    // ── Sections ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Parses p14:sectionLst from the presentation.xml extLst and populates
    /// <see cref="Presentation.Sections"/>.  <paramref name="sldIdToRId"/> maps the numeric
    /// sldId integer (as string) to the relationship id so sections can reference Slide.Id.
    /// </summary>
    private static void ReadSections(
        XElement presRoot,
        Dictionary<string, string> sldIdToRId,
        Presentation presentation)
    {
        var extLst = presRoot.Element(P + "extLst");
        if (extLst is null) return;

        foreach (var ext in extLst.Elements(P + "ext"))
        {
            if (ext.Attribute("uri")?.Value != SectionExtUri) continue;

            var sectionLst = ext.Element(P14 + "sectionLst");
            if (sectionLst is null) continue;

            foreach (var sectionEl in sectionLst.Elements(P14 + "section"))
            {
                var section = new PresentationSection
                {
                    Name = sectionEl.Attribute("name")?.Value ?? string.Empty,
                    Id   = sectionEl.Attribute("id")?.Value   ?? Guid.NewGuid().ToString("B").ToUpperInvariant(),
                };

                // p14:sldIdLst holds the slide ids belonging to this section.
                var sldIdLstEl = sectionEl.Element(P14 + "sldIdLst");
                if (sldIdLstEl is not null)
                {
                    foreach (var sldIdEl in sldIdLstEl.Elements(P14 + "sldId"))
                    {
                        // The id= attribute is the numeric sldId integer (same as p:sldId id=).
                        // Translate it to the rId (Slide.Id key space) via the map built from
                        // p:sldIdLst so that section.SlideIds values match Slide.Id exactly.
                        // Dangling references (numeric id not in any p:sldId) are dropped.
                        var numId = sldIdEl.Attribute("id")?.Value;
                        if (!string.IsNullOrWhiteSpace(numId) &&
                            sldIdToRId.TryGetValue(numId, out var rId))
                            section.SlideIds.Add(rId);
                    }
                }

                presentation.Sections.Add(section);
            }
            break; // only one sectionLst ext expected
        }
    }

    // ── Comment authors ──────────────────────────────────────────────────────────

    /// <summary>
    /// Reads ppt/commentAuthors.xml and returns a map of authorId → (name, initials).
    /// </summary>
    private static void ReadCustomShows(
        XElement presRoot,
        Dictionary<string, string> sldIdToRId,
        Presentation presentation)
    {
        var customShowList = presRoot.Element(P + "custShowLst");
        if (customShowList is null)
        {
            return;
        }

        var validSlideIds = sldIdToRId.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var customShowEl in customShowList.Elements(P + "custShow"))
        {
            var customShow = new PresentationCustomShow
            {
                Name = customShowEl.Attribute("name")?.Value ?? string.Empty,
                Id = uint.TryParse(
                    customShowEl.Attribute("id")?.Value,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var parsedId)
                    ? parsedId
                    : (uint)presentation.CustomShows.Count,
            };

            var slideListEl = customShowEl.Element(P + "sldLst");
            if (slideListEl is not null)
            {
                foreach (var slideEl in slideListEl.Elements(P + "sld"))
                {
                    var resolvedSlideId = ResolveCustomShowSlideId(slideEl, sldIdToRId, validSlideIds);
                    if (resolvedSlideId is not null)
                    {
                        customShow.SlideIds.Add(resolvedSlideId);
                    }
                }
            }

            presentation.CustomShows.Add(customShow);
        }
    }

    private static string? ResolveCustomShowSlideId(
        XElement slideEl,
        Dictionary<string, string> sldIdToRId,
        HashSet<string> validSlideIds)
    {
        var relId = slideEl.Attribute(R + "id")?.Value;
        if (!string.IsNullOrWhiteSpace(relId) && validSlideIds.Contains(relId))
        {
            return relId;
        }

        var numericId = slideEl.Attribute("id")?.Value;
        if (!string.IsNullOrWhiteSpace(numericId) && sldIdToRId.TryGetValue(numericId, out var mappedRelId))
        {
            return mappedRelId;
        }

        return null;
    }

    private static Dictionary<int, (string name, string initials)> ReadCommentAuthors(
        ZipArchive archive, string path)
    {
        var result = new Dictionary<int, (string name, string initials)>();
        var xml = TryLoadXmlPart(archive, path);
        if (xml?.Root is null) return result;

        foreach (var cmAuthorEl in xml.Root.Elements(P + "cmAuthor"))
        {
            if (!int.TryParse(cmAuthorEl.Attribute("id")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
            var name     = cmAuthorEl.Attribute("name")?.Value     ?? string.Empty;
            var initials = cmAuthorEl.Attribute("initials")?.Value ?? string.Empty;
            result[id] = (name, initials);
        }

        return result;
    }

    private static Dictionary<string, ModernCommentAuthor> ReadModernCommentAuthors(
        ZipArchive archive, string path)
    {
        var result = new Dictionary<string, ModernCommentAuthor>(StringComparer.OrdinalIgnoreCase);
        var xml = TryLoadXmlPart(archive, path);
        if (xml?.Root is null) return result;

        foreach (var authorEl in xml.Root.Elements(P188 + "author"))
        {
            var id = authorEl.Attribute("id")?.Value;
            if (string.IsNullOrWhiteSpace(id)) continue;

            var name = authorEl.Attribute("name")?.Value ?? string.Empty;
            var initials = authorEl.Attribute("initials")?.Value ?? string.Empty;
            var userId = authorEl.Attribute("userId")?.Value ?? string.Empty;
            var providerId = authorEl.Attribute("providerId")?.Value ?? string.Empty;
            var native = new SlideCommentNativeAuthor(id, name, initials, userId, providerId)
            {
                Attributes = ReadNativeAttributes(authorEl, _ => true),
                ExtensionXml = ReadNativeExtension(authorEl)
            };
            result[id] = new ModernCommentAuthor(id, name, initials, userId, providerId, native);
        }

        return result;
    }

    // ── Slide comments ───────────────────────────────────────────────────────────

    /// <summary>
    /// Reads a ppt/comments/commentN.xml part and appends parsed comments to
    /// <paramref name="comments"/>.  Author names/initials are resolved from
    /// <paramref name="authorMap"/>.
    /// </summary>
    private static void ReadSlideComments(
        ZipArchive archive,
        string path,
        Dictionary<int, (string name, string initials)> authorMap,
        List<SlideComment> comments)
    {
        var xml = TryLoadXmlPart(archive, path);
        if (xml?.Root is null) return;

        foreach (var cmEl in xml.Root.Elements(P + "cm"))
        {
            if (!int.TryParse(cmEl.Attribute("authorId")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var authorId)) authorId = 0;
            if (!int.TryParse(cmEl.Attribute("idx")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx)) idx = 0;

            // BB6: don't silently fabricate an empty author when authorId is not in the map.
            // Preserve the numeric id as a placeholder so identity is not destroyed on round-trip.
            if (!authorMap.TryGetValue(authorId, out var author))
                author = ($"Author {authorId}", $"A{authorId}");

            DateTime? dt = null;
            var dtStr = cmEl.Attribute("dt")?.Value;
            if (!string.IsNullOrWhiteSpace(dtStr) &&
                System.DateTime.TryParse(dtStr, null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed))
                dt = parsed;

            var posEl = cmEl.Element(P + "pos");
            long x = ParseLong(posEl?.Attribute("x")?.Value);
            long y = ParseLong(posEl?.Attribute("y")?.Value);

            var text = cmEl.Element(P + "text")?.Value ?? string.Empty;

            comments.Add(new SlideComment
            {
                AuthorId = authorId,
                Author   = author.name,
                Initials = author.initials,
                Text     = text,
                DateTime = dt,
                Xemu     = x,
                Yemu     = y,
                Idx      = idx,
            });
        }
    }

    private static void ReadModernSlideComments(
        ZipArchive archive,
        string path,
        Dictionary<string, ModernCommentAuthor> authorMap,
        List<SlideComment> comments)
    {
        var xml = TryLoadXmlPart(archive, path);
        if (xml?.Root is null) return;

        foreach (var cmEl in xml.Root.Elements(P188 + "cm"))
        {
            var authorId = cmEl.Attribute("authorId")?.Value ?? string.Empty;
            var author = ResolveModernAuthor(authorMap, authorId);
            var created = ParseDateTime(cmEl.Attribute("created")?.Value);
            var anchorEl = ReadModernAnchorElement(cmEl);
            var posEl = cmEl.Element(P188 + "pos");
            var comment = new SlideComment
            {
                Author = author.Name,
                Initials = author.Initials,
                Text = ReadModernCommentText(cmEl),
                DateTime = created,
                IsResolved = string.Equals(cmEl.Attribute("status")?.Value, "resolved", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(cmEl.Attribute("status")?.Value, "closed", StringComparison.OrdinalIgnoreCase),
                Xemu = ParseLong(posEl?.Attribute("x")?.Value),
                Yemu = ParseLong(posEl?.Attribute("y")?.Value),
                Idx = comments.Count + 1,
                UsesModernCommentSchema = true,
                ModernCommentId = cmEl.Attribute("id")?.Value ?? string.Empty,
                ModernAuthorId = author.Id,
                ModernAuthorUserId = author.UserId,
                ModernAuthorProviderId = author.ProviderId,
                ModernAnchorKind = anchorEl?.Name.LocalName ?? string.Empty,
                ModernAnchorXml = anchorEl?.ToString(SaveOptions.DisableFormatting) ?? string.Empty,
                ModernTextBodyXml = cmEl.Element(P188 + "txBody")?.ToString(SaveOptions.DisableFormatting) ?? string.Empty,
                CanEditModernTextBody = ModernCommentTextCodec.CanEdit(cmEl.Element(P188 + "txBody")),
                NativeMetadata = ReadCommentNativeMetadata(cmEl, authorMap),
            };
            comment.Mentions.AddRange(ModernCommentTextCodec.ReadMentions(cmEl.Element(P188 + "txBody")));

            foreach (var replyEl in cmEl.Element(P188 + "replyLst")?.Elements(P188 + "reply") ?? [])
            {
                var replyAuthorId = replyEl.Attribute("authorId")?.Value ?? string.Empty;
                var replyAuthor = ResolveModernAuthor(authorMap, replyAuthorId);
                comment.Replies.Add(new SlideCommentReply
                {
                    ModernReplyId = replyEl.Attribute("id")?.Value ?? string.Empty,
                    ModernAuthorId = replyAuthor.Id,
                    ModernAuthorUserId = replyAuthor.UserId,
                    ModernAuthorProviderId = replyAuthor.ProviderId,
                    Author = replyAuthor.Name,
                    Initials = replyAuthor.Initials,
                    Text = ReadModernCommentText(replyEl),
                    DateTime = ParseDateTime(replyEl.Attribute("created")?.Value),
                    ModernTextBodyXml = replyEl.Element(P188 + "txBody")?.ToString(SaveOptions.DisableFormatting) ?? string.Empty,
                    CanEditModernTextBody = ModernCommentTextCodec.CanEdit(replyEl.Element(P188 + "txBody")),
                    NativeMetadata = ReadCommentNativeMetadata(replyEl, authorMap),
                });
                comment.Replies[^1].Mentions.AddRange(ModernCommentTextCodec.ReadMentions(replyEl.Element(P188 + "txBody")));
            }

            comments.Add(comment);
        }
    }

    private static SlideCommentNativeMetadata ReadCommentNativeMetadata(
        XElement element, Dictionary<string, ModernCommentAuthor> authors)
    {
        var known = new HashSet<string>(StringComparer.Ordinal)
        {
            "id", "authorId", "status", "created", "startDate", "dueDate", "assignedTo", "complete", "title"
        };
        var extra = ReadNativeAttributes(element, a =>
            a.Name.Namespace != XNamespace.None || !known.Contains(a.Name.LocalName));
        var assignedTo = element.Attribute("assignedTo")?.Value;
        var assignedAuthors = (assignedTo ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(authors.ContainsKey)
            .Select(id => authors[id])
            .Select(a => a.Native!)
            .ToArray();
        return new SlideCommentNativeMetadata
        {
            StartDate = element.Attribute("startDate")?.Value,
            DueDate = element.Attribute("dueDate")?.Value,
            AssignedTo = assignedTo,
            Complete = element.Attribute("complete")?.Value,
            Title = element.Attribute("title")?.Value,
            Status = element.Attribute("status")?.Value,
            ExtensionXml = ReadNativeExtension(element),
            ExtraAttributes = extra,
            Author = authors.TryGetValue(element.Attribute("authorId")?.Value ?? string.Empty, out var author)
                ? author.Native : null,
            AssignedAuthors = assignedAuthors
        };
    }

    private static XAttribute[] NativeNamespaces(XElement element) => element.AncestorsAndSelf()
        .SelectMany(e => e.Attributes().Where(a => a.IsNamespaceDeclaration))
        .GroupBy(a => a.Name).Select(g => g.First()).ToArray();

    private static SlideCommentNativeAttribute[] ReadNativeAttributes(XElement element, Func<XAttribute, bool> include) =>
        NativeNamespaces(element).Concat(element.Attributes().Where(a => !a.IsNamespaceDeclaration && include(a)))
            .Select(a => new SlideCommentNativeAttribute(a.Name.ToString(), a.Value)).ToArray();

    private static string ReadNativeExtension(XElement element)
    {
        if (element.Element(P188 + "extLst") is not { } source)
            return string.Empty;
        var extension = new XElement(source);
        foreach (var ns in NativeNamespaces(element))
            if (extension.Attribute(ns.Name) is null)
                extension.Add(new XAttribute(ns));
        return extension.ToString(SaveOptions.DisableFormatting);
    }

    private static XElement? ReadModernAnchorElement(XElement commentEl)
        => commentEl.Elements()
            .FirstOrDefault(IsModernCommentAnchorElement);

    private static bool IsModernCommentAnchorElement(XElement element)
        => element.Name.LocalName is
            "unknownAnchor" or
            "sldMkLst" or
            "deMkLst" or
            "txMkLst";

    private static ModernCommentAuthor ResolveModernAuthor(
        Dictionary<string, ModernCommentAuthor> authorMap,
        string authorId)
    {
        if (!string.IsNullOrWhiteSpace(authorId) && authorMap.TryGetValue(authorId, out var author))
            return author;

        var suffix = string.IsNullOrWhiteSpace(authorId) ? "unknown" : authorId.Trim('{', '}');
        return new ModernCommentAuthor(authorId, $"Author {suffix}", "A", string.Empty, string.Empty);
    }

    private static string ReadModernCommentText(XElement commentEl)
        => string.Concat(commentEl
            .Element(P188 + "txBody")?
            .Descendants(A + "t")
            .Select(text => text.Value) ?? []);

    private static DateTime? ParseDateTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return DateTime.TryParse(
            value,
            null,
            DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed
            : null;
    }

    // ── Theme ────────────────────────────────────────────────────────────────────

    private static PresentationTheme? ReadTheme(ZipArchive archive, string masterPath)
    {
        var sharedTheme = DrawingMlThemeReader.TryReadThemePart(archive, masterPath, "ppt/theme/theme1.xml");
        if (sharedTheme is null)
            return null;

        var theme = new PresentationTheme
        {
            Name = sharedTheme.Name ?? "Office Theme"
        };

        foreach (var (slot, _) in DrawingMlThemeColorSlotMapper.ColorSchemeElements)
        {
            if (sharedTheme.ColorScheme[slot] is { } color)
                theme.ColorScheme[ToPresentationSlot(slot)] = new SrgbColor(
                    color.ResolvedColor.R,
                    color.ResolvedColor.G,
                    color.ResolvedColor.B);
        }

        theme.FontScheme.MajorLatinFont = sharedTheme.FontScheme.MajorLatinTypeface ?? theme.FontScheme.MajorLatinFont;
        theme.FontScheme.MinorLatinFont = sharedTheme.FontScheme.MinorLatinTypeface ?? theme.FontScheme.MinorLatinFont;

        // Preserve the original a:fontScheme XML (majorFont/minorFont ea/cs typefaces that
        // PresentationFontScheme does not model) so the writer can patch just the latin typeface
        // back in on save instead of discarding ea/cs entirely. Mirrors FreeX's
        // WorkbookTheme.WithFonts patch-preserve pattern.
        theme.NativeFontSchemeXml = sharedTheme.NativeFontSchemeXml;

        // a:fmtScheme (fillStyleLst / lnStyleLst / bgFillStyleLst / effectStyleLst) — needed to
        // resolve p:style/a:fillRef, a:lnRef and a:effectRef on shapes (PowerPoint's Shape Styles
        // gallery) AND so the writer can round-trip the real style lists (e.g. outer shadows)
        // instead of regenerating a generic placeholder fmtScheme on every save.
        if (!string.IsNullOrWhiteSpace(sharedTheme.NativeFormatSchemeXml))
        {
            try
            {
                var fmtScheme = XElement.Parse(sharedTheme.NativeFormatSchemeXml);
                theme.FillStyles = fmtScheme.Element(A + "fillStyleLst")?.Elements().ToList()
                    ?? new List<XElement>();
                theme.LineStyles = fmtScheme.Element(A + "lnStyleLst")?.Elements(A + "ln").ToList()
                    ?? new List<XElement>();
                theme.BackgroundFillStyles = fmtScheme.Element(A + "bgFillStyleLst")?.Elements().ToList()
                    ?? new List<XElement>();
                theme.EffectStyles = fmtScheme.Element(A + "effectStyleLst")?.Elements(A + "effectStyle").ToList()
                    ?? new List<XElement>();
            }
            catch (System.Xml.XmlException)
            {
                // Malformed fmtScheme in a hand-edited or third-party file — leave the style
                // lists empty. ApplyShapeStyleReferences degrades gracefully (fillRef/effectRef
                // become no-ops) rather than failing the whole import.
            }
        }

        return theme;
    }

    private static ThemeColorSlot ToPresentationSlot(DrawingMlThemeColorSlot slot) =>
        slot switch
        {
            DrawingMlThemeColorSlot.Dark1 => ThemeColorSlot.Dk1,
            DrawingMlThemeColorSlot.Light1 => ThemeColorSlot.Lt1,
            DrawingMlThemeColorSlot.Dark2 => ThemeColorSlot.Dk2,
            DrawingMlThemeColorSlot.Light2 => ThemeColorSlot.Lt2,
            DrawingMlThemeColorSlot.Accent1 => ThemeColorSlot.Accent1,
            DrawingMlThemeColorSlot.Accent2 => ThemeColorSlot.Accent2,
            DrawingMlThemeColorSlot.Accent3 => ThemeColorSlot.Accent3,
            DrawingMlThemeColorSlot.Accent4 => ThemeColorSlot.Accent4,
            DrawingMlThemeColorSlot.Accent5 => ThemeColorSlot.Accent5,
            DrawingMlThemeColorSlot.Accent6 => ThemeColorSlot.Accent6,
            DrawingMlThemeColorSlot.Hyperlink => ThemeColorSlot.HLink,
            DrawingMlThemeColorSlot.FollowedHyperlink => ThemeColorSlot.FolHLink,
            _ => ThemeColorSlot.Dk1
        };

    // ── Slide Master ─────────────────────────────────────────────────────────────

    private static (SlideMaster master, PresentationTheme? theme) ReadSlideMaster(
        ZipArchive archive, string masterPath, string masterId)
    {
        var master = new SlideMaster { Id = masterId };
        // Resolve the theme part's own zip path independent of whether it parses. This lets the
        // writer distinguish "no theme part" (ThemePartPath null) from "theme part present but
        // unparseable" (ThemePartPath set, Theme null) and re-emit the original bytes verbatim
        // in the latter case instead of silently overwriting them with a synthesized default
        // theme (see PptxPackageWriter's per-master theme-writing loop).
        master.ThemePartPath = DrawingMlThemeReader.ResolveThemePartPath(archive, masterPath, "ppt/theme/theme1.xml");
        var theme = ReadTheme(archive, masterPath);

        var xml = TryLoadXmlPart(archive, masterPath);
        if (xml?.Root is null) return (master, theme);

        var scheme = theme?.ColorScheme ?? PresentationColorScheme.CreateDefault();

        master.Name = xml.Root.Element(P + "cSld")?.Attribute("name")?.Value ?? string.Empty;

        var bg = xml.Root.Element(P + "cSld")?.Element(P + "bg");
        if (bg is not null) master.Background = ReadBackground(bg, scheme, theme);

        var spTree = xml.Root.Element(P + "cSld")?.Element(P + "spTree");
        if (spTree is not null)
        {
            foreach (var shape in ReadShapesFromTree(spTree, archive, masterPath, scheme, theme: theme))
                master.Placeholders.Add(shape);
        }

        // p:txStyles — master default text styles per placeholder category
        var txStyles = xml.Root.Element(P + "txStyles");
        if (txStyles is not null)
        {
            master.TextStyles = new MasterTextStyles();
            ReadTextStyleLevels(txStyles.Element(P + "titleStyle"), master.TextStyles.TitleStyle, scheme);
            ReadTextStyleLevels(txStyles.Element(P + "bodyStyle"),  master.TextStyles.BodyStyle,  scheme);
            ReadTextStyleLevels(txStyles.Element(P + "otherStyle"), master.TextStyles.OtherStyle, scheme);
        }

        // p:clrMap — master color role mapping
        var clrMap = xml.Root.Element(P + "clrMap");
        if (clrMap is not null)
        {
            master.ColorMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var attr in clrMap.Attributes())
            {
                if (attr.IsNamespaceDeclaration) continue;
                master.ColorMap[attr.Name.LocalName] = attr.Value;
            }
        }

        return (master, theme);
    }

    // ── p:txStyles parsing ────────────────────────────────────────────────────────

    /// <summary>
    /// Parses a p:titleStyle / p:bodyStyle / p:otherStyle element (or any element that holds
    /// a:lvl1pPr .. a:lvl9pPr) into a <see cref="TextStyleLevels"/> instance.
    /// </summary>
    private static void ReadTextStyleLevels(XElement? styleEl, TextStyleLevels levels, PresentationColorScheme scheme)
    {
        if (styleEl is null) return;
        if (ParseLongNullable(styleEl.Element(A + "defPPr")?.Attribute("defTabSz")?.Value) is > 0 and { } defaultTab)
            levels.DefaultTabSizeEmu = defaultTab;
        for (int i = 1; i <= 9; i++)
        {
            var lvlEl = styleEl.Element(A + $"lvl{i}pPr");
            if (lvlEl is null) continue;
            levels[i - 1] = ReadTextStyleLevel(lvlEl, scheme);
        }
    }

    /// <summary>
    /// Reads one <c>a:spcBef</c>/<c>a:spcAft</c>/<c>a:lnSpc</c> element into its points and
    /// percent forms. <c>a:spcPts</c> is hundredths of a point and <c>a:spcPct</c> is
    /// 1000ths-of-a-percent (ECMA-376 §21.1.2.2.9); the two children are mutually exclusive, so
    /// exactly one of the returned values is non-null. <paramref name="preferPercent"/> selects
    /// which child wins should a malformed file carry both — a:lnSpc is overwhelmingly authored
    /// as a percentage, spcBef/spcAft as points.
    /// </summary>
    private static (double? Points, double? Percent) ReadSpacing(XElement? spacingEl, bool preferPercent = false)
    {
        if (spacingEl is null)
            return (null, null);

        double? points = int.TryParse(
            spacingEl.Element(A + "spcPts")?.Attribute("val")?.Value,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var rawPoints) ? rawPoints / 100.0 : null;
        double? percent = int.TryParse(
            spacingEl.Element(A + "spcPct")?.Attribute("val")?.Value,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var rawPercent) ? rawPercent / 1000.0 : null;

        if (points is not null && (percent is null || !preferPercent))
            return (points, null);
        return percent is not null ? (null, percent) : (null, null);
    }

    private static List<TabStop> ReadTabStops(XElement tabs)
    {
        var result = new List<TabStop>();
        foreach (var tab in tabs.Elements(A + "tab"))
        {
            if (!long.TryParse(tab.Attribute("pos")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var position))
                continue;
            result.Add(new TabStop
            {
                PositionEmu = position,
                Alignment = tab.Attribute("algn")?.Value switch
                {
                    "ctr" => TabStopAlignment.Center,
                    "r" => TabStopAlignment.Right,
                    "dec" => TabStopAlignment.Decimal,
                    _ => TabStopAlignment.Left
                }
            });
        }
        return result;
    }

    private static TextStyleLevel ReadTextStyleLevel(XElement lvlEl, PresentationColorScheme scheme)
    {
        var level = new TextStyleLevel();

        // Paragraph spacing defaults (a:lnSpc / a:spcBef / a:spcAft) — PowerPoint's stock body
        // placeholder authors spcBef here, so a deck can depend entirely on this level for it.
        (level.SpaceBeforePt, level.SpaceBeforePercent) = ReadSpacing(lvlEl.Element(A + "spcBef"));
        (level.SpaceAfterPt, level.SpaceAfterPercent) = ReadSpacing(lvlEl.Element(A + "spcAft"));
        (level.LineSpacingPointsExact, level.LineSpacingPercent) =
            ReadSpacing(lvlEl.Element(A + "lnSpc"), preferPercent: true);

        // Paragraph-level attributes
        var algnStr = lvlEl.Attribute("algn")?.Value;
        if (!string.IsNullOrWhiteSpace(algnStr))
            level.Align = algnStr switch
            {
                "ctr"  => TextAlign.Center,
                "r"    => TextAlign.Right,
                "just" => TextAlign.Justify,
                "dist" => TextAlign.Distributed,
                "l"    => TextAlign.Left,
                _      => (TextAlign?)null
            };

        level.RightToLeft = ParseNullableBoolean(lvlEl.Attribute("rtl")?.Value);

        if (ParseLongNullable(lvlEl.Attribute("marL")?.Value) is { } ml)  level.MarginLeftEmu = ml;
        if (ParseLongNullable(lvlEl.Attribute("indent")?.Value) is { } ind) level.IndentEmu    = ind;
        if (ParseLongNullable(lvlEl.Attribute("defTabSz")?.Value) is > 0 and { } tabSize)
            level.DefaultTabSizeEmu = tabSize;

        if (lvlEl.Element(A + "tabLst") is { } tabs)
            level.TabStops = ReadTabStops(tabs);

        // Bullet
        if (lvlEl.Element(A + "buNone") is not null)
            level.BulletKind = BulletKind.None;
        else if (lvlEl.Element(A + "buChar") is { } buChar)
        {
            level.BulletKind = BulletKind.Char;
            level.BulletChar = buChar.Attribute("char")?.Value ?? "•";
        }
        else if (lvlEl.Element(A + "buAutoNum") is { } buAutoNum2)
        {
            level.BulletKind = BulletKind.Auto;
            level.AutoNumType = PptxAutoNumberTypeCodec.Parse(buAutoNum2.Attribute("type")?.Value);
        }

        // Wave 19A: extended bullet style fields
        if (lvlEl.Element(A + "buClrTx") is not null)
        {
            level.BulletColorFollowsText = true;
            level.BulletColor = null;
        }
        else if (lvlEl.Element(A + "buClr") is { } buClrL)
        {
            level.BulletColor = PptxColorReader.TryReadColor(buClrL, scheme);
        }

        if (lvlEl.Element(A + "buSzTx") is not null)
        {
            level.BulletSizeFollowsText = true;
            level.BulletSizePt = null;
            level.BulletSizePct = null;
        }
        else if (lvlEl.Element(A + "buSzPts") is { } buSzPtsL &&
                 int.TryParse(buSzPtsL.Attribute("val")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var szPtsL) &&
                 szPtsL > 0)
        {
            level.BulletSizePt = szPtsL / 100.0;
            level.BulletSizePct = null;
        }
        else if (lvlEl.Element(A + "buSzPct") is { } buSzPctL &&
                 int.TryParse(buSzPctL.Attribute("val")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var szPctL))
        {
            level.BulletSizePct = szPctL;
        }

        if (lvlEl.Element(A + "buFontTx") is not null)
        {
            level.BulletFontFollowsText = true;
            level.BulletFontFamily = null;
        }
        else if (lvlEl.Element(A + "buFont") is { } buFontL)
        {
            level.BulletFontFamily = buFontL.Attribute("typeface")?.Value;
        }

        // a:defRPr — default run properties
        var defRPr = lvlEl.Element(A + "defRPr");
        if (defRPr is not null)
        {
            if (int.TryParse(defRPr.Attribute("sz")?.Value,
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var sz) && sz > 0)
                level.FontSizePt = sz / 100.0;

            var bVal = defRPr.Attribute("b")?.Value;
            if (OoxmlBooleanLexical.IsTrue(bVal))  level.Bold = true;
            else if (bVal is "0" or "false") level.Bold = false;

            var iVal = defRPr.Attribute("i")?.Value;
            if (OoxmlBooleanLexical.IsTrue(iVal))  level.Italic = true;
            else if (iVal is "0" or "false") level.Italic = false;

            var solidFill = defRPr.Element(A + "solidFill");
            if (solidFill is not null)
                level.Color = PptxColorReader.TryReadColor(solidFill, scheme);

            level.LatinFont = defRPr.Element(A + "latin")?.Attribute("typeface")?.Value;
        }

        return level;
    }

    // ── Slide Layout ─────────────────────────────────────────────────────────────

    private static SlideLayout ReadSlideLayout(
        ZipArchive archive, string layoutPath, string layoutId, string masterId, PresentationColorScheme scheme,
        PresentationTheme? theme = null)
    {
        var layout = new SlideLayout { Id = layoutId, MasterId = masterId, PartPath = layoutPath };

        var xml = TryLoadXmlPart(archive, layoutPath);
        if (xml?.Root is null) return layout;

        layout.Name = xml.Root.Element(P + "cSld")?.Attribute("name")?.Value ?? string.Empty;
        layout.LayoutType = MapLayoutType(xml.Root.Attribute("type")?.Value);

        var bg = xml.Root.Element(P + "cSld")?.Element(P + "bg");
        if (bg is not null) layout.Background = ReadBackground(bg, scheme, theme);

        var spTree = xml.Root.Element(P + "cSld")?.Element(P + "spTree");
        if (spTree is not null)
        {
            foreach (var shape in ReadShapesFromTree(spTree, archive, layoutPath, scheme, theme: theme))
                layout.Placeholders.Add(shape);
        }

        // p:clrMapOvr — per-layout color map override (same shape as the per-slide one:
        // <a:overrideClrMapping .../> → explicit override, <a:masterClrMapping/> or absent → inherit).
        layout.ColorMapOverride = ReadColorMapOverride(xml.Root);

        // p:sldLayout/@showMasterSp — per-layout master decoration visibility ("Hide Background
        // Graphics" authored against the layout in Slide Master view). OOXML defaults to true;
        // only an explicit "0"/"false" turns it off.
        layout.ShowMasterShapes = ReadBooleanOrDefault(xml.Root.Attribute("showMasterSp")?.Value, defaultValue: true);

        return layout;
    }

    /// <summary>
    /// Reads a <c>p:clrMapOvr</c> child of <paramref name="root"/> (the <c>p:sld</c> or
    /// <c>p:sldLayout</c> root element) into a role→slot dictionary, or null when the element
    /// is absent or carries <c>a:masterClrMapping</c> (inherit the parent's color map).
    /// </summary>
    private static Dictionary<string, string>? ReadColorMapOverride(XElement root)
    {
        var clrMapOvrEl = root.Element(P + "clrMapOvr");
        var overrideEl = clrMapOvrEl?.Element(A + "overrideClrMapping");
        if (overrideEl is null) return null;

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var attr in overrideEl.Attributes())
        {
            if (attr.IsNamespaceDeclaration) continue;
            map[attr.Name.LocalName] = attr.Value;
        }
        return map;
    }

    // ── Slide ────────────────────────────────────────────────────────────────────

    private static Slide ReadSlide(
        ZipArchive archive, string slidePath, string slideId,
        PresentationColorScheme scheme, List<SlideLayout> layouts,
        Dictionary<string, TableStyleData>? tableStyles = null,
        List<Slide>? allSlides = null,
        IReadOnlyDictionary<string, string>? slidePartPathToId = null,
        PresentationTheme? theme = null,
        IReadOnlyDictionary<string, SlideMaster>? mastersByPath = null,
        // r454: where a damaged slide is REPORTED. Passed in rather than detected by the caller,
        // because the caller would have to parse the part a second time to learn what this method
        // already knows -- and these decks reach hundreds of slides, so paying a double parse on
        // every healthy open to describe a rare damaged one is the wrong trade.
        Action<string>? reportUnreadablePart = null)
    {
        var slide = new Slide { Id = slideId };

        var xml = TryLoadXmlPart(archive, slidePath);
        if (xml?.Root is null)
        {
            // The quiet path: a slide part that will not parse yields a BLANK slide and never throws,
            // so the per-slide catch in the caller is not even reached. Once this has returned, a
            // slide blank because it was damaged is indistinguishable from one the author left blank
            // -- which is precisely what made the loss invisible.
            reportUnreadablePart?.Invoke(slidePath);
            return slide;
        }

        // r601: the part parsed, but it is not a SLIDE. Found by giving a slide part another part's
        // XML -- valid zip, well-formed XML, wrong schema, the shape a buggy writer or a bad merge
        // produces. TryLoadXmlPart returns a document, so the check above cannot see it, and every
        // p:sld-relative lookup below then finds nothing: the slide reads BLANK and silently.
        //
        // r454 built the reporting for exactly this harm and said so -- "a slide blank because it was
        // damaged is indistinguishable from one the author left blank, which is precisely what made
        // the loss invisible" -- but it fires only when the part will not parse at all. The root
        // element name is a decisive test with no false positives: a slide part whose root is not
        // p:sld is wrong whatever else it contains, unlike "declares nothing", which is legitimate
        // for many parts.
        if (xml.Root.Name != P + "sld")
        {
            reportUnreadablePart?.Invoke(slidePath);
            return slide;
        }

        slide.IsHidden = xml.Root.Attribute("show")?.Value is { } show &&
            (show == "0" || string.Equals(show, "false", StringComparison.OrdinalIgnoreCase));

        // Layout via rels
        var slideRels = OpcRelationships.LoadTargets(archive, GetRelationshipPartPath(slidePath));
        var layoutTarget = OpcRelationships.FirstTargetByType(slideRels, SlideLayoutRelType);
        if (layoutTarget is not null)
        {
            var layoutPath = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(slidePath), layoutTarget);
            // Match with our loaded layouts by exact normalized path (PartPath).
            slide.LayoutId = MatchLayoutIdByPath(
                archive, layoutPath, layouts, mastersByPath ?? EmptyMastersByPath, scheme, theme);
        }

        var bg = xml.Root.Element(P + "cSld")?.Element(P + "bg");
        if (bg is not null) slide.Background = ReadBackground(bg, scheme, theme);

        var slideDir = GetDirectoryName(slidePath);
        var spTree = xml.Root.Element(P + "cSld")?.Element(P + "spTree");
        if (spTree is not null)
        {
            foreach (var shape in ReadShapesFromTree(spTree, archive, slidePath, scheme, tableStyles, slideRels, allSlides, slideDir, slidePartPathToId, theme: theme))
                slide.Shapes.Add(shape);
        }

        // Transition — may be a plain p:transition (legacy) or wrapped in mc:AlternateContent (modern).
        // AC1: resolve mc:AlternateContent → use mc:Choice p:transition (has p14:dur); fall back to
        // mc:Fallback p:transition or a bare p:transition for files written without the extension.
        slide.Transition = ResolveTransitionEl(xml.Root, archive, slideRels, slidePath);

        // Animations (main sequence only)
        var timingEl = xml.Root.Element(P + "timing");
        if (timingEl is not null)
        {
            ReadAnimations(timingEl, slide);
            slide.AnimationBuildListXml = timingEl.Element(P + "bldLst")?.ToString(SaveOptions.DisableFormatting);
        }

        // Speaker notes — follow notesSlide relationship if present
        var notesTarget = OpcRelationships.FirstTargetByType(slideRels, NotesSlideRelType);
        if (notesTarget is not null)
        {
            var notesPath = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(slidePath), notesTarget);
            ReadNotesSlide(slide, archive, notesPath, scheme, allSlides, slidePartPathToId);
        }

        // p:hf — header/footer visibility flags
        var hfEl = xml.Root.Element(P + "hf");
        if (hfEl is not null)
        {
            slide.HfVisibility = new HfFlags
            {
                ShowFooter   = hfEl.Attribute("ftr")?.Value    is not "0",
                ShowDate     = hfEl.Attribute("dt")?.Value     is not "0",
                ShowSlideNum = hfEl.Attribute("sldNum")?.Value is not "0",
                ShowHeader   = OoxmlBooleanLexical.IsTrue(hfEl.Attribute("hdr")?.Value),
            };
        }

        // p:clrMapOvr — per-slide color map override
        // <p:clrMapOvr><a:overrideClrMapping .../></p:clrMapOvr>  → override map
        // <p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>        → use master (null)
        slide.ColorMapOverride = ReadColorMapOverride(xml.Root);

        // p:sld/@showMasterSp, @showMasterPhAnim — per-slide master decoration visibility.
        // OOXML defaults both to true; only an explicit "0"/"false" turns them off.
        slide.ShowMasterShapes = ReadBooleanOrDefault(xml.Root.Attribute("showMasterSp")?.Value, defaultValue: true);
        slide.ShowMasterPhAnim = ReadBooleanOrDefault(xml.Root.Attribute("showMasterPhAnim")?.Value, defaultValue: true);

        return slide;
    }

    // ── Notes slide ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Reads the body placeholder txBody, both placeholders' position/size/rotation overrides,
    /// and any other notes-page shape FreeP does not model, from a
    /// ppt/notesSlides/notesSlideN.xml part, setting <see cref="Slide.Notes"/>,
    /// <see cref="Slide.NotesBodyGeometryOverride"/>, <see cref="Slide.NotesSlideImageGeometryOverride"/>
    /// and <see cref="Slide.NotesExtraShapesXml"/> on <paramref name="slide"/>.
    /// Leaves all four untouched when the part is missing or contains no shapes.
    /// Tolerates slides with no notes without throwing.
    /// </summary>
    private static void ReadNotesSlide(
        Slide slide, ZipArchive archive, string notesPath, PresentationColorScheme scheme,
        List<Slide>? allSlides, IReadOnlyDictionary<string, string>? slidePartPathToId)
    {
        var xml = TryLoadXmlPart(archive, notesPath);
        if (xml?.Root is null) return;

        // p:notes/p:cSld/p:spTree contains shape elements.
        // The body placeholder (p:ph type="body") holds the notes text.
        var spTree = xml.Root.Element(P + "cSld")?.Element(P + "spTree");
        if (spTree is null) return;

        // The two placeholder elements FreeP models (rebuilt on write from the fields above).
        // Everything else in spTree is preserved verbatim below (freep-notes-master F1) instead
        // of being silently discarded, matching the first-one-wins behavior this loop already
        // had for each placeholder before extra-shape tracking was added.
        XElement? sldImgPlaceholderEl = null;
        XElement? bodyPlaceholderEl = null;

        foreach (var spEl in spTree.Elements(P + "sp"))
        {
            var ph = spEl.Element(P + "nvSpPr")?.Element(P + "nvPr")?.Element(P + "ph");
            if (ph is null) continue;

            var phType = ph.Attribute("type")?.Value;

            if (phType == "sldImg")
            {
                // The explicit slide-image placeholder form (what PowerPoint itself always
                // writes). Carries no text -- only its geometry override matters.
                if (sldImgPlaceholderEl is null)
                {
                    sldImgPlaceholderEl = spEl;
                    slide.NotesSlideImageGeometryOverride = ReadNotesPlaceholderGeometryOverride(spEl.Element(P + "spPr"));
                }
                continue;
            }

            // body placeholder: type="body" or omitted (idx defaults to body placeholder when idx > 0 is absent)
            // We match explicitly on "body" or absent-type with idx != 0 (slide-image is usually idx=0).
            if (phType is null or "body")
            {
                // Skip the slide-image placeholder (idx="0" without type or type="sldImg").
                var idxStr = ph.Attribute("idx")?.Value;
                if (string.IsNullOrEmpty(idxStr) && phType is null)
                {
                    // slide-image: no type, no idx or idx=0 (legacy/malformed form) -- still
                    // capture its geometry override.
                    if (sldImgPlaceholderEl is null)
                    {
                        sldImgPlaceholderEl = spEl;
                        slide.NotesSlideImageGeometryOverride = ReadNotesPlaceholderGeometryOverride(spEl.Element(P + "spPr"));
                    }
                    continue;
                }

                if (bodyPlaceholderEl is null)
                {
                    bodyPlaceholderEl = spEl;

                    // Capture the body placeholder's geometry override regardless of whether it
                    // turns out to carry real text below.
                    slide.NotesBodyGeometryOverride = ReadNotesPlaceholderGeometryOverride(spEl.Element(P + "spPr"));

                    var txBody = spEl.Element(P + "txBody");
                    if (txBody is not null)
                    {
                        var notesRels = OpcRelationships.LoadTargets(archive, GetRelationshipPartPath(notesPath));
                        var body = ReadTxBody(txBody, scheme, notesRels, allSlides,
                            GetDirectoryName(notesPath), slidePartPathToId, archive, notesPath);
                        // Only treat as notes if there is actual text (ignore fully empty bodies).
                        if (body.Paragraphs.Count > 0 &&
                            body.Paragraphs.Any(para => para.Runs.Count > 0 && para.Runs.Any(r => !string.IsNullOrEmpty(r.Text))))
                        {
                            slide.Notes = body;
                        }
                    }
                }
                continue;
            }
        }

        // Anything in spTree besides the group-shape header and the two placeholders above is
        // content FreeP does not model on the notes page -- extra text boxes, pictures, drawn
        // shapes, or standard-but-unmodeled placeholders (footer/date/slide-number). Preserve it
        // verbatim so a save doesn't silently delete it (freep-notes-master F1).
        var extraShapes = spTree.Elements()
            .Where(el => el.Name.LocalName is not ("nvGrpSpPr" or "grpSpPr"))
            .Where(el => !ReferenceEquals(el, sldImgPlaceholderEl) && !ReferenceEquals(el, bodyPlaceholderEl))
            .ToList();

        slide.NotesExtraShapesXml = extraShapes.Count > 0
            ? new XElement("notesExtraShapes", extraShapes).ToString(SaveOptions.DisableFormatting)
            : null;
    }

    /// <summary>
    /// Reads a per-slide notes placeholder's position/size/rotation override from its
    /// <c>p:spPr/a:xfrm</c>. Returns null when <paramref name="spPr"/> is absent or carries no
    /// <c>a:xfrm</c> (the common case -- no override, inherit the notes master's placeholder
    /// geometry for this placeholder).
    /// </summary>
    private static NotesPlaceholderGeometryOverride? ReadNotesPlaceholderGeometryOverride(XElement? spPr)
    {
        var xfrm = spPr?.Element(A + "xfrm");
        if (xfrm is null) return null;

        var off = xfrm.Element(A + "off");
        var ext = xfrm.Element(A + "ext");

        double rotationDeg = 0;
        if (long.TryParse(xfrm.Attribute("rot")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rotRaw))
            rotationDeg = rotRaw / 60000.0;

        return new NotesPlaceholderGeometryOverride(
            ParseLong(off?.Attribute("x")?.Value),
            ParseLong(off?.Attribute("y")?.Value),
            ParseLong(ext?.Attribute("cx")?.Value),
            ParseLong(ext?.Attribute("cy")?.Value),
            rotationDeg);
    }

    /// <summary>
    /// Matches a slide to its layout by exact normalized OPC part path, then by bare file name.
    /// When neither matches a layout reached by walking the presentation's slide masters (a real
    /// file can still declare a layout relationship the master walk never reaches), reads the
    /// layout directly from the part the slide's own relationship names -- see
    /// <see cref="ResolveOrphanLayout"/> -- instead of silently reassigning the slide to an
    /// unrelated layout.
    /// </summary>
    private static string? MatchLayoutIdByPath(
        ZipArchive archive, string layoutPath, List<SlideLayout> layouts,
        IReadOnlyDictionary<string, SlideMaster> mastersByPath,
        PresentationColorScheme scheme, PresentationTheme? theme)
    {
        // Primary: exact path match against the stored PartPath.
        var match = layouts.Find(l => string.Equals(l.PartPath, layoutPath, StringComparison.OrdinalIgnoreCase));
        if (match is not null) return match.Id;
        // Fallback: match by file name only (handles minor path normalization differences).
        var seg = layoutPath.Split('/').Last();
        match = layouts.Find(l => string.Equals(l.PartPath.Split('/').Last(), seg, StringComparison.OrdinalIgnoreCase));
        if (match is not null) return match.Id;
        return ResolveOrphanLayout(archive, layoutPath, layouts, mastersByPath, scheme, theme);
    }

    /// <summary>
    /// Reads a slide layout directly from <paramref name="layoutPath"/> when the slide's declared
    /// layout relationship could not be matched against the layouts reached by walking the
    /// presentation's slide masters. This covers real-world/hand-edited packages where a slide's
    /// layout part exists in the zip but isn't reachable through the master-side relationship walk
    /// (e.g. divergent relative-path resolution). Ties the new layout back to its real owning
    /// master by following the layout part's own <c>slideMaster</c> relationship; falls back to
    /// the first known master/theme (matching this reader's existing single-master-deck fallback
    /// convention) only when that relationship is missing or unresolvable. Returns null -- leaving
    /// the slide's LayoutId unresolved, which <c>PlaceholderResolver</c> already tolerates by
    /// falling back to master-wide placeholder matching -- only when the part truly isn't present
    /// in the package.
    /// </summary>
    private static string? ResolveOrphanLayout(
        ZipArchive archive, string layoutPath, List<SlideLayout> layouts,
        IReadOnlyDictionary<string, SlideMaster> mastersByPath,
        PresentationColorScheme scheme, PresentationTheme? theme)
    {
        // A truly missing part (as opposed to one merely unreached by the master walk) keeps the
        // existing "unresolved layout" degrade path rather than fabricating an empty layout entry.
        var layoutXml = TryLoadXmlPart(archive, layoutPath);
        if (layoutXml?.Root is null) return null;

        string? masterId = layouts.Count > 0 ? layouts[0].MasterId : null;
        var resolvedTheme = theme;

        var layoutRels = OpcRelationships.LoadTargets(archive, GetRelationshipPartPath(layoutPath));
        var masterTarget = OpcRelationships.FirstTargetByType(layoutRels, SlideMasterRelType);
        if (masterTarget is not null)
        {
            var resolvedMasterPath = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(layoutPath), masterTarget);
            if (mastersByPath.TryGetValue(resolvedMasterPath, out var owningMaster))
            {
                masterId = owningMaster.Id;
                resolvedTheme = owningMaster.Theme ?? theme;
            }
        }

        var newLayout = ReadSlideLayout(
            archive, layoutPath, layoutPath, masterId ?? string.Empty,
            resolvedTheme?.ColorScheme ?? scheme, resolvedTheme);

        // Guard against re-adding the same orphan path if more than one slide references it --
        // after the first slide resolves it, later slides hit the exact-path match above instead.
        if (!layouts.Exists(l => string.Equals(l.PartPath, layoutPath, StringComparison.OrdinalIgnoreCase)))
            layouts.Add(newLayout);
        return newLayout.Id;
    }

    // ── Shape tree ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Maximum nesting of &lt;p:grpSp&gt; groups honoured while reading a shape tree.
    /// <para>
    /// Group shapes nest arbitrarily in the file format, and the reader descends one call frame per
    /// level. A .pptx with a few thousand nested groups — tiny on disk and easy to produce — would
    /// otherwise overflow the stack. StackOverflowException cannot be caught in .NET: it kills the
    /// process instantly, bypassing the load-failure handling that turns every other malformed-file
    /// fault into an error message. Real decks nest a handful of levels, so stopping here costs
    /// nothing real and removes an unrecoverable failure.
    /// </para>
    /// </summary>
    private const int MaxShapeGroupNestingDepth = 64;

    /// <summary>
    /// r501: the same ceiling for a SmartArt point chain. A diagram's hierarchy is rebuilt by
    /// recursion over parent-of connections, so its depth is chosen by the file. Real diagrams are
    /// a handful of levels deep -- an organisation chart that reached 64 would be unreadable -- so
    /// stopping here costs nothing real and removes an unrecoverable failure.
    /// </summary>
    private const int MaxSmartArtNodeDepth = 64;

    private static IEnumerable<SlideShape> ReadShapesFromTree(
        XElement spTree, ZipArchive archive, string partPath, PresentationColorScheme scheme,
        Dictionary<string, TableStyleData>? tableStyles = null,
        IReadOnlyList<OpcRelationshipTarget>? slideRels = null,
        List<Slide>? allSlides = null,
        string? slideDir = null,
        IReadOnlyDictionary<string, string>? slidePartPathToId = null,
        int groupDepth = 0,
        PresentationTheme? theme = null,
        IReadOnlyList<OpcRelationshipTarget>? partRels = null)
    {
        if (groupDepth > MaxShapeGroupNestingDepth)
            yield break;

        partRels ??= slideRels
            ?? OpcRelationships.LoadTargets(archive, GetRelationshipPartPath(partPath));
        foreach (var child in spTree.Elements())
        {
            // Theme 21: mc:AlternateContent at shape-tree level wraps OLE objects (and some
            // modern elements that older PowerPoint cannot read).  We look for the first
            // recognisable element in mc:Choice; if none found we fall back to mc:Fallback.
            var effectiveEl = child;
            XElement? mcChoiceEl = null;   // EA3: capture mc:Choice for Requires token
            XElement? mcFallbackEl = null;
            if (child.Name == MC + "AlternateContent")
            {
                mcChoiceEl = child.Element(MC + "Choice");
                mcFallbackEl = child.Element(MC + "Fallback")?.Elements().FirstOrDefault();
                var choiceChild = mcChoiceEl?.Elements().FirstOrDefault();
                if (choiceChild is not null)
                    effectiveEl = choiceChild;
                else
                {
                    var fallbackChild = child.Element(MC + "Fallback")?.Elements().FirstOrDefault();
                    if (fallbackChild is not null)
                        effectiveEl = fallbackChild;
                }
            }

            SlideShape? shape = effectiveEl.Name.LocalName switch
            {
                "sp"           => ReadSp(effectiveEl, scheme, slideRels, allSlides, slideDir, slidePartPathToId, archive, partPath, theme),
                "pic"          => ReadPic(effectiveEl, archive, partPath, scheme,
                                      partRels, slideRels, allSlides, slideDir, slidePartPathToId),
                "cxnSp"        => ReadCxnSp(effectiveEl, scheme, slideRels, allSlides, slideDir, slidePartPathToId, archive, partPath, theme),
                "grpSp"        => ReadGrpSp(effectiveEl, archive, partPath, scheme, tableStyles,
                                      partRels, slideRels, allSlides, slideDir, slidePartPathToId,
                                      groupDepth, theme),
                // EA3: pass mcChoiceEl so ReadGraphicFrame can capture the Requires token
                "graphicFrame" => ReadGraphicFrame(effectiveEl, archive, partPath, scheme, tableStyles,
                                      partRels, slideRels, allSlides, slideDir, slidePartPathToId,
                                      wasAlternateContent: child != effectiveEl, mcChoiceEl: mcChoiceEl,
                                      alternateContentFallbackXml: mcFallbackEl?.ToString(SaveOptions.DisableFormatting)),
                // Wave 25A: ink annotations arrive as p:contentPart (possibly inside mc:AlternateContent)
                "contentPart"  => ReadContentPartInk(
                                      child, effectiveEl, archive, partPath, partRels, mcChoiceEl),
                _ => null
            };

            if (shape is not null)
                yield return shape;
        }
    }

    // ── Hyperlink resolution from slide rels ─────────────────────────────────────

    /// <summary>
    /// Resolves an <c>a:hlinkClick</c> element from a slide's relationship list into a
    /// <see cref="Hyperlink"/> model object.
    /// External hyperlinks use TargetMode="External" and rel type .../hyperlink.
    /// Internal slide jumps use rel type .../slide (with an optional action attribute).
    /// Returns null when the rId is missing or the rels list is null.
    /// </summary>
    /// <param name="slideDir">
    /// Directory of the slide part (e.g. "ppt/slides") used to resolve relative rel targets
    /// to absolute OPC part paths when <paramref name="slidePartPathToId"/> is provided.
    /// </param>
    /// <param name="slidePartPathToId">
    /// Maps absolute normalized OPC part paths (e.g. "ppt/slides/slide3.xml") to their
    /// Slide.Id (= presentation-level rId). When supplied, internal slide-jump targets are
    /// resolved by part path rather than by filename digit, which is order-independent and
    /// correct for reordered decks (where slideN.xml filename ≠ presentation order).
    /// </param>
    private static Hyperlink? ResolveHlinkClick(
        XElement? hlinkEl,
        IReadOnlyList<OpcRelationshipTarget>? slideRels,
        List<Slide>? allSlides,
        string? slideDir = null,
        IReadOnlyDictionary<string, string>? slidePartPathToId = null)
    {
        if (hlinkEl is null) return null;

        var rId     = hlinkEl.Attribute(R + "id")?.Value;
        var action  = hlinkEl.Attribute("action")?.Value;
        var tooltip = hlinkEl.Attribute("tooltip")?.Value;

        // action="ppaction://hlinksldjump" with empty rId is a slide-jump with a rels entry.
        // Also handle action-only with no rId.
        bool isSlideJumpAction = action?.Contains("hlinksldjump", StringComparison.OrdinalIgnoreCase) == true;

        if (!string.IsNullOrEmpty(rId))
        {
            if (slideRels is null) return null;
            var rel = slideRels.FirstOrDefault(r => r.Id == rId);
            if (rel == default) return null;

            if (rel.Type == HyperlinkRelType)
            {
                // External hyperlink
                return new Hyperlink { Url = rel.Target, Tooltip = tooltip };
            }

            if (rel.Type == SlideRelType || rel.Type == SlideHlinkRelType || isSlideJumpAction)
            {
                // Internal slide jump: target is a relative path like "../slides/slide3.xml".
                // Resolve by part path → Slide.Id rather than filename digit, so decks where the
                // presentation order does not match slideN.xml filenames navigate correctly.
                if (slidePartPathToId is not null && slideDir is not null)
                {
                    // Resolve the relative target against the slide's directory to get an absolute
                    // OPC part path, then look it up in the part-path→rId map. No ZipArchive is
                    // available in this method (ResolveHlinkClick isn't given one) -- and none is
                    // needed here: this is a pure dictionary-key comparison against
                    // slidePartPathToId, whose keys are built the same way from the same base
                    // (presDir), so both sides are self-consistently cased without touching the
                    // archive.
                    var absTarget = ResolveRelationshipTargetZipPath(slideDir, rel.Target);
                    if (slidePartPathToId.TryGetValue(absTarget, out var slideId))
                        return new Hyperlink { TargetSlideId = slideId, Tooltip = tooltip };
                    // absTarget didn't match — fall through to filename-digit fallback below.
                }

                if (allSlides is not null)
                {
                    // Fallback (no map available or path not found): derive slide index from the
                    // numeric suffix of the filename. This is order-sensitive and wrong for reordered
                    // decks, but preserves the pre-fix behaviour when the map is absent.
                    var targetSeg = rel.Target.Split('/').Last(); // e.g. "slide2.xml"
                    var numStr = System.Text.RegularExpressions.Regex
                        .Match(targetSeg, @"\d+").Value;
                    if (int.TryParse(numStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) && num >= 1 && num <= allSlides.Count)
                    {
                        var targetSlide = allSlides[num - 1];
                        return new Hyperlink { TargetSlideId = targetSlide.Id, Tooltip = tooltip };
                    }
                }
                // Last resort: store the target path as the id (round-trip acceptable).
                return new Hyperlink { TargetSlideId = rel.Target, Tooltip = tooltip };
            }
        }
        else
        {
            // No r:id: either a standard action-only click (Next/Previous/First/Last Slide,
            // End Show, etc. — these need no relationship at all, per the OOXML spec) or a
            // hlinksldjump written without an r:id that we cannot resolve.
            var actionKind = ParseActionOnlyKind(action);
            if (actionKind != HyperlinkActionKind.None)
                return new Hyperlink { Action = actionKind, Tooltip = tooltip };

            if (isSlideJumpAction)
            {
                // action="ppaction://hlinksldjump" with no rId — some tools write slide jumps
                // this way; can't resolve the destination slide without rId. Return null; the
                // hyperlink will be dropped rather than producing garbage.
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// Maps a <c>a:hlinkClick/@action</c> URI to its <see cref="HyperlinkActionKind"/> when it is
    /// one of PowerPoint's standard action-only navigation verbs (the ones written by the built-in
    /// Action Buttons and by manually-authored click actions). Returns <see cref="HyperlinkActionKind.None"/>
    /// for anything else, including the slide-jump action (handled separately, since it needs an rId).
    /// </summary>
    private static HyperlinkActionKind ParseActionOnlyKind(string? action)
    {
        if (string.IsNullOrEmpty(action)) return HyperlinkActionKind.None;

        return action.ToLowerInvariant() switch
        {
            "ppaction://hlinkshowjump?jump=nextslide" => HyperlinkActionKind.NextSlide,
            "ppaction://hlinkshowjump?jump=previousslide" => HyperlinkActionKind.PreviousSlide,
            "ppaction://hlinkshowjump?jump=firstslide" => HyperlinkActionKind.FirstSlide,
            "ppaction://hlinkshowjump?jump=lastslideviewed" => HyperlinkActionKind.LastSlideViewed,
            "ppaction://hlinkshowjump?jump=lastslide" => HyperlinkActionKind.LastSlide,
            "ppaction://hlinkshowjump?jump=endshow" => HyperlinkActionKind.EndShow,
            "ppaction://hlinknextslide" => HyperlinkActionKind.NextSlide,
            "ppaction://hlinkprevslide" => HyperlinkActionKind.PreviousSlide,
            "ppaction://hlinkfirstslide" => HyperlinkActionKind.FirstSlide,
            "ppaction://hlinklastslideviewed" => HyperlinkActionKind.LastSlideViewed,
            "ppaction://hlinklastslide" => HyperlinkActionKind.LastSlide,
            "ppaction://hlinkendshow" => HyperlinkActionKind.EndShow,
            _ => HyperlinkActionKind.None,
        };
    }

    // ── p:graphicFrame (table, chart, etc.) ───────────────────────────────────────

    private const string DrawingTableUri =
        "http://schemas.openxmlformats.org/drawingml/2006/table";

    private const string DrawingChartUri =
        "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private const string DrawingChartExUri =
        "http://schemas.microsoft.com/office/drawing/2014/chartex";

    private const string ChartExRelType =
        "http://schemas.microsoft.com/office/2014/relationships/chartEx";

    private const string DrawingDiagramUri =
        "http://schemas.openxmlformats.org/drawingml/2006/diagram";

    // c: namespace for c:chart element inside graphicData
    private static readonly XNamespace CChart =
        "http://schemas.openxmlformats.org/drawingml/2006/chart";

    // dgm: namespace for SmartArt relId attributes inside graphicData
    private static readonly XNamespace Dgm =
        "http://schemas.openxmlformats.org/drawingml/2006/diagram";

    // dsp: namespace for dsp:drawing (SmartArt cached render)
    private static readonly XNamespace Dsp =
        "http://schemas.microsoft.com/office/drawing/2008/diagram";

    // ── OLE / math namespaces (Theme 21) ──────────────────────────────────────

    // OLE graphicData URI
    private const string DrawingOleUri =
        "http://schemas.openxmlformats.org/presentationml/2006/ole";

    // a14: namespace — hosts a14:m math element and a14:artisticEffect
    private static readonly XNamespace A14 =
        "http://schemas.microsoft.com/office/drawing/2010/main";

    // a14 "imgEffect" extension URI — carries a14:artisticEffect under a:blip/a:extLst.
    private const string ArtisticEffectExtUri = "{BEBA8EAE-BF5A-486C-A8C5-ECC9F3942E4B}";

    // m: namespace — OOXML OMML (Office Math Markup Language)
    private static readonly XNamespace M =
        "http://schemas.openxmlformats.org/officeDocument/2006/math";

    // OLE relationship types
    private const string OleObjectRelType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/oleObject";
    private const string PackageRelType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/package";
    // MS-proprietary OLE image rel type used by some encoders
    private const string OleImageRelType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";

    // Relationship type for the SmartArt drawing part
    private const string DiagramDrawingRelType = "http://schemas.microsoft.com/office/2007/relationships/diagramDrawing";

    // ── Wave 25A: Zoom, 3D-model, and ink URIs / rel-types ───────────────────
    // InkML relationship type
    private const string InkRelType = "http://schemas.microsoft.com/office/2016/05/19/relationships/ink";

    private static SlideShape? ReadGraphicFrame(
        XElement gfEl, ZipArchive archive, string partPath,
        PresentationColorScheme scheme,
        Dictionary<string, TableStyleData>? tableStyles,
        IReadOnlyList<OpcRelationshipTarget> partRels,
        IReadOnlyList<OpcRelationshipTarget>? slideRels = null,
        List<Slide>? allSlides = null,
        string? slideDir = null,
        IReadOnlyDictionary<string, string>? slidePartPathToId = null,
        bool wasAlternateContent = false, XElement? mcChoiceEl = null,
        string? alternateContentFallbackXml = null)
    {
        var cNvPr = gfEl.Element(P + "nvGraphicFramePr")?.Element(P + "cNvPr");

        // freep-tables-charts F1: p:nvGraphicFramePr/p:nvPr/p:ph carries the same placeholder
        // identity for a table/chart that p:nvSpPr/p:nvPr/p:ph and p:nvPicPr/p:nvPr/p:ph carry for
        // a shape/picture (see ReadSp/ReadPic) -- read it the same way so a table or chart dropped
        // into a content placeholder keeps its layout identity across layout switches and save.
        var graphicFramePh = gfEl.Element(P + "nvGraphicFramePr")?.Element(P + "nvPr")?.Element(P + "ph");
        var graphicFramePlaceholder = graphicFramePh is not null ? ReadPlaceholder(graphicFramePh) : null;

        // Read xfrm for position/size.
        var xfrmEl = gfEl.Element(P + "xfrm");
        long offX = ParseLong(xfrmEl?.Element(A + "off")?.Attribute("x")?.Value);
        long offY = ParseLong(xfrmEl?.Element(A + "off")?.Attribute("y")?.Value);
        long extCx = ParseLong(xfrmEl?.Element(A + "ext")?.Attribute("cx")?.Value);
        long extCy = ParseLong(xfrmEl?.Element(A + "ext")?.Attribute("cy")?.Value);

        // Detect graphic type from URI.
        var graphicData = gfEl
            .Element(A + "graphic")
            ?.Element(A + "graphicData");

        if (graphicData is null)
            return null;

        var uri = graphicData.Attribute("uri")?.Value;

        // ── Table ──────────────────────────────────────────────────────────────
        if (string.Equals(uri, DrawingTableUri, StringComparison.OrdinalIgnoreCase))
        {
            var tblEl = graphicData.Element(A + "tbl");
            if (tblEl is null) return null;

            var tableShape = ReadTable(tblEl, scheme, tableStyles, partRels, allSlides, slideDir, slidePartPathToId);

            return new SlideShape
            {
                Id = ParseUint(cNvPr?.Attribute("id")?.Value),
                Name = cNvPr?.Attribute("name")?.Value ?? string.Empty,
                AlternativeTextTitle = ReadAlternativeTextTitle(cNvPr),
                AlternativeText = ReadAlternativeText(cNvPr),
                IsDecorative = ReadDecorative(cNvPr),
                IsHidden = ReadHidden(cNvPr),
                Placeholder = graphicFramePlaceholder,
                Kind = SlideShapeKind.Table,
                OffsetXEmu = offX,
                OffsetYEmu = offY,
                ExtentCxEmu = extCx,
                ExtentCyEmu = extCy,
                RotationDeg = ParseLong(xfrmEl?.Attribute("rot")?.Value) / 60000.0,
                FlipH = OoxmlBooleanLexical.IsTrue(xfrmEl?.Attribute("flipH")?.Value),
                FlipV = OoxmlBooleanLexical.IsTrue(xfrmEl?.Attribute("flipV")?.Value),
                Hyperlink = ResolveHlinkClick(cNvPr?.Element(A + "hlinkClick"), slideRels, allSlides, slideDir, slidePartPathToId),
                Table = tableShape
            };
        }

        // ── Chart ──────────────────────────────────────────────────────────────
        if (string.Equals(uri, DrawingChartUri, StringComparison.OrdinalIgnoreCase))
        {
            var chartRelId = graphicData.Element(CChart + "chart")?.Attribute(R + "id")?.Value;
            if (string.IsNullOrWhiteSpace(chartRelId)) return null;

            // Resolve the chart part path via the slide's rels
            var chartTarget = partRels
                .FirstOrDefault(r => r.Id == chartRelId && r.Type == ChartRelType).Target;
            if (string.IsNullOrWhiteSpace(chartTarget)) return null;

            var chartPath = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(partPath), chartTarget);
            var chartShape = PptxChartReader.ReadChartPart(archive, chartPath, scheme);
            if (chartShape is null) return null;
            chartShape.SourcePartPath = chartPath;

            return new SlideShape
            {
                Id = ParseUint(cNvPr?.Attribute("id")?.Value),
                Name = cNvPr?.Attribute("name")?.Value ?? string.Empty,
                AlternativeTextTitle = ReadAlternativeTextTitle(cNvPr),
                AlternativeText = ReadAlternativeText(cNvPr),
                IsDecorative = ReadDecorative(cNvPr),
                IsHidden = ReadHidden(cNvPr),
                Placeholder = graphicFramePlaceholder,
                Kind = SlideShapeKind.Chart,
                OffsetXEmu = offX,
                OffsetYEmu = offY,
                ExtentCxEmu = extCx,
                ExtentCyEmu = extCy,
                Hyperlink = ResolveHlinkClick(cNvPr?.Element(A + "hlinkClick"), slideRels, allSlides, slideDir, slidePartPathToId),
                Chart = chartShape
            };
        }

        // Current PowerPoint waterfall charts use the ChartEx part family.
        if (string.Equals(uri, DrawingChartExUri, StringComparison.OrdinalIgnoreCase))
        {
            var chartRelId = graphicData.Elements()
                .FirstOrDefault(element => element.Name.LocalName == "chart")?
                .Attribute(R + "id")?.Value;
            if (string.IsNullOrWhiteSpace(chartRelId)) return null;

            var chartTarget = partRels
                .FirstOrDefault(r => r.Id == chartRelId && r.Type == ChartExRelType).Target;
            if (string.IsNullOrWhiteSpace(chartTarget)) return null;

            var chartPath = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(partPath), chartTarget);
            var chartShape = PptxChartReader.ReadChartExPart(archive, chartPath, scheme);
            if (chartShape is null) return null;
            chartShape.SourcePartPath = chartPath;
            chartShape.IsChartEx = true;
            chartShape.PreservedChartExXml = FindEntry(archive, chartPath) is { } chartEntry
                ? ReadEntryText(chartEntry)
                : null;

            return new SlideShape
            {
                Id = ParseUint(cNvPr?.Attribute("id")?.Value),
                Name = cNvPr?.Attribute("name")?.Value ?? string.Empty,
                AlternativeTextTitle = ReadAlternativeTextTitle(cNvPr),
                AlternativeText = ReadAlternativeText(cNvPr),
                IsDecorative = ReadDecorative(cNvPr),
                IsHidden = ReadHidden(cNvPr),
                Placeholder = graphicFramePlaceholder,
                Kind = SlideShapeKind.Chart,
                OffsetXEmu = offX,
                OffsetYEmu = offY,
                ExtentCxEmu = extCx,
                ExtentCyEmu = extCy,
                Hyperlink = ResolveHlinkClick(cNvPr?.Element(A + "hlinkClick"), slideRels, allSlides, slideDir, slidePartPathToId),
                Chart = chartShape,
            };
        }

        // ── SmartArt diagram ──────────────────────────────────────────────────
        if (string.Equals(uri, DrawingDiagramUri, StringComparison.OrdinalIgnoreCase))
        {
            var smartArt = ReadSmartArt(graphicData, archive, partPath, scheme, partRels);
            return new SlideShape
            {
                Id = ParseUint(cNvPr?.Attribute("id")?.Value),
                Name = cNvPr?.Attribute("name")?.Value ?? string.Empty,
                AlternativeTextTitle = ReadAlternativeTextTitle(cNvPr),
                AlternativeText = ReadAlternativeText(cNvPr),
                IsDecorative = ReadDecorative(cNvPr),
                IsHidden = ReadHidden(cNvPr),
                Kind = SlideShapeKind.SmartArt,
                OffsetXEmu = offX,
                OffsetYEmu = offY,
                ExtentCxEmu = extCx,
                ExtentCyEmu = extCy,
                Hyperlink = ResolveHlinkClick(cNvPr?.Element(A + "hlinkClick"), slideRels, allSlides, slideDir, slidePartPathToId),
                SmartArt = smartArt
            };
        }

        // ── OLE embedded object ────────────────────────────────────────────────
        // p:graphicFrame with uri=".../ole" or any graphicFrame containing p:oleObj
        if (string.Equals(uri, DrawingOleUri, StringComparison.OrdinalIgnoreCase)
            || graphicData.Descendants(P + "oleObj").Any())
        {
            // Find the p:oleObj element — it may be a direct child of graphicData or nested
            var oleObjEl = graphicData.Descendants(P + "oleObj").FirstOrDefault();
            if (oleObjEl is not null)
            {
                var oleShape = ReadOleObject(oleObjEl, gfEl, archive, partPath, scheme,
                    partRels, wasAlternateContent);
                if (oleShape is not null)
                {
                    oleShape.Id = ParseUint(cNvPr?.Attribute("id")?.Value);
                    oleShape.Name = cNvPr?.Attribute("name")?.Value ?? string.Empty;
                    oleShape.AlternativeTextTitle = ReadAlternativeTextTitle(cNvPr);
                    oleShape.AlternativeText = ReadAlternativeText(cNvPr);
                    oleShape.IsDecorative = ReadDecorative(cNvPr);
                    oleShape.IsHidden = ReadHidden(cNvPr);
                    oleShape.OffsetXEmu = offX;
                    oleShape.OffsetYEmu = offY;
                    oleShape.ExtentCxEmu = extCx;
                    oleShape.ExtentCyEmu = extCy;
                    var oleHlink = cNvPr?.Element(A + "hlinkClick");
                    if (oleHlink is not null)
                        oleShape.Hyperlink = ResolveHlinkClick(oleHlink, slideRels, allSlides, slideDir, slidePartPathToId);
                    return oleShape;
                }
            }
        }

        // Unknown graphicFrame type — preserve verbatim (Wave 25A: no-silent-loss guarantee).
        // EA3: pass mcChoiceEl so ReadPreservedGraphicFrame can capture the Requires token.
        var preserved = ReadPreservedGraphicFrame(gfEl, graphicData, uri, cNvPr, offX, offY, extCx, extCy,
            archive, partPath, partRels, wasAlternateContent, mcChoiceEl,
            alternateContentFallbackXml, allSlides);
        var preservedHlink = cNvPr?.Element(A + "hlinkClick");
        if (preservedHlink is not null)
            preserved.Hyperlink = ResolveHlinkClick(preservedHlink, slideRels, allSlides, slideDir, slidePartPathToId);
        return preserved;
    }

    // ── Wave 25A: Preserved modern objects (zoom / 3D / unknown graphicFrame) ─────────

    private static bool IsZoomUri(string? uri) =>
        uri is not null && (
            uri.Contains("zoom", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("http://schemas.microsoft.com/office/powerpoint/2010", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("http://schemas.microsoft.com/office/powerpoint/2011", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("http://schemas.microsoft.com/office/powerpoint/2012", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("http://schemas.microsoft.com/office/powerpoint/2013", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("http://schemas.microsoft.com/office/powerpoint/2014", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("http://schemas.microsoft.com/office/powerpoint/2015", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("http://schemas.microsoft.com/office/powerpoint/2016", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("http://schemas.microsoft.com/office/powerpoint/2017", StringComparison.OrdinalIgnoreCase));

    private static bool Is3dModelUri(string? uri) =>
        uri is not null && uri.Contains("model3d", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// FA2: resolves the namespace URI for EACH whitespace-separated token in a (possibly
    /// multi-token) mc:Choice Requires value, e.g. "p14 p15" -> {"p14": uri1, "p15": uri2}.
    /// mc:AlternateContent permits Requires to be a space-separated list of prefixes; treating
    /// the whole raw string as a single xmlns prefix (as the old code did via
    /// GetNamespaceOfPrefix(rawRequiresValue)) silently fails for every multi-token value.
    /// A token whose xmlns declaration cannot be found (not in scope on the Choice element or
    /// its ancestors) is OMITTED from the result — callers must not guess/substitute a URI for it.
    /// </summary>
    private static Dictionary<string, string> ResolveMcRequiresNsUris(XElement mcChoiceEl, string? requiresValue)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(requiresValue)) return result;

        foreach (var token in requiresValue.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var uri = mcChoiceEl.GetNamespaceOfPrefix(token)?.NamespaceName;
            if (!string.IsNullOrEmpty(uri))
                result[token] = uri;
        }
        return result;
    }

    /// <summary>
    /// Preserves an unknown or modern graphicFrame verbatim, capturing any referenced parts.
    /// </summary>
    private static SlideShape ReadPreservedGraphicFrame(
        XElement gfEl, XElement graphicData, string? uri,
        XElement? cNvPr, long offX, long offY, long extCx, long extCy,
        ZipArchive archive, string partPath,
        IReadOnlyList<OpcRelationshipTarget> partRels,
        bool wasAlternateContent,
        XElement? mcChoiceEl = null, string? alternateContentFallbackXml = null,
        List<Slide>? allSlides = null)
    {
        var kind = IsZoomUri(uri) ? PreservedObjectKind.Zoom
                 : Is3dModelUri(uri) ? PreservedObjectKind.Model3d
                 : PreservedObjectKind.Unknown;

        var slideShapeKind = kind switch
        {
            PreservedObjectKind.Zoom    => SlideShapeKind.Zoom,
            PreservedObjectKind.Model3d => SlideShapeKind.Model3d,
            _                           => SlideShapeKind.PreservedObject,
        };

        // EA3/FA2: capture the original mc:Choice Requires token(s) and their namespace URI(s) so
        // the writer can re-emit them verbatim (not hardcode "p14"). Requires may be a
        // space-separated list of tokens (e.g. "p14 p15") — resolve each one individually.
        string? mcRequiresToken = null;
        string? mcRequiresNsUri = null;
        Dictionary<string, string>? mcRequiresNsUris = null;
        if (wasAlternateContent && mcChoiceEl is not null)
        {
            mcRequiresToken = mcChoiceEl.Attribute("Requires")?.Value;
            if (mcRequiresToken is not null)
            {
                mcRequiresNsUris = ResolveMcRequiresNsUris(mcChoiceEl, mcRequiresToken);
                // Back-compat single-value fallback: only meaningful for a genuinely single token.
                var tokenParts = mcRequiresToken.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (tokenParts.Length == 1)
                    mcRequiresNsUris.TryGetValue(tokenParts[0], out mcRequiresNsUri);
            }
        }

        var info = new PreservedObjectInfo
        {
            ObjectKind          = kind,
            ZoomTargetSlideNumericId = kind == PreservedObjectKind.Zoom
                ? ReadZoomTargetSlideNumericId(gfEl)
                : null,
            // R162 F1: resolve the loaded numeric target to the stable Slide.Id of whichever
            // slide currently holds that numeric id, so the writer can re-patch the target if
            // a slide is duplicated/inserted before it and saved again without ever
            // re-authoring the zoom (SlideZoomInsertionPlanner/SetZoomTargetCommand aren't
            // involved on a plain re-save, so they can't refresh this on their own).
            ZoomTargetSlideId = kind == PreservedObjectKind.Zoom
                ? ResolveZoomTargetSlideId(ReadZoomTargetSlideNumericId(gfEl), allSlides)
                : null,
            ZoomTargetSectionId = kind == PreservedObjectKind.Zoom
                ? ReadZoomTargetSectionId(gfEl)
                : null,
            ZoomProperties       = kind == PreservedObjectKind.Zoom
                ? ReadZoomObjectProperties(gfEl)
                : null,
            RawXml              = gfEl.ToString(SaveOptions.DisableFormatting),
            AlternateContentFallbackXml = alternateContentFallbackXml,
            WasAlternateContent = wasAlternateContent,
            McRequiresToken     = mcRequiresToken,
            McRequiresNsUri     = mcRequiresNsUri,
        };
        if (mcRequiresNsUris is not null)
            foreach (var kv in mcRequiresNsUris)
                info.McRequiresNsUris[kv.Key] = kv.Value;
        if (kind == PreservedObjectKind.Zoom)
            info.SummaryZoomTargets.AddRange(ReadSummaryZoomTargets(gfEl));

        // Capture all referenced parts via the owning part's preloaded relationships.
        CaptureReferencedParts(gfEl, partRels, archive, partPath, info);

        // Extract fallback preview image if present (a:blip or p:pic inside graphicData or nearby)
        var fallbackImage = ExtractPreservedFallbackImage(gfEl, graphicData, partRels, archive, partPath);

        return new SlideShape
        {
            Id              = ParseUint(cNvPr?.Attribute("id")?.Value),
            Name            = cNvPr?.Attribute("name")?.Value ?? string.Empty,
            AlternativeTextTitle = ReadAlternativeTextTitle(cNvPr),
            AlternativeText = ReadAlternativeText(cNvPr),
            IsDecorative    = ReadDecorative(cNvPr),
            IsHidden        = ReadHidden(cNvPr),
            Kind            = slideShapeKind,
            OffsetXEmu      = offX,
            OffsetYEmu      = offY,
            ExtentCxEmu     = extCx,
            ExtentCyEmu     = extCy,
            RotationDeg     = ParseLong(gfEl.Element(P + "xfrm")?.Attribute("rot")?.Value) / 60000.0,
            FlipH           = OoxmlBooleanLexical.IsTrue(gfEl.Element(P + "xfrm")?.Attribute("flipH")?.Value),
            FlipV           = OoxmlBooleanLexical.IsTrue(gfEl.Element(P + "xfrm")?.Attribute("flipV")?.Value),
            Picture         = fallbackImage,
            PreservedObject = info,
        };
    }

    private static uint? ReadZoomTargetSlideNumericId(XElement graphicFrame)
    {
        var target = graphicFrame.Descendants()
            .FirstOrDefault(element => string.Equals(element.Name.LocalName, "sldZmObj", StringComparison.OrdinalIgnoreCase))
            ?.Attribute("sldId")?.Value;
        return uint.TryParse(target, NumberStyles.Integer, CultureInfo.InvariantCulture, out var slideId) ? slideId : null;
    }

    /// <summary>
    /// Finds the stable <see cref="Slide.Id"/> of whichever slide in <paramref name="allSlides"/>
    /// currently carries <paramref name="numericId"/>, so a loaded Slide Zoom's target survives
    /// as a slide-identity reference (not just the numeric id, which the writer may need to
    /// reassign — see <c>PptxPackageWriter.ReconcileSlideZoomTargets</c>). Returns null when the
    /// numeric id is absent or unmatched (e.g. a dangling/corrupt reference) rather than guessing.
    /// </summary>
    private static string? ResolveZoomTargetSlideId(uint? numericId, List<Slide>? allSlides)
    {
        if (numericId is not { } id || id == 0 || allSlides is null)
            return null;
        return allSlides.FirstOrDefault(slide => slide.NumericId == id)?.Id;
    }

    private static string? ReadZoomTargetSectionId(XElement graphicFrame) =>
        graphicFrame.Descendants()
            .FirstOrDefault(element => string.Equals(
                element.Name.LocalName, "sectionZmObj", StringComparison.OrdinalIgnoreCase))
            ?.Attribute("sectionId")?.Value;

    private static ZoomObjectProperties? ReadZoomObjectProperties(XElement graphicFrame)
    {
        var properties = graphicFrame.Descendants()
            .FirstOrDefault(element => string.Equals(element.Name.LocalName, "zmPr",
                StringComparison.OrdinalIgnoreCase));
        return properties is null ? null : PptxZoomObjectPropertiesXmlReader.Read(properties);
    }

    private static IEnumerable<SummaryZoomTarget> ReadSummaryZoomTargets(XElement graphicFrame)
    {
        foreach (var element in graphicFrame.Descendants().Where(candidate =>
                     string.Equals(candidate.Name.LocalName, "summaryZmObj", StringComparison.OrdinalIgnoreCase)))
        {
            var sectionId = element.Attribute("sectionId")?.Value;
            if (string.IsNullOrWhiteSpace(sectionId))
                continue;

            yield return new SummaryZoomTarget(
                sectionId,
                element.Attribute("title")?.Value ?? string.Empty,
                element.Attribute("descr")?.Value ?? string.Empty,
                ParseNullableInt(element.Attribute("offsetFactorX")?.Value) ?? 0,
                ParseNullableInt(element.Attribute("offsetFactorY")?.Value) ?? 0,
                ParseNullableInt(element.Attribute("scaleFactorX")?.Value) ?? 100000,
                ParseNullableInt(element.Attribute("scaleFactorY")?.Value) ?? 100000);
        }
    }

    /// <summary>
    /// Reads a p:contentPart element (ink annotation). May be wrapped in mc:AlternateContent.
    /// The mc:Fallback branch often contains a picture fallback image.
    /// </summary>
    private static SlideShape? ReadContentPartInk(
        XElement originalEl, XElement contentPartEl,
        ZipArchive archive, string partPath,
        IReadOnlyList<OpcRelationshipTarget> partRels,
        XElement? mcChoiceEl = null)
    {
        // Extract cNvPr from nvContentPartPr if present
        var cNvPr = contentPartEl
            .Elements()
            .FirstOrDefault(element => element.Name.LocalName == "nvContentPartPr")
            ?.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "cNvPr");

        // Get xfrm from p:xfrm with a:off/a:ext
        var xfrmEl = contentPartEl.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "xfrm")
                  ?? contentPartEl.Descendants()
                      .FirstOrDefault(element => element.Name.LocalName == "xfrm");
        long offX  = ParseLong(xfrmEl?.Elements().FirstOrDefault(element => element.Name.LocalName == "off")?.Attribute("x")?.Value);
        long offY  = ParseLong(xfrmEl?.Elements().FirstOrDefault(element => element.Name.LocalName == "off")?.Attribute("y")?.Value);
        long extCx = ParseLong(xfrmEl?.Elements().FirstOrDefault(element => element.Name.LocalName == "ext")?.Attribute("cx")?.Value);
        long extCy = ParseLong(xfrmEl?.Elements().FirstOrDefault(element => element.Name.LocalName == "ext")?.Attribute("cy")?.Value);

        // EA3/FA2: capture original mc:Choice Requires token(s) for round-trip fidelity.
        // Requires may be a space-separated list of tokens (e.g. "p14 p15") — resolve each
        // one individually rather than treating the whole raw string as a single prefix.
        bool wasAc = originalEl != contentPartEl;
        string? mcRequiresToken = null;
        string? mcRequiresNsUri = null;
        Dictionary<string, string>? mcRequiresNsUris = null;
        if (wasAc && mcChoiceEl is not null)
        {
            mcRequiresToken = mcChoiceEl.Attribute("Requires")?.Value;
            if (mcRequiresToken is not null)
            {
                mcRequiresNsUris = ResolveMcRequiresNsUris(mcChoiceEl, mcRequiresToken);
                var tokenParts = mcRequiresToken.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (tokenParts.Length == 1)
                    mcRequiresNsUris.TryGetValue(tokenParts[0], out mcRequiresNsUri);
            }
        }

        var info = new PreservedObjectInfo
        {
            ObjectKind          = PreservedObjectKind.Ink,
            RawXml              = contentPartEl.ToString(SaveOptions.DisableFormatting),
            WasAlternateContent = wasAc,
            AlternateContentFallbackXml = wasAc
                ? originalEl.Element(MC + "Fallback")?.Elements().FirstOrDefault()?.ToString(SaveOptions.DisableFormatting)
                : null,
            McRequiresToken     = mcRequiresToken,
            McRequiresNsUri     = mcRequiresNsUri,
        };
        if (mcRequiresNsUris is not null)
            foreach (var kv in mcRequiresNsUris)
                info.McRequiresNsUris[kv.Key] = kv.Value;

        // Follow r:id to the InkML part and capture its bytes
        var rId = contentPartEl.Attribute(R + "id")?.Value;
        if (!string.IsNullOrEmpty(rId))
        {
            var rel = partRels.FirstOrDefault(r => r.Id == rId);
            if (rel != default)
            {
                var inkPath = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(partPath), rel.Target);
                info.SlideRels[rId] = (rel.Type, inkPath);
                CapturePartBytes(inkPath, archive, info);
            }
        }

        // Try to extract fallback image from mc:Fallback
        ImagePart? fallback = null;
        if (originalEl != contentPartEl)
        {
            // originalEl is the mc:AlternateContent — look for a pic in mc:Fallback
            var fallbackEl = originalEl.Element(MC + "Fallback");
            if (fallbackEl is not null)
            {
                var blipEl = fallbackEl.Descendants(A + "blip").FirstOrDefault();
                var imgRelId = blipEl?.Attribute(R + "embed")?.Value;
                if (!string.IsNullOrEmpty(imgRelId))
                {
                    var imgRel = partRels.FirstOrDefault(r => r.Id == imgRelId);
                    if (imgRel != default)
                    {
                        var imgPath = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(partPath), imgRel.Target);
                        var imgBytes = ReadEntryBytes(archive, imgPath);
                        if (imgBytes is not null)
                        {
                            fallback = new ImagePart
                            {
                                Bytes       = imgBytes,
                                ContentType = GuessPreservedContentType(imgPath),
                            };
                        }
                    }
                }
            }
        }

        return new SlideShape
        {
            Id              = ParseUint(cNvPr?.Attribute("id")?.Value),
            Name            = cNvPr?.Attribute("name")?.Value ?? string.Empty,
            AlternativeTextTitle = ReadAlternativeTextTitle(cNvPr),
            AlternativeText = ReadAlternativeText(cNvPr),
            IsDecorative    = ReadDecorative(cNvPr),
            IsHidden        = ReadHidden(cNvPr),
            Kind            = SlideShapeKind.Ink,
            OffsetXEmu      = offX,
            OffsetYEmu      = offY,
            ExtentCxEmu     = extCx,
            ExtentCyEmu     = extCy,
            RotationDeg     = ParseLong(xfrmEl?.Attribute("rot")?.Value) / 60000.0,
            FlipH           = OoxmlBooleanLexical.IsTrue(xfrmEl?.Attribute("flipH")?.Value),
            FlipV           = OoxmlBooleanLexical.IsTrue(xfrmEl?.Attribute("flipV")?.Value),
            Picture         = fallback,
            PreservedObject = info,
        };
    }

    /// <summary>
    /// Walks all r:id / r:embed / r:link attributes in <paramref name="el"/> and captures
    /// the referenced OPC parts into <paramref name="info"/>.
    /// </summary>
    private static void CaptureReferencedParts(
        XElement el,
        IReadOnlyList<OpcRelationshipTarget> slideRels2,
        ZipArchive archive, string partPath,
        PreservedObjectInfo info)
    {
        var rNs = R.NamespaceName;
        var partDirectory = GetDirectoryName(partPath);
        var relationshipsById = new Dictionary<string, OpcRelationshipTarget>(StringComparer.Ordinal);
        foreach (var relationship in slideRels2)
            relationshipsById.TryAdd(relationship.Id, relationship);

        foreach (var attr in el.Descendants()
                                .SelectMany(e => e.Attributes())
                                .Where(a => a.Name.NamespaceName == rNs))
        {
            var rId = attr.Value;
            if (info.SlideRels.ContainsKey(rId)) continue;
            if (!relationshipsById.TryGetValue(rId, out var rel)) continue;
            var targetPath = ResolveRelationshipTargetZipPath(archive, partDirectory, rel.Target);
            info.SlideRels[rId] = (rel.Type, targetPath);
            CapturePartBytes(targetPath, archive, info);
        }
    }

    /// <summary>
    /// Captures a preserved/unknown OPC part's bytes (+ its own .rels, if any) into
    /// <paramref name="info"/>.
    ///
    /// BUG EA5 fix: capture is now TRANSITIVE. A preserved part (e.g. a 3D-model part,
    /// "ppt/embeddings/model3d/model1.glb") can itself declare a .rels file pointing at a
    /// SECONDARY part (e.g. an embedded texture/thumbnail). The old implementation captured only
    /// the part's own bytes and its .rels bytes VERBATIM but never followed the relationship
    /// targets declared inside that .rels — so the secondary part was never captured, and the
    /// writer re-emitted the (verbatim) .rels file referencing a target that was never written to
    /// the output zip. PowerPoint sees the dangling relationship target when it tries to load the
    /// model part and reports "needs repair".
    ///
    /// The fix parses the just-captured .rels XML, resolves each internal (non-External) relationship
    /// Target relative to this part's own directory (matching OPC part-path resolution: targets in a
    /// part's .rels are relative to that PART's directory, not the root or the referencing slide),
    /// and recursively captures each target that hasn't already been captured — walking arbitrarily
    /// deep (e.g. texture -> texture's own .rels -> further sub-parts) via the same recursive call.
    /// TargetMode="External" relationships are skipped: they point outside the package (e.g. a URL)
    /// and are not OPC parts to capture — <see cref="OpcRelationships.Load"/> (not the External-blind
    /// <c>LoadTargets</c> projection) is used here specifically so IsExternal is available.
    ///
    /// <paramref name="visited"/> guards against relationship cycles (a part whose .rels — directly
    /// or transitively — points back at itself or an ancestor) causing infinite recursion; it is
    /// seeded with the current part path on entry and shared across the whole recursive walk for a
    /// given top-level capture.
    /// </summary>
    private static void CapturePartBytes(
        string partPath2, ZipArchive archive, PreservedObjectInfo info,
        HashSet<string>? visited = null)
    {
        visited ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!visited.Add(partPath2)) return; // already visited this path in this walk (cycle guard)

        if (info.Parts.ContainsKey(partPath2)) return;
        var bytes = ReadEntryBytes(archive, partPath2);
        if (bytes is null) return;
        info.Parts[partPath2]            = bytes;
        info.PartContentTypes[partPath2] = GuessPreservedContentType(partPath2);

        // Capture rels file for this part if it exists
        var relsPath2 = GetRelationshipPartPath(partPath2);
        byte[]? relsBytes = null;
        if (!info.PartRels.ContainsKey(partPath2))
        {
            relsBytes = ReadEntryBytes(archive, relsPath2);
            if (relsBytes is not null)
                info.PartRels[partPath2] = relsBytes;
        }
        else
        {
            relsBytes = info.PartRels[partPath2];
        }

        // EA5: recursively follow this part's own .rels targets so transitively-referenced
        // secondary parts (e.g. a 3D model's texture) are captured too, not just the part itself.
        // Uses the shared hardened OpcXml.TryLoadXml (DTD/XXE-safe, bounded) rather than a raw
        // XDocument.Load, consistent with every other XML parse in this reader.
        if (relsBytes is not null)
        {
            var relsDoc = OpcXml.TryLoadXml(relsBytes);
            if (relsDoc is null) return; // malformed .rels — nothing more we can safely walk

            var partDir = GetDirectoryName(partPath2);
            foreach (var rel in OpcRelationships.Load(relsDoc))
            {
                if (rel.IsExternal) continue; // external targets aren't packaged parts
                if (string.IsNullOrEmpty(rel.Target)) continue;

                var childPath = ResolveRelationshipTargetZipPath(archive, partDir, rel.Target);
                CapturePartBytes(childPath, archive, info, visited);
            }
        }
    }

    private static ImagePart? ExtractPreservedFallbackImage(
        XElement gfEl, XElement graphicData,
        IReadOnlyList<OpcRelationshipTarget> slideRels2,
        ZipArchive archive, string partPath)
    {
        // Look for an a:blip with r:embed inside the graphicData (common for 3D model preview)
        var blipEl = graphicData.Descendants(A + "blip").FirstOrDefault();
        var imgRelId = blipEl?.Attribute(R + "embed")?.Value;
        if (string.IsNullOrEmpty(imgRelId))
        {
            // Also check the top-level graphicFrame (some zoom variants embed preview at frame level)
            imgRelId = gfEl.Descendants(A + "blip").FirstOrDefault()
                           ?.Attribute(R + "embed")?.Value;
        }
        if (string.IsNullOrEmpty(imgRelId)) return null;

        var imgRel = slideRels2.FirstOrDefault(r => r.Id == imgRelId);
        if (imgRel == default) return null;

        var imgPath = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(partPath), imgRel.Target);
        var imgBytes = ReadEntryBytes(archive, imgPath);
        if (imgBytes is null) return null;

        return new ImagePart
        {
            Bytes       = imgBytes,
            ContentType = GuessPreservedContentType(imgPath),
        };
    }

    private static string GuessPreservedContentType(string path)
    {
        var ext = path.Contains('.') ? path[(path.LastIndexOf('.') + 1)..].ToLowerInvariant() : "";
        if (ext is "png" or "jpg" or "jpeg" or "gif" or "svg" or "wmf" or "emf" &&
            OpcMediaTypes.TryGetDefaultContentType(ext, out var contentType))
        {
            return contentType;
        }

        return ext switch
        {
            "glb" or "gltf" => "model/gltf-binary",
            "xml"  => "application/xml",
            _      => "application/octet-stream",
        };
    }

    // ── SmartArt diagram parsing ──────────────────────────────────────────────────

    private static SmartArtShape ReadSmartArt(
        XElement graphicData,
        ZipArchive archive,
        string partPath,
        PresentationColorScheme scheme,
        IReadOnlyList<OpcRelationshipTarget> partRels)
    {
        var smart = new SmartArtShape();

        // The graphicData element holds a dgm:relIds child (or attributes directly) with
        // r:dm / r:lo / r:qs / r:cs pointing to the diagram sub-parts via slide rels.
        // Some encoders put them directly on the graphicData element; others use dgm:relIds.
        var relIdsEl = graphicData.Element(Dgm + "relIds") ?? graphicData;

        var dmRelId = relIdsEl.Attribute(R + "dm")?.Value;
        var loRelId = relIdsEl.Attribute(R + "lo")?.Value;
        var qsRelId = relIdsEl.Attribute(R + "qs")?.Value;
        var csRelId = relIdsEl.Attribute(R + "cs")?.Value;

        if (dmRelId is not null) smart.DiagramRelIds["dm"] = dmRelId;
        if (loRelId is not null) smart.DiagramRelIds["lo"] = loRelId;
        if (qsRelId is not null) smart.DiagramRelIds["qs"] = qsRelId;
        if (csRelId is not null) smart.DiagramRelIds["cs"] = csRelId;

        // Resolve each rel id -> part path via the owning part's preloaded relationships.
        var slideDir  = GetDirectoryName(partPath);

        string? dataPartPath = null;

        foreach (var (key, relId) in smart.DiagramRelIds)
        {
            var contentType = key switch
            {
                "dm" => "application/vnd.openxmlformats-officedocument.drawingml.diagramData+xml",
                "lo" => "application/vnd.openxmlformats-officedocument.drawingml.diagramLayout+xml",
                "qs" => "application/vnd.openxmlformats-officedocument.drawingml.diagramStyle+xml",
                "cs" => "application/vnd.openxmlformats-officedocument.drawingml.diagramColors+xml",
                _ => null
            };
            if (contentType is null) continue;

            // Find target by relId (type not always set correctly — match by id first)
            var target = partRels.FirstOrDefault(r => r.Id == relId).Target;
            if (string.IsNullOrWhiteSpace(target)) continue;

            var absPath = ResolveRelationshipTargetZipPath(archive, slideDir, target);
            var bytes = ReadEntryBytes(archive, absPath);
            if (bytes is null) continue;

            smart.Parts[absPath] = new DiagramPart
            {
                ContentType = contentType,
                PartPath    = absPath,
                Bytes       = bytes
            };

            // Capture and store rels for this part
            var partRelsPath = GetRelationshipPartPath(absPath);
            var partRelsBytes = ReadEntryBytes(archive, partRelsPath);
            if (partRelsBytes is not null)
                smart.PartRels[absPath] = partRelsBytes;

            if (key == "dm") dataPartPath = absPath;
        }

        // Resolve the dsp:drawing part path from the data part's rels.
        if (dataPartPath is not null)
        {
            var dataPartRels = OpcRelationships.LoadTargets(archive, GetRelationshipPartPath(dataPartPath));
            var drawingTarget = dataPartRels
                .FirstOrDefault(r => r.Type == DiagramDrawingRelType).Target;

            var drawingPath = !string.IsNullOrWhiteSpace(drawingTarget)
                ? ResolveRelationshipTargetZipPath(archive, GetDirectoryName(dataPartPath), drawingTarget)
                : InferSiblingDiagramDrawingPath(archive, dataPartPath);

            if (!string.IsNullOrWhiteSpace(drawingPath))
            {
                smart.DrawingPartPath = drawingPath;

                var drawingBytes = ReadEntryBytes(archive, drawingPath);
                if (drawingBytes is not null)
                {
                    smart.Parts[drawingPath] = new DiagramPart
                    {
                        ContentType = "application/vnd.ms-office.drawingml.diagramDrawing+xml",
                        PartPath    = drawingPath,
                        Bytes       = drawingBytes
                    };

                    // Also capture rels for drawing part if present
                    var drawRelsBytes = ReadEntryBytes(archive, GetRelationshipPartPath(drawingPath));
                    if (drawRelsBytes is not null)
                    {
                        smart.PartRels[drawingPath] = drawRelsBytes;

                        // SmartArt picture layouts store their media behind the diagram
                        // drawing part rather than in the slide's normal picture table.
                        // Rehydrate those media parts into the same raw-part bag so the
                        // writer can preserve them and authoring can replace one node image
                        // without dangling the dsp:drawing relationship.
                        var drawingRels = OpcXml.TryLoadXml(drawRelsBytes);
                        if (drawingRels is not null)
                        {
                            foreach (var relationship in OpcRelationships.Load(drawingRels))
                            {
                                if (relationship.IsExternal ||
                                    !relationship.Type.EndsWith("/image", StringComparison.OrdinalIgnoreCase) ||
                                    string.IsNullOrWhiteSpace(relationship.Target))
                                    continue;

                                var mediaPath = ResolveRelationshipTargetZipPath(
                                    archive,
                                    GetDirectoryName(drawingPath),
                                    relationship.Target);
                                var mediaBytes = ReadEntryBytes(archive, mediaPath);
                                if (mediaBytes is null)
                                    continue;

                                smart.Parts[mediaPath] = new DiagramPart
                                {
                                    ContentType = GuessPreservedContentType(mediaPath),
                                    PartPath = mediaPath,
                                    Bytes = mediaBytes,
                                };
                            }
                        }
                    }

                    // Parse dsp:drawing shapes into FallbackShapes
                    try
                    {
                        ReadDspDrawing(drawingBytes, smart, scheme, archive, drawingPath);
                    }
                    catch
                    {
                        // Graceful degradation: if dsp parsing fails, FallbackShapes stays empty
                    }
                }
            }
        }

        // Theme 17: Parse SmartArtData (node tree + family) from data1.xml + layout1.xml
        try
        {
            smart.Data = ReadSmartArtData(smart, scheme);
            // Restore cache authority only when the drawing can be paired to the
            // reloaded nodes without relying on drawing order.
            if (smart.FallbackShapes.Count > 0 && dataPartPath is not null &&
                smart.Parts.TryGetValue(dataPartPath, out var dataPart) &&
                smart.DrawingPartPath is { } cachePath && smart.Parts.TryGetValue(cachePath, out var cachePart))
            {
                var dataXml = OpcXml.TryLoadXml(dataPart.Bytes);
                var cacheXml = OpcXml.TryLoadXml(cachePart.Bytes);
                smart.PreferPreservedDrawing = cacheXml is not null &&
                    SmartArtDrawingProvenance.IsMarked(cacheXml) &&
                    CanPreferPreservedSmartArtDrawing(smart, dataXml, cacheXml);
            }
            if (smart.Data is { } data
                && IsGroupedListLayout(data.LayoutUniqueId)
                && (CanUseGroupedListNodeAndBandCache(smart, data)
                    || CanUseSimpleNodeCache(smart, data)))
            {
                // These layouts have bounded live geometry. Imported caches may still
                // contain backgrounds, roles, or other content that it cannot model,
                // so admit only the exact node-only or node-and-edge cache shapes
                // proven by the guards above.
                data.IsLiveLayoutSupported = true;
                data.UsesGroupedListBands = CanUseGroupedListNodeAndBandCache(smart, data);
            }
            else if (smart.Data is { } hierarchyData
                     && IsHierarchy3Layout(hierarchyData.LayoutUniqueId)
                     && CanUseHierarchy3NodeAndConnectorCache(smart, hierarchyData))
            {
                hierarchyData.IsLiveLayoutSupported = true;
            }
            else if (smart.Data is { } balanceData && IsBalanceLayout(balanceData.LayoutUniqueId)
                     && SmartArtNodeTraversal.FlattenPreorder(balanceData).Count == 2
                     && CanUseSimpleNodeCache(smart, balanceData))
            {
                balanceData.IsLiveLayoutSupported = true;
            }
            else if (smart.Data is { } funnelData && IsFunnelLayout(funnelData.LayoutUniqueId)
                     && SmartArtNodeTraversal.FlattenPreorder(funnelData).Count is >= 2 and <= 5
                     && CanUseSimpleNodeCache(smart, funnelData))
            {
                funnelData.IsLiveLayoutSupported = true;
            }
            else if (smart.Data is { } circleData && IsCircleRelationshipLayout(circleData.LayoutUniqueId)
                     && HasCircleRelationshipTopology(circleData) && CanUseSimpleNodeCache(smart, circleData))
            {
                circleData.IsLiveLayoutSupported = true;
            }
            else if (smart.Data is { } targetData && IsNestedTargetLayout(targetData.LayoutUniqueId)
                     && CanUseNestedTarget(targetData) && CanUseSimpleNodeCache(smart, targetData))
            {
                targetData.IsLiveLayoutSupported = true;
            }
            else if (smart.Data is { } chevronData && IsChevronListLayout(chevronData.LayoutUniqueId)
                     && HasChevronListTopology(chevronData) && CanUseSimpleNodeCache(smart, chevronData))
            {
                chevronData.IsLiveLayoutSupported = true;
            }
            TryAttachPictureNodePictures(smart, archive);
            if (smart.Data is { } pictureHierarchy && IsCirclePictureHierarchyLayout(pictureHierarchy.LayoutUniqueId)
                && !HasCirclePictureHierarchyTopology(pictureHierarchy))
                pictureHierarchy.IsLiveLayoutSupported = false;
            if (smart.Data is { } pictureOrg && IsPictureOrgChartLayout(pictureOrg.LayoutUniqueId)
                && !HasPictureOrgChartTopology(pictureOrg))
                pictureOrg.IsLiveLayoutSupported = false;
            if (smart.Data is { } circles && IsAlternatingPictureCirclesLayout(circles.LayoutUniqueId)
                && !HasAlternatingPictureCirclesTopology(circles))
                circles.IsLiveLayoutSupported = false;
            if (smart.Data is { } themeGrid && IsThemePictureGridLayout(themeGrid.LayoutUniqueId)
                && !HasThemePictureGridTopology(themeGrid))
                themeGrid.IsLiveLayoutSupported = false;
        }
        catch
        {
            // Graceful degradation: Data stays null, compositor will use cached fallback
        }

        try
        {
            smart.QuickStyle = ReadSmartArtQuickStyleMetadata(smart);
            smart.Colors = ReadSmartArtColorMetadata(smart, scheme);
        }
        catch
        {
            // Style/color metadata is advisory only; raw diagram parts stay preserved.
        }

        return smart;
    }

    private static string? InferSiblingDiagramDrawingPath(ZipArchive archive, string dataPartPath)
    {
        var slash = dataPartPath.LastIndexOf('/');
        var directory = slash >= 0 ? dataPartPath[..slash] : string.Empty;
        var fileName = slash >= 0 ? dataPartPath[(slash + 1)..] : dataPartPath;

        if (!fileName.StartsWith("data", StringComparison.OrdinalIgnoreCase))
            return null;

        var candidateName = "drawing" + fileName["data".Length..];
        var candidatePath = string.IsNullOrEmpty(directory)
            ? candidateName
            : $"{directory}/{candidateName}";

        return FindEntry(archive, candidatePath) is null ? null : candidatePath;
    }

    // ── OLE embedded object parsing (Theme 21) ────────────────────────────────────

    /// <summary>
    /// Reads an OLE embedded-object frame.
    ///
    /// Structure (both forms accepted):
    ///   (A) p:graphicFrame / a:graphic / a:graphicData[@uri="…/ole"] / p:oleObj
    ///   (B) mc:AlternateContent / mc:Choice / p:graphicFrame / … (same nested structure)
    ///
    /// The p:oleObj element carries:
    ///   - @r:id → relationship to the embedded binary (xlsx/bin/…)
    ///   - @progId → e.g. "Excel.Sheet.12"
    ///   - p:pic child → the fallback preview image (has its own r:id → an image rel)
    ///
    /// We store:
    ///   - shape.OleObject  : progId, embedded bytes, rel type, verbatim oleObj XML
    ///   - shape.Picture    : fallback image bytes (so the compositor can render it)
    /// </summary>
    private static SlideShape? ReadOleObject(
        XElement oleObjEl,
        XElement gfEl,
        ZipArchive archive,
        string partPath,
        PresentationColorScheme scheme,
        IReadOnlyList<OpcRelationshipTarget> partRels,
        bool wasAlternateContent)
    {
        var slideDir  = GetDirectoryName(partPath);

        var ole = new OleObjectInfo
        {
            ProgId              = oleObjEl.Attribute("progId")?.Value ?? string.Empty,
            WasAlternateContent = wasAlternateContent,
        };

        // ── Load embedded binary ───────────────────────────────────────────────
        var embRelId = oleObjEl.Attribute(R + "id")?.Value;
        if (!string.IsNullOrWhiteSpace(embRelId))
        {
            var embRel = partRels.FirstOrDefault(r => r.Id == embRelId);
            if (!string.IsNullOrWhiteSpace(embRel.Target) && embRel.IsExternal)
            {
                // LINKED OLE object: the relationship's target is an external file/URL, not a
                // package part. There is nothing to read from the zip — preserve the link target
                // and rel type so the writer can re-emit the External relationship verbatim
                // instead of silently dropping the link (which would leave the shape's r:id
                // dangling with no matching relationship).
                ole.IsLinked = true;
                ole.LinkTarget = embRel.Target;
                ole.RelType = string.IsNullOrWhiteSpace(embRel.Type)
                    ? OleObjectRelType
                    : embRel.Type;
            }
            else if (!string.IsNullOrWhiteSpace(embRel.Target))
            {
                var embPath = ResolveRelationshipTargetZipPath(archive, slideDir, embRel.Target);
                var embBytes = ReadEntryBytes(archive, embPath);
                if (embBytes is not null)
                    ole.EmbeddedBytes = embBytes;

                // Infer content type and extension from path
                var ext = embRel.Target.Split('.').LastOrDefault() ?? "bin";
                ole.EmbeddedExtension = ext;
                ole.EmbeddedContentType = OpcMediaTypes.GetContentTypeForFileNameOrExtension(
                    ext,
                    OpcMediaContentTypeProfile.OfficeEmbeddedObjectPackageRead);

                // Capture the rel type for round-trip (package vs oleObject vs other)
                ole.RelType = string.IsNullOrWhiteSpace(embRel.Type)
                    ? PackageRelType
                    : embRel.Type;
            }
        }

        // ── Store verbatim oleObj XML for round-trip ───────────────────────────
        // Strip the p:pic child — we will rebuild it from shape.Picture on write.
        var oleObjCopy = new XElement(oleObjEl);
        oleObjCopy.Elements(P + "pic").Remove();
        // Also strip any sub-shape picture picker (mc:AlternateContent inside oleObj)
        oleObjCopy.Descendants(MC + "AlternateContent").ToList().ForEach(e => e.Remove());
        using (var sw = new System.IO.StringWriter())
        {
            oleObjCopy.Save(sw, SaveOptions.DisableFormatting);
            ole.OleObjXml = sw.ToString();
        }

        // ── Load fallback preview image ────────────────────────────────────────
        // The fallback image may be:
        //   (a) p:oleObj/p:pic/p:blipFill/a:blip r:embed
        //   (b) a:blip r:embed directly under oleObj
        ImagePart? fallbackImage = null;
        var picEl = oleObjEl.Element(P + "pic");
        if (picEl is not null)
        {
            var blip = picEl.Descendants(A + "blip").FirstOrDefault();
            fallbackImage = LoadImageFromBlip(blip, partRels, slideDir, archive);
        }
        if (fallbackImage is null)
        {
            // Fallback: look for any a:blip directly under oleObj
            var blip = oleObjEl.Descendants(A + "blip").FirstOrDefault();
            fallbackImage = LoadImageFromBlip(blip, partRels, slideDir, archive);
        }

        var shape = new SlideShape
        {
            Kind      = SlideShapeKind.Ole,
            OleObject = ole,
            Picture   = fallbackImage,
        };
        return shape;
    }

    /// <summary>
    /// Loads an image referenced by an a:blip element via r:embed in the slide rels.
    /// Returns null when the blip or image is absent.
    /// </summary>
    private static ImagePart? LoadImageFromBlip(
        XElement? blip,
        IReadOnlyList<OpcRelationshipTarget> slideRels,
        string slideDir,
        ZipArchive archive)
    {
        if (blip is null) return null;
        var embedId = blip.Attribute(R + "embed")?.Value;
        if (string.IsNullOrWhiteSpace(embedId)) return null;

        var rel = slideRels.FirstOrDefault(r => r.Id == embedId);
        if (string.IsNullOrWhiteSpace(rel.Target)) return null;

        var imgPath = ResolveRelationshipTargetZipPath(archive, slideDir, rel.Target);
        var bytes = ReadEntryBytes(archive, imgPath);
        if (bytes is null) return null;

        return new ImagePart
        {
            Bytes = bytes,
            ContentType = OpcMediaTypes.GetDrawingMediaContentType(imgPath)
        };
    }

    private static SmartArtQuickStyleMetadata? ReadSmartArtQuickStyleMetadata(SmartArtShape smart)
    {
        var entry = smart.Parts.Values.FirstOrDefault(p =>
            p.ContentType.Contains("diagramStyle", StringComparison.OrdinalIgnoreCase)
            || p.PartPath.Contains("quickStyle", StringComparison.OrdinalIgnoreCase));
        if (entry is null) return null;

        using var ms = new MemoryStream(entry.Bytes);
        var doc = OpcXml.LoadXml(ms);
        var root = doc.Root;
        if (root is null) return null;

        var metadata = new SmartArtQuickStyleMetadata
        {
            UniqueId = root.Attribute("uniqueId")?.Value ?? string.Empty,
            Title = ReadDiagramTitle(root),
            Category = ReadDiagramCategory(root)
        };

        foreach (var label in root.Descendants().Where(e => e.Name.LocalName == "styleLbl"))
        {
            var name = label.Attribute("name")?.Value;
            if (string.IsNullOrWhiteSpace(name))
                continue;

            if (!metadata.StyleLabels.Contains(name, StringComparer.OrdinalIgnoreCase))
                metadata.StyleLabels.Add(name);

            var lineReference = label.Elements().FirstOrDefault(e => e.Name.LocalName == "lnRef");
            var fillReference = label.Elements().FirstOrDefault(e => e.Name.LocalName == "fillRef");
            var effectReference = label.Elements().FirstOrDefault(e => e.Name.LocalName == "effectRef");
            var fontReference = label.Elements().FirstOrDefault(e => e.Name.LocalName == "fontRef");
            metadata.StyleLabelMetadata.Add(new SmartArtQuickStyleLabelMetadata
            {
                Name = name,
                LineReferenceIndex = ParseNullableInt(lineReference?.Attribute("idx")?.Value),
                FillReferenceIndex = ParseNullableInt(fillReference?.Attribute("idx")?.Value),
                EffectReferenceIndex = ParseNullableInt(effectReference?.Attribute("idx")?.Value),
                FontReferenceIndex = fontReference?.Attribute("idx")?.Value,
            });
        }

        return metadata;
    }

    private static SmartArtColorMetadata? ReadSmartArtColorMetadata(SmartArtShape smart, PresentationColorScheme scheme)
    {
        var entry = smart.Parts.Values.FirstOrDefault(p =>
            p.ContentType.Contains("diagramColors", StringComparison.OrdinalIgnoreCase)
            || p.PartPath.Contains("colors", StringComparison.OrdinalIgnoreCase));
        if (entry is null) return null;

        using var ms = new MemoryStream(entry.Bytes);
        var doc = OpcXml.LoadXml(ms);
        var root = doc.Root;
        if (root is null) return null;

        var metadata = new SmartArtColorMetadata
        {
            UniqueId = root.Attribute("uniqueId")?.Value ?? string.Empty,
            Title = ReadDiagramTitle(root),
            Category = ReadDiagramCategory(root)
        };

        var styleLabels = root.Elements().Where(e => e.Name.LocalName == "styleLbl").ToList();
        foreach (var label in styleLabels)
        {
            var name = label.Attribute("name")?.Value;
            if (!string.IsNullOrWhiteSpace(name)
                && !metadata.ColorLabels.Contains(name, StringComparer.OrdinalIgnoreCase))
                metadata.ColorLabels.Add(name);
        }

        // KB1 fix: the node FILL cycle must come from the fillClrLst of the node styleLbl
        // (e.g. name="node0"/"node1"), NOT a flatten of every color in the part. A real
        // colorsDef also carries linClrLst/txFillClrLst/txLinClrLst/bgFillClrLst under
        // node and non-node styleLbls (e.g. "lnNode", "trans1D", "bg") — those must never
        // leak into the node fill palette, even when their resolved RGB happens to be
        // identical to a fill color's un-shaded siblings (the pre-existing dedup key was
        // RoleName+Resolved, which is not enough on its own to keep lists separated).
        var nodeFillList = SelectNodeFillColorList(styleLabels);
        if (nodeFillList is not null)
        {
            foreach (var colorEl in nodeFillList.Elements().Where(e =>
                e.Name.LocalName is "schemeClr" or "srgbClr" or "sysClr"))
            {
                var color = TryReadSmartArtPaletteColor(colorEl, scheme);
                if (color is null) continue;

                if (!metadata.Palette.Any(existing =>
                    string.Equals(existing.SchemeColor?.RoleName, color.SchemeColor?.RoleName, StringComparison.OrdinalIgnoreCase)
                    && existing.Resolved == color.Resolved))
                    metadata.Palette.Add(color);

                if (metadata.Palette.Count >= 12) break;
            }
        }

        return metadata;
    }

    /// <summary>
    /// Picks the fillClrLst that supplies the node FILL color cycle for SmartArt shapes.
    /// PowerPoint's colorsDef labels the diagram-node style with a styleLbl whose name
    /// starts with "node" (commonly "node0", sometimes "node1" for diagrams with two node
    /// families). That styleLbl's dgm:fillClrLst is the accent cycle used for node fills;
    /// linClrLst/txFillClrLst/txLinClrLst/bgFillClrLst on that same (or any other) styleLbl
    /// are unrelated (line, text, background) and must be ignored here.
    /// Falls back to the first styleLbl carrying a fillClrLst at all (mirrors PowerPoint's
    /// own leniency for non-standard/older colorsDef parts), then to null when none exists.
    /// </summary>
    private static XElement? SelectNodeFillColorList(IReadOnlyList<XElement> styleLabels)
    {
        XElement? FillListOf(XElement label) =>
            label.Elements().FirstOrDefault(e => e.Name.LocalName == "fillClrLst");

        // Prefer an exact "node0" label (the overwhelmingly common case), then any other
        // "node*" label (e.g. "node1" for two-family diagrams), then fall back to whatever
        // styleLbl happens to carry a fillClrLst.
        var node0 = styleLabels.FirstOrDefault(l =>
            string.Equals(l.Attribute("name")?.Value, "node0", StringComparison.OrdinalIgnoreCase));
        if (node0 is not null && FillListOf(node0) is { } node0Fill) return node0Fill;

        var otherNode = styleLabels.FirstOrDefault(l =>
            (l.Attribute("name")?.Value ?? string.Empty).StartsWith("node", StringComparison.OrdinalIgnoreCase)
            && FillListOf(l) is not null);
        if (otherNode is not null) return FillListOf(otherNode);

        return styleLabels.FirstOrDefault(l => FillListOf(l) is not null) is { } anyLabel
            ? FillListOf(anyLabel)
            : null;
    }

    private static string ReadDiagramTitle(XElement root) =>
        root.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "title")
            ?.Attribute("val")?.Value
        ?? string.Empty;

    private static string ReadDiagramCategory(XElement root) =>
        root.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "cat")
            ?.Attribute("type")?.Value
        ?? string.Empty;

    private static ThemeAwareColor? TryReadSmartArtPaletteColor(XElement colorEl, PresentationColorScheme scheme)
    {
        if (colorEl.Name.LocalName == "srgbClr")
        {
            var rgb = ParseHexColor(colorEl.Attribute("val")?.Value);
            return rgb.HasValue ? new ThemeAwareColor(rgb.Value) : null;
        }

        if (colorEl.Name.LocalName == "sysClr")
        {
            var rgb = ParseHexColor(colorEl.Attribute("lastClr")?.Value);
            return rgb.HasValue ? new ThemeAwareColor(rgb.Value) : null;
        }

        if (colorEl.Name.LocalName != "schemeClr") return null;

        var roleName = colorEl.Attribute("val")?.Value;
        if (!PptxColorReader.TryMapSchemeColor(roleName, out var slot))
            return null;

        var lumMod = ReadDiagramColorPercentage(colorEl, "lumMod") ?? 1.0;
        var lumOff = ReadDiagramColorPercentage(colorEl, "lumOff") ?? 0.0;
        var tint = ReadDiagramColorPercentage(colorEl, "tint") ?? 1.0;
        var shade = ReadDiagramColorPercentage(colorEl, "shade") ?? 1.0;

        var resolved = ThemeColorTransform.Apply(scheme[slot], lumMod, lumOff, tint, shade);
        return new ThemeAwareColor(resolved, new SchemeColorRef
        {
            RoleName = roleName?.Trim(),
            Slot = slot,
            LumMod = lumMod,
            LumOff = lumOff,
            Tint = tint,
            Shade = shade
        });
    }

    private static double? ReadDiagramColorPercentage(XElement colorEl, string localName)
    {
        var raw = colorEl.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Attribute("val")?.Value;
        // r548: IsFinite as well as TryParse -- Math.Clamp bounds Infinity but PASSES NaN THROUGH,
        // so the clamp below is not the guard it looks like. Same trap as FreeW's ParseVmlOpacity.
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || !double.IsFinite(value))
            return null;
        return Math.Clamp(value / 100000.0, 0.0, 1.0);
    }

    private static SrgbColor? ParseHexColor(string? hex)
    {
        return RgbColorTextCodec.TryParse(
            hex,
            RgbColorTextProfile.DrawingMl,
            out var rgb)
            ? new SrgbColor(rgb.R, rgb.G, rgb.B)
            : null;
    }

    /// <summary>
    /// Theme 17: Parses the SmartArtData model (node tree + family) from the verbatim
    /// part bytes already loaded into <paramref name="smart"/>.Parts.
    /// Returns null when the data or layout part is absent or unreadable.
    /// </summary>
    private static bool CanPreferPreservedSmartArtDrawing(
        SmartArtShape smart, XDocument? dataXml, XDocument? cacheXml)
    {
        if (smart.Data is not { } data || dataXml is null || cacheXml is null)
            return false;

        XNamespace diagram = "http://schemas.openxmlformats.org/drawingml/2006/diagram";
        XNamespace drawing = "http://schemas.microsoft.com/office/drawing/2008/diagram";
        XNamespace art = "http://schemas.openxmlformats.org/drawingml/2006/main";
        if (cacheXml.Descendants(drawing + "grpSp").Any())
            return false;

        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        var bodies = cacheXml.Descendants(drawing + "txBody").ToArray();
        var fallbacks = smart.FallbackShapes.Where(shape => shape.TextBody is not null).ToArray();
        if (nodes.Count == 0 || bodies.Length != nodes.Count || fallbacks.Length != bodies.Length ||
            bodies.Any(body => body.Parent?.Name != drawing + "sp") ||
            nodes.Any(node => string.IsNullOrWhiteSpace(node.ModelId)) ||
            nodes.Select(node => node.ModelId).Distinct(StringComparer.Ordinal).Count() != nodes.Count)
            return false;

        static string Normalize(string? text) =>
            (text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string BodyText(XElement body) => string.Join("\n", body.Elements(art + "p").Select(paragraph =>
        {
            var text = new System.Text.StringBuilder();
            foreach (var element in paragraph.Descendants())
            {
                if (element.Name == art + "t")
                    text.Append(element.Value);
                else if (element.Name == art + "br")
                    text.Append('\n');
            }
            return text.ToString();
        }));

        var texts = bodies.Select(BodyText).ToArray();
        if (!texts.SequenceEqual(fallbacks.Select(shape => Normalize(shape.PlainText)), StringComparer.Ordinal))
            return false;
        var ids = bodies.Select(body => ((string?)body.Parent?.Attribute("modelId"))?.Trim()).ToArray();
        if (ids.All(string.IsNullOrWhiteSpace))
        {
            // Text is usable as identity only for a complete one-to-one mapping.
            var nodeTexts = nodes.Select(node => Normalize(node.Text)).ToArray();
            return nodeTexts.All(text => !string.IsNullOrWhiteSpace(text)) &&
                nodeTexts.Distinct(StringComparer.Ordinal).Count() == nodes.Count &&
                texts.Distinct(StringComparer.Ordinal).Count() == texts.Length &&
                nodeTexts.ToHashSet(StringComparer.Ordinal).SetEquals(texts);
        }

        if (ids.Any(string.IsNullOrWhiteSpace) ||
            ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
            return false;
        var owners = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var connection in dataXml.Root?.Element(diagram + "cxnLst")?.Elements(diagram + "cxn") ?? [])
        {
            if ((string?)connection.Attribute("type") != "presOf")
                continue;
            var source = ((string?)connection.Attribute("srcId"))?.Trim();
            var destination = ((string?)connection.Attribute("destId"))?.Trim();
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(destination))
                return false;
            if (!owners.TryGetValue(destination, out var sources))
                owners[destination] = sources = new HashSet<string>(StringComparer.Ordinal);
            sources.Add(source);
        }

        var used = new HashSet<int>();
        foreach (var node in nodes)
        {
            var matches = Enumerable.Range(0, ids.Length).Where(index =>
                ids[index] == node.ModelId ||
                owners.TryGetValue(ids[index]!, out var sources) && sources.Contains(node.ModelId)).ToArray();
            if (matches.Length != 1)
                return false;
            var index = matches[0];
            if (owners.TryGetValue(ids[index]!, out var mapped) &&
                (mapped.Count != 1 || !mapped.Contains(node.ModelId)) ||
                texts[index] != Normalize(node.Text) || !used.Add(index))
                return false;
        }
        return true;
    }

    private static SmartArtData? ReadSmartArtData(SmartArtShape smart, PresentationColorScheme scheme)
    {
        // Find data part (ends with data*.xml)
        var dataEntry = smart.Parts.Values
            .FirstOrDefault(p => p.ContentType.Contains("diagramData", StringComparison.OrdinalIgnoreCase));
        var layoutEntry = smart.Parts.Values
            .FirstOrDefault(p => p.ContentType.Contains("diagramLayout", StringComparison.OrdinalIgnoreCase));

        if (dataEntry is null) return null;

        // ── Parse layout1.xml → family ─────────────────────────────────────────
        var family = SmartArtFamily.Unknown;
        string layoutUniqueId = string.Empty;

        if (layoutEntry is not null)
        {
            XDocument layoutDoc;
            using (var ms = new MemoryStream(layoutEntry.Bytes))
                layoutDoc = OpcXml.LoadXml(ms);

            layoutUniqueId = layoutDoc.Root?.Attribute("uniqueId")?.Value ?? string.Empty;
            family = ClassifySmartArtFamily(layoutUniqueId);
        }

        // ── Parse data1.xml → node tree ────────────────────────────────────────
        XDocument dataDoc;
        using (var ms2 = new MemoryStream(dataEntry.Bytes))
            dataDoc = OpcXml.LoadXml(ms2);

        var isLiveLayoutSupported = IsLiveSmartArtLayoutSupported(layoutUniqueId, family);
        // PowerPoint's hierarchy3 cache is the authoritative imported drawing. The
        // bounded live hierarchy plan remains available for authoring paths, which
        // explicitly regenerate the cache before re-enabling live consumption.
        if (layoutUniqueId.EndsWith("/hierarchy3", StringComparison.OrdinalIgnoreCase)
            && smart.FallbackShapes.Count > 0)
        {
            isLiveLayoutSupported = false;
        }
        if (IsPictureNodeLayout(layoutUniqueId))
        {
            // A valid picture layout may intentionally contain no images yet: PowerPoint
            // exposes those nodes as editable "Add picture" placeholders. Relationship
            // validation below still rejects ambiguous partial media mappings.
            isLiveLayoutSupported = true;
        }

        var data = new SmartArtData
        {
            Family        = family,
            LayoutUniqueId = layoutUniqueId,
            IsLiveLayoutSupported = isLiveLayoutSupported
        };

        // dgm: namespace in data1.xml
        var dgmNsData = XNamespace.Get("http://schemas.openxmlformats.org/drawingml/2006/diagram");
        var aNsData   = XNamespace.Get("http://schemas.openxmlformats.org/drawingml/2006/main");

        var ptLst  = dataDoc.Root?.Element(dgmNsData + "ptLst");
        var cxnLst = dataDoc.Root?.Element(dgmNsData + "cxnLst");

        if (ptLst is null) return data; // empty but valid

        // Build a dict: modelId → (type, text)
        var points = new Dictionary<string, (string type, string text, bool isAsst)>(StringComparer.OrdinalIgnoreCase);
        var formattedPoints = new Dictionary<string, SmartArtFormattedText>(StringComparer.OrdinalIgnoreCase);
        var layoutName = layoutUniqueId.Replace('\\', '/').Trim().Split('/').Last().ToLowerInvariant();
        var preserveAuthoredText = (family == SmartArtFamily.Process &&
            layoutName is "chevronprocess" or "basicchevronprocess" or "closedchevronprocess") ||
            (family == SmartArtFamily.List && layoutName == "verticalblocklist");
        foreach (var pt in ptLst.Elements(dgmNsData + "pt"))
        {
            var modelId = pt.Attribute("modelId")?.Value ?? string.Empty;
            var typeValue = pt.Attribute("type")?.Value;
            var type = string.IsNullOrWhiteSpace(typeValue) ? "node" : typeValue;

            // Extract text from dgm:t/a:p/a:r/a:t while preserving paragraph and break
            // boundaries. SmartArt name-and-title nodes commonly use two authored a:p
            // elements; flattening them into a space loses editing and layout semantics.
            var tEl = pt.Element(dgmNsData + "t");
            var paragraphTexts = tEl?.Elements(aNsData + "p")
                .Select(ReadSmartArtParagraphText)
                .ToArray() ?? [];
            var text = paragraphTexts.Length > 0
                ? string.Join("\n", paragraphTexts)
                : tEl is null
                    ? string.Empty
                    : string.Concat(tEl.Descendants(aNsData + "t").Select(element => element.Value));

            if (!string.IsNullOrWhiteSpace(modelId))
            {
                points[modelId] = (type, text, type == "asst");
                if (preserveAuthoredText && tEl is not null && tEl.Elements(aNsData + "p").Any())
                    formattedPoints[modelId] = new SmartArtFormattedText(text, ReadTxBody(tEl, scheme));
            }
        }

        // Build parent→children map from cxnLst parOf connections
        var childrenOf = new Dictionary<string, List<(string Id, int Order, int Sequence)>>(StringComparer.OrdinalIgnoreCase);
        var hasParent  = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var connectionSequence = 0;

        if (cxnLst is not null)
        {
            foreach (var cxn in cxnLst.Elements(dgmNsData + "cxn"))
            {
                var cxnType = cxn.Attribute("type")?.Value ?? string.Empty;
                // DiagramML defaults an untyped connection to parOf. PowerPoint omits
                // @type on ordinary parent links, while presOf/presParOf are explicit.
                if (!string.IsNullOrWhiteSpace(cxnType)
                    && !string.Equals(cxnType, "parOf", StringComparison.OrdinalIgnoreCase))
                    continue;

                var srcId  = cxn.Attribute("srcId")?.Value  ?? string.Empty;
                var destId = cxn.Attribute("destId")?.Value ?? string.Empty;
                if (string.IsNullOrWhiteSpace(srcId) || string.IsNullOrWhiteSpace(destId)) continue;

                if (points.TryGetValue(srcId, out var sourcePoint)
                    && string.Equals(sourcePoint.type, "doc", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!childrenOf.TryGetValue(srcId, out var kids))
                    childrenOf[srcId] = kids = new List<(string Id, int Order, int Sequence)>();
                var srcOrd = int.TryParse(cxn.Attribute("srcOrd")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSrcOrd)
                    ? parsedSrcOrd
                    : int.MaxValue;
                kids.Add((destId, srcOrd, connectionSequence++));
                hasParent.Add(destId);
            }
        }

        // Collect root node-type points (not a child of any other node, type == node or asst)
        var roots = points
            .Where(kv =>
            {
                var t = kv.Value.type;
                return (t == "node" || t == "asst") && !hasParent.Contains(kv.Key);
            })
            .Select(kv => kv.Key)
            .ToList();

        // Recursively build tree. The parent→child edges come from the diagram data part, and
        // nothing in the file format prevents a back edge (A→B, B→C, C→B): roots only exclude
        // points that have a parent, so such a cycle is still reachable and would recurse forever.
        // StackOverflowException is uncatchable, so track the ids on the current path and refuse to
        // re-enter one.
        var buildPath = new HashSet<string>(StringComparer.Ordinal);
        SmartArtNode BuildNode(string id, int level)
        {
            var (_, text, isAsst) = points.TryGetValue(id, out var info) ? info : ("node", id, false);
            var node = new SmartArtNode
            {
                ModelId    = id,
                Text       = text,
                Level      = level,
                IsAssistant = isAsst
            };
            if (formattedPoints.TryGetValue(id, out var formatted))
                node.FormattedText = formatted;
            // r501: buildPath already stops a CYCLE, but nothing stopped DEPTH. A diagram whose
            // points form a long parent-of chain recursed once per link, and a 5,000-node chain --
            // a small file, since each point is a few dozen bytes -- overflowed the stack while
            // OPENING the deck. StackOverflowException cannot be caught, so the process dies with
            // no error and no recovery. Same bound and same reasoning as MaxShapeGroupNestingDepth
            // above, which guards the shape tree in this very reader; SmartArt was simply missed.
            if (level > MaxSmartArtNodeDepth)
                return node;

            if (!buildPath.Add(id))
                return node;

            try
            {
                if (childrenOf.TryGetValue(id, out var kids))
                {
                    foreach (var kid in kids.OrderBy(edge => edge.Order).ThenBy(edge => edge.Sequence))
                    {
                        if (points.ContainsKey(kid.Id))
                            node.Children.Add(BuildNode(kid.Id, level + 1));
                    }
                }
            }
            finally
            {
                buildPath.Remove(id);
            }

            return node;
        }

        foreach (var rootId in roots)
            data.Nodes.Add(BuildNode(rootId, 0));

        if (IsDefaultListLayout(layoutUniqueId))
        {
            // /layout/default is a broad Office definition.  Only promote the
            // checked-in five-slot 3-over-2 cache whose geometry is modeled below.
            data.IsLiveLayoutSupported = CanUseDefaultListStaggeredCache(smart, data);
        }

        if (IsList1Layout(layoutUniqueId)
            && smart.FallbackShapes.Count > 0
            && !CanUseList1Cache(smart, data))
        {
            // list1 is live for authoring, but imported drawings are promoted
            // only for the exact four-slot cache reproduced by the corpus.
            data.IsLiveLayoutSupported = false;
        }

        if (IsCycle2Layout(layoutUniqueId)
            && smart.FallbackShapes.Count > 0
            && !CanUseCycle2NodeAndArrowCache(smart, data))
        {
            // cycle2 is live only for the exact ellipse-plus-arrow drawing
            // grammar modeled by the shared planner. Preserve richer imported
            // caches until the authoring path explicitly regenerates them.
            data.IsLiveLayoutSupported = false;
        }

        if (IsBasicRelationshipLayout(layoutUniqueId)
            && smart.FallbackShapes.Count > 0
            && !CanUseBasicRelationshipNodeCache(smart, data))
        {
            // relationship1 is live only for the exact two- or three-node
            // overlapping-ellipse cache reproduced by the shared planner. Preserve
            // any richer imported relationship drawing until its extra roles have
            // a dedicated plan.
            data.IsLiveLayoutSupported = false;
        }

        if (IsGridMatrixLayout(layoutUniqueId)
            && smart.FallbackShapes.Count > 0
            && !CanUseGridMatrixCache(smart, data))
        {
            // gridMatrix is live only for the exact four-cell square grammar
            // reproduced by the shared planner. Preserve richer imported caches
            // until their additional roles have a dedicated plan.
            data.IsLiveLayoutSupported = false;
        }

        if (IsIncreasingCircleProcessLayout(layoutUniqueId)
            && smart.FallbackShapes.Count > 0
            && !CanUseIncreasingCircleProcessCache(smart, data))
        {
            // increasingCircleProcess is live only for the exact ordered growing
            // ellipse-and-line grammar reproduced by the shared planner. Preserve
            // richer imported caches, including PowerPoint background roles.
            data.IsLiveLayoutSupported = false;
        }

        if (IsVerticalArrowListLayout(layoutUniqueId)
            && smart.FallbackShapes.Count > 0
            && !CanUseVerticalArrowListCache(smart, data))
        {
            // verticalArrowList is live for authoring, but imported caches are
            // promoted only when their four ordered arrow slots exactly match
            // the shared planner. Preserve richer or ambiguous drawings.
            data.IsLiveLayoutSupported = false;
        }

        if (IsProcess1Layout(layoutUniqueId)
            && smart.FallbackShapes.Count > 0
            && !CanUseProcess1NodeAndConnectorCache(smart, data))
        {
            // process1 is live for authoring, but imported drawings are promoted
            // only for the exact five-stage cache reproduced by the corpus.
            data.IsLiveLayoutSupported = false;
        }

        if (IsAccentProcessLayout(layoutUniqueId)
            && (!HasAuthoredAccentProcessTopology(data)
                || !HasAuthoredAccentProcessCache(smart, data)))
        {
            // Accent Process is currently an authored-only live contract. The writer
            // emits an exact main/accent data topology and cache signature; imported
            // native caches remain authoritative until their roles are proven.
            data.IsLiveLayoutSupported = false;
        }

        if (IsBalanceLayout(layoutUniqueId) && smart.FallbackShapes.Count == 0
            && SmartArtNodeTraversal.FlattenPreorder(data).Count == 2)
            data.IsLiveLayoutSupported = true;

        if (IsFunnelLayout(layoutUniqueId) && smart.FallbackShapes.Count == 0 &&
            SmartArtNodeTraversal.FlattenPreorder(data).Count is >= 2 and <= 5)
            data.IsLiveLayoutSupported = true;

        if (IsCircleRelationshipLayout(layoutUniqueId) && smart.FallbackShapes.Count == 0 && HasCircleRelationshipTopology(data))
            data.IsLiveLayoutSupported = true;

        if (IsNestedTargetLayout(layoutUniqueId) && smart.FallbackShapes.Count == 0 && CanUseNestedTarget(data))
            data.IsLiveLayoutSupported = true;

        if (IsChevronListLayout(layoutUniqueId) && smart.FallbackShapes.Count == 0 && HasChevronListTopology(data))
            data.IsLiveLayoutSupported = true;

        if (IsSubStepsLayout(layoutUniqueId) && data.Nodes.Count is >= 2 and <= 5 &&
            data.Nodes.All(s => !string.IsNullOrWhiteSpace(s.Text) && s.Children.Count is >= 1 and <= 4 &&
                s.Children.All(c => !string.IsNullOrWhiteSpace(c.Text) && c.Children.Count == 0)) &&
            (smart.FallbackShapes.Count == 0 || CanUseSimpleNodeCache(smart, data)))
            data.IsLiveLayoutSupported = true;

        return data;

        string ReadSmartArtParagraphText(XElement paragraph)
        {
            var text = new System.Text.StringBuilder();
            foreach (var node in paragraph.DescendantNodes())
            {
                if (node is not XElement element)
                    continue;

                if (element.Name == aNsData + "t")
                    text.Append(element.Value);
                else if (element.Name == aNsData + "br")
                    text.Append('\n');
            }

            return text.ToString();
        }
    }

    private static void TryAttachPictureNodePictures(SmartArtShape smart, ZipArchive archive)
    {
        var data = smart.Data;
        if (data is null || !IsPictureNodeLayout(data.LayoutUniqueId))
            return;

        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        if (nodes.Count == 0)
        {
            data.IsLiveLayoutSupported = false;
            return;
        }

        var pictures = ReadSmartArtDrawingPictures(smart, archive)
            .Where(p => p.Picture.Bytes.Length > 0)
            .ToList();

        // An empty drawing is the valid placeholder-only state. Tagged pictures can be mapped
        // by model identity, while an entirely untagged complete drawing retains the legacy
        // document-order mapping. Any ambiguous partial identity remains on the cached fallback.
        if (pictures.Count == 0)
        {
            data.IsLiveLayoutSupported = true;
            return;
        }

        var taggedPictures = pictures
            .Where(p => !string.IsNullOrWhiteSpace(p.ModelId))
            .ToList();
        if (taggedPictures.Count == pictures.Count)
        {
            var nodeById = new Dictionary<string, SmartArtNode>(StringComparer.OrdinalIgnoreCase);
            var identitiesAreValid = true;
            foreach (var node in nodes)
            {
                if (string.IsNullOrWhiteSpace(node.ModelId) || !nodeById.TryAdd(node.ModelId!, node))
                {
                    identitiesAreValid = false;
                    break;
                }
            }
            var mappedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var mappings = new List<(SmartArtNode Node, ImagePart Picture)>();
            if (identitiesAreValid)
            {
                foreach (var (modelId, picture) in taggedPictures)
                {
                    if (modelId is null || !nodeById.TryGetValue(modelId, out var node) || !mappedIds.Add(modelId))
                    {
                        identitiesAreValid = false;
                        break;
                    }

                    mappings.Add((node, picture));
                }
            }

            if (identitiesAreValid)
            {
                foreach (var (node, picture) in mappings)
                    node.Picture = picture;
                data.IsLiveLayoutSupported = true;
                return;
            }
        }

        if (pictures.Count != nodes.Count)
        {
            data.IsLiveLayoutSupported = false;
            return;
        }

        for (var i = 0; i < nodes.Count; i++)
            nodes[i].Picture = pictures[i].Picture;

        data.IsLiveLayoutSupported = true;
    }

    private static bool IsGroupedListLayout(string uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId))
            return false;

        var id = uniqueId.Replace('\\', '/').Trim().ToLowerInvariant();
        return id.Split('/').Last() == "groupedlist";
    }

    private static bool IsHierarchy3Layout(string uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId))
            return false;

        var id = uniqueId.Replace('\\', '/').Trim().ToLowerInvariant();
        return id.Split('/').Last() == "hierarchy3";
    }

    private static bool IsCycle2Layout(string uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId))
            return false;

        var id = uniqueId.Replace('\\', '/').Trim().ToLowerInvariant();
        return id.Split('/').Last() == "cycle2";
    }

    private static bool IsBasicRelationshipLayout(string uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId))
            return false;

        var id = uniqueId.Replace('\\', '/').Trim().ToLowerInvariant();
        return id.Split('/').Last() == "relationship1";
    }

    private static bool IsGridMatrixLayout(string uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId))
            return false;

        var id = uniqueId.Replace('\\', '/').Trim().ToLowerInvariant();
        return id.Split('/').Last() == "gridmatrix";
    }

    private static bool IsDefaultListLayout(string uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId))
            return false;

        var id = uniqueId.Replace('\\', '/').Trim().ToLowerInvariant();
        return id.Split('/').Last() == "default";
    }

    private static bool IsList1Layout(string uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId))
            return false;

        var id = uniqueId.Replace('\\', '/').Trim().ToLowerInvariant();
        return id.Split('/').Last() == "list1";
    }

    private static bool CanUseSimpleNodeCache(SmartArtShape smart, SmartArtData data)
    {
        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        if (nodes.Count == 0 || smart.FallbackShapes.Count != nodes.Count)
            return false;

        for (var i = 0; i < nodes.Count; i++)
        {
            var cached = smart.FallbackShapes[i];
            if (cached.Kind != SlideShapeKind.AutoShape
                || string.IsNullOrEmpty(cached.PlainText)
                || !string.Equals(cached.PlainText, nodes[i].Text, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool CanUseGroupedListNodeAndBandCache(SmartArtShape smart, SmartArtData data)
    {
        if (!IsGroupedListLayout(data.LayoutUniqueId)
            || data.Nodes.Count < 2)
            return false;

        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        var visibleNodes = nodes.Where(node => !string.IsNullOrWhiteSpace(node.Text)).ToList();
        var groups = data.Nodes
            .Where(node => !string.IsNullOrWhiteSpace(node.Text))
            .ToList();
        if (visibleNodes.Count == 0
            || groups.Any(group => !group.Children.Any(child => !string.IsNullOrWhiteSpace(child.Text))))
            return false;

        var nodeShapes = smart.FallbackShapes
            .Where(shape => shape.Kind == SlideShapeKind.AutoShape
                && !string.IsNullOrWhiteSpace(shape.PlainText))
            .ToList();
        var bandShapes = smart.FallbackShapes
            .Where(shape => shape.Kind == SlideShapeKind.AutoShape
                && shape.AutoShapeKind == DrawingShapeKind.Rectangle
                && string.IsNullOrWhiteSpace(shape.PlainText))
            .ToList();
        if (nodeShapes.Count != visibleNodes.Count
            || bandShapes.Count != groups.Count
            || nodeShapes.Count + bandShapes.Count != smart.FallbackShapes.Count
            || nodeShapes.Select(shape => shape.PlainText).Distinct(StringComparer.Ordinal).Count() != nodeShapes.Count)
            return false;

        var nodeByText = nodeShapes.ToDictionary(shape => shape.PlainText, StringComparer.Ordinal);
        var matchedBandIds = new HashSet<uint>();
        foreach (var group in groups)
        {
            if (!nodeByText.TryGetValue(group.Text, out var header)
                || header.AutoShapeKind != DrawingShapeKind.RoundedRectangle)
                return false;

            var children = FlattenGroupNodes(group)
                .Skip(1)
                .Where(node => !string.IsNullOrWhiteSpace(node.Text))
                .ToList();
            if (children.Count == 0
                || children.Any(child => !nodeByText.TryGetValue(child.Text, out var childShape)
                    || childShape.AutoShapeKind != DrawingShapeKind.Rectangle))
                return false;

            var band = bandShapes.FirstOrDefault(candidate =>
                !matchedBandIds.Contains(candidate.Id)
                && children.All(child => Contains(candidate, nodeByText[child.Text])));
            if (band is null)
                return false;
            matchedBandIds.Add(band.Id);
        }

        return !smart.FallbackShapes.Any(HasUnsupportedSmartArtShapeEffects)
            && !HasUnsupportedSmartArtDrawingEffects(smart);

        static bool Contains(SlideShape container, SlideShape child)
        {
            var childRight = child.OffsetXEmu + child.ExtentCxEmu;
            var childBottom = child.OffsetYEmu + child.ExtentCyEmu;
            return child.OffsetXEmu >= container.OffsetXEmu
                && child.OffsetYEmu >= container.OffsetYEmu
                && childRight <= container.OffsetXEmu + container.ExtentCxEmu
                && childBottom <= container.OffsetYEmu + container.ExtentCyEmu;
        }

        static IEnumerable<SmartArtNode> FlattenGroupNodes(SmartArtNode root)
        {
            yield return root;
            foreach (var child in root.Children)
            {
                foreach (var node in FlattenGroupNodes(child))
                    yield return node;
            }
        }
    }

    private static bool CanUseHierarchy3NodeAndConnectorCache(SmartArtShape smart, SmartArtData data)
    {
        if (!IsHierarchy3Layout(data.LayoutUniqueId))
            return false;

        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        if (nodes.Count == 0)
            return false;

        var visibleNodes = nodes
            .Where(node => !string.IsNullOrWhiteSpace(node.Text))
            .ToList();
        if (visibleNodes.Count == 0)
            return false;

        var expectedConnectorCount = visibleNodes.Sum(node => node.Children.Count(child =>
            !string.IsNullOrWhiteSpace(child.Text)));
        var nodeShapes = smart.FallbackShapes
            .Where(shape => shape.Kind == SlideShapeKind.AutoShape
                && shape.AutoShapeKind != DrawingShapeKind.Line
                && !string.IsNullOrWhiteSpace(shape.PlainText))
            .ToList();
        var templateShapes = smart.FallbackShapes
            .Where(shape => shape.Kind == SlideShapeKind.AutoShape
                && shape.AutoShapeKind == DrawingShapeKind.RoundedRectangle
                && string.IsNullOrWhiteSpace(shape.PlainText))
            .ToList();
        var connectorShapes = smart.FallbackShapes
            .Where(shape => shape.Kind == SlideShapeKind.Connector
                || (shape.Kind == SlideShapeKind.AutoShape
                    && shape.AutoShapeKind == DrawingShapeKind.Line))
            .ToList();

        // A hierarchy3 cache is safe to hand to the live planner only when its
        // entire visible drawing is the same node-and-edge contract the planner
        // can regenerate. PowerPoint may represent one parent edge as either a
        // single diagonal line or the four-segment orthogonal route observed in
        // the corpus. Any extra background, role, group, or picture keeps
        // PowerPoint's cached drawing authoritative.
        var hasSupportedConnectorGrammar = connectorShapes.Count == expectedConnectorCount
            || (visibleNodes.Count == 4
                && templateShapes.Count == 2
                && connectorShapes.Count == 4);
        if (nodeShapes.Count != visibleNodes.Count
            || templateShapes.Count is not (0 or 2)
            || !hasSupportedConnectorGrammar
            || nodeShapes.Any(shape => shape.AutoShapeKind is not (DrawingShapeKind.Rectangle or DrawingShapeKind.RoundedRectangle))
            || nodeShapes.Count + templateShapes.Count + connectorShapes.Count != smart.FallbackShapes.Count)
            return false;

        if (smart.FallbackShapes.Any(HasUnsupportedHierarchy3ShapeEffects)
            || HasUnsupportedHierarchy3DrawingEffects(smart))
            return false;

        var cachedNodeTexts = nodeShapes.Select(shape => shape.PlainText)
            .OrderBy(text => text, StringComparer.Ordinal);
        var modelNodeTexts = visibleNodes.Select(node => node.Text)
            .OrderBy(text => text, StringComparer.Ordinal);
        if (!cachedNodeTexts.SequenceEqual(modelNodeTexts, StringComparer.Ordinal))
            return false;

        return connectorShapes.All(shape => string.IsNullOrWhiteSpace(shape.PlainText));
    }

    private static bool HasUnsupportedHierarchy3ShapeEffects(SlideShape shape)
    {
        var effects = shape.Effects;
        return effects is not null && (effects.BevelTop is not null || effects.BevelBottom is not null ||
            effects.ExtrusionHeightEmu != 0 || effects.ContourWidthEmu != 0 || effects.Scene3d is not null ||
            !string.IsNullOrWhiteSpace(effects.PrstMaterial) || effects.ExtrusionColor is not null || effects.ContourColor is not null);
    }

    private static bool HasUnsupportedHierarchy3DrawingEffects(SmartArtShape smart)
    {
        if (smart.DrawingPartPath is not { } path || !smart.Parts.TryGetValue(path, out var part)) return false;
        var doc = OpcXml.TryLoadXml(part.Bytes);
        return doc is null || doc.Descendants(A + "effectDag").Any() || doc.Descendants(A + "effectLst")
            .SelectMany(e => e.Elements()).Any(e => e.Name != A + "glow" && e.Name != A + "outerShdw" &&
                e.Name != A + "innerShdw" && e.Name != A + "softEdge");
    }

    private static bool CanUseCycle2NodeAndArrowCache(SmartArtShape smart, SmartArtData data)
    {
        if (!IsCycle2Layout(data.LayoutUniqueId))
            return false;

        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        if (nodes.Count is < 2 or > 7)
            return false;

        var nodeShapes = smart.FallbackShapes
            .Where(shape => shape.Kind == SlideShapeKind.AutoShape
                && shape.AutoShapeKind == DrawingShapeKind.Ellipse)
            .ToList();
        var arrowShapes = smart.FallbackShapes
            .Where(shape => shape.Kind == SlideShapeKind.AutoShape
                && shape.AutoShapeKind == DrawingShapeKind.RightArrow)
            .ToList();

        // The repository's native cycle2 package evidence is exactly one ellipse
        // per data node plus one empty right-arrow transition per node. Any extra
        // role, connector, picture, or authored effect leaves the imported drawing
        // authoritative because the shared cycle2 planner does not reproduce it.
        if (nodeShapes.Count != nodes.Count
            || arrowShapes.Count != nodes.Count
            || nodeShapes.Count + arrowShapes.Count != smart.FallbackShapes.Count)
            return false;

        if (smart.FallbackShapes.Any(HasUnsupportedSmartArtShapeEffects)
            || HasUnsupportedSmartArtDrawingEffects(smart))
            return false;

        for (var i = 0; i < nodes.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(nodeShapes[i].PlainText)
                || !string.Equals(nodeShapes[i].PlainText, nodes[i].Text, StringComparison.Ordinal))
                return false;
        }

        return arrowShapes.All(shape => string.IsNullOrWhiteSpace(shape.PlainText));
    }

    private static bool CanUseBasicRelationshipNodeCache(SmartArtShape smart, SmartArtData data)
    {
        if (!IsBasicRelationshipLayout(data.LayoutUniqueId))
            return false;

        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        if (nodes.Count is < 2 or > 3 || smart.FallbackShapes.Count != nodes.Count)
            return false;

        if (data.Nodes.Count != nodes.Count
            || data.Nodes.Any(node => node.Level != 0 || node.Children.Count != 0))
            return false;

        if (smart.FallbackShapes.Any(HasUnsupportedSmartArtShapeEffects)
            || HasUnsupportedSmartArtDrawingEffects(smart))
            return false;

        var shapes = smart.FallbackShapes;
        if (shapes.Any(shape => shape.Kind != SlideShapeKind.AutoShape
                || shape.AutoShapeKind != DrawingShapeKind.Ellipse
                || string.IsNullOrWhiteSpace(shape.PlainText)))
            return false;

        if (!shapes.Select(shape => shape.PlainText)
            .SequenceEqual(nodes.Select(node => node.Text), StringComparer.Ordinal))
            return false;

        if (shapes.Select(shape => shape.PlainText)
            .Distinct(StringComparer.Ordinal)
            .Count() != nodes.Count)
            return false;

        var first = shapes[0];
        if (first.ExtentCxEmu <= 0
            || first.ExtentCyEmu <= 0
            || first.ExtentCxEmu != first.ExtentCyEmu)
            return false;

        // The shared relationship1 planner truncates diameter * 0.58 to an EMU
        // step. Allow one EMU for package integer rounding, but do not admit a
        // materially different overlap plan under the live renderer.
        const double sharedRelationshipStepFraction = 0.58;
        const long relationshipStepIntegerToleranceEmu = 1;
        var expectedStepEmu = (long)(first.ExtentCxEmu * sharedRelationshipStepFraction);

        for (var index = 1; index < shapes.Count; index++)
        {
            var previous = shapes[index - 1];
            var current = shapes[index];
            var horizontalStepEmu = current.OffsetXEmu - previous.OffsetXEmu;
            if (current.ExtentCxEmu != first.ExtentCxEmu
                || current.ExtentCyEmu != first.ExtentCyEmu
                || current.OffsetYEmu != first.OffsetYEmu
                || current.OffsetXEmu <= previous.OffsetXEmu
                || Math.Abs(horizontalStepEmu - expectedStepEmu) > relationshipStepIntegerToleranceEmu
                || current.OffsetXEmu >= previous.OffsetXEmu + previous.ExtentCxEmu)
                return false;
        }

        return true;
    }

    private static bool CanUseGridMatrixCache(SmartArtShape smart, SmartArtData data)
    {
        if (!IsGridMatrixLayout(data.LayoutUniqueId))
            return false;

        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        var shapes = smart.FallbackShapes;
        if (nodes.Count is < 1 or > 4 || shapes.Count != nodes.Count)
            return false;

        if (smart.FallbackShapes.Any(HasUnsupportedSmartArtShapeEffects)
            || HasUnsupportedSmartArtDrawingEffects(smart))
            return false;

        if (shapes.Any(shape => shape.Kind != SlideShapeKind.AutoShape
                || shape.AutoShapeKind != DrawingShapeKind.Rectangle
                || string.IsNullOrWhiteSpace(shape.PlainText)))
            return false;

        if (!shapes.Select(shape => shape.PlainText)
            .SequenceEqual(nodes.Select(node => node.Text), StringComparer.Ordinal)
            || shapes.Select(shape => shape.PlainText)
                .Distinct(StringComparer.Ordinal)
                .Count() != nodes.Count)
            return false;

        var cellSize = shapes[0].ExtentCxEmu;
        if (cellSize <= 0
            || shapes.Any(shape => shape.ExtentCxEmu != cellSize
                || shape.ExtentCyEmu != cellSize))
            return false;

        if (shapes.Count == 1)
            return true;

        var horizontalStep = shapes[1].OffsetXEmu - shapes[0].OffsetXEmu;
        if (shapes[0].OffsetYEmu != shapes[1].OffsetYEmu
            || horizontalStep <= cellSize)
            return false;

        if (shapes.Count == 2)
            return HasExpectedGridGap(horizontalStep, cellSize);

        var verticalStep = shapes[2].OffsetYEmu - shapes[0].OffsetYEmu;
        if (shapes[2].OffsetXEmu != shapes[0].OffsetXEmu
            || verticalStep != horizontalStep)
            return false;

        if (shapes.Count == 3)
            return HasExpectedGridGap(horizontalStep, cellSize);

        if (shapes[3].OffsetXEmu != shapes[1].OffsetXEmu
            || shapes[3].OffsetYEmu != shapes[2].OffsetYEmu)
            return false;

        // The shared Grid Matrix plan uses a centered square with a deterministic
        // 2.5% gap. Recompute that gap from the cache so arbitrary four-cell grids
        // do not get mistaken for the proven native grammar.
        return HasExpectedGridGap(horizontalStep, cellSize);

        static bool HasExpectedGridGap(long step, long cellSize)
        {
            var gap = step - cellSize;
            var gridSize = 2 * cellSize + gap;
            var expectedGap = (long)(gridSize * 0.025);
            return Math.Abs(gap - expectedGap) <= 1;
        }
    }

    private static bool CanUseIncreasingCircleProcessCache(SmartArtShape smart, SmartArtData data)
    {
        if (!IsIncreasingCircleProcessLayout(data.LayoutUniqueId))
            return false;

        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        var shapes = smart.FallbackShapes;
        if (nodes.Count != 4 || shapes.Count != 7)
            return false;

        if (shapes.Any(HasUnsupportedSmartArtShapeEffects)
            || HasUnsupportedSmartArtDrawingEffects(smart))
            return false;

        var nodeShapes = shapes.Take(4).ToArray();
        var connectorShapes = shapes.Skip(4).ToArray();
        if (nodeShapes.Any(shape => shape.Kind != SlideShapeKind.AutoShape
                || shape.AutoShapeKind != DrawingShapeKind.Ellipse
                || string.IsNullOrWhiteSpace(shape.PlainText))
            || connectorShapes.Any(shape => shape.Kind != SlideShapeKind.AutoShape
                || shape.AutoShapeKind != DrawingShapeKind.Line
                || !string.IsNullOrWhiteSpace(shape.PlainText)
                || shape.ExtentCxEmu <= 0
                || shape.ExtentCyEmu <= 0))
            return false;

        if (!nodeShapes.Select(shape => shape.PlainText)
            .SequenceEqual(nodes.Select(node => node.Text), StringComparer.Ordinal)
            || nodeShapes.Select(shape => shape.PlainText)
                .Distinct(StringComparer.Ordinal)
                .Count() != nodes.Count)
            return false;

        var diameter = nodeShapes[^1].ExtentCxEmu;
        if (diameter <= 0
            || nodeShapes.Any(shape => shape.ExtentCxEmu != shape.ExtentCyEmu)
            || !nodeShapes.Select(shape => shape.ExtentCxEmu)
                .SequenceEqual(nodeShapes.Select(shape => shape.ExtentCxEmu).OrderBy(value => value)))
            return false;

        const double minimumScale = 0.52;
        for (var index = 0; index < nodeShapes.Length; index++)
        {
            var expectedDiameter = (long)(diameter *
                (minimumScale + (1.0 - minimumScale) * index / (nodeShapes.Length - 1)));
            if (nodeShapes[index].ExtentCxEmu != expectedDiameter)
                return false;

            if (index > 0)
            {
                var previous = nodeShapes[index - 1];
                var current = nodeShapes[index];
                if (current.OffsetXEmu <= previous.OffsetXEmu
                    || current.OffsetYEmu + current.ExtentCyEmu
                        != previous.OffsetYEmu + previous.ExtentCyEmu)
                    return false;
            }
        }

        var gap = nodeShapes[1].OffsetXEmu
            - (nodeShapes[0].OffsetXEmu + nodeShapes[0].ExtentCxEmu);
        if (gap <= 0
            || !nodeShapes.Skip(1).Zip(nodeShapes,
                (current, previous) => current.OffsetXEmu
                    - (previous.OffsetXEmu + previous.ExtentCxEmu))
                .All(candidateGap => candidateGap == gap))
            return false;

        for (var index = 0; index < connectorShapes.Length; index++)
        {
            var current = nodeShapes[index];
            var next = nodeShapes[index + 1];
            var connector = connectorShapes[index];
            var currentCenterY = current.OffsetYEmu + current.ExtentCyEmu / 2;
            var nextCenterY = next.OffsetYEmu + next.ExtentCyEmu / 2;
            if (connector.OffsetXEmu != current.OffsetXEmu + current.ExtentCxEmu
                || connector.ExtentCxEmu != gap
                || connector.OffsetYEmu != Math.Min(currentCenterY, nextCenterY)
                || connector.ExtentCyEmu != Math.Abs(nextCenterY - currentCenterY))
                return false;
        }

        return true;
    }

    private static bool IsIncreasingCircleProcessLayout(string uniqueId)
    {
        var id = uniqueId.Replace('\\', '/').Trim();
        return id.EndsWith("/increasingCircleProcess", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsVerticalArrowListLayout(string uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId))
            return false;

        var id = uniqueId.Replace('\\', '/').Trim().ToLowerInvariant();
        return id.Split('/').Last() == "verticalarrowlist";
    }

    private static bool IsProcess1Layout(string uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId))
            return false;

        var id = uniqueId.Replace('\\', '/').Trim().ToLowerInvariant();
        return id.Split('/').Last() == "process1";
    }

    private static bool IsAccentProcessLayout(string uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId))
            return false;

        var id = uniqueId.Replace('\\', '/').Trim().ToLowerInvariant();
        return id.Split('/').Last() == "accentprocess";
    }

    private static bool HasAuthoredAccentProcessTopology(SmartArtData data)
    {
        if (data.Nodes.Count == 0)
            return false;

        for (var index = 0; index < data.Nodes.Count; index++)
        {
            var main = data.Nodes[index];
            if (main.Level != 0
                || main.ModelId != $"main-{index + 1}"
                || !string.IsNullOrEmpty(main.Text)
                || main.Children.Count != 1)
                return false;

            var accent = main.Children[0];
            if (accent.Level != 1
                || accent.ModelId != $"accent-{index + 1}"
                || string.IsNullOrWhiteSpace(accent.Text)
                || accent.Children.Count != 0)
                return false;
        }

        return true;
    }

    private static bool HasAuthoredAccentProcessCache(SmartArtShape smart, SmartArtData data)
    {
        var stages = data.Nodes.Select(node => node.Children[0].Text).ToArray();
        var shapes = smart.FallbackShapes;
        if (shapes.Count != (stages.Length * 3) - 1
            || shapes.Any(HasUnsupportedSmartArtShapeEffects)
            || HasUnsupportedSmartArtDrawingEffects(smart))
            return false;

        for (var index = 0; index < stages.Length - 1; index++)
        {
            var connector = shapes[index];
            if (connector.Kind != SlideShapeKind.AutoShape
                || connector.AutoShapeKind != DrawingShapeKind.Line
                || connector.Name != $"SmartArt_Conn_{900 + index}"
                || !string.IsNullOrEmpty(connector.PlainText))
                return false;
        }

        var stageShapeOffset = stages.Length - 1;
        for (var index = 0; index < stages.Length; index++)
        {
            var main = shapes[stageShapeOffset + (index * 2)];
            var accent = shapes[stageShapeOffset + (index * 2) + 1];
            if (main.Kind != SlideShapeKind.AutoShape
                || main.AutoShapeKind != DrawingShapeKind.Rectangle
                || main.Name != $"SmartArt_AccentProcess_Main_{index + 1}"
                || !string.IsNullOrEmpty(main.PlainText)
                || accent.Kind != SlideShapeKind.AutoShape
                || accent.AutoShapeKind != DrawingShapeKind.RoundedRectangle
                || accent.Name != $"SmartArt_AccentProcess_Accent_{index + 1}"
                || !string.Equals(accent.PlainText, stages[index], StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    private static bool CanUseVerticalArrowListCache(SmartArtShape smart, SmartArtData data)
    {
        if (!IsVerticalArrowListLayout(data.LayoutUniqueId)
            || data.Nodes.Count != 4)
            return false;

        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        var shapes = smart.FallbackShapes;
        if (nodes.Count != 4
            || data.Nodes.Any(node => node.Level != 0 || node.Children.Count != 0)
            || shapes.Count != 4)
            return false;

        if (shapes.Any(HasUnsupportedSmartArtShapeEffects)
            || HasUnsupportedSmartArtDrawingEffects(smart))
            return false;

        if (shapes.Any(shape => shape.Kind != SlideShapeKind.AutoShape
                || shape.AutoShapeKind != DrawingShapeKind.DownArrow
                || string.IsNullOrWhiteSpace(shape.PlainText))
            || shapes.Select(shape => shape.PlainText)
                .Distinct(StringComparer.Ordinal)
                .Count() != nodes.Count
            || !shapes.Select(shape => shape.PlainText)
                .SequenceEqual(nodes.Select(node => node.Text), StringComparer.Ordinal))
            return false;

        // These are the exact four slots emitted by LayoutVerticalArrowList for
        // the deterministic fixture frame. Keep the signature exact because the
        // reader does not have the graphic-frame dimensions at this layer.
        const long slotX = 329_184;
        const long slotWidth = 7_571_232;
        const long slotHeight = 1_251_289;
        var expectedY = new long[] { 229_792, 1_574_434, 2_919_076, 4_263_718 };
        return shapes.Select(shape => shape.OffsetXEmu).All(value => value == slotX)
            && shapes.Select(shape => shape.ExtentCxEmu).All(value => value == slotWidth)
            && shapes.Select(shape => shape.ExtentCyEmu).All(value => value == slotHeight)
            && shapes.Select(shape => shape.OffsetYEmu).SequenceEqual(expectedY);
    }

    private static bool CanUseProcess1NodeAndConnectorCache(SmartArtShape smart, SmartArtData data)
    {
        if (!IsProcess1Layout(data.LayoutUniqueId))
            return false;

        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        var shapes = smart.FallbackShapes;
        if (data.Nodes.Count != 1
            || nodes.Count != 5
            || shapes.Count != 9
            || nodes.Any(node => string.IsNullOrWhiteSpace(node.Text)))
            return false;

        // The deterministic process1 fixture is one ordered five-node chain.
        if (nodes.Select((node, index) => node.Level == index
                && node.Children.Count == (index < nodes.Count - 1 ? 1 : 0))
            .Any(valid => !valid))
            return false;

        if (shapes.Any(HasUnsupportedSmartArtShapeEffects)
            || HasUnsupportedSmartArtDrawingEffects(smart))
            return false;

        const long boxWidth = 1_152_144;
        const long boxHeight = 4_366_048;
        const long boxY = 689_376;
        const long connectorWidth = 246_888;
        const long connectorHeight = 914;
        var expectedBoxX = new long[] { 329_184, 1_933_956, 3_538_728, 5_143_500, 6_748_272 };
        var expectedConnectorX = new long[] { 1_584_198, 3_188_970, 4_793_742, 6_398_514 };

        for (var index = 0; index < nodes.Count; index++)
        {
            var box = shapes[index * 2];
            if (box.Kind != SlideShapeKind.AutoShape
                || box.AutoShapeKind != DrawingShapeKind.RoundedRectangle
                || !string.Equals(box.PlainText, nodes[index].Text, StringComparison.Ordinal)
                || box.OffsetXEmu != expectedBoxX[index]
                || box.OffsetYEmu != boxY
                || box.ExtentCxEmu != boxWidth
                || box.ExtentCyEmu != boxHeight)
                return false;

            if (index == nodes.Count - 1)
                continue;

            var connector = shapes[index * 2 + 1];
            if (connector.Kind != SlideShapeKind.AutoShape
                || connector.AutoShapeKind != DrawingShapeKind.Line
                || !string.IsNullOrWhiteSpace(connector.PlainText)
                || connector.OffsetXEmu != expectedConnectorX[index]
                || connector.OffsetYEmu != 2_872_400
                || connector.ExtentCxEmu != connectorWidth
                || connector.ExtentCyEmu != connectorHeight)
                return false;
        }

        return nodes.Select(node => node.Text)
            .Distinct(StringComparer.Ordinal)
            .Count() == nodes.Count;
    }

    private static bool CanUseDefaultListStaggeredCache(SmartArtShape smart, SmartArtData data)
    {
        if (!IsDefaultListLayout(data.LayoutUniqueId))
            return false;

        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        var shapes = smart.FallbackShapes;
        if (nodes.Count != 5 || shapes.Count != 5)
            return false;

        // These are the local EMU values observed in corpus slide 4's drawing4.xml.
        // Keep the admission signature exact; a similar-looking default layout is
        // still safer on its preserved cached-drawing path.
        const long slotWidth = 3_413_125;
        const long slotHeight = 2_047_875;
        if (!shapes.Select(shape => shape.ExtentCxEmu).All(value => value == slotWidth)
            || !shapes.Select(shape => shape.ExtentCyEmu).All(value => value == slotHeight)
            || !shapes.Select(shape => shape.OffsetXEmu)
                .SequenceEqual(new long[] { 0, 3_754_437, 7_508_875, 1_877_218, 5_631_656 })
            || !shapes.Select(shape => shape.OffsetYEmu)
                .SequenceEqual(new long[] { 194_468, 194_468, 194_468, 2_583_656, 2_583_656 }))
            return false;

        // The audited cache has four visible node texts and one deliberately empty
        // fifth template slot.  Preserve that slot in the live plan for authoring.
        if (nodes.Take(4).Select(node => node.Text)
                .Any(string.IsNullOrWhiteSpace)
            || !string.IsNullOrWhiteSpace(nodes[4].Text))
            return false;

        if (shapes.Any(shape => shape.Kind != SlideShapeKind.AutoShape
                || shape.AutoShapeKind != DrawingShapeKind.Rectangle
                || HasUnsupportedSmartArtShapeEffects(shape)))
            return false;

        if (HasUnsupportedSmartArtDrawingEffects(smart))
            return false;

        for (var index = 0; index < 4; index++)
        {
            if (!string.Equals(shapes[index].PlainText, nodes[index].Text, StringComparison.Ordinal))
                return false;
        }

        if (!string.IsNullOrWhiteSpace(shapes[4].PlainText))
            return false;

        var firstRow = shapes.Take(3).ToArray();
        var secondRow = shapes.Skip(3).ToArray();
        if (firstRow.Any(shape => shape.ExtentCxEmu <= 0 || shape.ExtentCyEmu <= 0)
            || secondRow.Any(shape => shape.ExtentCxEmu <= 0 || shape.ExtentCyEmu <= 0))
            return false;

        if (firstRow.Any(shape => shape.ExtentCxEmu != firstRow[0].ExtentCxEmu
                || shape.ExtentCyEmu != firstRow[0].ExtentCyEmu)
            || secondRow.Any(shape => shape.ExtentCxEmu != firstRow[0].ExtentCxEmu
                || shape.ExtentCyEmu != firstRow[0].ExtentCyEmu))
            return false;

        var columnStep = firstRow[1].OffsetXEmu - firstRow[0].OffsetXEmu;
        var secondColumnStep = firstRow[2].OffsetXEmu - firstRow[1].OffsetXEmu;
        var horizontalGap = columnStep - firstRow[0].ExtentCxEmu;
        var verticalGap = secondRow[0].OffsetYEmu - firstRow[0].OffsetYEmu - firstRow[0].ExtentCyEmu;
        if (columnStep <= firstRow[0].ExtentCxEmu
            || secondColumnStep != columnStep + 1
            || horizontalGap <= 0
            || Math.Abs(verticalGap - horizontalGap) > 1
            || firstRow.Any(shape => shape.OffsetYEmu != firstRow[0].OffsetYEmu)
            || secondRow.Any(shape => shape.OffsetYEmu != secondRow[0].OffsetYEmu))
            return false;

        // The lower pair is centered between the upper pair's columns, with the
        // same midpoint rounding PowerPoint used in the checked-in package.
        var expectedSecondRowFirstX = firstRow[0].OffsetXEmu
            + (firstRow[1].OffsetXEmu - firstRow[0].OffsetXEmu) / 2;
        var expectedSecondRowSecondX = firstRow[1].OffsetXEmu
            + (firstRow[2].OffsetXEmu - firstRow[1].OffsetXEmu) / 2;
        return secondRow[0].OffsetXEmu == expectedSecondRowFirstX
            && secondRow[1].OffsetXEmu == expectedSecondRowSecondX;
    }

    private static bool CanUseList1Cache(SmartArtShape smart, SmartArtData data)
    {
        if (!IsList1Layout(data.LayoutUniqueId))
            return false;

        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        var shapes = smart.FallbackShapes;
        if (data.Nodes.Count != 4
            || nodes.Count != 4
            || data.Nodes.Any(node => node.Level != 0 || node.Children.Count != 0)
            || shapes.Count != 4)
            return false;

        if (shapes.Any(HasUnsupportedSmartArtShapeEffects)
            || HasUnsupportedSmartArtDrawingEffects(smart))
            return false;

        if (shapes.Any(shape => shape.Kind != SlideShapeKind.AutoShape
                || shape.AutoShapeKind != DrawingShapeKind.RoundedRectangle
                || string.IsNullOrWhiteSpace(shape.PlainText))
            || !shapes.Select(shape => shape.PlainText)
                .SequenceEqual(nodes.Select(node => node.Text), StringComparer.Ordinal)
            || nodes.Select(node => node.Text)
                .Distinct(StringComparer.Ordinal)
                .Count() != nodes.Count)
            return false;

        // Keep the signature exact because the reader does not have the
        // graphic-frame dimensions at this layer.
        const long boxX = 329_184;
        const long boxWidth = 7_571_232;
        const long boxHeight = 1_213_589;
        var expectedY = new long[] { 229_792, 1_587_001, 2_944_210, 4_301_419 };
        return shapes.Select(shape => shape.OffsetXEmu).All(value => value == boxX)
            && shapes.Select(shape => shape.ExtentCxEmu).All(value => value == boxWidth)
            && shapes.Select(shape => shape.ExtentCyEmu).All(value => value == boxHeight)
            && shapes.Select(shape => shape.OffsetYEmu).SequenceEqual(expectedY);
    }

    private static bool HasUnsupportedSmartArtShapeEffects(SlideShape shape)
    {
        var effects = shape.Effects;
        return effects is not null
            && (effects.HasOuterShadow
                || effects.HasInnerShadow
                || effects.HasGlow
                || effects.HasSoftEdge
                || effects.BevelTop is not null
                || effects.BevelBottom is not null
                || effects.ExtrusionHeightEmu != 0
                || effects.ContourWidthEmu != 0
                || effects.Scene3d is not null
                || !string.IsNullOrWhiteSpace(effects.PrstMaterial)
                || effects.ExtrusionColor is not null
                || effects.ContourColor is not null);
    }

    private static bool HasUnsupportedSmartArtDrawingEffects(SmartArtShape smart)
    {
        if (string.IsNullOrWhiteSpace(smart.DrawingPartPath)
            || !smart.Parts.TryGetValue(smart.DrawingPartPath, out var drawingPart))
            return false;

        try
        {
            using var stream = new MemoryStream(drawingPart.Bytes);
            var document = OpcXml.LoadXml(stream);
            return document.Descendants(A + "effectLst")
                .Any(effectList => effectList.Elements().Any());
        }
        catch
        {
            // A malformed preserved drawing must not be promoted to live geometry.
            return true;
        }
    }

    private static List<(string? ModelId, ImagePart Picture)> ReadSmartArtDrawingPictures(SmartArtShape smart, ZipArchive archive)
    {
        var pictures = new List<(string? ModelId, ImagePart Picture)>();
        if (string.IsNullOrWhiteSpace(smart.DrawingPartPath))
            return pictures;

        if (!smart.Parts.TryGetValue(smart.DrawingPartPath, out var drawingPart))
            return pictures;

        XDocument doc;
        using (var ms = new MemoryStream(drawingPart.Bytes))
            doc = OpcXml.LoadXml(ms);

        var root = doc.Root;
        if (root is null) return pictures;

        var rels = OpcRelationships.LoadTargets(archive, GetRelationshipPartPath(smart.DrawingPartPath));
        var drawingDir = GetDirectoryName(smart.DrawingPartPath);

        foreach (var el in root.Descendants().Where(e => e.Name.LocalName is "pic" or "sp"))
        {
            var blipFill = el.Elements().FirstOrDefault(e => e.Name.LocalName == "blipFill")
                ?? el.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr")
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName == "blipFill");
            var blip = blipFill?.Descendants().FirstOrDefault(e => e.Name == A + "blip" || e.Name.LocalName == "blip");
            var image = LoadImageFromBlip(blip, rels, drawingDir, archive);
            if (image is not null)
            {
                var modelId = (string?)el.Attribute("modelId")
                    ?? el.Elements().FirstOrDefault(e => e.Name.LocalName is "nvSpPr" or "nvPicPr")
                        ?.Elements().FirstOrDefault(e => e.Name.LocalName is "cNvPr")
                        ?.Attribute("modelId")?.Value;
                pictures.Add((modelId, image));
            }
        }

        return pictures;
    }

    private static bool IsPictureNodeLayout(string uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId))
            return false;

        var id = uniqueId.Replace('\\', '/').Trim().ToLowerInvariant();
        return id.Split('/').Last() is "pictureaccentprocess" or "picturecaptionlist" or "pictureaccentlist" or "picturestack" or "picturelineup" or "picturestrips" or "continuouspicturelist" or "picturegrid" or "verticalpicturelist" or "circlepicturehierarchy" or "pictureorgchart+icon" or "alternatingpicturecircles" or "themepicturegrid";
    }

    private static bool IsThemePictureGridLayout(string uniqueId) =>
        uniqueId.Replace('\\', '/').Trim().Split('/').Last().Equals("themePictureGrid", StringComparison.OrdinalIgnoreCase);

    private static bool HasThemePictureGridTopology(SmartArtData data) =>
        data.Nodes.Count is >= 1 and <= 5 && data.Nodes.All(n =>
            !n.IsAssistant && n.Children.Count == 0 && !string.IsNullOrWhiteSpace(n.Text));

    private static bool IsAlternatingPictureCirclesLayout(string uniqueId) =>
        uniqueId.Replace('\\', '/').Trim().Split('/').Last().Equals("alternatingPictureCircles", StringComparison.OrdinalIgnoreCase);

    private static bool HasAlternatingPictureCirclesTopology(SmartArtData data) =>
        data.Nodes.Count is >= 2 and <= 6 && data.Nodes.All(n =>
            !n.IsAssistant && n.Children.Count == 0 && !string.IsNullOrWhiteSpace(n.Text));

    private static bool IsPictureOrgChartLayout(string uniqueId) =>
        uniqueId.Replace('\\', '/').Trim().Split('/').Last().Equals("pictureOrgChart+Icon", StringComparison.OrdinalIgnoreCase);

    private static bool HasPictureOrgChartTopology(SmartArtData data)
    {
        if (data.Nodes.Count != 1) return false;
        var root = data.Nodes[0];
        return !root.IsAssistant && !string.IsNullOrWhiteSpace(root.Text) && root.Children.Count is >= 1 and <= 4 &&
            root.Children.All(c => !c.IsAssistant && !string.IsNullOrWhiteSpace(c.Text) && c.Children.Count <= 3 &&
                c.Children.All(g => !g.IsAssistant && !string.IsNullOrWhiteSpace(g.Text) && g.Children.Count == 0)) &&
            root.Children.Sum(c => Math.Max(c.Children.Count, 1)) <= 6;
    }

    private static bool IsCirclePictureHierarchyLayout(string uniqueId) =>
        uniqueId.Replace('\\', '/').Trim().Split('/').Last().Equals("circlePictureHierarchy", StringComparison.OrdinalIgnoreCase);

    private static bool HasCirclePictureHierarchyTopology(SmartArtData data)
    {
        if (data.Nodes.Count != 1) return false;
        var root = data.Nodes[0];
        return !string.IsNullOrWhiteSpace(root.Text) && root.Children.Count is >= 1 and <= 4 &&
            root.Children.All(c => !string.IsNullOrWhiteSpace(c.Text) && c.Children.Count <= 3 &&
                c.Children.All(g => !string.IsNullOrWhiteSpace(g.Text) && g.Children.Count == 0)) &&
            root.Children.Sum(c => Math.Max(c.Children.Count, 1)) <= 6;
    }

    /// <summary>
    /// Classifies a layoutDef @uniqueId string into a <see cref="SmartArtFamily"/>.
    /// The uniqueId is a URN like "urn:microsoft.com/office/officeart/2005/8/layout/process1".
    /// </summary>
    private static SmartArtFamily ClassifySmartArtFamily(string uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId)) return SmartArtFamily.Unknown;

        // Normalise to lowercase for matching
        var uid = uniqueId.Replace('\\', '/').Trim().ToLowerInvariant();
        var layoutId = uid.Split('/').Last();
        if (layoutId == "substeps") return SmartArtFamily.Process;
        if (layoutId == "chevronlist") return SmartArtFamily.List;
        if (layoutId is "alternatingpicturecircles" or "themepicturegrid") return SmartArtFamily.List;
        if (layoutId is "balance" or "funnel" or "circlerelationship") return SmartArtFamily.Relationship;

        // Office's generic default definition is list-like, but it is only
        // renderable below after the exact audited cache signature is proven.
        if (layoutId == "default")
            return SmartArtFamily.List;

        // Order matters: check more-specific patterns first
        if (uid.Contains("hierarchy") || uid.Contains("orgchart") || uid.Contains("org-chart")
            || uid.Contains("verticalbullet") || uid.Contains("vert") && uid.Contains("tree"))
            return SmartArtFamily.Hierarchy;

        if (uid.Contains("matrix"))
            return SmartArtFamily.Matrix;

        if (uid.Contains("venn") || uid.Contains("relationship") || uid.Contains("target") || uid.Contains("opposingideas") || uid.Contains("convergingradial") || uid.Contains("divergingradial") || uid.Contains("interlockingrings"))
            return SmartArtFamily.Relationship;

        if (uid.Contains("cycle") || uid.Contains("gear") || uid.Contains("radial"))
            return SmartArtFamily.Cycle;

        if (uid.Contains("horizontalbulletlist") || uid.Contains("horizontalblocklist") || uid.Contains("verticalchevronlist") || uid.Contains("verticalarrowlist") || uid.Contains("verticalblocklist"))
            return SmartArtFamily.List;

        if (uid.Contains("process") || uid.Contains("timeline") || uid.Contains("arrow") || uid.Contains("chevron")
            || uid.Contains("funnel") || uid.Contains("horiz"))
            return SmartArtFamily.Process;

        if (uid.Contains("list") || uid.Contains("lproc") || uid.Contains("bullet")
            || uid.Contains("pyramid") || uid.Contains("stack") || uid.Contains("picturegrid") || uid.Contains("pictureaccentlist") || uid.Contains("picturestack") || uid.Contains("picturelineup") || uid.Contains("picturestrips") || uid.Contains("continuouspicturelist") || uid.Contains("verticalpicturelist"))
            return SmartArtFamily.List;

        return SmartArtFamily.Unknown;
    }

    private static bool IsBalanceLayout(string uniqueId) =>
        uniqueId.Replace('\\', '/').Trim().Split('/').Last().Equals("balance", StringComparison.OrdinalIgnoreCase);

    private static bool IsFunnelLayout(string uniqueId) =>
        uniqueId.Replace('\\', '/').Trim().Split('/').Last().Equals("funnel", StringComparison.OrdinalIgnoreCase);

    private static bool IsCircleRelationshipLayout(string uniqueId) =>
        uniqueId.Replace('\\', '/').Trim().Split('/').Last().Equals("circleRelationship", StringComparison.OrdinalIgnoreCase);

    private static bool IsNestedTargetLayout(string uniqueId) =>
        uniqueId.Replace('\\', '/').Trim().Split('/').Last().Equals("nestedTarget", StringComparison.OrdinalIgnoreCase);

    private static bool IsChevronListLayout(string uniqueId) =>
        uniqueId.Replace('\\', '/').Trim().Split('/').Last().Equals("chevronList", StringComparison.OrdinalIgnoreCase);

    private static bool HasChevronListTopology(SmartArtData data) =>
        data.Nodes.Count is >= 1 and <= 4 && data.Nodes.All(r => !string.IsNullOrWhiteSpace(r.Text) &&
            r.Children.Count is >= 1 and <= 4 && r.Children.All(c => !string.IsNullOrWhiteSpace(c.Text) && c.Children.Count == 0)) &&
        data.Nodes.Sum(r => r.Children.Count) <= 12;

    private static bool CanUseNestedTarget(SmartArtData data)
    {
        var nodes = SmartArtNodeTraversal.FlattenPreorder(data);
        return nodes.Count is >= 2 and <= 4 && nodes.All(n => !string.IsNullOrWhiteSpace(n.Text));
    }

    private static bool HasCircleRelationshipTopology(SmartArtData data) =>
        data.Nodes.Count == 1 && !string.IsNullOrWhiteSpace(data.Nodes[0].Text) &&
        data.Nodes[0].Children.Count is >= 1 and <= 5 &&
        data.Nodes[0].Children.All(c => !string.IsNullOrWhiteSpace(c.Text) && c.Children.Count == 0);

    private static bool IsSubStepsLayout(string uniqueId) =>
        uniqueId.Replace('\\', '/').Trim().Split('/').Last().Equals("subSteps", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Bounded live-layout allow-list. Broader family classification still lets the
    /// model describe richer layouts, but rendering should use the cached
    /// dsp:drawing until a specific layout geometry is implemented.
    /// </summary>
    private static bool IsLiveSmartArtLayoutSupported(string uniqueId, SmartArtFamily family)
    {
        if (family == SmartArtFamily.Unknown || string.IsNullOrWhiteSpace(uniqueId))
            return false;

        var id = uniqueId.Replace('\\', '/').Trim().ToLowerInvariant();
        var layoutId = id.Split('/').Last();

        return family switch
        {
            SmartArtFamily.Process => layoutId is "process1" or "basicprocess" or "accentprocess" or "ascendingprocess" or "descendingprocess" or "basictimeline" or "phasedprocess" or "circleaccenttimeline" or "stepdownprocess" or "continuousblockprocess" or "segmentedprocess" or "chevronprocess" or "basicchevronprocess" or "closedchevronprocess" or "bendingprocess" or "alternatingprocess" or "arrowribbon" or "circleprocess" or "circlearrowprocess" or "increasingcircleprocess" or "funnelprocess" or "verticalprocess" or "pictureaccentprocess",
            // Grouped List has authoring/live geometry, but imported PowerPoint caches
            // remain authoritative until every background and connector role is modelled.
            SmartArtFamily.List => layoutId is "list1" or "list2" or "basicblocklist" or "verticalboxlist" or "verticalblocklist" or "verticalchevronlist" or "verticalarrowlist" or "stackedlist" or "descendingblocklist" or "basicpyramid" or "pyramidlist" or "invertedpyramid" or "horizontalbulletlist" or "horizontalblocklist" or "trapezoidlist" or "picturecaptionlist" or "pictureaccentlist" or "picturestack" or "picturelineup" or "picturestrips" or "continuouspicturelist" or "picturegrid" or "verticalpicturelist",
            SmartArtFamily.Cycle => layoutId is "cycle1" or "cycle2" or "radial1" or "basiccycle" or "multidirectionalcycle" or "radialcycle" or "radialcluster" or "radiallist" or "gearcycle" or "textcycle" or "blockcycle" or "nondirectionalcycle" or "continuouscycle",
            SmartArtFamily.Hierarchy => layoutId is "hierarchy1" or "hierarchy3" or "basichierarchy" or "horizontalhierarchy" or "labeledhierarchy" or "tablehierarchy" or "verticalbulletlist" or "orgchart" or "nameandtitleorgchart",
            SmartArtFamily.Matrix => layoutId is "matrix1" or "basicmatrix" or "titledmatrix" or "gridmatrix",
            SmartArtFamily.Relationship => layoutId is "relationship1" or "opposingideas" or "convergingradial" or "divergingradial" or "basicvenn" or "linearvenn" or "radialvenn" or "targetlist" or "stackedvenn" or "interlockingrings",
            _ => false
        };
    }

    /// <summary>
    /// Parses a dsp:drawing XML (SmartArt cached render) into FallbackShapes on the SmartArtShape.
    /// dsp:sp elements are structurally like p:sp (spPr + txBody); dsp:grpSp like p:grpSp.
    /// </summary>
    private static void ReadDspDrawing(
        byte[] bytes,
        SmartArtShape smart,
        PresentationColorScheme scheme,
        ZipArchive? archive = null,
        string? drawingPartPath = null)
    {
        XDocument doc;
        using (var ms = new MemoryStream(bytes))
            doc = OpcXml.LoadXml(ms);

        var root = doc.Root;
        if (root is null) return;

        // dsp:drawing / dsp:spTree
        var spTree = root.Element(Dsp + "spTree");
        if (spTree is null) return;

        foreach (var el in spTree.Elements())
        {
            var shape = ReadDspElement(el, scheme, archive, drawingPartPath);
            if (shape is not null)
                smart.FallbackShapes.Add(shape);
        }
    }

    /// <summary>
    /// Reads a dsp:sp or dsp:grpSp element into a SlideShape using the existing spPr/txBody helpers.
    /// </summary>
    private static SlideShape? ReadDspElement(
        XElement el,
        PresentationColorScheme scheme,
        ZipArchive? archive = null,
        string? drawingPartPath = null,
        int groupDepth = 0)
    {
        // Same uncatchable-StackOverflow guard as the slide shape tree: the diagram drawing part
        // nests dsp:grpSp arbitrarily, and each level costs a stack frame.
        if (groupDepth > MaxShapeGroupNestingDepth)
            return null;

        switch (el.Name.LocalName)
        {
            case "sp":
                return ReadDspSp(el, scheme, archive, drawingPartPath);
            case "cxnSp":
                return ReadDspCxnSp(el, scheme);
            case "pic":
                return ReadDspPic(el, scheme, archive, drawingPartPath);
            case "grpSp":
                return ReadDspGrpSp(el, scheme, archive, drawingPartPath, groupDepth);
            default:
                return null;
        }
    }

    private static SlideShape ReadDspSp(
        XElement sp,
        PresentationColorScheme scheme,
        ZipArchive? archive = null,
        string? drawingPartPath = null)
    {
        // dsp:sp has dsp:nvSpPr/dsp:cNvPr (id, name), dsp:spPr (a: children), dsp:txBody (a: children)
        var cNvPrEl = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "nvSpPr")
                        ?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvPr");

        var shape = new SlideShape
        {
            Id   = ParseUint(cNvPrEl?.Attribute("id")?.Value),
            Name = cNvPrEl?.Attribute("name")?.Value ?? string.Empty,
            AlternativeTextTitle = ReadAlternativeTextTitle(cNvPrEl),
            AlternativeText = ReadAlternativeText(cNvPrEl),
            IsDecorative = ReadDecorative(cNvPrEl),
            IsHidden = ReadHidden(cNvPrEl),
            Kind = SlideShapeKind.AutoShape
        };

        // spPr — same structure as p:spPr with a: children
        var spPrEl = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr");
        if (spPrEl is not null)
        {
            // Build a synthetic a:spPr element so we can reuse ReadSpPr (it uses the A namespace)
            var aSpPr = new XElement(A + "spPr", spPrEl.Attributes(), spPrEl.Elements());
            var blipResolver = (archive is not null && !string.IsNullOrWhiteSpace(drawingPartPath))
                ? BuildBlipResolver(archive, OpcRelationships.LoadTargets(archive, GetRelationshipPartPath(drawingPartPath)), drawingPartPath)
                : null;
            ReadSpPr(aSpPr, shape, scheme, blipResolver);

            var prst = aSpPr.Element(A + "prstGeom")?.Attribute("prst")?.Value;
            shape.AutoShapeKind = PptxShapeKindMap.FromPreset(prst);
            ReadPresetGeometryAdjustments(aSpPr, shape);

            // PowerPoint's cached hierarchy SmartArt drawing represents connector
            // segments as empty dsp:sp elements with a line and an xfrm, but no
            // preset geometry.  Treating those as the default rectangle paints
            // the connector bounding box instead of its thin line.  Keep this
            // scoped to geometry-less, textless cached shapes so ordinary
            // geometry-less text boxes and normal slide shapes retain their
            // existing fallback behavior.
            if (string.IsNullOrWhiteSpace(prst) && string.IsNullOrWhiteSpace(shape.PlainText))
                shape.AutoShapeKind = DrawingShapeKind.Line;
        }

        // txBody
        var txBodyEl = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "txBody");
        if (txBodyEl is not null)
        {
            // dsp:txBody uses a: children — same as p:txBody
            var aTxBody = new XElement(A + "txBody", txBodyEl.Attributes(), txBodyEl.Elements());
            shape.TextBody = ReadTxBody(aTxBody, scheme);

            // Cached drawings can place text in a subframe of a larger shape (notably
            // lProcess2 group headings). Preserve that frame in the neutral text body
            // rather than centering the text over the entire container.
            var textFrame = sp.Elements().FirstOrDefault(element => element.Name.LocalName == "txXfrm");
            var frameExtent = textFrame?.Elements().FirstOrDefault(element => element.Name.LocalName == "ext");
            var frameHeight = ParseLongNullable(frameExtent?.Attribute("cy")?.Value);
            if (textFrame is not null &&
                ((shape.AutoShapeKind == DrawingShapeKind.RightArrow &&
                  shape.TextBody.Paragraphs.Any(paragraph => paragraph.BulletKind != BulletKind.None)) ||
                 (frameHeight is > 0 && frameHeight.Value < shape.ExtentCyEmu / 2)))
            {
                var txOff = textFrame.Elements().FirstOrDefault(e => e.Name.LocalName == "off");
                var txExt = frameExtent;
                var txX = ParseLongNullable(txOff?.Attribute("x")?.Value);
                var txY = ParseLongNullable(txOff?.Attribute("y")?.Value);
                var txCx = ParseLongNullable(txExt?.Attribute("cx")?.Value);
                var txCy = ParseLongNullable(txExt?.Attribute("cy")?.Value);
                if (txX is { } frameX && txY is { } frameY &&
                    txCx is > 0 && txCy is > 0 &&
                    frameX >= shape.OffsetXEmu && frameY >= shape.OffsetYEmu &&
                    frameX + txCx.Value <= shape.OffsetXEmu + shape.ExtentCxEmu &&
                    frameY + txCy.Value <= shape.OffsetYEmu + shape.ExtentCyEmu)
                {
                    shape.TextBody.InsetLeftPt = (shape.TextBody.InsetLeftPt ?? 0) +
                        DrawingMlCoordinateUnits.EmuToPoints(frameX - shape.OffsetXEmu);
                    shape.TextBody.InsetTopPt = (shape.TextBody.InsetTopPt ?? 0) +
                        DrawingMlCoordinateUnits.EmuToPoints(frameY - shape.OffsetYEmu);
                    shape.TextBody.InsetRightPt = (shape.TextBody.InsetRightPt ?? 0) +
                        DrawingMlCoordinateUnits.EmuToPoints(shape.OffsetXEmu + shape.ExtentCxEmu - frameX - txCx.Value);
                    shape.TextBody.InsetBottomPt = (shape.TextBody.InsetBottomPt ?? 0) +
                        DrawingMlCoordinateUnits.EmuToPoints(shape.OffsetYEmu + shape.ExtentCyEmu - frameY - txCy.Value);
                }
            }

            // SmartArt's cached drawing can carry its default foreground through
            // dsp:style/a:fontRef instead of individual a:rPr elements.
            var fontRef = sp.Elements().FirstOrDefault(e => e.Name.LocalName == "style")
                ?.Element(A + "fontRef");
            var fontColor = PptxColorReader.TryReadColor(fontRef, scheme);
            if (fontColor is not null)
            {
                foreach (var paragraph in shape.TextBody.Paragraphs)
                {
                    foreach (var run in paragraph.Runs.Where(run => run.Color is null))
                        run.Color = fontColor;
                }
            }
        }

        return shape;
    }

    private static SlideShape ReadDspCxnSp(
        XElement cxnSp,
        PresentationColorScheme scheme)
    {
        // Some Office producers use a native connector element in the SmartArt
        // drawing cache instead of the more common line-shaped dsp:sp form.  Keep
        // it as a connector fallback rather than silently dropping the cached edge.
        var cNvPrEl = cxnSp.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "nvCxnSpPr")
            ?.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "cNvPr");

        var shape = new SlideShape
        {
            Id = ParseUint(cNvPrEl?.Attribute("id")?.Value),
            Name = cNvPrEl?.Attribute("name")?.Value ?? string.Empty,
            AlternativeTextTitle = ReadAlternativeTextTitle(cNvPrEl),
            AlternativeText = ReadAlternativeText(cNvPrEl),
            IsDecorative = ReadDecorative(cNvPrEl),
            IsHidden = ReadHidden(cNvPrEl),
            Kind = SlideShapeKind.Connector,
        };

        var connectionProperties = cxnSp.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "nvCxnSpPr")
            ?.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "cNvCxnSpPr");
        if (connectionProperties is not null)
        {
            shape.ConnectionStart = ReadDspConnectorAttachment(
                connectionProperties.Elements().FirstOrDefault(element => element.Name.LocalName == "stCxn"));
            shape.ConnectionEnd = ReadDspConnectorAttachment(
                connectionProperties.Elements().FirstOrDefault(element => element.Name.LocalName == "endCxn"));
        }

        var spPr = cxnSp.Elements().FirstOrDefault(element => element.Name.LocalName == "spPr");
        if (spPr is not null)
        {
            var aSpPr = new XElement(A + "spPr", spPr.Attributes(), spPr.Elements());
            ReadSpPr(aSpPr, shape, scheme);
            var preset = aSpPr.Element(A + "prstGeom")?.Attribute("prst")?.Value;
            shape.AutoShapeKind = PptxShapeKindMap.FromPreset(preset);
        }

        return shape;
    }

    private static ConnectorAttachment? ReadDspConnectorAttachment(XElement? element)
    {
        if (element is null ||
            !uint.TryParse(element.Attribute("id")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var shapeId) ||
            !int.TryParse(element.Attribute("idx")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var siteIndex))
        {
            return null;
        }

        return new ConnectorAttachment { ShapeId = shapeId, SiteIndex = siteIndex };
    }

    private static SlideShape ReadDspPic(
        XElement pic,
        PresentationColorScheme scheme,
        ZipArchive? archive = null,
        string? drawingPartPath = null)
    {
        var cNvPrEl = pic.Elements().FirstOrDefault(e => e.Name.LocalName == "nvPicPr")
                        ?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvPr");

        var shape = new SlideShape
        {
            Id = ParseUint(cNvPrEl?.Attribute("id")?.Value),
            Name = cNvPrEl?.Attribute("name")?.Value ?? string.Empty,
            AlternativeTextTitle = ReadAlternativeTextTitle(cNvPrEl),
            AlternativeText = ReadAlternativeText(cNvPrEl),
            IsDecorative = ReadDecorative(cNvPrEl),
            IsHidden = ReadHidden(cNvPrEl),
            Kind = SlideShapeKind.Picture
        };

        var spPrEl = pic.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr");
        if (spPrEl is not null)
        {
            var aSpPr = new XElement(A + "spPr", spPrEl.Attributes(), spPrEl.Elements());
            ReadSpPr(aSpPr, shape, scheme);

            var prst = aSpPr.Element(A + "prstGeom")?.Attribute("prst")?.Value;
            if (!string.IsNullOrEmpty(prst) && prst != "rect")
                shape.PictureFrameGeometry = prst;
        }

        var blipFillEl = pic.Elements().FirstOrDefault(e => e.Name.LocalName == "blipFill");
        var blip = blipFillEl?.Elements().FirstOrDefault(e => e.Name == A + "blip" || e.Name.LocalName == "blip");
        if (archive is not null && !string.IsNullOrWhiteSpace(drawingPartPath))
        {
            var rels = OpcRelationships.LoadTargets(archive, GetRelationshipPartPath(drawingPartPath));
            shape.Picture = LoadImageFromBlip(blip, rels, GetDirectoryName(drawingPartPath), archive);
        }

        if (blipFillEl is not null || blip is not null)
            shape.PictureFormat = ReadPictureFormat(blipFillEl, blip);

        return shape;
    }

    private static SlideShape ReadDspGrpSp(
        XElement grpSp,
        PresentationColorScheme scheme,
        ZipArchive? archive = null,
        string? drawingPartPath = null,
        int groupDepth = 0)
    {
        var cNvPrEl = grpSp.Elements().FirstOrDefault(e => e.Name.LocalName == "nvGrpSpPr")
                           ?.Elements().FirstOrDefault(e => e.Name.LocalName == "cNvPr");

        var shape = new SlideShape
        {
            Id   = ParseUint(cNvPrEl?.Attribute("id")?.Value),
            Name = cNvPrEl?.Attribute("name")?.Value ?? string.Empty,
            AlternativeTextTitle = ReadAlternativeTextTitle(cNvPrEl),
            AlternativeText = ReadAlternativeText(cNvPrEl),
            IsDecorative = ReadDecorative(cNvPrEl),
            IsHidden = ReadHidden(cNvPrEl),
            Kind = SlideShapeKind.Group
        };

        var grpSpPrEl = grpSp.Elements().FirstOrDefault(e => e.Name.LocalName == "grpSpPr");
        if (grpSpPrEl is not null)
        {
            var aGrpSpPr = new XElement(A + "spPr", grpSpPrEl.Attributes(), grpSpPrEl.Elements());
            ReadSpPr(aGrpSpPr, shape, scheme);
        }

        // Recurse children
        var spTreeEl = grpSp.Elements().FirstOrDefault(e => e.Name.LocalName == "spTree")
                     ?? grpSp; // some encoders put children directly inside grpSp
        foreach (var child in spTreeEl.Elements())
        {
            var childShape = ReadDspElement(child, scheme, archive, drawingPartPath, groupDepth + 1);
            if (childShape is not null)
                shape.Children.Add(childShape);
        }

        return shape;
    }

    // ── a:tbl table parsing ───────────────────────────────────────────────────────

    private static TableShape ReadTable(
        XElement tblEl, PresentationColorScheme scheme,
        Dictionary<string, TableStyleData>? tableStyles,
        IReadOnlyList<OpcRelationshipTarget> partRels, List<Slide>? allSlides, string? slideDir,
        IReadOnlyDictionary<string, string>? slidePartPathToId)
    {
        var table = new TableShape();

        // tblPr — flags + styleId
        var tblPr = tblEl.Element(A + "tblPr");
        if (tblPr is not null)
        {
            table.Flags.FirstRow = OoxmlBooleanLexical.IsTrue(tblPr.Attribute("firstRow")?.Value);
            table.Flags.LastRow  = OoxmlBooleanLexical.IsTrue(tblPr.Attribute("lastRow")?.Value);
            table.Flags.FirstCol = OoxmlBooleanLexical.IsTrue(tblPr.Attribute("firstCol")?.Value);
            table.Flags.LastCol  = OoxmlBooleanLexical.IsTrue(tblPr.Attribute("lastCol")?.Value);
            // OOXML default for bandRow/bandCol is false; treat absent attribute as false.
            table.Flags.BandRow  = OoxmlBooleanLexical.IsTrue(tblPr.Attribute("bandRow")?.Value);
            table.Flags.BandCol  = OoxmlBooleanLexical.IsTrue(tblPr.Attribute("bandCol")?.Value);

            var styleId = tblPr.Element(A + "tableStyleId")?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(styleId))
            {
                table.TableStyleId = styleId;
                if (tableStyles?.TryGetValue(styleId, out var styleData) == true)
                    table.StyleData = styleData;
            }
        }

        // tblGrid — column widths
        foreach (var gridCol in tblEl.Element(A + "tblGrid")?.Elements(A + "gridCol") ?? Enumerable.Empty<XElement>())
        {
            if (long.TryParse(gridCol.Attribute("w")?.Value,
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var colW))
                table.ColumnWidthsEmu.Add(colW);
        }

        // tr — rows
        foreach (var trEl in tblEl.Elements(A + "tr"))
        {
            long rowH = ParseLong(trEl.Attribute("h")?.Value);
            var row = new TableRow { HeightEmu = rowH };

            foreach (var tcEl in trEl.Elements(A + "tc"))
                row.Cells.Add(ReadTableCell(tcEl, scheme, partRels, allSlides, slideDir, slidePartPathToId));

            table.Rows.Add(row);
        }

        return table;
    }

    private static TableCell ReadTableCell(XElement tcEl, PresentationColorScheme scheme,
        IReadOnlyList<OpcRelationshipTarget> partRels, List<Slide>? allSlides, string? slideDir,
        IReadOnlyDictionary<string, string>? slidePartPathToId)
    {
        var cell = new TableCell();

        // Merge attributes.
        if (int.TryParse(tcEl.Attribute("gridSpan")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var gs) && gs > 1)
            cell.GridSpan = gs;
        if (int.TryParse(tcEl.Attribute("rowSpan")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rs) && rs > 1)
            cell.RowSpan = rs;
        cell.HMerge = OoxmlBooleanLexical.IsTrue(tcEl.Attribute("hMerge")?.Value);
        cell.VMerge = OoxmlBooleanLexical.IsTrue(tcEl.Attribute("vMerge")?.Value);

        // txBody
        var txBody = tcEl.Element(A + "txBody");
        if (txBody is not null)
            cell.TextBody = ReadTxBody(txBody, scheme, partRels, allSlides, slideDir, slidePartPathToId);

        // tcPr
        var tcPr = tcEl.Element(A + "tcPr");
        if (tcPr is not null)
        {
            // Cell direction belongs to tcPr; retain bodyPr as a legacy fallback.
            if (tcPr.Attribute("vert") is { } direction && cell.TextBody is { } body)
                body.VerticalType = PptxTextVerticalTypeCodec.Read(direction.Value);

            // Insets (EMU -> points)
            if (ParseLongNullable(tcPr.Attribute("marL")?.Value) is { } ml) cell.InsetLeftPt   = DrawingMlCoordinateUnits.EmuToPoints(ml);
            if (ParseLongNullable(tcPr.Attribute("marR")?.Value) is { } mr) cell.InsetRightPt  = DrawingMlCoordinateUnits.EmuToPoints(mr);
            if (ParseLongNullable(tcPr.Attribute("marT")?.Value) is { } mt) cell.InsetTopPt    = DrawingMlCoordinateUnits.EmuToPoints(mt);
            if (ParseLongNullable(tcPr.Attribute("marB")?.Value) is { } mb) cell.InsetBottomPt = DrawingMlCoordinateUnits.EmuToPoints(mb);

            // Vertical anchor
            cell.Anchor = tcPr.Attribute("anchor")?.Value switch
            {
                "ctr"  => TableCellAnchor.Middle,
                "b"    => TableCellAnchor.Bottom,
                "t"    => TableCellAnchor.Top,
                _      => (TableCellAnchor?)null
            };

            // Explicit fill. The schema stores fill properties directly under tcPr;
            // accept the older nested form as well so existing FreeP files remain readable.
            var fillOwner = tcPr.Element(A + "fill") ?? tcPr;
            cell.Fill = PptxColorReader.TryReadFill(fillOwner, scheme);

            // Per-side borders
            var borders = new TableCellBorders
            {
                Left   = PptxColorReader.TryReadOutline(tcPr.Element(A + "lnL"), scheme),
                Right  = PptxColorReader.TryReadOutline(tcPr.Element(A + "lnR"), scheme),
                Top    = PptxColorReader.TryReadOutline(tcPr.Element(A + "lnT"), scheme),
                Bottom = PptxColorReader.TryReadOutline(tcPr.Element(A + "lnB"), scheme),
                DiagonalDown = PptxColorReader.TryReadOutline(tcPr.Element(A + "lnTlToBr"), scheme),
                DiagonalUp = PptxColorReader.TryReadOutline(tcPr.Element(A + "lnBlToTr"), scheme)
            };

            if (borders.Left is not null || borders.Right is not null ||
                borders.Top is not null  || borders.Bottom is not null ||
                borders.DiagonalDown is not null || borders.DiagonalUp is not null)
                cell.Borders = borders;
        }

        return cell;
    }

    // ── p:sp ─────────────────────────────────────────────────────────────────────

    private static SlideShape ReadSp(XElement sp, PresentationColorScheme scheme,
        IReadOnlyList<OpcRelationshipTarget>? slideRels = null,
        List<Slide>? allSlides = null,
        string? slideDir = null,
        IReadOnlyDictionary<string, string>? slidePartPathToId = null,
        ZipArchive? archive = null,
        string? partPath = null,
        PresentationTheme? theme = null)
    {
        var cNvPr = sp.Element(P + "nvSpPr")?.Element(P + "cNvPr");
        var nvPr = sp.Element(P + "nvSpPr")?.Element(P + "nvPr");

        var shape = new SlideShape
        {
            Id = ParseUint(cNvPr?.Attribute("id")?.Value),
            Name = cNvPr?.Attribute("name")?.Value ?? string.Empty,
            AlternativeTextTitle = ReadAlternativeTextTitle(cNvPr),
            AlternativeText = ReadAlternativeText(cNvPr),
            IsDecorative = ReadDecorative(cNvPr),
            IsHidden = ReadHidden(cNvPr),
            Kind = SlideShapeKind.AutoShape
        };

        // Shape-level hyperlink: a:hlinkClick inside cNvPr.
        var shapeHlink = cNvPr?.Element(A + "hlinkClick");
        if (shapeHlink is not null)
            shape.Hyperlink = ResolveHlinkClick(shapeHlink, slideRels, allSlides, slideDir, slidePartPathToId);

        var ph = nvPr?.Element(P + "ph");
        if (ph is not null) shape.Placeholder = ReadPlaceholder(ph);

        var spPr = sp.Element(P + "spPr");
        var blipResolver = (archive is not null && slideRels is not null && partPath is not null)
            ? BuildBlipResolver(archive, slideRels, partPath)
            : null;
        ReadSpPr(spPr, shape, scheme, blipResolver);

        var prst = spPr?.Element(A + "prstGeom")?.Attribute("prst")?.Value;
        shape.AutoShapeKind = PptxShapeKindMap.FromPreset(prst, out var unmodeledPreset);
        shape.UnmodeledPresetGeometry = unmodeledPreset;
        ReadPresetGeometryAdjustments(spPr, shape);

        var txBody = sp.Element(P + "txBody");
        if (txBody is not null) shape.TextBody = ReadTxBody(txBody, scheme, slideRels, allSlides, slideDir, slidePartPathToId, archive, partPath);

        ApplyShapeStyleReferences(sp.Element(P + "style"), shape, scheme, theme);

        return shape;
    }

    // ── p:pic ────────────────────────────────────────────────────────────────────

    private static SlideShape ReadPic(XElement pic, ZipArchive archive, string partPath, PresentationColorScheme scheme,
        IReadOnlyList<OpcRelationshipTarget> partRels,
        IReadOnlyList<OpcRelationshipTarget>? slideRels = null,
        List<Slide>? allSlides = null,
        string? slideDir = null,
        IReadOnlyDictionary<string, string>? slidePartPathToId = null)
    {
        var cNvPr = pic.Element(P + "nvPicPr")?.Element(P + "cNvPr");
        var nvPr  = pic.Element(P + "nvPicPr")?.Element(P + "nvPr");

        var shape = new SlideShape
        {
            Id = ParseUint(cNvPr?.Attribute("id")?.Value),
            Name = cNvPr?.Attribute("name")?.Value ?? string.Empty,
            AlternativeTextTitle = ReadAlternativeTextTitle(cNvPr),
            AlternativeText = ReadAlternativeText(cNvPr),
            IsDecorative = ReadDecorative(cNvPr),
            IsHidden = ReadHidden(cNvPr),
            Kind = SlideShapeKind.Picture
        };

        // freep-media-3: a picture/media <p:pic> that fills a slide placeholder (inserted via
        // the content placeholder's picture/media icon) carries <p:nvPr><p:ph .../></p:nvPr>
        // exactly like ReadSp's autoshapes do. Preserve it the same way ReadSp does, so the
        // shape keeps inheriting layout-driven placeholder geometry/behavior instead of
        // becoming an ordinary free-floating shape.
        var ph = nvPr?.Element(P + "ph");
        if (ph is not null) shape.Placeholder = ReadPlaceholder(ph);

        var spPr = pic.Element(P + "spPr");
        ReadSpPr(spPr, shape, scheme);
        // P3: also carry the picture's outline (a:ln inside p:spPr) — already handled by ReadSpPr.

        // Wave 26: read picture frame geometry (prstGeom prst= from p:spPr) so the renderer
        // can clip the image to a rounded-rect or ellipse.
        var picPrst = spPr?.Element(A + "prstGeom")?.Attribute("prst")?.Value;
        if (!string.IsNullOrEmpty(picPrst) && picPrst != "rect")
            shape.PictureFrameGeometry = picPrst;

        // blipFill → poster / image
        var blipFillEl = pic.Element(P + "blipFill");
        var blip = blipFillEl?.Element(A + "blip");
        var embedId = blip?.Attribute(R + "embed")?.Value;
        if (!string.IsNullOrWhiteSpace(embedId))
        {
            var imageTarget = partRels.FirstOrDefault(r => r.Id == embedId && r.Type == ImageRelType).Target;
            if (!string.IsNullOrWhiteSpace(imageTarget))
            {
                var imagePath = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(partPath), imageTarget);
                var entry = FindEntry(archive, imagePath);
                if (entry is not null)
                {
                    using var imgStream = entry.Open();
                    using var ms = new MemoryStream();
                    imgStream.CopyTo(ms);
                    shape.Picture = new ImagePart
                    {
                        Bytes = ms.ToArray(),
                        ContentType = OpcMediaTypes.GetDrawingMediaContentType(imagePath)
                    };
                }
            }
        }

        // 18A: parse crop (a:srcRect) and blip colour effects
        if (blipFillEl is not null || blip is not null)
            shape.PictureFormat = ReadPictureFormat(blipFillEl, blip);

        // Detect media (audio/video) — a:videoFile or a:audioFile inside p:nvPr
        if (nvPr is not null)
        {
            var videoFileEl = nvPr.Element(A + "videoFile");
            var audioFileEl = nvPr.Element(A + "audioFile");
            var mediaEl     = videoFileEl ?? audioFileEl;
            if (mediaEl is not null)
            {
                bool isVideo  = videoFileEl is not null;
                var  mediaRelId = mediaEl.Attribute(R + "link")?.Value
                               ?? mediaEl.Attribute(R + "embed")?.Value;

                // freep-media F1: CT_VideoFile (a:videoFile) has no fullScrn attribute in
                // ECMA-376 -- fullScrn lives on CT_TLMediaNodeVideo (the p:video element in
                // the slide's p:timing tree) and is read there by
                // ReadMediaPlaybackStartModes. Do not read it off a:videoFile/a:audioFile;
                // a real PowerPoint-authored deck never puts it here, so reading it from
                // this element would default it off for every foreign deck.
                var mediaInfo = new MediaInfo { IsVideo = isVideo };
                ReadMediaTiming(nvPr, mediaInfo);

                if (!string.IsNullOrWhiteSpace(mediaRelId))
                {
                    var mediaRel = partRels.FirstOrDefault(r => r.Id == mediaRelId);
                    if (!string.IsNullOrEmpty(mediaRel.Target))
                    {
                        if (mediaRel.Type == HyperlinkRelType ||
                            mediaRel.IsExternal ||
                            mediaRel.Target.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                        {
                            // External / link-only. TargetMode="External" (mediaRel.IsExternal) is the
                            // authoritative OOXML signal — a linked video/audio can target a UNC path,
                            // a bare filesystem path, or any non-http scheme, not just http(s) URLs.
                            // Relying on a "http" prefix alone silently dropped those: the target was
                            // neither an in-package path (ResolveRelativeZipPath+ReadEntryBytes below
                            // would just miss) nor captured as a link, so both Bytes and LinkUrl stayed
                            // empty and the media info vanished — yet the writer still emitted a
                            // p:videoFile/audioFile r:link pointing at a relationship it never wrote
                            // (dangling relationship on save).
                            mediaInfo.LinkUrl = mediaRel.Target;
                        }
                        else
                        {
                            // Embedded
                            var mediaPath  = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(partPath), mediaRel.Target);
                            var mediaBytes = ReadEntryBytes(archive, mediaPath);
                            if (mediaBytes is not null)
                            {
                                mediaInfo.Bytes       = mediaBytes;
                                mediaInfo.ContentType = OpcMediaTypes.GetAudioVideoContentType(mediaPath);
                                mediaInfo.SourcePackagePath = mediaPath;
                            }
                        }
                    }
                }

                // Also try p:extLst media references (newer PowerPoint embeds via p:media)
                if (mediaInfo.Bytes.Length == 0 && string.IsNullOrEmpty(mediaInfo.LinkUrl))
                {
                    var extLst = nvPr.Element(P + "extLst");
                    if (extLst is not null)
                    {
                        foreach (var ext in extLst.Elements(P + "ext"))
                        {
                            var mediaRef = ext.Descendants()
                                .FirstOrDefault(e => e.Attribute(R + "embed") is not null
                                                 || e.Attribute(R + "link") is not null);
                            if (mediaRef is null) continue;
                            var mRelId = mediaRef.Attribute(R + "embed")?.Value
                                      ?? mediaRef.Attribute(R + "link")?.Value;
                            if (string.IsNullOrEmpty(mRelId)) continue;
                            var mRel = partRels.FirstOrDefault(r => r.Id == mRelId);
                            if (string.IsNullOrEmpty(mRel.Target)) continue;
                            var mPath  = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(partPath), mRel.Target);
                            var mBytes = ReadEntryBytes(archive, mPath);
                            if (mBytes is not null)
                            {
                                mediaInfo.Bytes       = mBytes;
                                mediaInfo.ContentType = OpcMediaTypes.GetAudioVideoContentType(mPath);
                                mediaInfo.SourcePackagePath = mPath;
                            }
                            break;
                        }
                    }
                }

                foreach (var track in ReadMediaCaptionTracks(
                             archive, partPath, partRels, nvPr, mediaRelId))
                {
                    mediaInfo.CaptionTracks.Add(track);
                }

                shape.Media = mediaInfo;
                shape.Kind  = SlideShapeKind.Media;
            }
        }

        var shapeHlink = cNvPr?.Element(A + "hlinkClick");
        if (shapeHlink is not null)
            shape.Hyperlink = ResolveHlinkClick(shapeHlink, slideRels, allSlides, slideDir, slidePartPathToId);

        return shape;
    }

    private static void ReadMediaTiming(XElement nvPr, MediaInfo media)
    {
        var mediaEl = nvPr.Element(P + "extLst")?
            .Elements(P + "ext")
            .SelectMany(ext => ext.Elements(P14 + "media"))
            .FirstOrDefault();
        if (mediaEl is null)
            return;

        var trim = mediaEl.Element(P14 + "trim");
        media.TrimStartMilliseconds = ReadMediaMilliseconds(trim?.Attribute("st")?.Value);
        media.TrimEndMilliseconds = ReadMediaMilliseconds(trim?.Attribute("end")?.Value);

        var fade = mediaEl.Element(P14 + "fade");
        media.FadeInMilliseconds = ReadMediaMilliseconds(fade?.Attribute("in")?.Value);
        media.FadeOutMilliseconds = ReadMediaMilliseconds(fade?.Attribute("out")?.Value);

        foreach (var bookmark in mediaEl.Element(P14 + "bmkLst")?.Elements(P14 + "bmk")
                     ?? Enumerable.Empty<XElement>())
        {
            media.Bookmarks.Add(new MediaBookmarkInfo
            {
                Name = bookmark.Attribute("name")?.Value ?? string.Empty,
                TimeMilliseconds = ReadMediaMilliseconds(bookmark.Attribute("time")?.Value),
            });
        }
    }

    private static double ReadMediaMilliseconds(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            && double.IsFinite(parsed)
            ? Math.Max(0, parsed)
            : 0;

    // ── p:cxnSp ──────────────────────────────────────────────────────────────────

    private static IReadOnlyList<MediaCaptionTrackInfo> ReadMediaCaptionTracks(
        ZipArchive archive,
        string partPath,
        IReadOnlyList<OpcRelationshipTarget> partRels,
        XElement nvPr,
        string? primaryMediaRelId)
    {
        if (partRels.Count == 0)
        {
            return [];
        }

        var relById = partRels
            .GroupBy(rel => rel.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var defaultContentTypes = OpcMediaTypes.ReadDefaultContentTypes(archive);
        var overrideContentTypes = OpcMediaTypes.ReadOverrideContentTypes(archive);
        var candidates = new List<(OpcRelationshipTarget Rel, XElement? Metadata)>();

        foreach (var element in nvPr.DescendantsAndSelf())
        {
            foreach (var attribute in element.Attributes())
            {
                if (attribute.Name.Namespace != R
                    || (attribute.Name.LocalName != "embed"
                        && attribute.Name.LocalName != "link"
                        && attribute.Name.LocalName != "id"))
                {
                    continue;
                }

                var relId = attribute.Value;
                if (string.IsNullOrWhiteSpace(relId)
                    || string.Equals(relId, primaryMediaRelId, StringComparison.Ordinal)
                    || !relById.TryGetValue(relId, out var rel))
                {
                    continue;
                }

                if (IsCaptionTrackRelationship(rel)
                    || IsCaptionTrackTarget(rel.Target)
                    || IsCaptionTrackElement(element))
                {
                    candidates.Add((rel, element));
                }
            }
        }

        var tracks = new List<MediaCaptionTrackInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (rel, metadata) in candidates)
        {
            var key = string.IsNullOrWhiteSpace(rel.Id) ? rel.Target : rel.Id;
            if (string.IsNullOrWhiteSpace(key) || !seen.Add(key))
            {
                continue;
            }

            var target = rel.Target.Trim();
            var isExternal = rel.IsExternal || IsExternalCaptionTrackTarget(target);
            var source = isExternal
                ? target
                : ResolveRelationshipTargetZipPath(archive, GetDirectoryName(partPath), target);
            var captionBytes = isExternal
                ? Array.Empty<byte>()
                : ReadEntryBytes(archive, source) ?? Array.Empty<byte>();

            tracks.Add(new MediaCaptionTrackInfo
            {
                RelationshipId = rel.Id,
                Source = source,
                Bytes = captionBytes,
                ContentType = GetCaptionTrackContentType(source, isExternal, defaultContentTypes, overrideContentTypes),
                Language = ReadCaptionTrackLanguage(metadata),
                Label = ReadCaptionTrackLabel(metadata, source),
                IsExternal = isExternal
            });
        }

        return tracks;
    }

    private static bool IsCaptionTrackRelationship(OpcRelationshipTarget rel)
        => rel.Type.Contains("caption", StringComparison.OrdinalIgnoreCase)
            || rel.Type.Contains("subtitle", StringComparison.OrdinalIgnoreCase)
            || rel.Type.Contains("timedText", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rel.Type, CaptionRelType, StringComparison.OrdinalIgnoreCase);

    private static bool IsCaptionTrackElement(XElement element)
    {
        var localName = element.Name.LocalName;
        return localName.Contains("caption", StringComparison.OrdinalIgnoreCase)
            || localName.Contains("subtitle", StringComparison.OrdinalIgnoreCase)
            || localName.Contains("timedText", StringComparison.OrdinalIgnoreCase)
            || string.Equals(localName, "track", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCaptionTrackTarget(string? target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return false;
        }

        var normalized = target.Replace('\\', '/');
        if (normalized.Contains("caption", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("subtitle", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("timedtext", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return OpcMediaTypes.GetSourceExtension(normalized) is "vtt" or "ttml" or "dfxp" or "srt";
    }

    private static bool IsExternalCaptionTrackTarget(string target)
        => Uri.TryCreate(target, UriKind.Absolute, out var uri)
            && !string.IsNullOrWhiteSpace(uri.Scheme);

    private static string GetCaptionTrackContentType(
        string source,
        bool isExternal,
        IReadOnlyDictionary<string, string> defaultContentTypes,
        IReadOnlyDictionary<string, string> overrideContentTypes)
    {
        if (!isExternal)
        {
            var partName = "/" + source.TrimStart('/');
            if (overrideContentTypes.TryGetValue(partName, out var overrideContentType) &&
                !string.IsNullOrWhiteSpace(overrideContentType))
            {
                return overrideContentType;
            }
        }

        var extension = OpcMediaTypes.GetSourceExtension(source);
        if (extension.Length > 0 &&
            defaultContentTypes.TryGetValue(extension, out var defaultContentType) &&
            !string.IsNullOrWhiteSpace(defaultContentType))
        {
            return defaultContentType;
        }

        return OpcMediaTypes.GetContentTypeForFileNameOrExtension(
            extension,
            OpcMediaContentTypeProfile.PresentationCaptionTrack);
    }

    private static string ReadCaptionTrackLanguage(XElement? metadata)
        => ReadAttributeByLocalName(metadata, "lang")
            ?? ReadAttributeByLocalName(metadata, "language")
            ?? ReadAttributeByLocalName(metadata, "srclang")
            ?? string.Empty;

    private static string ReadCaptionTrackLabel(XElement? metadata, string source)
        => ReadAttributeByLocalName(metadata, "label")
            ?? ReadAttributeByLocalName(metadata, "name")
            ?? ReadAttributeByLocalName(metadata, "title")
            ?? ReadCaptionTrackLabelFromSource(source);

    private static string? ReadAttributeByLocalName(XElement? element, string localName)
        => element?.Attributes()
            .FirstOrDefault(attribute => string.Equals(
                attribute.Name.LocalName,
                localName,
                StringComparison.OrdinalIgnoreCase))
            ?.Value
            .Trim();

    private static string ReadCaptionTrackLabelFromSource(string source)
    {
        var normalized = source.Replace('\\', '/');
        var queryIndex = normalized.IndexOfAny(['?', '#']);
        if (queryIndex >= 0)
        {
            normalized = normalized[..queryIndex];
        }

        var slashIndex = normalized.LastIndexOf('/');
        var fileName = slashIndex >= 0 ? normalized[(slashIndex + 1)..] : normalized;
        return string.IsNullOrWhiteSpace(fileName) ? "Caption track" : fileName;
    }

    private static SlideShape ReadCxnSp(XElement cxnSp, PresentationColorScheme scheme,
        IReadOnlyList<OpcRelationshipTarget>? slideRels = null,
        List<Slide>? allSlides = null,
        string? slideDir = null,
        IReadOnlyDictionary<string, string>? slidePartPathToId = null,
        ZipArchive? archive = null,
        string? partPath = null,
        PresentationTheme? theme = null)
    {
        var cNvPr = cxnSp.Element(P + "nvCxnSpPr")?.Element(P + "cNvPr");

        var shape = new SlideShape
        {
            Id = ParseUint(cNvPr?.Attribute("id")?.Value),
            Name = cNvPr?.Attribute("name")?.Value ?? string.Empty,
            AlternativeTextTitle = ReadAlternativeTextTitle(cNvPr),
            AlternativeText = ReadAlternativeText(cNvPr),
            IsDecorative = ReadDecorative(cNvPr),
            IsHidden = ReadHidden(cNvPr),
            Kind = SlideShapeKind.Connector
        };

        // Shape-level hyperlink on connector.
        var shapeHlink = cNvPr?.Element(A + "hlinkClick");
        if (shapeHlink is not null)
            shape.Hyperlink = ResolveHlinkClick(shapeHlink, slideRels, allSlides, slideDir, slidePartPathToId);

        // Connector attachment: a:stCxn / a:endCxn inside p:nvCxnSpPr/p:cNvCxnSpPr.
        var cNvCxnSpPr = cxnSp.Element(P + "nvCxnSpPr")?.Element(P + "cNvCxnSpPr");
        if (cNvCxnSpPr is not null)
        {
            var stCxnEl = cNvCxnSpPr.Element(A + "stCxn");
            if (stCxnEl is not null &&
                uint.TryParse(stCxnEl.Attribute("id")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stId) &&
                int.TryParse(stCxnEl.Attribute("idx")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stIdx))
            {
                shape.ConnectionStart = new ConnectorAttachment { ShapeId = stId, SiteIndex = stIdx };
            }

            var endCxnEl = cNvCxnSpPr.Element(A + "endCxn");
            if (endCxnEl is not null &&
                uint.TryParse(endCxnEl.Attribute("id")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var endId) &&
                int.TryParse(endCxnEl.Attribute("idx")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var endIdx))
            {
                shape.ConnectionEnd = new ConnectorAttachment { ShapeId = endId, SiteIndex = endIdx };
            }
        }

        var spPr = cxnSp.Element(P + "spPr");
        var blipResolver = (archive is not null && slideRels is not null && partPath is not null)
            ? BuildBlipResolver(archive, slideRels, partPath)
            : null;
        ReadSpPr(spPr, shape, scheme, blipResolver);

        var prst = spPr?.Element(A + "prstGeom")?.Attribute("prst")?.Value;
        shape.AutoShapeKind = PptxShapeKindMap.FromPreset(prst, out var unmodeledPreset);
        shape.UnmodeledPresetGeometry = unmodeledPreset;

        // Connectors carry the same p:style element as p:sp (CT_Connector shares CT_ShapeStyle),
        // so a connector styled from the gallery needs the same fillRef/lnRef/effectRef/fontRef
        // resolution as a shape.
        ApplyShapeStyleReferences(cxnSp.Element(P + "style"), shape, scheme, theme);

        return shape;
    }

    // ── p:grpSp ──────────────────────────────────────────────────────────────────

    private static SlideShape ReadGrpSp(XElement grpSp, ZipArchive archive, string partPath,
        PresentationColorScheme scheme, Dictionary<string, TableStyleData>? tableStyles = null,
        IReadOnlyList<OpcRelationshipTarget>? partRels = null,
        IReadOnlyList<OpcRelationshipTarget>? slideRels = null,
        List<Slide>? allSlides = null,
        string? slideDir = null,
        IReadOnlyDictionary<string, string>? slidePartPathToId = null,
        int groupDepth = 0,
        PresentationTheme? theme = null)
    {
        var cNvPr = grpSp.Element(P + "nvGrpSpPr")?.Element(P + "cNvPr");

        var shape = new SlideShape
        {
            Id = ParseUint(cNvPr?.Attribute("id")?.Value),
            Name = cNvPr?.Attribute("name")?.Value ?? string.Empty,
            AlternativeTextTitle = ReadAlternativeTextTitle(cNvPr),
            AlternativeText = ReadAlternativeText(cNvPr),
            IsDecorative = ReadDecorative(cNvPr),
            IsHidden = ReadHidden(cNvPr),
            Kind = SlideShapeKind.Group
        };

        var shapeHlink = cNvPr?.Element(A + "hlinkClick");
        if (shapeHlink is not null)
            shape.Hyperlink = ResolveHlinkClick(shapeHlink, slideRels, allSlides, slideDir, slidePartPathToId);

        ReadSpPr(grpSp.Element(P + "grpSpPr"), shape, scheme);

        // groupDepth + 1: descending into this group's children costs one more stack level, and the
        // tree reader stops once the nesting exceeds MaxShapeGroupNestingDepth.
        foreach (var child in ReadShapesFromTree(
                     grpSp, archive, partPath, scheme, tableStyles, slideRels, allSlides, slideDir,
                     slidePartPathToId, groupDepth + 1, theme, partRels))
            shape.Children.Add(child);

        return shape;
    }

    // ── spPr ─────────────────────────────────────────────────────────────────────

    private static void ReadSpPr(
        XElement? spPr,
        SlideShape shape,
        PresentationColorScheme scheme,
        Func<string, (byte[] bytes, string contentType)?>? resolveBlip = null)
    {
        if (spPr is null) return;

        var xfrm = spPr.Element(A + "xfrm");
        if (xfrm is not null)
        {
            shape.OffsetXEmu = ParseLong(xfrm.Element(A + "off")?.Attribute("x")?.Value);
            shape.OffsetYEmu = ParseLong(xfrm.Element(A + "off")?.Attribute("y")?.Value);
            var ext = xfrm.Element(A + "ext");
            shape.ExtentCxEmu = ParseLong(ext?.Attribute("cx")?.Value);
            shape.ExtentCyEmu = ParseLong(ext?.Attribute("cy")?.Value);
            shape.HasExplicitZeroExtentTransform = ext is not null &&
                shape.ExtentCxEmu == 0 && shape.ExtentCyEmu == 0;

            if (long.TryParse(xfrm.Attribute("rot")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rotRaw))
                shape.RotationDeg = rotRaw / 60000.0;

            shape.FlipH = OoxmlBooleanLexical.IsTrue(xfrm.Attribute("flipH")?.Value);
            shape.FlipV = OoxmlBooleanLexical.IsTrue(xfrm.Attribute("flipV")?.Value);

            // Group child coordinate space (a:chOff/a:chExt). Only ever present on a group's
            // grpSpPr/xfrm — regular shape xfrm never carries these children per ECMA-376 — so
            // it is safe to always attempt the read here rather than gate on shape.Kind, which
            // is not fully populated yet on this code path for some callers.
            var chOff = xfrm.Element(A + "chOff");
            if (chOff is not null)
            {
                shape.ChildOffsetXEmu = ParseLong(chOff.Attribute("x")?.Value);
                shape.ChildOffsetYEmu = ParseLong(chOff.Attribute("y")?.Value);
            }
            var chExt = xfrm.Element(A + "chExt");
            if (chExt is not null)
            {
                shape.ChildExtentCxEmu = ParseLong(chExt.Attribute("cx")?.Value);
                shape.ChildExtentCyEmu = ParseLong(chExt.Attribute("cy")?.Value);
            }
        }

        shape.Fill = PptxColorReader.TryReadFill(spPr, scheme, resolveBlip);
        shape.Outline = PptxColorReader.TryReadOutline(spPr.Element(A + "ln"), scheme);

        // Custom geometry
        var custGeom = spPr.Element(A + "custGeom");
        if (custGeom is not null)
            ReadCustGeom(custGeom, shape);

        // Shape effects (effectLst, sp3d, scene3d all go into ShapeEffects)
        var effectLst = spPr.Element(A + "effectLst");
        var sp3d      = spPr.Element(A + "sp3d");
        var scene3d   = spPr.Element(A + "scene3d");

        if (effectLst is not null || sp3d is not null || scene3d is not null)
        {
            var fx = effectLst is not null
                ? (ReadEffectLst(effectLst, scheme) ?? new ShapeEffects())
                : new ShapeEffects();

            if (sp3d is not null)
                ReadSp3d(sp3d, fx, scheme);

            if (scene3d is not null)
                ReadScene3d(scene3d, fx);

            // Only store if there's actually something
            bool hasSomething = fx.HasOuterShadow || fx.HasInnerShadow || fx.HasGlow
                || fx.HasSoftEdge || fx.Reflection is not null || fx.BevelTop is not null
                || fx.BevelBottom is not null || fx.ExtrusionHeightEmu != 0
                || fx.ContourWidthEmu != 0 || fx.Scene3d is not null;
            if (hasSomething)
                shape.Effects = fx;
        }
    }

    private static void ApplyShapeStyleReferences(
        XElement? style,
        SlideShape shape,
        PresentationColorScheme scheme,
        PresentationTheme? theme)
    {
        if (style is null) return;

        // p:style references theme format-matrix entries. The reference color is
        // supplied alongside the index, so materialize the common inherited line
        // and font color only when the shape did not author an explicit override.
        if (shape.Outline is null)
        {
            var lineReference = style.Element(A + "lnRef");
            var lineColor = PptxColorReader.TryReadColor(lineReference, scheme);
            if (lineColor is not null)
            {
                var index = int.TryParse(lineReference?.Attribute("idx")?.Value,
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedIndex)
                    ? parsedIndex
                    : 0;
                var widthPt = index switch
                {
                    1 => 1.0,
                    2 => 1.5,
                    3 => 2.0,
                    _ => 0.75
                };
                shape.Outline = new ShapeOutline.Visible(lineColor, widthPt, OutlineDash.Solid);
            }
        }

        // p:style/a:fillRef: PowerPoint's built-in Shape Styles gallery encodes a shape's fill
        // purely as a fillStyleLst/bgFillStyleLst reference with a phClr placeholder color — the
        // shape's own spPr carries no explicit fill at all, so without this the shape renders
        // blank. Only materialize it when the shape did not author an explicit override.
        if (shape.Fill is null && theme is not null)
        {
            var fillReference = style.Element(A + "fillRef");
            var resolvedFill = ResolveStyleMatrixFill(fillReference, theme, scheme);
            if (resolvedFill is not null)
                shape.Fill = resolvedFill;
        }

        // p:style/a:effectRef: same story for the shadow/glow/soft-edge effects a gallery style
        // carries (effectStyleLst), which likewise have no explicit spPr effectLst counterpart.
        if (shape.Effects is null && theme is not null)
        {
            var effectReference = style.Element(A + "effectRef");
            var resolvedEffects = ResolveStyleMatrixEffects(effectReference, theme, scheme);
            if (resolvedEffects is not null)
                shape.Effects = resolvedEffects;
        }

        if (shape.TextBody is null) return;

        var fontColor = PptxColorReader.TryReadColor(style.Element(A + "fontRef"), scheme);
        if (fontColor is null) return;

        foreach (var paragraph in shape.TextBody.Paragraphs)
        foreach (var run in paragraph.Runs.Where(run => run.Color is null))
            run.Color = fontColor;
    }

    /// <summary>
    /// Resolves a <c>p:style/a:fillRef</c> against the theme's format scheme
    /// (<see cref="PresentationTheme.FillStyles"/> / <see cref="PresentationTheme.BackgroundFillStyles"/>),
    /// substituting the reference's actual color for the style entry's <c>phClr</c> placeholder.
    /// Per ECMA-376, an <c>idx</c> of 1000 or greater refers to the background fill style list
    /// using (idx - 1000) as the 1-based index; anything below that indexes the plain fill style
    /// list. Returns null when there is no reference, no matching entry, or the entry has no
    /// fill color FreeP understands (e.g. a:noFill, or an unresolvable color).
    /// </summary>
    private static ShapeFill? ResolveStyleMatrixFill(
        XElement? fillReference, PresentationTheme theme, PresentationColorScheme scheme)
    {
        if (fillReference is null) return null;
        if (!int.TryParse(fillReference.Attribute("idx")?.Value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var idx) || idx <= 0)
            return null;

        var useBackgroundList = idx >= 1000;
        var list = useBackgroundList ? theme.BackgroundFillStyles : theme.FillStyles;
        var oneBasedIndex = useBackgroundList ? idx - 1000 : idx;
        if (oneBasedIndex < 1 || oneBasedIndex > list.Count) return null;

        var styleEntry = list[oneBasedIndex - 1];
        var refColorEl = fillReference.Elements().FirstOrDefault();
        var substituted = SubstitutePlaceholderColor(styleEntry, refColorEl);

        // PptxColorReader.TryReadFill expects a parent element that directly contains the fill
        // child (a:solidFill/a:gradFill/...); the format-scheme entry IS that child, so wrap it.
        var wrapper = new XElement("styleFillWrapper", substituted);
        return PptxColorReader.TryReadFill(wrapper, scheme);
    }

    /// <summary>
    /// Resolves a <c>p:style/a:effectRef</c> against the theme's <see cref="PresentationTheme.EffectStyles"/>
    /// (<c>a:effectStyleLst</c>), substituting the reference's actual color for any <c>phClr</c>
    /// placeholder inside the referenced <c>a:effectStyle</c>. Returns null when there is no
    /// reference, no matching entry, or the entry carries no effects FreeP understands.
    /// </summary>
    private static ShapeEffects? ResolveStyleMatrixEffects(
        XElement? effectReference, PresentationTheme theme, PresentationColorScheme scheme)
    {
        if (effectReference is null) return null;
        if (!int.TryParse(effectReference.Attribute("idx")?.Value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var idx) || idx <= 0 || idx > theme.EffectStyles.Count)
            return null;

        var effectStyle = theme.EffectStyles[idx - 1];
        var refColorEl = effectReference.Elements().FirstOrDefault();
        var substituted = SubstitutePlaceholderColor(effectStyle, refColorEl);

        var effectLst = substituted.Element(A + "effectLst");
        var fx = effectLst is not null ? ReadEffectLst(effectLst, scheme) : null;

        var sp3d = substituted.Element(A + "sp3d");
        var scene3d = substituted.Element(A + "scene3d");
        if (sp3d is not null || scene3d is not null)
        {
            fx ??= new ShapeEffects();
            if (sp3d is not null) ReadSp3d(sp3d, fx, scheme);
            if (scene3d is not null) ReadScene3d(scene3d, fx);
        }

        return fx;
    }

    /// <summary>
    /// Clones <paramref name="source"/>, replacing every <c>a:schemeClr[@val='phClr']</c>
    /// placeholder with the color element referenced from <paramref name="refColorEl"/>. Theme
    /// format-scheme entries (fillStyleLst/bgFillStyleLst/effectStyleLst) author their colors
    /// generically against this "parent color" placeholder; fillRef/lnRef/effectRef supply the
    /// actual color to substitute. The style entry's own modifiers on the placeholder
    /// (lumMod/lumOff/tint/shade/satMod/...) are preserved, and any modifiers present directly on
    /// the reference color itself are appended on top (rare, but valid per the schema).
    /// No-op (returns an unmodified clone) when <paramref name="refColorEl"/> is null or no
    /// placeholder is found.
    /// </summary>
    private static XElement SubstitutePlaceholderColor(XElement source, XElement? refColorEl)
    {
        var clone = new XElement(source);
        if (refColorEl is null) return clone;

        foreach (var placeholder in clone.Descendants(A + "schemeClr")
                     .Where(e => string.Equals(e.Attribute("val")?.Value, "phClr", StringComparison.OrdinalIgnoreCase))
                     .ToList())
        {
            var replacement = new XElement(refColorEl.Name,
                refColorEl.Attributes().Where(a => !a.IsNamespaceDeclaration));
            replacement.Add(placeholder.Elements());
            replacement.Add(refColorEl.Elements());
            placeholder.ReplaceWith(replacement);
        }

        return clone;
    }

    // ── Blip resolver ─────────────────────────────────────────────────────────

    /// <summary>
    /// Builds a delegate that resolves a blip embed rId to (bytes, contentType) using
    /// the slide's image rels and the archive. Used for a:blipFill shape fills.
    /// </summary>
    private static Func<string, (byte[] bytes, string contentType)?> BuildBlipResolver(
        ZipArchive archive,
        IReadOnlyList<OpcRelationshipTarget> slideRels,
        string partPath)
    {
        return (embedId) =>
        {
            var imageTarget = slideRels
                .FirstOrDefault(r => r.Id == embedId && r.Type == ImageRelType).Target;
            if (string.IsNullOrWhiteSpace(imageTarget)) return null;

            var imagePath = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(partPath), imageTarget);
            var entry = FindEntry(archive, imagePath);
            if (entry is null) return null;

            using var imgStream = entry.Open();
            using var ms = new MemoryStream();
            imgStream.CopyTo(ms);
            return (ms.ToArray(), OpcMediaTypes.GetDrawingMediaContentType(imagePath));
        };
    }

    // ── a:sp3d ───────────────────────────────────────────────────────────────

    private static void ReadSp3d(XElement sp3d, ShapeEffects fx, PresentationColorScheme scheme)
    {
        fx.ExtrusionHeightEmu = ParseLong(sp3d.Attribute("extrusionH")?.Value);
        fx.ContourWidthEmu    = ParseLong(sp3d.Attribute("contourW")?.Value);
        fx.PrstMaterial       = sp3d.Attribute("prstMaterial")?.Value ?? string.Empty;

        // a:bevelT
        var bevelT = sp3d.Element(A + "bevelT");
        if (bevelT is not null)
        {
            fx.BevelTop = new BevelInfo
            {
                WidthEmu   = ParseLongOrDefault(bevelT.Attribute("w")?.Value,  76200),
                HeightEmu  = ParseLongOrDefault(bevelT.Attribute("h")?.Value,  76200),
                PresetName = bevelT.Attribute("prst")?.Value ?? string.Empty
            };
        }

        // a:bevelB
        var bevelB = sp3d.Element(A + "bevelB");
        if (bevelB is not null)
        {
            fx.BevelBottom = new BevelInfo
            {
                WidthEmu   = ParseLongOrDefault(bevelB.Attribute("w")?.Value,  76200),
                HeightEmu  = ParseLongOrDefault(bevelB.Attribute("h")?.Value,  76200),
                PresetName = bevelB.Attribute("prst")?.Value ?? string.Empty
            };
        }

        // a:extrusionClr
        var extClr = sp3d.Element(A + "extrusionClr");
        if (extClr is not null)
        {
            var tac = PptxColorReader.TryReadColor(extClr, scheme);
            if (tac is not null) fx.ExtrusionColor = tac.Resolved;
        }

        // a:contourClr
        var ctrClr = sp3d.Element(A + "contourClr");
        if (ctrClr is not null)
        {
            var tac = PptxColorReader.TryReadColor(ctrClr, scheme);
            if (tac is not null) fx.ContourColor = tac.Resolved;
        }
    }

    // ── a:scene3d ────────────────────────────────────────────────────────────

    private static void ReadScene3d(XElement scene3d, ShapeEffects fx)
    {
        var camera   = scene3d.Element(A + "camera");
        var lightRig = scene3d.Element(A + "lightRig");

        if (camera is null && lightRig is null) return;

        fx.Scene3d = new Scene3dInfo
        {
            CameraPreset = camera?.Attribute("prst")?.Value   ?? string.Empty,
            LightRig     = lightRig?.Attribute("rig")?.Value  ?? string.Empty,
            LightRigDir  = lightRig?.Attribute("dir")?.Value  ?? string.Empty
        };
    }

    private static long ParseLongOrDefault(string? value, long defaultValue)
    {
        if (value is null) return defaultValue;
        return long.TryParse(value, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : defaultValue;
    }

    private static void ReadCustGeom(XElement custGeom, SlideShape shape)
    {
        var cxnLst = custGeom.Element(A + "cxnLst");
        if (cxnLst is not null)
        {
            foreach (var cxnEl in cxnLst.Elements(A + "cxn"))
            {
                var pos = cxnEl.Element(A + "pos");
                var x = pos?.Attribute("x")?.Value;
                var y = pos?.Attribute("y")?.Value;
                if (x is null || y is null)
                    continue;

                shape.CustomConnectionSites.Add(new CustomGeometryConnectionSite
                {
                    X = x,
                    Y = y,
                    Angle = cxnEl.Attribute("ang")?.Value ?? string.Empty,
                });
            }
        }

        var pathLst = custGeom.Element(A + "pathLst");
        if (pathLst is null) return;

        foreach (var pathEl in pathLst.Elements(A + "path"))
        {
            var cgp = new CustomGeometryPath
            {
                PathW  = ParseLong(pathEl.Attribute("w")?.Value),
                PathH  = ParseLong(pathEl.Attribute("h")?.Value),
                Fill   = pathEl.Attribute("fill")?.Value   is not ("none" or "0"),
                Stroke = pathEl.Attribute("stroke")?.Value is not ("0" or "false")
            };

            foreach (var segEl in pathEl.Elements())
            {
                switch (segEl.Name.LocalName)
                {
                    case "moveTo":
                    {
                        var pt = segEl.Element(A + "pt");
                        cgp.Segments.Add(new CustomSegment(CustomSegmentKind.MoveTo,
                            X: ParseLong(pt?.Attribute("x")?.Value),
                            Y: ParseLong(pt?.Attribute("y")?.Value)));
                        break;
                    }
                    case "lnTo":
                    {
                        var pt = segEl.Element(A + "pt");
                        cgp.Segments.Add(new CustomSegment(CustomSegmentKind.LineTo,
                            X: ParseLong(pt?.Attribute("x")?.Value),
                            Y: ParseLong(pt?.Attribute("y")?.Value)));
                        break;
                    }
                    case "cubicBezTo":
                    {
                        var pts = segEl.Elements(A + "pt").ToList();
                        if (pts.Count >= 3)
                            cgp.Segments.Add(new CustomSegment(CustomSegmentKind.CubicBezTo,
                                X:  ParseLong(pts[0].Attribute("x")?.Value),
                                Y:  ParseLong(pts[0].Attribute("y")?.Value),
                                X1: ParseLong(pts[1].Attribute("x")?.Value),
                                Y1: ParseLong(pts[1].Attribute("y")?.Value),
                                X2: ParseLong(pts[2].Attribute("x")?.Value),
                                Y2: ParseLong(pts[2].Attribute("y")?.Value)));
                        break;
                    }
                    case "quadBezTo":
                    {
                        var pts = segEl.Elements(A + "pt").ToList();
                        if (pts.Count >= 2)
                            cgp.Segments.Add(new CustomSegment(CustomSegmentKind.QuadBezTo,
                                X:  ParseLong(pts[0].Attribute("x")?.Value),
                                Y:  ParseLong(pts[0].Attribute("y")?.Value),
                                X1: ParseLong(pts[1].Attribute("x")?.Value),
                                Y1: ParseLong(pts[1].Attribute("y")?.Value)));
                        break;
                    }
                    case "arcTo":
                    {
                        // arcTo attributes wR, hR, stAng, swAng are in 1/60000 degrees
                        cgp.Segments.Add(new CustomSegment(CustomSegmentKind.ArcTo,
                            WR:    ParseDouble(segEl.Attribute("wR")?.Value),
                            HR:    ParseDouble(segEl.Attribute("hR")?.Value),
                            StAng: ParseDouble(segEl.Attribute("stAng")?.Value) / 60000.0,
                            SwAng: ParseDouble(segEl.Attribute("swAng")?.Value) / 60000.0));
                        break;
                    }
                    case "close":
                        cgp.Segments.Add(new CustomSegment(CustomSegmentKind.Close));
                        break;
                }
            }

            // Cached SmartArt connector paths may omit a:path/@w and @h even
            // though their points use a local coordinate space. Infer the
            // authored path extent before the compositor maps the path into
            // the shape bounds; otherwise a long horizontal branch is scaled
            // as though its source units were the already-rendered DIP box.
            if (cgp.PathW <= 0 && cgp.Segments.Count > 0)
            {
                var maxX = cgp.Segments.Max(segment => Math.Max(segment.X,
                    Math.Max(segment.X1, Math.Max(segment.X2, segment.X3))));
                cgp.PathW = Math.Max(1, (long)Math.Ceiling(maxX));
            }

            if (cgp.PathH <= 0 && cgp.Segments.Count > 0)
            {
                var maxY = cgp.Segments.Max(segment => Math.Max(segment.Y,
                    Math.Max(segment.Y1, Math.Max(segment.Y2, segment.Y3))));
                cgp.PathH = Math.Max(1, (long)Math.Ceiling(maxY));
            }

            if (cgp.Segments.Count > 0)
                shape.CustomGeometry.Add(cgp);
        }
    }

    private static void ReadPresetGeometryAdjustments(XElement? spPr, SlideShape shape)
    {
        var avLst = spPr?.Element(A + "prstGeom")?.Element(A + "avLst");
        if (avLst is null)
            return;

        foreach (var guide in avLst.Elements(A + "gd"))
        {
            var name = guide.Attribute("name")?.Value;
            var formula = guide.Attribute("fmla")?.Value;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(formula))
                continue;

            var valueText = formula.StartsWith("val ", StringComparison.OrdinalIgnoreCase)
                ? formula[4..].Trim()
                : null;
            if (valueText is not null && double.TryParse(
                    valueText,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var value) && double.IsFinite(value))
            {
                shape.PresetGeometryAdjustments[name] = value;
            }
        }
    }

    private static ShapeEffects? ReadEffectLst(XElement effectLst, PresentationColorScheme scheme)
    {
        var fx = new ShapeEffects();
        bool any = false;

        // a:outerShdw
        var outerShdw = effectLst.Element(A + "outerShdw");
        if (outerShdw is not null)
        {
            fx.HasOuterShadow = true; any = true;
            fx.OuterShadowBlurRadEmu = ParseLong(outerShdw.Attribute("blurRad")?.Value);
            fx.OuterShadowDistEmu    = ParseLong(outerShdw.Attribute("dist")?.Value);
            fx.OuterShadowDirDeg     = ParseDouble(outerShdw.Attribute("dir")?.Value) / 60000.0;
            var colorEl = outerShdw.Elements().FirstOrDefault();
            if (colorEl is not null)
            {
                var tac = PptxColorReader.TryReadColor(outerShdw, scheme);
                if (tac is not null)
                {
                    fx.OuterShadowColor = tac.Resolved;
                    fx.OuterShadowAlpha = ReadAlphaFromColorEl(colorEl);
                }
            }
        }

        // a:innerShdw
        var innerShdw = effectLst.Element(A + "innerShdw");
        if (innerShdw is not null)
        {
            fx.HasInnerShadow = true; any = true;
            fx.InnerShadowBlurRadEmu = ParseLong(innerShdw.Attribute("blurRad")?.Value);
            fx.InnerShadowDistEmu    = ParseLong(innerShdw.Attribute("dist")?.Value);
            fx.InnerShadowDirDeg     = ParseDouble(innerShdw.Attribute("dir")?.Value) / 60000.0;
            var colorEl = innerShdw.Elements().FirstOrDefault();
            if (colorEl is not null)
            {
                var tac = PptxColorReader.TryReadColor(innerShdw, scheme);
                if (tac is not null)
                {
                    fx.InnerShadowColor = tac.Resolved;
                    fx.InnerShadowAlpha = ReadAlphaFromColorEl(colorEl);
                }
            }
        }

        // a:glow
        var glow = effectLst.Element(A + "glow");
        if (glow is not null)
        {
            fx.HasGlow = true; any = true;
            fx.GlowRadiusEmu = ParseLong(glow.Attribute("rad")?.Value);
            var colorEl = glow.Elements().FirstOrDefault();
            if (colorEl is not null)
            {
                var tac = PptxColorReader.TryReadColor(glow, scheme);
                if (tac is not null)
                {
                    fx.GlowColor = tac.Resolved;
                    fx.GlowAlpha = ReadAlphaFromColorEl(colorEl);
                }
            }
        }

        // a:softEdge
        var softEdge = effectLst.Element(A + "softEdge");
        if (softEdge is not null)
        {
            fx.HasSoftEdge = true; any = true;
            fx.SoftEdgeRadEmu = ParseLong(softEdge.Attribute("rad")?.Value);
        }

        // a:reflection — stored for lossless round-trip; rendering not yet implemented.
        var reflection = effectLst.Element(A + "reflection");
        if (reflection is not null)
        {
            any = true;
            var reflectionInfo = new ReflectionInfo();
            var blurRad = reflection.Attribute("blurRad")?.Value;
            if (blurRad is not null) reflectionInfo.BlurRadEmu = ParseLong(blurRad);
            var stA = reflection.Attribute("stA")?.Value;
            if (stA is not null) reflectionInfo.StartAlpha = ParseLong(stA);
            var stPos = reflection.Attribute("stPos")?.Value;
            if (stPos is not null) reflectionInfo.StartPos = ParseLong(stPos);
            var endA = reflection.Attribute("endA")?.Value;
            if (endA is not null) reflectionInfo.EndAlpha = ParseLong(endA);
            var endPos = reflection.Attribute("endPos")?.Value;
            if (endPos is not null) reflectionInfo.EndPos = ParseLong(endPos);
            var dist = reflection.Attribute("dist")?.Value;
            if (dist is not null) reflectionInfo.DistEmu = ParseLong(dist);
            var dir = reflection.Attribute("dir")?.Value;
            if (dir is not null) reflectionInfo.DirDeg = ParseDouble(dir) / 60000.0;
            var fadeDir = reflection.Attribute("fadeDir")?.Value;
            if (fadeDir is not null) reflectionInfo.FadeDirDeg = ParseDouble(fadeDir) / 60000.0;
            var sx = reflection.Attribute("sx")?.Value;
            if (sx is not null) reflectionInfo.ScaleXPercent = ParseDouble(sx) / 1000.0;
            var sy = reflection.Attribute("sy")?.Value;
            if (sy is not null) reflectionInfo.ScaleYPercent = ParseDouble(sy) / 1000.0;
            var kx = reflection.Attribute("kx")?.Value;
            if (kx is not null) reflectionInfo.SkewXDeg = ParseDouble(kx) / 60000.0;
            var ky = reflection.Attribute("ky")?.Value;
            if (ky is not null) reflectionInfo.SkewYDeg = ParseDouble(ky) / 60000.0;
            var algn = reflection.Attribute("algn")?.Value;
            if (!string.IsNullOrEmpty(algn)) reflectionInfo.Align = algn;
            var rotWithShape = reflection.Attribute("rotWithShape")?.Value;
            if (rotWithShape is not null) reflectionInfo.RotWithShape = ParseBoolean(rotWithShape);
            fx.Reflection = reflectionInfo;
        }

        return any ? fx : null;
    }

    private static byte ReadAlphaFromColorEl(XElement colorEl)
    {
        // Look for a:alpha child directly on the color element
        var alphaEl = colorEl.Element(A + "alpha");
        if (alphaEl is not null && long.TryParse(alphaEl.Attribute("val")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var alpha100k))
        {
            // r428: ROUNDED, not truncated. Alpha is a byte here and a percentage in the file, and
            // both conversions used integer division, so every save-and-reload lost one step: 0x40
            // was written as 25098 (truncated from 25098.04) and read back as 63.99 -> 0x3F. Adding
            // half the divisor before dividing recovers the original for all 256 values, which the
            // accompanying test checks exhaustively rather than at a sample.
            return (byte)Math.Min(255L, (alpha100k * 255 + 50000) / 100000);
        }
        return 0x80; // default ~50% opacity
    }

    private static double ParseDouble(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return 0;
        return double.TryParse(value, NumberStyles.Float,
            CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : 0;
    }

    // ── TextBody ─────────────────────────────────────────────────────────────────

    private static TextBody ReadTxBody(XElement txBody, PresentationColorScheme scheme,
        IReadOnlyList<OpcRelationshipTarget>? slideRels = null,
        List<Slide>? allSlides = null,
        string? slideDir = null,
        IReadOnlyDictionary<string, string>? slidePartPathToId = null,
        ZipArchive? archive = null,
        string? partPath = null)
    {
        var body = new TextBody();

        var bodyPr = txBody.Element(A + "bodyPr");
        if (bodyPr is not null)
        {
            // Parse anchor only when explicitly present (null = inherit from layout/master).
            body.Anchor = bodyPr.Attribute("anchor")?.Value switch
            {
                "ctr" => VerticalAnchor.Middle,
                "b" => VerticalAnchor.Bottom,
                "t" => VerticalAnchor.Top,
                "dist" => VerticalAnchor.Distributed,
                _ => (VerticalAnchor?)null
            };

            if (ParseLongNullable(bodyPr.Attribute("lIns")?.Value) is { } li) body.InsetLeftPt = DrawingMlCoordinateUnits.EmuToPoints(li);
            if (ParseLongNullable(bodyPr.Attribute("rIns")?.Value) is { } ri) body.InsetRightPt = DrawingMlCoordinateUnits.EmuToPoints(ri);
            if (ParseLongNullable(bodyPr.Attribute("tIns")?.Value) is { } ti) body.InsetTopPt = DrawingMlCoordinateUnits.EmuToPoints(ti);
            if (ParseLongNullable(bodyPr.Attribute("bIns")?.Value) is { } bi) body.InsetBottomPt = DrawingMlCoordinateUnits.EmuToPoints(bi);
            body.Wrap = bodyPr.Attribute("wrap")?.Value != "none";
            var normAf = bodyPr.Element(A + "normAutofit");
            var spAf   = bodyPr.Element(A + "spAutoFit");
            body.AutoFitKind = normAf is not null
                ? TextAutoFitKind.Normal
                : spAf is not null
                    ? TextAutoFitKind.Shape
                    : TextAutoFitKind.None;
            // Wave 19A: parse cached normAutofit scaling values
            if (normAf is not null)
            {
                if (int.TryParse(normAf.Attribute("fontScale")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fs) && fs > 0)
                    body.FontScalePPT = fs;
                if (int.TryParse(normAf.Attribute("lnSpcReduction")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var lsr) && lsr > 0)
                    body.LnSpcReductionPPT = lsr;
            }

            // Wave 18B: text vertical orientation (a:bodyPr vert=)
            body.VerticalType = PptxTextVerticalTypeCodec.Read(bodyPr.Attribute("vert")?.Value);

            // Wave 16A: warp preset + adjust guides (BA4)
            var prstTxWarp = bodyPr.Element(A + "prstTxWarp");
            if (prstTxWarp is not null)
            {
                body.WarpPreset = prstTxWarp.Attribute("prst")?.Value;
                foreach (var gd in prstTxWarp.Element(A + "avLst")?.Elements(A + "gd")
                                   ?? Enumerable.Empty<XElement>())
                {
                    var gdName = gd.Attribute("name")?.Value;
                    var gdFmla = gd.Attribute("fmla")?.Value;
                    if (gdName is not null && gdFmla is not null)
                        body.WarpAdjusts.Add((gdName, gdFmla));
                }
            }

            // WordArt 3-D data is stored on a:bodyPr rather than p:spPr.
            var textSp3d = bodyPr.Element(A + "sp3d");
            var textScene3d = bodyPr.Element(A + "scene3d");
            if (textSp3d is not null || textScene3d is not null)
            {
                var textEffects = new ShapeEffects();
                if (textSp3d is not null)
                    ReadSp3d(textSp3d, textEffects, scheme);
                if (textScene3d is not null)
                    ReadScene3d(textScene3d, textEffects);
                body.Text3dEffects = textEffects;
            }

            // Wave 22B: text columns (a:bodyPr numCol= spcCol=)
            if (int.TryParse(bodyPr.Attribute("numCol")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numCol) && numCol > 1)
                body.ColumnCount = numCol;
            if (ParseLongNullable(bodyPr.Attribute("spcCol")?.Value) is { } spcColEmu)
                body.ColumnSpacingEmu = spcColEmu;
            body.RightToLeftColumns = ParseNullableBoolean(bodyPr.Attribute("rtlCol")?.Value);
        }

        // Parse a:lstStyle — full per-level paragraph/run defaults.
        var lstStyle = txBody.Element(A + "lstStyle");
        if (lstStyle is not null)
        {
            // Quick compat: keep existing DefaultParaAlign from lvl1pPr algn
            var lvl1Algn = lstStyle.Element(A + "lvl1pPr")?.Attribute("algn")?.Value;
            body.DefaultParaAlign = lvl1Algn switch
            {
                "ctr" => TextAlign.Center,
                "r" => TextAlign.Right,
                "just" => TextAlign.Justify,
                "dist" => TextAlign.Distributed,
                "l" => TextAlign.Left,
                _ => (TextAlign?)null
            };
            body.DefaultParaRightToLeft = ParseNullableBoolean(
                lstStyle.Element(A + "lvl1pPr")?.Attribute("rtl")?.Value);

            // Full lstStyle — read all 9 levels if any are present
            var levels = new TextStyleLevels();
            ReadTextStyleLevels(lstStyle, levels, scheme);
            if (levels.HasAny) body.LstStyle = levels;
        }

        foreach (var pEl in txBody.Elements(A + "p"))
            body.Paragraphs.Add(ReadParagraph(pEl, scheme, slideRels, allSlides, slideDir, slidePartPathToId, archive, partPath));

        return body;
    }

    private static Paragraph ReadParagraph(XElement pEl, PresentationColorScheme scheme,
        IReadOnlyList<OpcRelationshipTarget>? slideRels = null,
        List<Slide>? allSlides = null,
        string? slideDir = null,
        IReadOnlyDictionary<string, string>? slidePartPathToId = null,
        ZipArchive? archive = null,
        string? partPath = null)
    {
        var para = new Paragraph();
        var pPr = pEl.Element(A + "pPr");
        if (pPr is not null)
        {
            para.Align = pPr.Attribute("algn")?.Value switch
            {
                "ctr" => TextAlign.Center,
                "r" => TextAlign.Right,
                "just" => TextAlign.Justify,
                "dist" => TextAlign.Distributed,
                "l" => TextAlign.Left,
                _ => (TextAlign?)null
            };
            para.RightToLeft = ParseNullableBoolean(pPr.Attribute("rtl")?.Value);

            if (int.TryParse(pPr.Attribute("lvl")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var lvl)) para.Level = Math.Clamp(lvl, 0, 8); // BU3: clamp to valid array range [0,8]

            if (pPr.Element(A + "buNone") is not null)
            {
                para.BulletKind = BulletKind.None;
                para.BulletSuppressed = true;   // BU1: explicit <a:buNone/> — suppress inheritance
            }
            else if (pPr.Element(A + "buChar") is { } buChar)
            {
                para.BulletKind = BulletKind.Char;
                para.BulletChar = buChar.Attribute("char")?.Value ?? "•";
            }
            else if (pPr.Element(A + "buAutoNum") is { } buAutoNum)
            {
                para.BulletKind = BulletKind.Auto;
                para.AutoNumType = PptxAutoNumberTypeCodec.Parse(buAutoNum.Attribute("type")?.Value);
                if (int.TryParse(buAutoNum.Attribute("startAt")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var startAt) && startAt >= 1)
                {
                    para.AutoNumStartAt = startAt;
                    para.AutoNumStartAtSpecified = true;
                }

                var templateExtension = pPr.Element(A + "extLst")?
                    .Elements(A + "ext")
                    .FirstOrDefault(extension =>
                        string.Equals(extension.Attribute("uri")?.Value, AutoNumTemplateExtUri, StringComparison.Ordinal));
                para.AutoNumTextTemplate = templateExtension?
                    .Attribute(FreePText + "autoNumTemplate")?.Value;
            }
            else if (pPr.Element(A + "buBlip") is { } buBlip)
            {
                para.BulletImage = ReadBulletImage(buBlip, slideRels, archive, partPath);
                if (para.BulletImage is not null)
                    para.BulletKind = BulletKind.Image;
            }

            // Wave 19A: marL/indent/buClr/buSzPct/buFont
            if (ParseLongNullable(pPr.Attribute("marL")?.Value) is { } paraMarL) para.MarginLeftEmu = paraMarL;
            if (ParseLongNullable(pPr.Attribute("indent")?.Value) is { } paraInd) para.IndentEmu = paraInd;
            if (ParseLongNullable(pPr.Attribute("defTabSz")?.Value) is > 0 and { } tabSize)
                para.DefaultTabSizeEmu = tabSize;
            if (pPr.Element(A + "buClrTx") is not null)
            {
                para.BulletColorFollowsText = true;
                para.BulletColor = null;
            }
            else if (pPr.Element(A + "buClr") is { } buClr)
            {
                para.BulletColor = PptxColorReader.TryReadColor(buClr, scheme);
            }

            if (pPr.Element(A + "buSzTx") is not null)
            {
                para.BulletSizeFollowsText = true;
                para.BulletSizePt = null;
                para.BulletSizePct = null;
            }
            else if (pPr.Element(A + "buSzPts") is { } buSzPts &&
                     int.TryParse(buSzPts.Attribute("val")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var szPts) &&
                     szPts > 0)
            {
                para.BulletSizePt = szPts / 100.0;
                para.BulletSizePct = null;
            }
            else if (pPr.Element(A + "buSzPct") is { } buSzPct &&
                     int.TryParse(buSzPct.Attribute("val")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var szPct))
            {
                para.BulletSizePct = szPct;
            }

            if (pPr.Element(A + "buFontTx") is not null)
            {
                para.BulletFontFollowsText = true;
                para.BulletFontFamily = null;
            }
            else if (pPr.Element(A + "buFont") is { } buFont)
            {
                para.BulletFontFamily = buFont.Attribute("typeface")?.Value;
            }

            (para.SpaceBeforePt, para.SpaceBeforePercent) = ReadSpacing(pPr.Element(A + "spcBef"));
            (para.SpaceAfterPt, para.SpaceAfterPercent) = ReadSpacing(pPr.Element(A + "spcAft"));

            // (c) a:lnSpc — paragraph line spacing. Percentage is 1000ths-of-a-percent per
            // ECMA-376 (§21.1.2.2.9), e.g. val="150000" means 150%. spcPts is hundredths of a point.
            (para.LineSpacingPointsExact, para.LineSpacingPercent) =
                ReadSpacing(pPr.Element(A + "lnSpc"), preferPercent: true);

            // Wave 18B: tab stop list (a:tabLst)
            if (pPr.Element(A + "tabLst") is { } tabLst)
                para.TabStops.AddRange(ReadTabStops(tabLst));
        }

        foreach (var child in pEl.Elements())
            AppendParagraphContent(
                para,
                child,
                scheme,
                slideRels,
                allSlides,
                slideDir,
                slidePartPathToId);

        if (pEl.Element(A + "endParaRPr") is { } endProperties)
        {
            var run = new XElement(A + "r", new XElement(A + "rPr", endProperties.Attributes(), endProperties.Elements()));
            para.EndParagraphProperties = ReadRun(run, scheme, slideRels, allSlides, slideDir, slidePartPathToId);
        }

        return para;
    }

    private static void AppendParagraphContent(
        Paragraph para,
        XElement child,
        PresentationColorScheme scheme,
        IReadOnlyList<OpcRelationshipTarget>? slideRels,
        List<Slide>? allSlides,
        string? slideDir,
        IReadOnlyDictionary<string, string>? slidePartPathToId)
    {
        if (child.Name == A + "r")
        {
            para.Runs.Add(ReadRun(child, scheme, slideRels, allSlides, slideDir, slidePartPathToId));
            return;
        }

        if (child.Name == A + "br")
        {
            // DrawingML soft breaks may carry their own character properties.
            var lineBreak = ReadRun(child, scheme, slideRels, allSlides, slideDir, slidePartPathToId);
            lineBreak.Text = "\n";
            para.Runs.Add(lineBreak);
            return;
        }

        if (child.Name == A + "fld")
        {
            para.Runs.Add(ReadFieldRun(child, scheme));
            return;
        }

        if (child.Name == A14 + "m")
        {
            para.Runs.Add(ReadMathRun(child, isAlternateContent: false));
            return;
        }

        if (child.Name != MC + "AlternateContent")
            return;

        // Theme 21: OMML math — mc:AlternateContent wraps the full
        // m:oMathPara form with a plain-text mc:Fallback. Keep math as one
        // structured run; ordinary alternate content is handled below.
        var hasMath = child.Descendants(M + "oMath").Any()
                   || child.Descendants(M + "oMathPara").Any()
                   || child.Descendants(A14 + "m").Any();
        if (hasMath)
        {
            para.Runs.Add(ReadMathRun(child, isAlternateContent: true));
            return;
        }

        // PowerPoint uses AlternateContent for extension text as well as
        // math. If the Choice does not contain a paragraph construct that
        // FreeP understands, consume the visible Fallback instead of
        // silently dropping the paragraph content.
        var branch = SelectParagraphAlternateBranch(child);
        if (branch is null)
            return;

        foreach (var branchChild in branch.Elements())
            AppendParagraphContent(
                para,
                branchChild,
                scheme,
                slideRels,
                allSlides,
                slideDir,
                slidePartPathToId);
    }

    private static XElement? SelectParagraphAlternateBranch(XElement alternateContent)
    {
        var choice = alternateContent.Element(MC + "Choice");
        if (choice is not null && ContainsSupportedParagraphContent(choice))
            return choice;

        return alternateContent.Element(MC + "Fallback");
    }

    private static bool ContainsSupportedParagraphContent(XElement branch) =>
        branch.DescendantsAndSelf().Any(element =>
            element.Name == A + "r" ||
            element.Name == A + "br" ||
            element.Name == A + "fld" ||
            element.Name == A14 + "m" ||
            element.Name == MC + "AlternateContent");

    private static ImagePart? ReadBulletImage(
        XElement buBlip,
        IReadOnlyList<OpcRelationshipTarget>? slideRels,
        ZipArchive? archive,
        string? partPath)
    {
        var embedId = buBlip.Element(A + "blip")?.Attribute(R + "embed")?.Value
            ?? buBlip.Descendants(A + "blip").FirstOrDefault()?.Attribute(R + "embed")?.Value;
        if (string.IsNullOrWhiteSpace(embedId) || slideRels is null || archive is null || partPath is null)
            return null;

        var imageTarget = slideRels.FirstOrDefault(r => r.Id == embedId && r.Type == ImageRelType).Target;
        if (string.IsNullOrWhiteSpace(imageTarget))
            return null;

        var imagePath = ResolveRelationshipTargetZipPath(archive, GetDirectoryName(partPath), imageTarget);
        var bytes = ReadEntryBytes(archive, imagePath);
        return bytes is null
            ? null
            : new ImagePart
            {
                Bytes = bytes,
                ContentType = OpcMediaTypes.GetDrawingMediaContentType(imagePath)
            };
    }

    // ── OMML math run parsing (Theme 21) ─────────────────────────────────────────

    /// <summary>
    /// Reads an OMML math element into a Run with MathRunInfo.
    /// The run's Text is the flattened m:t plain text (used as the render fallback).
    /// RawXml is the verbatim serialization of the element (re-emitted on write).
    /// </summary>
    private static Run ReadMathRun(XElement mathEl, bool isAlternateContent)
    {
        // Flatten all m:t text nodes for the plain-text fallback used by the compositor.
        var plainTextSb = new System.Text.StringBuilder();
        foreach (var tEl in mathEl.Descendants(M + "t"))
            plainTextSb.Append(tEl.Value);

        // Also capture mc:Fallback plain text when present and m:t gave nothing
        if (plainTextSb.Length == 0 && isAlternateContent)
        {
            var fallbackEl = mathEl.Element(MC + "Fallback");
            if (fallbackEl is not null)
                foreach (var rEl in fallbackEl.Descendants(A + "r"))
                    plainTextSb.Append(rEl.Element(A + "t")?.Value ?? string.Empty);
        }

        // Serialize the element verbatim for round-trip preservation.
        string rawXml;
        using (var sw = new System.IO.StringWriter())
        {
            mathEl.Save(sw, SaveOptions.DisableFormatting);
            rawXml = sw.ToString();
        }

        return new Run
        {
            Text = plainTextSb.ToString(),
            Math = new MathRunInfo
            {
                RawXml              = rawXml,
                IsAlternateContent  = isAlternateContent,
                ContainingProperties = ReadContainingMathProperties(mathEl),
            }
        };
    }

    /// <summary>
    /// Captures the valid PresentationML containing-part form:
    /// <c>a:graphicData/m:mathPr</c>. The element is kept separate from
    /// <see cref="MathRunInfo.RawXml"/> so round-trip output remains byte-faithful
    /// and the parser can apply the required precedence below package defaults
    /// but above the raw equation wrapper.
    /// </summary>
    private static OmmlMathProperties? ReadContainingMathProperties(XElement mathElement)
    {
        foreach (var ancestor in mathElement.Ancestors())
        {
            if (ancestor.Name != A + "graphicData")
                continue;

            return ReadOmmlMathProperties(ancestor.Element(M + "mathPr"));
        }

        return null;
    }

    private static OmmlMathProperties? ReadOmmlMathProperties(XElement? mathProperties)
    {
        if (mathProperties is null)
            return null;

        static string? ReadValue(XElement? element)
        {
            var value = element?.Attribute(M + "val")?.Value
                ?? element?.Attribute("val")?.Value
                ?? element?.Value;
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        return new OmmlMathProperties(
            BinaryBreak: ReadValue(mathProperties.Element(M + "brkBin")),
            BinarySubtraction: ReadValue(mathProperties.Element(M + "brkBinSub")),
            MathFontFamily: ReadValue(mathProperties.Element(M + "mathFont")),
            SmallFraction: ReadOnOffValue(mathProperties.Element(M + "smallFrac")),
            DefaultJustification: ReadDefaultJustificationValue(mathProperties.Element(M + "defJc")),
            IntegralLimitLocation: ReadLimitLocationValue(
                mathProperties.Element(M + "intLim"),
                defaultValue: "subSup"),
            NaryLimitLocation: ReadLimitLocationValue(
                mathProperties.Element(M + "naryLim"),
                defaultValue: "undOvr"),
            DisplayDefaults: ReadOnOffValue(mathProperties.Element(M + "dispDef")),
            LeftMargin: ReadTwipsMeasureValue(mathProperties.Element(M + "lMargin")),
            RightMargin: ReadTwipsMeasureValue(mathProperties.Element(M + "rMargin")),
            WrapIndent: ReadTwipsMeasureValue(mathProperties.Element(M + "wrapIndent")),
            WrapRight: ReadOnOffValue(mathProperties.Element(M + "wrapRight")));
    }

    private static string? ReadTwipsMeasureValue(XElement? element)
    {
        if (element is null)
            return null;

        var value = element.Attribute(M + "val")?.Value
            ?? element.Attribute("val")?.Value
            ?? element.Value;
        // A present val-less CT_TwipsMeasure defaults to 1440 twips. This is
        // shared by lMargin, rMargin, and wrapIndent at the package boundary.
        return string.IsNullOrWhiteSpace(value) ? "1440" : value.Trim();
    }

    private static string? ReadLimitLocationValue(XElement? element, string defaultValue)
    {
        if (element is null)
            return null;

        // CT_LimLoc defaults val-less elements to the property's documented
        // default. Preserve non-empty invalid values for the shared parser to
        // resolve conservatively instead of silently changing authored XML.
        var value = element.Attribute(M + "val")?.Value
            ?? element.Attribute("val")?.Value
            ?? element.Value;
        return string.IsNullOrWhiteSpace(value) ? defaultValue : value.Trim();
    }

    private static string? ReadDefaultJustificationValue(XElement? element)
    {
        if (element is null)
            return null;

        var value = element.Attribute(M + "val")?.Value
            ?? element.Attribute("val")?.Value
            ?? element.Value;
        return string.IsNullOrWhiteSpace(value) ? "centerGroup" : value.Trim();
    }

    private static bool? ReadOnOffValue(XElement? element)
    {
        if (element is null)
            return null;

        var value = element.Attribute(M + "val")?.Value
            ?? element.Attribute("val")?.Value
            ?? element.Value;
        return OoxmlOnOffLexical.Parse(
            value?.Trim().ToLowerInvariant(),
            absentDefault: true,
            invalidDefault: true);
    }

    private static Run ReadFieldRun(XElement fldEl, PresentationColorScheme scheme)
    {
        var fieldType  = fldEl.Attribute("type")?.Value ?? string.Empty;
        var cachedText = fldEl.Element(A + "t")?.Value ?? string.Empty;

        var fld = new FieldRun
        {
            FieldType  = fieldType,
            Id         = fldEl.Attribute("id")?.Value,
            Dirty      = ParseNullableBoolean(fldEl.Attribute("dirty")?.Value),
            CachedText = cachedText,
        };

        var rPr = fldEl.Element(A + "rPr");
        if (rPr is not null)
        {
            if (int.TryParse(rPr.Attribute("sz")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sz) && sz > 0)
                fld.FontSizePt = sz / 100.0;
            fld.FontFamily = rPr.Element(A + "latin")?.Attribute("typeface")?.Value;
            fld.EastAsiaFontFamily = rPr.Element(A + "ea")?.Attribute("typeface")?.Value;
            fld.ComplexScriptFontFamily = rPr.Element(A + "cs")?.Attribute("typeface")?.Value;
            fld.Language = rPr.Attribute("lang")?.Value;
            fld.AlternateLanguage = rPr.Attribute("altLang")?.Value;
            fld.RunDirty = ParseNullableBoolean(rPr.Attribute("dirty")?.Value);
            fld.NoProof = ParseNullableBoolean(rPr.Attribute("noProof")?.Value);
            fld.Error = ParseNullableBoolean(rPr.Attribute("err")?.Value);
            fld.Kumimoji = ParseNullableBoolean(rPr.Attribute("kumimoji")?.Value);
            fld.SmartTagClean = ParseNullableBoolean(rPr.Attribute("smtClean")?.Value);
            fld.NormalizeHeight = ParseNullableBoolean(rPr.Attribute("normalizeH")?.Value);
            if (int.TryParse(rPr.Attribute("spc")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var characterSpacing))
                fld.CharacterSpacingHundredthsPt = characterSpacing;
            if (int.TryParse(rPr.Attribute("kern")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var kerningThreshold))
                fld.KerningThresholdHundredthsPt = kerningThreshold;
            if (int.TryParse(rPr.Attribute("baseline")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var baseline))
                fld.BaselineOffset = baseline;
            fld.RightToLeft = ParseNullableBoolean(rPr.Attribute("rtl")?.Value);
            fld.Caps = rPr.Attribute("cap")?.Value.ToLowerInvariant() switch
            {
                "all" => RunTextCaps.All,
                "small" => RunTextCaps.Small,
                _ => RunTextCaps.None,
            };
            var bAttr = rPr.Attribute("b");
            if (bAttr is not null) { fld.BoldSet = true; fld.Bold = OoxmlBooleanLexical.IsTrue(bAttr.Value); }
            var iAttr = rPr.Attribute("i");
            if (iAttr is not null) { fld.ItalicSet = true; fld.Italic = OoxmlBooleanLexical.IsTrue(iAttr.Value); }
            fld.UnderlineStyleToken = rPr.Attribute("u")?.Value;
            fld.StrikeStyleToken = rPr.Attribute("strike")?.Value;
            fld.Underline = fld.UnderlineStyleToken is not null and not "none";
            fld.Strikethrough = fld.StrikeStyleToken is "sngStrike" or "dblStrike";
            var solidFill = rPr.Element(A + "solidFill");
            if (solidFill is not null)
            {
                var tac = PptxColorReader.TryReadColor(solidFill, scheme);
                if (tac is not null) fld.ThemeColor = tac;
            }
        }

        return new Run
        {
            Text  = cachedText,
            Language = fld.Language,
            AlternateLanguage = fld.AlternateLanguage,
            Dirty = fld.RunDirty,
            NoProof = fld.NoProof,
            Error = fld.Error,
            Kumimoji = fld.Kumimoji,
            SmartTagClean = fld.SmartTagClean,
            NormalizeHeight = fld.NormalizeHeight,
            CharacterSpacingHundredthsPt = fld.CharacterSpacingHundredthsPt,
            KerningThresholdHundredthsPt = fld.KerningThresholdHundredthsPt,
            BaselineOffset = fld.BaselineOffset,
            RightToLeft = fld.RightToLeft,
            Caps = fld.Caps,
            Bold = fld.Bold,
            BoldSet = fld.BoldSet,
            Italic = fld.Italic,
            ItalicSet = fld.ItalicSet,
            UnderlineStyleToken = fld.UnderlineStyleToken,
            StrikeStyleToken = fld.StrikeStyleToken,
            Underline = fld.Underline,
            Strikethrough = fld.Strikethrough,
            Field = fld,
        };
    }

    private static Run ReadRun(XElement rEl, PresentationColorScheme scheme,
        IReadOnlyList<OpcRelationshipTarget>? slideRels = null,
        List<Slide>? allSlides = null,
        string? slideDir = null,
        IReadOnlyDictionary<string, string>? slidePartPathToId = null)
    {
        var run = new Run { Text = rEl.Element(A + "t")?.Value ?? string.Empty };
        var rPr = rEl.Element(A + "rPr");
        if (rPr is not null)
        {
            run.Language = rPr.Attribute("lang")?.Value;
            run.AlternateLanguage = rPr.Attribute("altLang")?.Value;
            run.Kumimoji = ParseNullableBoolean(rPr.Attribute("kumimoji")?.Value);
            run.SmartTagClean = ParseNullableBoolean(rPr.Attribute("smtClean")?.Value);
            run.NormalizeHeight = ParseNullableBoolean(rPr.Attribute("normalizeH")?.Value);
            if (int.TryParse(rPr.Attribute("spc")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var characterSpacing))
                run.CharacterSpacingHundredthsPt = characterSpacing;
            if (int.TryParse(rPr.Attribute("kern")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var kerningThreshold))
                run.KerningThresholdHundredthsPt = kerningThreshold;
            run.UnderlineStyleToken = rPr.Attribute("u")?.Value;
            run.StrikeStyleToken = rPr.Attribute("strike")?.Value;
            run.Dirty = ParseNullableBoolean(rPr.Attribute("dirty")?.Value);
            run.NoProof = ParseNullableBoolean(rPr.Attribute("noProof")?.Value);
            run.Error = ParseNullableBoolean(rPr.Attribute("err")?.Value);
            var bAttr = rPr.Attribute("b");
            if (bAttr is not null) { run.BoldSet = true;   run.Bold   = OoxmlBooleanLexical.IsTrue(bAttr.Value); }
            var iAttr = rPr.Attribute("i");
            if (iAttr is not null) { run.ItalicSet = true; run.Italic = OoxmlBooleanLexical.IsTrue(iAttr.Value); }
            run.Underline = run.UnderlineStyleToken is not null and not "none";
            run.Strikethrough = run.StrikeStyleToken is "sngStrike" or "dblStrike";
            run.RightToLeft = ParseNullableBoolean(rPr.Attribute("rtl")?.Value);
            run.Caps = rPr.Attribute("cap")?.Value.ToLowerInvariant() switch
            {
                "all" => RunTextCaps.All,
                "small" => RunTextCaps.Small,
                _ => RunTextCaps.None,
            };
            if (int.TryParse(rPr.Attribute("sz")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sz) && sz > 0)
                run.FontSizePt = sz / 100.0;
            if (int.TryParse(rPr.Attribute("baseline")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var baseline))
                run.BaselineOffset = baseline;
            run.FontFamily = rPr.Element(A + "latin")?.Attribute("typeface")?.Value;
            run.EastAsiaFontFamily = rPr.Element(A + "ea")?.Attribute("typeface")?.Value;
            run.ComplexScriptFontFamily = rPr.Element(A + "cs")?.Attribute("typeface")?.Value;

            // Simple solid run color
            var solidFill = rPr.Element(A + "solidFill");
            if (solidFill is not null)
                run.Color = PptxColorReader.TryReadColor(solidFill, scheme);

            // Wave 16A: gradient text fill — stored as TextFill when present
            var gradFill = rPr.Element(A + "gradFill");
            if (gradFill is not null)
            {
                var grad = PptxColorReader.TryReadGradFill(gradFill, scheme);
                if (grad is not null) run.TextFill = grad;
            }

            // Wave 16A: text outline (a:ln inside a:rPr)
            var lnEl = rPr.Element(A + "ln");
            if (lnEl is not null)
                run.TextOutline = PptxColorReader.TryReadOutline(lnEl, scheme);

            var runEffectLst = rPr.Element(A + "effectLst");

            // Wave 16A: text shadow (a:effectLst/a:outerShdw inside a:rPr)
            var outerShdw = runEffectLst?.Element(A + "outerShdw");
            if (outerShdw is not null)
            {
                var shdwColor = PptxColorReader.TryReadColor(outerShdw, scheme);
                // DrawingML: absent a:alpha on the color element = fully opaque (255).
                // Default was previously 128 (50%), which made opaque shadows half-transparent on read.
                byte alpha = 255;
                // a:outerShdw may have alpha on its color element
                var schemeClrEl = outerShdw.Element(A + "schemeClr") ?? outerShdw.Element(A + "srgbClr");
                if (schemeClrEl is not null)
                {
                    var alphaEl = schemeClrEl.Element(A + "alpha");
                    if (alphaEl is not null &&
                        long.TryParse(alphaEl.Attribute("val")?.Value,
                            System.Globalization.NumberStyles.Integer,
                            System.Globalization.CultureInfo.InvariantCulture, out var av))
                        alpha = (byte)Math.Clamp((int)Math.Round(av / 100000.0 * 255), 0, 255);
                }
                double blurPt = 2.0, distPt = 2.0, dirDeg = 45.0;
                if (long.TryParse(outerShdw.Attribute("blurRad")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var blurEmu)) blurPt = DrawingMlCoordinateUnits.EmuToPoints(blurEmu);
                if (long.TryParse(outerShdw.Attribute("dist")?.Value,    NumberStyles.Integer, CultureInfo.InvariantCulture, out var distEmu)) distPt = DrawingMlCoordinateUnits.EmuToPoints(distEmu);
                if (long.TryParse(outerShdw.Attribute("dir")?.Value,     NumberStyles.Integer, CultureInfo.InvariantCulture, out var dirRaw))  dirDeg = dirRaw  / 60000.0;
                run.TextShadow = new RunTextShadow
                {
                    Color  = shdwColor ?? new ThemeAwareColor(new SrgbColor(0, 0, 0)),
                    Alpha  = alpha,
                    BlurPt = blurPt,
                    DistPt = distPt,
                    DirDeg = dirDeg,
                };
            }

            // WordArt text reflection (a:effectLst/a:reflection inside a:rPr).
            var reflection = runEffectLst?.Element(A + "reflection");
            if (reflection is not null)
            {
                byte alpha = 128;
                if (long.TryParse(
                        reflection.Attribute("stA")?.Value,
                        System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out var stA))
                    alpha = (byte)Math.Clamp((int)Math.Round(stA / 100000.0 * 255), 0, 255);

                double blurPt = 0, distPt = 0, dirDeg = 90.0, scaleY = -1.0, endPos = 1.0;
                if (long.TryParse(reflection.Attribute("blurRad")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var blurEmu)) blurPt = DrawingMlCoordinateUnits.EmuToPoints(blurEmu);
                if (long.TryParse(reflection.Attribute("dist")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var distEmu)) distPt = DrawingMlCoordinateUnits.EmuToPoints(distEmu);
                if (long.TryParse(reflection.Attribute("dir")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var dirRaw)) dirDeg = dirRaw / 60000.0;
                if (long.TryParse(reflection.Attribute("sy")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var syRaw) && syRaw != 0) scaleY = syRaw / 100000.0;
                if (long.TryParse(reflection.Attribute("endPos")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var endPosRaw)) endPos = Math.Clamp(endPosRaw / 100000.0, 0.0, 1.0);

                run.TextReflection = new RunTextReflection
                {
                    Alpha = alpha,
                    BlurPt = blurPt,
                    DistPt = distPt,
                    DirDeg = dirDeg,
                    ScaleY = scaleY,
                    EndPos = endPos,
                };
            }

            // WordArt text glow (a:effectLst/a:glow inside a:rPr).
            var glow = runEffectLst?.Element(A + "glow");
            if (glow is not null)
            {
                double radiusPt = 0;
                if (long.TryParse(glow.Attribute("rad")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var radEmu))
                    radiusPt = DrawingMlCoordinateUnits.EmuToPoints(radEmu);

                byte alpha = 0xA0;
                var glowColorEl = glow.Elements().FirstOrDefault();
                if (glowColorEl is not null)
                    alpha = ReadAlphaFromColorEl(glowColorEl);

                run.TextGlow = new RunTextGlow
                {
                    Color = PptxColorReader.TryReadColor(glow, scheme)
                        ?? new ThemeAwareColor(new SrgbColor(0, 0, 0)),
                    Alpha = alpha,
                    RadiusPt = radiusPt,
                };
            }

            // WordArt text soft edge (a:effectLst/a:softEdge inside a:rPr).
            var softEdge = runEffectLst?.Element(A + "softEdge");
            if (softEdge is not null)
            {
                double radiusPt = 0;
                if (long.TryParse(softEdge.Attribute("rad")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var radEmu))
                    radiusPt = DrawingMlCoordinateUnits.EmuToPoints(radEmu);

                run.TextSoftEdge = new RunTextSoftEdge
                {
                    RadiusPt = radiusPt,
                };
            }

            // Run-level hyperlink: a:hlinkClick inside a:rPr.
            var runHlink = rPr.Element(A + "hlinkClick");
            if (runHlink is not null)
                run.Hyperlink = ResolveHlinkClick(runHlink, slideRels, allSlides, slideDir, slidePartPathToId);
        }
        return run;
    }

    // ── p:transition ─────────────────────────────────────────────────────────────

    /// <summary>
    /// AC1: Resolve the transition element from a slide root, handling both:
    /// (a) mc:AlternateContent wrapper (written by FreeP and real PowerPoint for p14:dur precision)
    /// (b) bare p:transition (legacy files / files without p14 extension)
    /// When an mc:AlternateContent is present, use the mc:Choice p:transition (which carries p14:dur);
    /// if no Choice exists, fall back to mc:Fallback's p:transition.
    /// </summary>
    private static SlideTransition? ResolveTransitionEl(
        XElement? root,
        ZipArchive? archive = null,
        IReadOnlyList<OpcRelationshipTarget>? slideRels = null,
        string? slidePath = null)
    {
        if (root is null) return null;

        // Modern format: mc:AlternateContent > mc:Choice > p:transition (with p14:dur)
        var altContent = root.Element(MC + "AlternateContent");
        if (altContent is not null)
        {
            var choice = altContent.Element(MC + "Choice");
            var choiceTrans = choice?.Element(P + "transition");
            if (choiceTrans is not null)
            {
                var t = ReadTransition(choiceTrans, preferP14Dur: true, archive, slideRels, slidePath);

                // F1: for an unrecognized (Other) transition, remember that the source wrapped
                // it in mc:AlternateContent (and with what Requires token/fallback) so the writer
                // can re-wrap RawXml the same way instead of emitting it as a bare, invalid
                // p:transition child and discarding the original mc:Fallback degrade content.
                if (t.Kind == TransitionKind.Other && choice is not null)
                {
                    t.WasAlternateContent = true;
                    var requiresToken = choice.Attribute("Requires")?.Value;
                    t.McRequiresToken = requiresToken;
                    foreach (var kv in ResolveMcRequiresNsUris(choice, requiresToken))
                        t.McRequiresNsUris[kv.Key] = kv.Value;

                    var fallbackTransForOther = altContent.Element(MC + "Fallback")?.Element(P + "transition");
                    if (fallbackTransForOther is not null)
                        t.AlternateContentFallbackXml = fallbackTransForOther.ToString(SaveOptions.DisableFormatting);
                }

                return t;
            }

            // Fallback inside mc:AlternateContent
            var fallback = altContent.Element(MC + "Fallback");
            var fallbackTrans = fallback?.Element(P + "transition");
            if (fallbackTrans is not null)
                return ReadTransition(fallbackTrans, preferP14Dur: false, archive, slideRels, slidePath);
        }

        // Legacy: bare p:transition (no mc:AlternateContent wrapper)
        var transEl = root.Element(P + "transition");
        if (transEl is not null)
            return ReadTransition(transEl, preferP14Dur: false, archive, slideRels, slidePath);

        return null;
    }

    private static SlideTransition ReadTransition(
        XElement transEl,
        bool preferP14Dur,
        ZipArchive? archive = null,
        IReadOnlyList<OpcRelationshipTarget>? slideRels = null,
        string? slidePath = null)
    {
        var t = new SlideTransition();

        // Duration: spd gives quantized fallback; p14:dur (namespaced) gives precise ms.
        // AC1: when preferP14Dur=true (reading from mc:Choice) try p14:dur first.
        var spd = transEl.Attribute("spd")?.Value;
        if (!string.IsNullOrEmpty(spd))
            t.DurationMs = PptxAnimationMap.SpdToDuration(spd);

        if (preferP14Dur)
        {
            // p14:dur is the namespaced attribute on p:transition inside mc:Choice
            if (int.TryParse(transEl.Attribute(P14 + "dur")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p14Dur) && p14Dur > 0)
                t.DurationMs = p14Dur;
        }
        // (No bare "dur" fallback — bare dur on p:transition is invalid and was the bug we're fixing.)

        // advClick
        t.AdvanceOnClick = transEl.Attribute("advClick")?.Value != "0";

        // advTm (auto-advance)
        if (int.TryParse(transEl.Attribute("advTm")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var advTm) && advTm >= 0)
            t.AdvanceAfterMs = advTm;

        // EB2: Find the effect child element across P, P14, and P159 namespaces.
        // Real-PowerPoint extended transitions (p14:cube / p14:glitter / p159:morph) live inside
        // mc:Choice as direct p:transition children (we're already inside the Choice p:transition
        // when ReadTransition is called from ResolveTransitionEl). We search all non-sndAc/extLst
        // children regardless of namespace so that p14:/p159: effects are not silently dropped.
        // "sndAc" and "extLst" are the only legitimate non-effect P-namespace children.
        var effectEl = transEl.Elements()
            .FirstOrDefault(e => (e.Name.Namespace == P ||
                                  e.Name.Namespace == P14 ||
                                  e.Name.Namespace == P15 ||
                                  e.Name.Namespace == P159)
                                 && e.Name.LocalName != "sndAc"
                                 && e.Name.LocalName != "extLst");

        if (effectEl is not null)
        {
            t.Kind = PptxAnimationMap.ElementNameToTransitionKind(effectEl.Name.LocalName);
            if (t.Kind == TransitionKind.Fade)
                t.FadeThroughBlack = OoxmlBooleanLexical.IsTrue(effectEl.Attribute("thruBlk")?.Value);

            // Split carries two independent modifiers: orient=horz|vert and
            // dir=in|out. Preserve both; other transitions use dir (or the
            // legacy orient fallback) as their single direction.
            var dirValue = effectEl.Attribute("dir")?.Value;
            var orientValue = effectEl.Attribute("orient")?.Value;
            if (t.Kind == TransitionKind.Split)
            {
                t.SplitOrientation = PptxAnimationMap.AttrToTransitionDirection(orientValue);
                t.Direction = PptxAnimationMap.AttrToTransitionDirection(dirValue)
                    ?? PptxAnimationMap.AttrToTransitionDirection(orientValue);
            }
            else
            {
                t.Direction = PptxAnimationMap.AttrToTransitionDirection(dirValue ?? orientValue);
            }

            // Morph option (p159:morph carries option="byWord"/"byChar"/"byObject")
            if (t.Kind == TransitionKind.Morph)
                t.MorphOption = effectEl.Attribute("option")?.Value;

            if (t.Kind is TransitionKind.Wheel or TransitionKind.WheelReverse)
                t.WheelSpokeCount = ReadPositiveInt(effectEl.Attribute("spokes")?.Value);

            // For unrecognized (Other) transitions, capture the entire p:transition element verbatim
            // so the writer can re-emit it byte-faithfully — ensuring NO transition is silently dropped.
            // EB2: also captures transitions with p14:/p159: effect children that fall through to Other.
            if (t.Kind == TransitionKind.Other)
                t.RawXml = transEl.ToString(SaveOptions.DisableFormatting);
        }

        // p:sndAc / p:stSnd — transition sound
        var sndAcEl = transEl.Element(P + "sndAc");
        if (sndAcEl is not null)
            t.Sound = ReadTransitionSound(sndAcEl, archive, slideRels, slidePath);

        return t;
    }

    /// <summary>
    /// Parses a <c>p:sndAc</c> element and resolves the referenced audio part bytes.
    /// </summary>
    private static TransitionSound? ReadTransitionSound(
        XElement sndAcEl,
        ZipArchive? archive,
        IReadOnlyList<OpcRelationshipTarget>? slideRels,
        string? slidePath)
    {
        // p:sndAc > p:stSnd > p:snd  (snd has r:embed or r:link)
        var stSnd = sndAcEl.Element(P + "stSnd");
        if (stSnd is null) return null;

        var sndEl = stSnd.Element(P + "snd");
        if (sndEl is null) return null;

        var sound = new TransitionSound();
        sound.Loop      = stSnd.Attribute("loop")?.Value == "1";
        sound.RelId     = sndEl.Attribute(R + "embed")?.Value
                       ?? sndEl.Attribute(R + "link")?.Value;

        // Try to resolve the audio part from the slide's relationships.
        if (sound.RelId is not null && slideRels is not null && archive is not null && slidePath is not null)
        {
            var slideDir = GetDirectoryName(slidePath);
            var audioTarget = slideRels.FirstOrDefault(r => r.Id == sound.RelId).Target;
            if (!string.IsNullOrEmpty(audioTarget))
            {
                var audioPath = ResolveRelationshipTargetZipPath(archive, slideDir, audioTarget);
                sound.PartPath = audioPath;

                // Try to load the audio bytes.
                try
                {
                    var entry = FindEntry(archive, audioPath) ?? FindEntry(archive, audioPath.TrimStart('/'));
                    if (entry is not null)
                    {
                        using var audioStream = entry.Open();
                        using var ms = new MemoryStream();
                        audioStream.CopyTo(ms);
                        sound.AudioBytes = ms.ToArray();
                    }
                }
                catch
                {
                    // Audio part missing or unreadable — still preserve relId for re-emit.
                }
            }
        }

        return sound;
    }

    // ── p:timing (main sequence + trigger sequences) ─────────────────────────────

    private static void ReadAnimations(XElement timingEl, Slide slide)
    {
        // Walk: p:timing > p:tnLst > p:par (interactive) > p:cTn > p:childTnLst > p:seq (main seq)
        // > p:cTn > p:childTnLst > p:par (build step) > p:cTn > p:childTnLst > p:par > p:cTn
        // > ... > p:set | p:animEffect | p:animMotion (target shape).
        //
        // Additionally: trigger sequences live as sibling p:seq elements whose p:cTn/p:stCondLst/p:cond
        // has evt="onClick" and tgtEl/p:spTgt pointing to the trigger shape.

        try
        {
            var tnLst = timingEl.Element(P + "tnLst");
            if (tnLst is null) return;

            // Find the main sequence: p:seq with nodeType="mainSeq"
            var mainSeq = FindSequence(tnLst, "mainSeq");

            if (mainSeq is not null)
            {
                var seqChildTnLst = mainSeq.Element(P + "cTn")?.Element(P + "childTnLst");
                if (seqChildTnLst is not null)
                {
                    foreach (var clickGroup in EnumerateTimeNodeParElements(seqChildTnLst))
                        ReadClickGroup(clickGroup, slide, triggerShapeId: null);
                }
            }

            // Find all trigger (interactive) sequences: p:seq with stCondLst/cond evt="onClick" tgtEl/spTgt
            foreach (var triggerSeq in FindTriggerSequences(tnLst))
            {
                var trigSpid = GetTriggerShapeId(triggerSeq);
                if (trigSpid is null) continue;

                var seqChild = triggerSeq.Element(P + "cTn")?.Element(P + "childTnLst");
                if (seqChild is null) continue;

                foreach (var clickGroup in EnumerateTimeNodeParElements(seqChild))
                    ReadClickGroup(clickGroup, slide, triggerShapeId: trigSpid);
            }

            ReadMediaPlaybackStartModes(timingEl, slide);
        }
        catch
        {
            // If we fail to parse the timing tree (complex/unknown structure), skip silently.
        }
    }

    private static void ReadMediaPlaybackStartModes(XElement timingEl, Slide slide)
    {
        Dictionary<uint, SlideShape>? shapesById = null;
        foreach (var videoOrAudioEl in timingEl.Descendants()
                     .Where(element => element.Name == P + "video" || element.Name == P + "audio"))
        {
            var mediaNode = videoOrAudioEl.Element(P + "cMediaNode");
            if (mediaNode is null)
                continue;

            var shapeIdText = mediaNode.Element(P + "tgtEl")?.Element(P + "spTgt")?.Attribute("spid")?.Value;
            if (!uint.TryParse(shapeIdText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var shapeId))
                continue;

            shapesById ??= IndexShapesById(slide.Shapes);
            if (!shapesById.TryGetValue(shapeId, out var shape) || shape.Media is null)
                continue;

            var cTn = mediaNode.Element(P + "cTn");
            var volumeToken = mediaNode.Attribute("vol")?.Value;
            if (int.TryParse(volumeToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out var volume))
                shape.Media.VolumePercent = Math.Clamp((int)Math.Round(volume / 1000d), 0, 100);

            shape.Media.ShowWhenStopped = ReadBooleanOrDefault(
                mediaNode.Attribute("showWhenStopped")?.Value,
                defaultValue: true);

            var stopAfterSlides = mediaNode.Attribute("numSld")?.Value;
            shape.Media.StopAfterSlides = int.TryParse(
                stopAfterSlides,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var slideCount)
                ? Math.Max(1, slideCount)
                : 1;

            var repeatCount = cTn?.Attribute("repeatCount")?.Value;
            shape.Media.Loop = string.Equals(repeatCount, "indefinite", StringComparison.OrdinalIgnoreCase)
                || (int.TryParse(repeatCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
                    && count > 1);
            shape.Media.RewindAfterPlaying = ReadBooleanOrDefault(
                cTn?.Attribute("autoRev")?.Value,
                defaultValue: false);

            // freep-media F1: fullScrn is an attribute of CT_TLMediaNodeVideo (the p:video
            // element itself, a sibling of p:cMediaNode) -- not of p:cMediaNode and not of
            // a:videoFile. CT_TLMediaNodeAudio has no fullScrn attribute, so only p:video
            // carries it.
            if (videoOrAudioEl.Name == P + "video")
            {
                shape.Media.PlayFullScreen = ReadBooleanOrDefault(
                    videoOrAudioEl.Attribute("fullScrn")?.Value,
                    defaultValue: false);
            }

            var conditions = cTn?.Element(P + "stCondLst")?.Elements(P + "cond")
                ?? Enumerable.Empty<XElement>();
            if (conditions.Any(condition =>
                    condition.Attribute("evt")?.Value == "onBegin" &&
                    (condition.Attribute("delay")?.Value is null or "0")))
            {
                shape.Media.PlaybackStartMode = MediaPlaybackStartMode.Automatically;
            }
            else
            {
                shape.Media.PlaybackStartMode = MediaPlaybackStartMode.InClickSequence;
            }
        }
    }

    private static Dictionary<uint, SlideShape> IndexShapesById(IEnumerable<SlideShape> shapes)
    {
        var shapesById = new Dictionary<uint, SlideShape>();
        AddShapesById(shapes, shapesById);
        return shapesById;
    }

    private static void AddShapesById(
        IEnumerable<SlideShape> shapes,
        Dictionary<uint, SlideShape> shapesById)
    {
        foreach (var shape in shapes)
        {
            shapesById.TryAdd(shape.Id, shape);

            if (shape.Children.Count > 0)
                AddShapesById(shape.Children, shapesById);
        }
    }

    private static XElement? FindSequence(XElement tnLst, string nodeType)
    {
        return tnLst.Descendants(P + "seq")
            .FirstOrDefault(s => s.Element(P + "cTn")?.Attribute("nodeType")?.Value == nodeType);
    }

    /// <summary>
    /// Finds all p:seq elements whose stCondLst has a cond with evt="onClick" and a spTgt target.
    /// These are the interactive-trigger sequences.
    /// </summary>
    private static IEnumerable<XElement> FindTriggerSequences(XElement tnLst)
    {
        foreach (var seq in tnLst.Descendants(P + "seq"))
        {
            var nodeType = seq.Element(P + "cTn")?.Attribute("nodeType")?.Value;
            // Skip the main sequence itself.
            if (nodeType == "mainSeq") continue;

            var condLst = seq.Element(P + "cTn")?.Element(P + "stCondLst");
            if (condLst is null) continue;

            foreach (var cond in condLst.Elements(P + "cond"))
            {
                if (cond.Attribute("evt")?.Value == "onClick" &&
                    cond.Descendants(P + "spTgt").Any())
                {
                    yield return seq;
                    break;
                }
            }
        }
    }

    private static uint? GetTriggerShapeId(XElement triggerSeq)
    {
        var condLst = triggerSeq.Element(P + "cTn")?.Element(P + "stCondLst");
        if (condLst is null) return null;
        foreach (var cond in condLst.Elements(P + "cond"))
        {
            if (cond.Attribute("evt")?.Value == "onClick")
            {
                var spTgt = cond.Descendants(P + "spTgt").FirstOrDefault();
                if (spTgt is not null && uint.TryParse(spTgt.Attribute("spid")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var spid))
                    return spid;
            }
        }
        return null;
    }

    private static void ReadClickGroup(XElement clickGroup, Slide slide, uint? triggerShapeId)
    {
        var innerTnLst = clickGroup.Element(P + "cTn")?.Element(P + "childTnLst");
        if (innerTnLst is null) return;

        // Determine trigger from the click group's stCondLst
        var trigger = GetTrigger(clickGroup.Element(P + "cTn")?.Element(P + "stCondLst"));

        foreach (var buildItem in EnumerateTimeNodeParElements(innerTnLst))
        {
            var anim = ReadBuildItem(buildItem, trigger, triggerShapeId);
            if (anim is not null)
                slide.Animations.Add(anim);
        }
    }

    /// <summary>
    /// round171 F1: enumerates the effective <c>p:par</c> nodes within a <c>childTnLst</c>, in
    /// document order, descending transparently into any <c>p:excl</c> or <c>p:seq</c> wrapper.
    /// ECMA-376's EG_TLTimeNodeList permits <c>p:par</c>, <c>p:excl</c>, and <c>p:seq</c> (among
    /// others) as siblings inside a childTnLst -- real PowerPoint emits a click-triggered "Play
    /// Media" animation wrapped in <c>p:excl</c> (to make playback exclusive) instead of the bare
    /// <c>p:par</c> every other click-triggered animation uses. The two call sites that used to
    /// scan only <c>.Elements(P + "par")</c> (the mainSeq/trigger-seq click-group level and the
    /// build-item level inside each click group) silently skipped any node nested in a
    /// <c>p:excl</c>/<c>p:seq</c> sibling -- permanently dropping that animation on save and
    /// desyncing the click number of every later click-triggered animation on the slide, because
    /// the wrapper's click slot was still consumed by the outer scan while its content vanished.
    /// FreeP does not model exclusivity/sequencing itself, so the wrapper is unwrapped rather than
    /// preserved verbatim: its <c>p:par</c> descendants are yielded as if they were direct children
    /// of <paramref name="childTnLst"/>, in the same document order, so the animation and the click
    /// step it occupies are both preserved instead of silently discarded.
    /// </summary>
    private static IEnumerable<XElement> EnumerateTimeNodeParElements(XElement childTnLst)
    {
        foreach (var child in childTnLst.Elements())
        {
            if (child.Name == P + "par")
            {
                yield return child;
            }
            else if (child.Name == P + "excl" || child.Name == P + "seq")
            {
                var nestedChildTnLst = child.Element(P + "cTn")?.Element(P + "childTnLst");
                if (nestedChildTnLst is null)
                    continue;

                foreach (var nested in EnumerateTimeNodeParElements(nestedChildTnLst))
                    yield return nested;
            }
        }
    }

    private static AnimationTrigger GetTrigger(XElement? stCondLst)
    {
        if (stCondLst is null) return AnimationTrigger.OnClick;
        var cond = stCondLst.Element(P + "cond");
        var delay = cond?.Attribute("delay")?.Value;
        if (delay == "indefinite") return AnimationTrigger.OnClick;
        if (delay == "0") return AnimationTrigger.WithPrevious;
        return AnimationTrigger.AfterPrevious;
    }

    private static ShapeAnimation? ReadBuildItem(XElement buildPar, AnimationTrigger outerTrigger, uint? triggerShapeId)
    {
        var cTn = buildPar.Element(P + "cTn");
        if (cTn is null) return null;

        // AC2/AC3/AF1: Read duration from the structural level the writer uses — the animCTn
        // which is the p:cTn direct child of childTnLst of the inner p:par (sibling of p:set).
        // This avoids picking a sub-behavior's dur (AC2) and naturally excludes the p:set
        // sentinel cTn dur="1" (AC3) because it is inside p:set, not a bare childTnLst child.
        // Writer structure (BuildBuildItemEl):
        //   p:par > p:cTn[presetClass/ID] > p:childTnLst >
        //     p:par > p:cTn[fill=hold] > p:childTnLst >
        //       animCTn (p:cTn with dur=anim.DurationMs)  ← read from here (FreeP round-trip)
        //       p:set > p:cBhvr > p:cTn (dur="1" sentinel) ← NOT touched
        //
        // AF1: Real PowerPoint emits p:animEffect/p:anim/p:set as children of innerChildTnLst,
        // NOT a bare p:cTn. The actual duration lives on the p:cTn inside p:cBhvr under those
        // elements. When the primary structural nav finds no direct p:cTn child, fall back to a
        // bounded descendant search within innerChildTnLst, excluding any p:cTn that has a p:set
        // ancestor (which would be the sentinel dur="1" on the p:set behavior element).
        int durationMs = 500;
        if (int.TryParse(cTn.Attribute("dur")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) && d > 0)
        {
            durationMs = d;
        }
        else
        {
            // Navigate structurally to the animCTn level (mirrors BuildBuildItemEl nesting).
            var innerPar = cTn.Element(P + "childTnLst")?.Element(P + "par");
            var innerParCTn = innerPar?.Element(P + "cTn");
            var innerChildTnLst = innerParCTn?.Element(P + "childTnLst");
            if (innerChildTnLst is not null)
            {
                // Primary: animCTn is a direct p:cTn child of innerChildTnLst (FreeP's own form).
                var animCTn = innerChildTnLst.Elements(P + "cTn").FirstOrDefault();
                if (animCTn is not null &&
                    int.TryParse(animCTn.Attribute("dur")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var animDur) && animDur >= 1)
                {
                    durationMs = animDur;
                }
                else
                {
                    // AF1 fallback: real PowerPoint nesting — dur is on a p:cTn inside p:cBhvr under
                    // p:animEffect/p:anim/p:set. Search descendants of innerChildTnLst for a p:cTn
                    // that has a dur attribute and is NOT inside a p:set element (sentinel exclusion).
                    var fallbackCTn = innerChildTnLst
                        .Descendants(P + "cTn")
                        .FirstOrDefault(c =>
                            c.Attribute("dur") != null &&
                            !c.Ancestors(P + "set").Any());
                    if (fallbackCTn is not null &&
                        int.TryParse(fallbackCTn.Attribute("dur")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fbDur) && fbDur >= 1)
                        durationMs = fbDur;
                }
            }
        }

        // Node type identifies the trigger independently of the start-condition delay.
        // Older FreeP wrote withEffect for both With Previous and After Previous.
        // Their positive delays are indistinguishable from genuine With Previous;
        // package properties are retained from arbitrary producers, not a version marker.
        // Prefer the OOXML node type rather than guessing from the delay.
        var delay = cTn.Element(P + "stCondLst")?.Element(P + "cond")?.Attribute("delay")?.Value;
        bool hasDelay = int.TryParse(delay, NumberStyles.Integer, CultureInfo.InvariantCulture, out int delayMs);
        var innerTrigger = delay == "indefinite" ? AnimationTrigger.OnClick : cTn.Attribute("nodeType")?.Value switch
        {
            "clickEffect" => AnimationTrigger.OnClick,
            "withEffect" => AnimationTrigger.WithPrevious,
            "afterEffect" => AnimationTrigger.AfterPrevious,
            _ => hasDelay ? (delayMs == 0 ? AnimationTrigger.WithPrevious : AnimationTrigger.AfterPrevious) : outerTrigger
        };
        if ((!hasDelay || delayMs == 0) && TryReadBehaviorDelay(buildPar, out var behaviorDelayMs))
            delayMs = behaviorDelayMs;

        // Check for motion path: look for p:animMotion anywhere in descendants.
        var animMotion = buildPar.Descendants(P + "animMotion").FirstOrDefault();
        if (animMotion is not null)
        {
            var motionRepeat = ReadRepeat(cTn);
            var motion = ReadMotionBuildItem(
                animMotion,
                buildPar,
                durationMs,
                innerTrigger,
                triggerShapeId,
                motionRepeat.Count,
                motionRepeat.Indefinite,
                ReadBoolean(cTn.Attribute("autoRev")?.Value));
            if (motion is not null)
                motion.DelayMs = delayMs;
            if (motion is not null && cTn.Attribute("autoRev") is null && FindSpTgt(buildPar) is { } motionTarget
                && uint.TryParse(motionTarget.Attribute("spid")?.Value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var motionShapeId)
                && ReadBehaviorAutoReverse(buildPar, motionShapeId) is { Count: 1 } motionFlags
                && motionFlags[0] is { ElementName: "animMotion", Enabled: true })
            {
                motion.AutoReverse = true;
                motion.BehaviorAutoReverse = motionFlags;
            }
            return motion;
        }

        // Preset entrance/emphasis/exit animation.
        var presetClass = cTn.Attribute("presetClass")?.Value;
        var presetIdStr = cTn.Attribute("presetID")?.Value;
        if (string.IsNullOrEmpty(presetClass)) return null;
        if (!int.TryParse(presetIdStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var presetId)) return null;

        var presetSubtype = cTn.Attribute("presetSubtype")?.Value;
        var spinRotations = presetClass == "emph" && presetId == 8
            ? buildPar.Descendants(P + "animRot").ToArray() : [];
        var preservedSpinRotationXml = spinRotations.Length == 0 ? null
            : new XElement(P + "childTnLst", spinRotations.Select(element => new XElement(element)))
                .ToString(SaveOptions.DisableFormatting);
        var scaleBehavior = ReadScaleBehavior(
            buildPar.Descendants(P + "animScale").FirstOrDefault());
        var preservedNumericBehaviorXml = presetClass == "emph" && presetId == 4
            ? buildPar.Descendants(P + "anim")
                .FirstOrDefault(element => element.Attribute("valueType")?.Value == "num")
                ?.ToString(SaveOptions.DisableFormatting)
            : null;
        var colorBehavior = buildPar.Descendants(P + "animClr")
            .FirstOrDefault();
        var lineColorBehavior = presetClass == "emph"
            && presetId == 7
            ? buildPar.Descendants(P + "animClr")
                .FirstOrDefault(element => element.Descendants(P + "attrName")
                    .Any(attribute => attribute.Value == "stroke.color"))
            : null;
        var fontStyleBehavior = presetClass == "emph"
            && presetId == 5
            ? buildPar.Descendants(P + "set")
                .FirstOrDefault(element => element.Descendants(P + "attrName")
                    .Any(attribute => attribute.Value == "style.fontWeight"))
            : null;
        var fontStyleTargets = fontStyleBehavior is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : buildPar.Descendants(P + "set")
                .Descendants(P + "attrName")
                .Select(element => element.Value)
                .ToHashSet(StringComparer.Ordinal);
        var isNativeFontStyle = fontStyleTargets.IsSupersetOf(new[]
        {
            "style.fontStyle",
            "style.fontWeight",
            "style.textDecorationUnderline",
        });
        var boldBehavior = presetClass == "emph" && presetId == 15
            ? buildPar.Descendants(P + "set")
                .FirstOrDefault(element => element.Descendants(P + "attrName")
                    .Any(attribute => attribute.Value == "style.fontWeight")
                    && element.Descendants(P + "strVal")
                        .Any(value => value.Attribute("val")?.Value == "bold"))
            : null;
        var underlineBehavior = presetClass == "emph" && presetId == 18
            ? buildPar.Descendants(P + "set")
                .FirstOrDefault(element => element.Descendants(P + "attrName")
                    .Any(attribute => attribute.Value == "style.textDecorationUnderline")
                    && element.Descendants(P + "strVal")
                        .Any(value => value.Attribute("val")?.Value == "true"))
            : null;
        var isNativeBold = boldBehavior is not null;
        var isNativeUnderline = underlineBehavior is not null;
        var nativeFontBehavior = fontStyleBehavior ?? boldBehavior ?? underlineBehavior;
        var isNativeFillColor = presetClass == "emph"
            && presetId == 1
            && colorBehavior?.Descendants(P + "attrName")
                .Any(element => element.Value == "fillcolor") == true;
        var isNativeLineColor = lineColorBehavior is not null;
        var preservedColorBehaviorXml = isNativeFillColor
            || isNativeLineColor
            ? null
            : colorBehavior?.ToString(SaveOptions.DisableFormatting);
        var preservedFillBehaviorXml = isNativeFillColor
            ? BuildPreservedFillBehaviorXml(colorBehavior!)
            : null;
        var preservedLineBehaviorXml = isNativeLineColor
            ? BuildPreservedFillBehaviorXml(lineColorBehavior!)
            : null;
        var preservedFontStyleBehaviorXml = isNativeFontStyle || isNativeBold || isNativeUnderline
            ? BuildPreservedFillBehaviorXml(nativeFontBehavior!)
            : null;
        var preservedIterationXml = isNativeBold || isNativeUnderline ||
            (presetClass is "entr" or "exit" && presetId == 10)
            ? buildPar.Descendants(P + "iterate").FirstOrDefault()
                ?.ToString(SaveOptions.DisableFormatting)
            : null;

        var repeatInfo = ReadRepeat(cTn);
        var autoReverse = ReadBoolean(cTn.Attribute("autoRev")?.Value);
        var acceleration = ReadTimingPercentage(cTn.Attribute("accel")?.Value);
        var deceleration = ReadTimingPercentage(cTn.Attribute("decel")?.Value);

        var spTgt = FindSpTgt(buildPar);
        if (spTgt is null) return null;
        if (!uint.TryParse(spTgt.Attribute("spid")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var shapeId)) return null;
        var (paragraphRangeStart, paragraphRangeEnd, characterRangeStart, characterRangeEnd, preservedTextTarget) =
            ReadTextTarget(spTgt);

        var (kind, preset) = PptxAnimationMap.OoxmlToAnimationPreset(presetClass, presetId);
        if (isNativeFillColor)
            preset = AnimationPreset.ChangeFillColor;
        else if (isNativeLineColor)
            preset = AnimationPreset.ChangeLineColor;
        else if (isNativeFontStyle)
            preset = AnimationPreset.ChangeFontStyle;
        else if (isNativeBold)
            preset = AnimationPreset.Bold;
        else if (isNativeUnderline)
            preset = AnimationPreset.Underline;
        if (presetClass == "emph" && presetId == 4 && scaleBehavior is null)
        {
            var numericTo = buildPar.Descendants(P + "anim")
                .FirstOrDefault(element => element.Attribute("valueType")?.Value == "num")
                ?.Attribute("to")?.Value;
            // r486: `scale >= 0` alone admits POSITIVE infinity -- .NET parses "Infinity" and
            // overflows "1e999" to it -- and this value comes straight off the file. An infinite
            // scale is then stored as the literal "Infinity" by AnimationScaleBehavior.Format and
            // written back out verbatim as x="Infinity", which is not a number in ST_Percentage: the
            // deck we SAVE is the one PowerPoint refuses. Sibling of r485, which guarded the string
            // parser; this site parses the double itself and so needed its own check.
            if (double.TryParse(numericTo, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale)
                && double.IsFinite(scale)
                && scale >= 0)
            {
                scaleBehavior = AnimationScaleBehavior.FromTo(scale);
            }
        }
        bool knownPreset = !isNativeFillColor
            && !isNativeBold
            && !isNativeUnderline
            && PptxAnimationMap.IsKnownOoxmlPreset(presetClass, presetId);
        if (preset == AnimationPreset.Grow)
            preset = AnimationAmountSemantics.ResolvePreset(preset, scaleBehavior);
        var behaviorAutoReverse = cTn.Attribute("autoRev") is null
            ? ReadBehaviorAutoReverse(buildPar, shapeId) : null;
        autoReverse |= behaviorAutoReverse is not null && behaviorAutoReverse.All(flag => flag.Enabled);
        var direction = AnimationAmountSemantics.IsGrowShrink(preset)
            ? null
            : PptxAnimationMap.SubtypeToAnimationDirection(presetSubtype, preset);
        var wheelSpokeCount = preset == AnimationPreset.Wheel
            ? ReadWheelSpokeCount(buildPar, cTn)
            : null;
        var authoredEffectSubtype = direction is null
            && (preset == AnimationPreset.Pulse
                || !AnimationAmountSemantics.IsGrowShrink(preset))
            && !string.IsNullOrWhiteSpace(presetSubtype)
            && !StringComparer.Ordinal.Equals(presetSubtype, "0")
                ? presetSubtype
                : null;

        return new ShapeAnimation
        {
            ShapeId        = shapeId,
            Kind           = kind,
            Preset         = preset,
            Trigger        = innerTrigger,
            DelayMs        = delayMs,
            DurationMs     = durationMs,
            RepeatCount    = repeatInfo.Count,
            RepeatIndefinitely = repeatInfo.Indefinite,
            AutoReverse    = autoReverse,
            BehaviorAutoReverse = behaviorAutoReverse,
            Acceleration   = acceleration,
            Deceleration   = deceleration,
            Direction      = direction,
            WheelSpokeCount = wheelSpokeCount,
            EffectSubtype  = authoredEffectSubtype,
            PreservedSpinRotationXml = preservedSpinRotationXml,
            PreservedSpinDurationMs = preservedSpinRotationXml is null ? null : durationMs,
            ScaleBehavior = scaleBehavior,
            PreservedColorBehaviorXml = preservedColorBehaviorXml,
            PreservedNumericBehaviorXml = preservedNumericBehaviorXml,
            PreservedFillBehaviorXml = preservedFillBehaviorXml,
            PreservedLineBehaviorXml = preservedLineBehaviorXml,
            PreservedFontStyleBehaviorXml = preservedFontStyleBehaviorXml,
            PreservedIterationXml = preservedIterationXml,
            TriggerShapeId = triggerShapeId,
            RawPresetClass = knownPreset ? null : presetClass,
            RawPresetId = knownPreset ? null : presetId,
            RawPresetSubtype = knownPreset ? null : presetSubtype,
            ParagraphRangeStart = paragraphRangeStart,
            ParagraphRangeEnd = paragraphRangeEnd,
            CharacterRangeStart = characterRangeStart,
            CharacterRangeEnd = characterRangeEnd,
            PreservedTextTargetXml = preservedTextTarget,
        };
    }

    private static (uint? ParagraphStart, uint? ParagraphEnd, uint? CharacterStart, uint? CharacterEnd, string? Preserved)
        ReadTextTarget(XElement spTgt)
    {
        var txEl = spTgt.Element(P + "txEl");
        if (txEl is null) return (null, null, null, null, null);
        var children = txEl.Elements().ToArray();
        if (children.Length == 1 && txEl.Attributes().All(a => a.IsNamespaceDeclaration)
            && txEl.Nodes().OfType<XText>().All(t => string.IsNullOrWhiteSpace(t.Value))
            && children[0].Attributes().All(a => a.IsNamespaceDeclaration || a.Name == "st" || a.Name == "end")
            && !children[0].HasElements && string.IsNullOrWhiteSpace(children[0].Value))
        {
            var range = children[0];
            var startText = range.Attribute("st")?.Value;
            var endText = range.Attribute("end")?.Value;
            if (range.Name == P + "pRg"
                && TryReadTextIndex(startText, out var ps)
                && TryReadTextIndex(endText, out var pe) && pe >= ps)
                return (ps, pe, null, null, null);
            if (range.Name == P + "charRg"
                && TryReadTextIndex(startText, out var cs)
                && TryReadTextIndex(endText, out var ce) && ce >= cs)
                return (null, null, cs, ce, null);
        }

        return (null, null, null, null, txEl.ToString(SaveOptions.DisableFormatting));
    }

    private static bool TryReadTextIndex(string? text, out uint value) =>
        uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private static string? BuildPreservedFillBehaviorXml(XElement colorBehavior)
    {
        var behaviorList = colorBehavior.AncestorsAndSelf(P + "childTnLst").FirstOrDefault();
        if (behaviorList is null)
            return colorBehavior.ToString(SaveOptions.DisableFormatting);

        return new XElement(
            P + "childTnLst",
            behaviorList.Elements().Select(element => new XElement(element)))
            .ToString(SaveOptions.DisableFormatting);
    }

    private static IReadOnlyList<AnimationBehaviorReverse>? ReadBehaviorAutoReverse(XElement buildPar, uint shapeId)
    {
        // Keep individual flags for mixed groups; promote only uniformly reversed groups.
        var behaviors = buildPar.Descendants(P + "cBhvr")
            .Where(behavior => behavior.Parent?.Name.LocalName is "animScale" or "animMotion"
                or "animRot" or "animClr" or "anim" or "animEffect")
            .Where(behavior => uint.TryParse(behavior.Element(P + "tgtEl")?.Element(P + "spTgt")
                ?.Attribute("spid")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
                && id == shapeId)
            .ToArray();
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var flags = behaviors.Select(behavior =>
        {
            var name = behavior.Parent!.Name.LocalName;
            var occurrence = occurrences.GetValueOrDefault(name);
            occurrences[name] = occurrence + 1;
            return new AnimationBehaviorReverse(name, occurrence,
                ReadBoolean(behavior.Element(P + "cTn")?.Attribute("autoRev")?.Value));
        }).ToArray();
        return flags.Any(flag => flag.Enabled) ? flags : null;
    }

    private static AnimationScaleBehavior? ReadScaleBehavior(XElement? animScale)
    {
        if (animScale is null)
            return null;

        var from = animScale.Element(P + "from");
        var to = animScale.Element(P + "to");
        var by = animScale.Element(P + "by");
        return new AnimationScaleBehavior
        {
            FromX = from?.Attribute("x")?.Value,
            FromY = from?.Attribute("y")?.Value,
            ToX = to?.Attribute("x")?.Value,
            ToY = to?.Attribute("y")?.Value,
            ByX = by?.Attribute("x")?.Value,
            ByY = by?.Attribute("y")?.Value,
            ZoomContents = animScale.Attribute("zoomContents") is { } zoom
                ? ReadBoolean(zoom.Value)
                : null,
        };
    }

    private static int? ReadWheelSpokeCount(XElement buildPar, XElement cTn)
    {
        foreach (var animEffect in buildPar.Descendants(P + "animEffect"))
        {
            var fromFilter = ReadWheelSpokeCountFromFilter(animEffect.Attribute("filter")?.Value);
            if (fromFilter is not null)
                return fromFilter;

            var fromAttr = ReadPositiveInt(animEffect.Attribute("spokes")?.Value);
            if (fromAttr is not null)
                return fromAttr;
        }

        var cTnSpokes = ReadPositiveInt(cTn.Attribute("spokes")?.Value);
        if (cTnSpokes is not null)
            return cTnSpokes;

        return buildPar
            .Descendants(P + "wheel")
            .Select(wheel => ReadPositiveInt(wheel.Attribute("spokes")?.Value))
            .FirstOrDefault(spokes => spokes is not null);
    }

    private static (double? Count, bool Indefinite) ReadRepeat(XElement cTn)
    {
        var value = cTn.Attribute("repeatCount")?.Value;
        if (string.Equals(value, "indefinite", StringComparison.OrdinalIgnoreCase))
            return (null, true);

        // Repeat counts are thousandths of a pass, unlike accel/decel percentages.
        if (!uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var scaled))
            return (null, false);

        return scaled > 0 ? (scaled / 1000.0, false) : (null, false);
    }

    private static bool ReadBoolean(string? value) =>
        OoxmlOnOffLexical.Parse(value, absentDefault: false, invalidDefault: false);

    private static int? ReadTimingPercentage(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, 0, 100000)
            : null;

    private static int? ReadWheelSpokeCountFromFilter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
            return null;

        var spokesIndex = filter.IndexOf("spokes", StringComparison.OrdinalIgnoreCase);
        if (spokesIndex < 0)
            return null;

        var equalsIndex = filter.IndexOf('=', spokesIndex);
        if (equalsIndex < 0)
            return null;

        var start = equalsIndex + 1;
        while (start < filter.Length && char.IsWhiteSpace(filter[start]))
            start++;

        var end = start;
        while (end < filter.Length && char.IsDigit(filter[end]))
            end++;

        return end > start
            ? ReadPositiveInt(filter[start..end])
            : null;
    }

    private static int? ReadPositiveInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed
            : null;

    private static ShapeAnimation? ReadMotionBuildItem(
        XElement animMotion, XElement buildPar,
        int durationMs, AnimationTrigger trigger, uint? triggerShapeId,
        double? repeatCount, bool repeatIndefinitely, bool autoReverse)
    {
        // p:animMotion has: path attr (mini-language), origin attr, cBhvr child with spTgt.
        var pathStr = animMotion.Attribute("path")?.Value ?? string.Empty;
        var origin  = animMotion.Attribute("origin")?.Value ?? "parent";
        var ptsTypes = animMotion.Attribute("ptsTypes")?.Value;

        // Target shape from p:cBhvr/p:tgtEl/p:spTgt
        var cBhvr = animMotion.Element(P + "cBhvr");
        var spTgt = cBhvr?.Element(P + "tgtEl")?.Element(P + "spTgt")
                 ?? FindSpTgt(buildPar);
        if (spTgt is null) return null;
        if (!uint.TryParse(spTgt.Attribute("spid")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var shapeId)) return null;
        var (paragraphStart, paragraphEnd, characterStart, characterEnd, preservedTarget) = ReadTextTarget(spTgt);

        // Duration from animMotion/cBhvr/cTn
        var cTnDur = cBhvr?.Element(P + "cTn")?.Attribute("dur")?.Value;
        if (cTnDur != null && int.TryParse(cTnDur, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) && d > 0)
            durationMs = d;

        var motion = ParseMotionPath(pathStr, origin, ptsTypes);

        return new ShapeAnimation
        {
            ShapeId        = shapeId,
            Kind           = AnimationKind.Motion,
            Preset         = AnimationPreset.Appear, // unused for motion
            Trigger        = trigger,
            DelayMs        = 0, // The enclosing effect supplies the start delay.
            DurationMs     = durationMs,
            RepeatCount    = repeatCount,
            RepeatIndefinitely = repeatIndefinitely,
            AutoReverse    = autoReverse,
            Acceleration   = ReadTimingPercentage(buildPar.Element(P + "cTn")?.Attribute("accel")?.Value),
            Deceleration   = ReadTimingPercentage(buildPar.Element(P + "cTn")?.Attribute("decel")?.Value),
            Motion         = motion,
            TriggerShapeId = triggerShapeId,
            ParagraphRangeStart = paragraphStart,
            ParagraphRangeEnd = paragraphEnd,
            CharacterRangeStart = characterStart,
            CharacterRangeEnd = characterEnd,
            PreservedTextTargetXml = preservedTarget,
        };
    }

    private static bool TryReadBehaviorDelay(XElement timingRoot, out int delayMs)
    {
        delayMs = 0;

        var behaviorCTn = timingRoot
            .Descendants(P + "cBhvr")
            .Where(cBhvr => !cBhvr.Ancestors(P + "set").Any())
            .Select(cBhvr => cBhvr.Element(P + "cTn"))
            .FirstOrDefault(cTn => cTn is not null);

        var delay = behaviorCTn?
            .Element(P + "stCondLst")?
            .Element(P + "cond")?
            .Attribute("delay")?
            .Value;

        return delay is not null
            && delay != "indefinite"
            && int.TryParse(delay, NumberStyles.Integer, CultureInfo.InvariantCulture, out delayMs)
            && delayMs >= 0;
    }

    /// <summary>
    /// Parses the OOXML motion-path mini-language into a <see cref="MotionPath"/>.
    /// Grammar: (M x,y | L x,y | C x1,y1 x2,y2 x,y | Z | E)*
    /// Coordinates are fractions of slide size (0..1), origin at shape center.
    /// Handles both spaced ("M 0 0") and packed ("M0 0") PowerPoint output.
    /// </summary>
    private static MotionPath ParseMotionPath(string pathStr, string origin, string? ptsTypes)
    {
        var mp = new MotionPath { Origin = origin, PtsTypes = ptsTypes };
        if (string.IsNullOrWhiteSpace(pathStr)) return mp;

        // Tokenise: split on whitespace + commas, then further split any token that
        // starts with a command letter immediately followed by a digit/sign (packed
        // form like "M0" → ["M", "0"] or "L-0.5" → ["L", "-0.5"]).
        // PowerPoint emits both spaced and packed strings depending on version.
        var rawTokens = pathStr
            .Replace(',', ' ')
            .Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        var tokenList = new List<string>(rawTokens.Length * 2);
        foreach (var raw in rawTokens)
        {
            // A command letter is one of: M L C Z E (case-insensitive).
            // If the first char is a letter and is followed by more chars, split it off.
            if (raw.Length > 1 && char.IsLetter(raw[0]))
            {
                tokenList.Add(raw[0].ToString());
                var rest = raw.Substring(1);
                if (!string.IsNullOrEmpty(rest))
                    tokenList.Add(rest);
            }
            else
            {
                tokenList.Add(raw);
            }
        }

        var tokens = tokenList;
        int count = tokens.Count;

        int i = 0;
        double currentX = 0, currentY = 0, startX = 0, startY = 0;
        while (i < count)
        {
            var cmd = tokens[i++];
            bool relative = cmd.Length == 1 && char.IsLower(cmd[0]);
            switch (cmd.ToUpperInvariant())
            {
                case "M":
                {
                    if (i + 1 >= count) break;
                    double x = ParsePathDouble(tokens[i++]);
                    double y = ParsePathDouble(tokens[i++]);
                    if (relative) { x += currentX; y += currentY; }
                    currentX = startX = x;
                    currentY = startY = y;
                    mp.Segments.Add(MotionPathSegment.MoveTo(x, y));
                    break;
                }
                case "L":
                {
                    if (i + 1 >= count) break;
                    double x = ParsePathDouble(tokens[i++]);
                    double y = ParsePathDouble(tokens[i++]);
                    if (relative) { x += currentX; y += currentY; }
                    currentX = x;
                    currentY = y;
                    mp.Segments.Add(MotionPathSegment.LineTo(x, y));
                    break;
                }
                case "C":
                {
                    if (i + 5 >= count) break;
                    double x1 = ParsePathDouble(tokens[i++]);
                    double y1 = ParsePathDouble(tokens[i++]);
                    double x2 = ParsePathDouble(tokens[i++]);
                    double y2 = ParsePathDouble(tokens[i++]);
                    double x  = ParsePathDouble(tokens[i++]);
                    double y  = ParsePathDouble(tokens[i++]);
                    if (relative)
                    {
                        x1 += currentX; y1 += currentY;
                        x2 += currentX; y2 += currentY;
                        x += currentX; y += currentY;
                    }
                    currentX = x;
                    currentY = y;
                    mp.Segments.Add(MotionPathSegment.CubicTo(x1, y1, x2, y2, x, y));
                    break;
                }
                case "Z":
                    mp.Segments.Add(MotionPathSegment.Close());
                    currentX = startX;
                    currentY = startY;
                    break;
                case "E":
                    return mp;
                // Silently skip unknown commands.
            }
        }

        return mp;
    }

    private static double ParsePathDouble(string s)
    {
        // r548: a non-finite path coordinate would propagate into custom-geometry rendering.
        if (double.TryParse(s.TrimEnd('f'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var v) && double.IsFinite(v))
            return v;
        return 0;
    }

    private static XElement? FindSpTgt(XElement root)
    {
        foreach (var el in root.Descendants(P + "spTgt"))
            return el;
        return null;
    }

    // ── Background ───────────────────────────────────────────────────────────────

    private static ShapeFill? ReadBackground(XElement bg, PresentationColorScheme scheme, PresentationTheme? theme)
    {
        // p:bgPr — explicit fill (solid/gradient/blip/pattern).
        var bgPr = bg.Element(P + "bgPr");
        if (bgPr is not null)
            return PptxColorReader.TryReadFill(bgPr, scheme);

        // p:bgRef — reference to a theme background-fill style (PowerPoint's Design > Variants >
        // Background Styles gallery, and Format Background's theme gradient/pattern presets).
        // Per ECMA-376, idx >= 1000 indexes theme.BackgroundFillStyles (a:bgFillStyleLst) using
        // (idx - 1000) as the 1-based index, substituting the bgRef's own color for the style
        // entry's phClr placeholder -- exactly the algorithm ResolveStyleMatrixFill already
        // implements for a shape's p:style/a:fillRef. All 12 of PowerPoint's built-in Background
        // Styles are gradients/patterns built from bgFillStyleLst, so resolving against the
        // format scheme (rather than reading a flat color) is required to render them correctly.
        var bgRef = bg.Element(P + "bgRef");
        if (bgRef is not null)
        {
            if (theme is not null)
            {
                var resolved = ResolveStyleMatrixFill(bgRef, theme, scheme);
                if (resolved is not null)
                    return resolved;
            }

            // No theme available, or the format scheme had no matching entry for this idx --
            // fall back to the bgRef's own color child (if any), then a bare idx-parity guess.
            var tac = PptxColorReader.TryReadColor(bgRef, scheme);
            if (tac is not null)
                return new ShapeFill.Solid(tac);
            if (int.TryParse(bgRef.Attribute("idx")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
            {
                // Approximate: use the theme background color (dk1 for odd indices, lt1 otherwise).
                var approxColor = (idx % 2 == 0)
                    ? scheme[ThemeColorSlot.Lt1]
                    : scheme[ThemeColorSlot.Dk1];
                return new ShapeFill.Solid(new ThemeAwareColor(approxColor));
            }
        }

        return null;
    }

    // ── Placeholder ───────────────────────────────────────────────────────────────

    private static Placeholder ReadPlaceholder(XElement ph)
    {
        var type = (ph.Attribute("type")?.Value ?? "body").ToLowerInvariant() switch
        {
            "title" => PlaceholderType.Title,
            "ctrtitle" => PlaceholderType.CenteredTitle,
            "subtitle" => PlaceholderType.SubTitle,
            "body" => PlaceholderType.Body,
            "dt" => PlaceholderType.DateTime,
            "ftr" => PlaceholderType.Footer,
            "sldnum" => PlaceholderType.SlideNumber,
            "hdr" => PlaceholderType.Header,
            "obj" => PlaceholderType.Object,
            "chart" => PlaceholderType.Chart,
            "tbl" => PlaceholderType.Table,
            "clipart" => PlaceholderType.ClipArt,
            "dgm" => PlaceholderType.Diagram,
            "media" => PlaceholderType.Media,
            "pic" => PlaceholderType.Picture,
            // Notes masters use an explicit sldImg placeholder for the slide thumbnail.
            // Keep it out of the Body lookup used for the notes text region.
            "sldimg" => PlaceholderType.Picture,
            _ => PlaceholderType.Body
        };

        int.TryParse(ph.Attribute("idx")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx);
        return new Placeholder { Type = type, Idx = idx };
    }

    // ── Layout type ───────────────────────────────────────────────────────────────

    private static SlideLayoutType MapLayoutType(string? typeStr) =>
        typeStr?.ToLowerInvariant() switch
        {
            "title" => SlideLayoutType.Title,
            "obj" or "tx" => SlideLayoutType.TitleContent,
            "titleonly" => SlideLayoutType.TitleOnly,
            "blank" => SlideLayoutType.Blank,
            "twocol" or "twoobj" or "twocontent" => SlideLayoutType.TwoContent,
            "pictx" or "picandcaption" => SlideLayoutType.PictureCaption,
            _ => SlideLayoutType.Custom
        };

    // ── tableStyles.xml reading ───────────────────────────────────────────────────

    /// <summary>
    /// Reads ppt/tableStyles.xml and populates the <paramref name="tableStyles"/> dictionary
    /// keyed by style GUID string (e.g. "{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}").
    /// Only fills/borders/text-color from the regions we care about for rendering are captured.
    /// </summary>
    private static void ReadTableStyles(
        ZipArchive archive, string path, PresentationColorScheme scheme,
        Dictionary<string, TableStyleData> tableStyles)
    {
        var xml = TryLoadXmlPart(archive, path);
        if (xml?.Root is null) return;

        foreach (var styleEl in xml.Root.Elements(A + "tblStyle"))
        {
            var styleId = styleEl.Attribute("styleId")?.Value;
            if (string.IsNullOrWhiteSpace(styleId)) continue;

            var data = new TableStyleData { StyleId = styleId };

            data.WholeTbl = ReadTableStyleEntry(styleEl.Element(A + "wholeTbl"), scheme, styleId, TableStyleRegion.Whole);
            data.FirstRow = ReadTableStyleEntry(styleEl.Element(A + "firstRow"), scheme, styleId, TableStyleRegion.FirstRow);
            data.LastRow  = ReadTableStyleEntry(styleEl.Element(A + "lastRow"),  scheme, styleId, TableStyleRegion.LastRow);
            data.FirstCol = ReadTableStyleEntry(styleEl.Element(A + "firstCol"), scheme, styleId, TableStyleRegion.FirstCol);
            data.LastCol  = ReadTableStyleEntry(styleEl.Element(A + "lastCol"),  scheme, styleId, TableStyleRegion.LastCol);
            data.Band1H   = ReadTableStyleEntry(styleEl.Element(A + "band1H"),   scheme, styleId, TableStyleRegion.Band1H);
            data.Band2H   = ReadTableStyleEntry(styleEl.Element(A + "band2H"),   scheme, styleId, TableStyleRegion.Band2H);
            data.Band1V   = ReadTableStyleEntry(styleEl.Element(A + "band1V"),   scheme, styleId, TableStyleRegion.Band1V);
            data.Band2V   = ReadTableStyleEntry(styleEl.Element(A + "band2V"),   scheme, styleId, TableStyleRegion.Band2V);

            tableStyles[styleId] = data;
        }
    }

    private enum TableStyleRegion
    {
        Whole,
        FirstRow,
        LastRow,
        FirstCol,
        LastCol,
        Band1H,
        Band2H,
        Band1V,
        Band2V
    }

    private static TableStyleEntry? ReadTableStyleEntry(
        XElement? regionEl,
        PresentationColorScheme scheme,
        string styleId,
        TableStyleRegion region)
    {
        if (regionEl is null) return null;

        var tcStyle = regionEl.Element(A + "tcStyle");
        var tcTxStyle = regionEl.Element(A + "tcTxStyle");

        ShapeFill? fill = null;
        ShapeOutline? border = null;
        ThemeAwareColor? textColor = null;

        if (tcStyle is not null)
        {
            // Fill comes from tcStyle/fill or tcStyle/fillRef (theme fill reference).
            var fillEl = tcStyle.Element(A + "fill");
            if (fillEl is not null)
                fill = PptxColorReader.TryReadFill(fillEl, scheme);

            fill = ApplyPowerPointBuiltInTableBandFillCompatibility(fill, scheme, styleId, region);

            // Border: use tcBdr/insideH and insideV for interior, or lnB for bottom etc.
            // Each side element (a:bottom etc.) wraps an a:ln child — pass the ln to TryReadOutline.
            var tcBdr = tcStyle.Element(A + "tcBdr");
            if (tcBdr is not null)
            {
                // Try common border elements: insideH/insideV for interior grid, then outer sides.
                // Each side is structured as: a:bottom/a:ln, a:left/a:ln, etc.
                static XElement? Ln(XElement? side) => side?.Element(
                    XName.Get("ln", "http://schemas.openxmlformats.org/drawingml/2006/main"));

                border = PptxColorReader.TryReadOutline(Ln(tcBdr.Element(A + "insideH")), scheme)
                      ?? PptxColorReader.TryReadOutline(Ln(tcBdr.Element(A + "insideV")), scheme)
                      ?? PptxColorReader.TryReadOutline(Ln(tcBdr.Element(A + "bottom")), scheme)
                      ?? PptxColorReader.TryReadOutline(Ln(tcBdr.Element(A + "left")),   scheme)
                      ?? PptxColorReader.TryReadOutline(Ln(tcBdr.Element(A + "top")),    scheme)
                      ?? PptxColorReader.TryReadOutline(Ln(tcBdr.Element(A + "right")),  scheme);
            }
        }

        if (tcTxStyle is not null)
        {
            // Text color: first try solidFill wrapper, then direct schemeClr/srgbClr child
            // (DrawingML allows direct color child of tcTxStyle without a solidFill wrapper).
            var solidFill = tcTxStyle.Element(A + "solidFill");
            if (solidFill is not null)
                textColor = PptxColorReader.TryReadColor(solidFill, scheme);
            else
                textColor = PptxColorReader.TryReadColor(tcTxStyle, scheme);
        }

        if (fill is null && border is null && textColor is null)
            return null;

        return new TableStyleEntry { Fill = fill, BorderOutline = border, TextColor = textColor };
    }

    private static ShapeFill? ApplyPowerPointBuiltInTableBandFillCompatibility(
        ShapeFill? fill,
        PresentationColorScheme scheme,
        string styleId,
        TableStyleRegion region)
    {
        const string mediumStyle2Accent1 = "{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}";
        if (!styleId.Equals(mediumStyle2Accent1, StringComparison.OrdinalIgnoreCase)
            || region is not (TableStyleRegion.Whole or TableStyleRegion.Band1H or TableStyleRegion.Band1V)
            || fill is not ShapeFill.Solid solid
            || solid.Color.SchemeColor is not { Slot: ThemeColorSlot.Accent1 } accent1)
        {
            return fill;
        }

        // PowerPoint keeps the built-in style's Accent 1 header, but renders its body
        // bands from Dark 2 with half the authored tint. Keep this compatibility rule
        // table-scoped so ordinary DrawingML tint consumers retain their existing meaning.
        var bodyTint = Math.Clamp(accent1.Tint * 0.5, 0.0, 1.0);
        var bodyRef = new SchemeColorRef
        {
            RoleName = "dk2",
            Slot = ThemeColorSlot.Dk2,
            LumMod = accent1.LumMod,
            LumOff = accent1.LumOff,
            Tint = bodyTint,
            Shade = accent1.Shade
        };
        var resolved = ThemeColorTransform.Apply(
            scheme[ThemeColorSlot.Dk2],
            bodyRef.LumMod,
            bodyRef.LumOff,
            bodyRef.Tint,
            bodyRef.Shade);
        return new ShapeFill.Solid(new ThemeAwareColor(resolved, bodyRef, solid.Color.Alpha));
    }

    // ── 18A: picture crop + colour effects ───────────────────────────────────────────

    /// <summary>
    /// Parses <c>a:srcRect</c> (crop) from <paramref name="blipFillEl"/> and colour-effect
    /// child elements of <paramref name="blip"/> into a <see cref="PictureFormat"/>.
    /// Returns null when neither crop nor any effect is present.
    /// </summary>
    private static PictureFormat? ReadPictureFormat(XElement? blipFillEl, XElement? blip)
    {
        var fmt = new PictureFormat();

        // ── Crop — a:blipFill/a:srcRect ──────────────────────────────────────────
        // l/t/r/b are in 1/1000 of a percent (100000 = 100%).  Divide by 100000 to get 0..1.
        var srcRect = blipFillEl?.Element(A + "srcRect");
        if (srcRect is not null)
        {
            fmt.CropLeft   = ParsePercentFraction(srcRect.Attribute("l")?.Value);
            fmt.CropTop    = ParsePercentFraction(srcRect.Attribute("t")?.Value);
            fmt.CropRight  = ParsePercentFraction(srcRect.Attribute("r")?.Value);
            fmt.CropBottom = ParsePercentFraction(srcRect.Attribute("b")?.Value);
        }

        // ── Colour effects — children of a:blip ──────────────────────────────────
        if (blip is not null)
        {
            // a:grayscl (no attributes)
            if (blip.Element(A + "grayscl") is not null)
                fmt.Grayscale = true;

            // a:biLevel thresh="50000"  (1/1000 %)
            var biLevel = blip.Element(A + "biLevel");
            if (biLevel is not null)
                fmt.BiLevelThreshold = ParsePercentFraction(biLevel.Attribute("thresh")?.Value);

            // a:lum bright="-10000" contrast="20000"
            var lum = blip.Element(A + "lum");
            if (lum is not null)
            {
                var bStr = lum.Attribute("bright")?.Value;
                var cStr = lum.Attribute("contrast")?.Value;
                if (bStr is not null)
                    fmt.Brightness = ParseSignedPercentFraction(bStr);
                if (cStr is not null)
                    fmt.Contrast = ParseSignedPercentFraction(cStr);
            }

            // a:alphaModFix amt="75000" (1/1000 %; 100000 = fully opaque = 1.0)
            var alphaFix = blip.Element(A + "alphaModFix");
            if (alphaFix is not null)
                fmt.AlphaModPct = ParsePercentFraction(alphaFix.Attribute("amt")?.Value);

            // a:duotone — Picture Format > Color > Recolor gallery (every preset other than "No
            // Recolor" serializes as a two-stop a:duotone). Not decomposed into a model per-color
            // pair; captured verbatim (like ArtisticEffectXml below) so it survives a save even
            // though FreeP doesn't render or edit it yet.
            var duotone = blip.Element(A + "duotone");
            if (duotone is not null)
                fmt.DuotoneXml = duotone.ToString(SaveOptions.DisableFormatting);

            // a:clrChange — Picture Format > Color > Set Transparent Color. Captured verbatim for
            // the same reason as a:duotone above.
            var clrChange = blip.Element(A + "clrChange");
            if (clrChange is not null)
                fmt.ClrChangeXml = clrChange.ToString(SaveOptions.DisableFormatting);

            // a:extLst/a:ext[@uri=a14 imgEffect] — Artistic Effects (Picture Format > Artistic
            // Effects: Pencil Sketch, Photocopy, Glow Diffused, Glass, Mosaic Bubbles, etc). Not
            // decomposed into a model per-effect; captured verbatim so it survives a save even
            // though FreeP doesn't render or edit it yet (matches the a14:artisticEffect ISO/IEC
            // 29500 transitional extension used exclusively for this feature).
            var artisticExt = blip.Element(A + "extLst")?.Elements(A + "ext")
                .FirstOrDefault(e => string.Equals(
                    e.Attribute("uri")?.Value, ArtisticEffectExtUri, StringComparison.OrdinalIgnoreCase)
                    && e.Element(A14 + "artisticEffect") is not null);
            if (artisticExt is not null)
                fmt.ArtisticEffectXml = artisticExt.ToString(SaveOptions.DisableFormatting);
        }

        // Return null when nothing was set so the caller can use null as "no format".
        return (fmt.HasCrop || fmt.HasColorEffect) ? fmt : null;
    }

    /// <summary>Parses an OOXML 1/1000-of-a-percent string to a 0..1 fraction (unsigned).</summary>
    private static double ParsePercentFraction(string? value)
    {
        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
            return 0;
        return v / 100_000.0;
    }

    /// <summary>Parses an OOXML 1/1000-of-a-percent string to a -1..1 fraction (signed, e.g. lum bright=).</summary>
    private static double ParseSignedPercentFraction(string? value)
    {
        if (!long.TryParse(value, NumberStyles.Integer | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var v))
            return 0;
        return v / 100_000.0;
    }

    // ── Value parsers ─────────────────────────────────────────────────────────────

    private static uint ParseUint(string? value) =>
        uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static long ParseLong(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static long? ParseLongNullable(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static string ReadAlternativeText(XElement? cNvPr)
        => cNvPr?.Attribute("descr")?.Value ?? string.Empty;

    private static string ReadAlternativeTextTitle(XElement? cNvPr)
        => cNvPr?.Attribute("title")?.Value ?? string.Empty;

    private static bool ReadDecorative(XElement? cNvPr)
    {
        var decorative = cNvPr?
            .Element(A + "extLst")
            ?.Elements(A + "ext")
            .Elements(Adec + "decorative")
            .FirstOrDefault();
        var value = decorative?.Attribute("val")?.Value;
        return decorative is not null && (value is null || ParseBoolean(value));
    }

    private static bool ReadHidden(XElement? cNvPr) =>
        cNvPr is not null && ParseBoolean(cNvPr.Attribute("hidden")?.Value);

    private static bool ParseBoolean(string? value)
        => value is "1"
            || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    private static bool? ParseNullableBoolean(string? value) =>
        value is null ? null : ParseBoolean(value);

    private static int? ParseNullableInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;

    private static long? ParseNullableLong(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;

    // Kept as the product-model adapter for non-theme DrawingML color helpers and source contracts.
    private static bool TryParseHex6(string? hex, out SrgbColor color)
    {
        color = default;
        if (!DrawingMlRgbColor.TryParseHexRgb(hex, out var rgb))
            return false;

        color = new SrgbColor(rgb.R, rgb.G, rgb.B);
        return true;
    }

    /// <summary>
    /// Reads the raw bytes of a zip entry. Returns null when the entry does not exist.
    /// </summary>
    private static byte[]? ReadEntryBytes(ZipArchive archive, string path)
    {
        var entry = FindEntry(archive, path);
        if (entry is null) return null;
        try
        {
            using var stream = entry.Open();
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
        catch { return null; }
    }

    /// <summary>
    /// Loads a part's XML, first resolving the entry's actual (possibly differently-cased) zip
    /// name via <see cref="FindEntry"/> -- OPC part-name comparison is case-insensitive even though
    /// zip entries themselves are case-sensitive (round173 F1). Falls back to the un-resolved
    /// <paramref name="path"/> when no entry matches at all, so <c>OpcXml.TryLoadXml</c> still
    /// degrades the same way it always has for a genuinely missing part.
    /// </summary>
    private static XDocument? TryLoadXmlPart(ZipArchive archive, string path) =>
        OpcXml.TryLoadXml(archive, FindEntry(archive, path)?.FullName ?? path);

    private static string ReadEntryText(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
