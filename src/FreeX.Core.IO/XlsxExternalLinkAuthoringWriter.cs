using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Globalization;

using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// R96-io-external-link-writer-1: FreeX's formula lexer/parser fully accepts a freshly TYPED
/// bracketed external-workbook reference (e.g. <c>='[Budget.xlsx]Sheet1'!A1</c>), but until this
/// writer nothing ever synthesized the supporting OOXML infrastructure Excel always writes
/// alongside such a formula -- the <c>xl/externalLinks/externalLinkN.xml</c> part (with its
/// <c>externalBook</c>/<c>sheetNames</c> scaffolding), that part's own <c>_rels</c>
/// <c>externalLinkPath</c> relationship, the <c>xl/_rels/workbook.xml.rels</c> <c>externalLink</c>
/// relationship, the <c>workbook.xml</c> <c>&lt;externalReferences&gt;</c>/<c>&lt;externalReference&gt;</c>
/// entry, and the <c>[Content_Types].xml</c> Override. Without this, a save emitted the literal
/// bracketed formula text with none of that backing -- a shape real Excel never produces on its own
/// (Excel always writes the externalLink part the moment such a formula is entered) -- leaving Edit
/// Links with nothing to show and the reference permanently orphaned.
/// <para>
/// Scoped to the realistic "typed directly into a cell" shape: the quoted FILENAME form
/// <c>'[Book.xlsx]Sheet1'!A1</c>. The sibling numeric unquoted/quoted form (<c>[1]Sheet1!A1</c> /
/// <c>'[1]Sheet1'!A1</c>) only ever addresses an ALREADY-existing external reference by its 1-based
/// position; with none existing there is no filename to synthesize a backing part for (and if one
/// does exist, it is already backed), so purely-numeric bracket content is left untouched -- still
/// resolving to #REF! exactly as before, same as any other genuinely dangling reference. Likewise
/// the external DEFINED-NAME shape (<c>'[Book.xlsx]'!TaxRate</c>, zero-length sheet segment) is left
/// for a follow-up; only the sheet-qualified cell/range shape is synthesized here.
/// </para>
/// <para>
/// Idempotent by construction: before synthesizing a new part for a given book name, this scans the
/// package's OWN already-written external-link infrastructure (freshly merged in by
/// <see cref="XlsxExternalLinkReferencePreserver"/> when the workbook has a source package, or simply
/// absent for a brand-new workbook) rather than any in-memory model, so a book already backed by a
/// part -- whether carried forward from a prior save or added earlier in this same pass -- is left
/// alone instead of accumulating a duplicate externalLinkN.xml on every subsequent save.
/// </para>
/// <para>
/// R126-io-external-link-sheetnames-extend-1: "already backed" is about the PART existing, not about
/// every sheet the live workbook now references being cataloged in it. A book already backed by an
/// existing externalLinkN.xml (carried forward from a prior save/source package) can have a
/// <c>sheetNames</c> list that only covers the sheet(s) referenced as of that link's last refresh; if
/// the user then types a formula against a DIFFERENT sheet of that same book, that sheet has nowhere
/// to go without this -- <c>ExternalSheetReferenceResolver.TryFindSheetIndex</c> can never find it, so
/// the reference silently fails to resolve, forever, surviving save/reload. So this also appends any
/// newly referenced sheet name missing from an already-backed book's existing <c>sheetNames</c> --
/// always at the END, so every existing sheet keeps its 0-based index (cached
/// <c>sheetDataSet/sheetData</c> entries key off that index; reordering would silently repoint a
/// genuinely cached value at the wrong sheet).
/// </para>
/// </summary>
internal static class XlsxExternalLinkAuthoringWriter
{
    private static readonly XNamespace WorkbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    private const string ExternalLinkRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/externalLink";
    private const string ExternalLinkPathRelationshipType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/externalLinkPath";
    private const string ExternalLinkContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.externalLink+xml";

    // Matches the shape Lexer.ReadQuotedSheetQualifier accepts and reduces to a bracketed
    // "[Book]Sheet" SheetQualifier token: a quoted span opening with "[", closing with "]", a sheet
    // name run (permitting the "''" doubled-apostrophe escape), and the closing quote immediately
    // followed by "!". The book segment deliberately excludes "'" -- a book name containing an
    // escaped apostrophe is a rare edge case this best-effort scan leaves unsynthesized rather than
    // mis-splitting (matches the class of heuristic RecalcEngine.ExternalWorkbookReferencePattern
    // already uses for the sibling "is this even shaped like an external reference" check).
    private static readonly Regex QuotedExternalReferencePattern = new(
        @"'\[([^\[\]']+)\]((?:[^']|'')*)'!",
        RegexOptions.Compiled);

    // R108-io-external-link-string-literal-false-positive-1: QuotedExternalReferencePattern is a raw-text
    // regex with no notion of Excel's actual token grammar -- it cannot tell a genuine bracketed external
    // reference (='[Budget.xlsx]Data'!A1) apart from the SAME bracket/quote/bang shape sitting inertly
    // inside a double-quoted STRING LITERAL (="'[Budget.xlsx]Data'!A1", which just evaluates to that
    // literal text with no external link involved at all -- e.g. a user documenting formula syntax, or a
    // CONCATENATE result). Both scan sites below must exclude any regex match that starts inside an
    // unescaped-double-quote-delimited run, or they will (1) synthesize a bogus externalLink part/
    // <externalReference> entry for a book the user never referenced, and (2) rewrite the matched text
    // INSIDE the string literal from the quoted-filename form to the numeric-ordinal form, mutating the
    // literal's actual value out from under the user on the very next save.
    private static List<(int Start, int End)> FindDoubleQuotedStringLiteralSpans(string text)
    {
        var spans = new List<(int Start, int End)>();
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] != '"')
            {
                i++;
                continue;
            }

            var start = i;
            i++;
            while (i < text.Length)
            {
                if (text[i] == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        // "" escape -- a literal quote character embedded in the string; the
                        // literal is still open.
                        i += 2;
                        continue;
                    }

                    i++; // consume the closing quote.
                    break;
                }

                i++;
            }

            spans.Add((start, i));
        }

        return spans;
    }

    private static bool IsIndexInsideAnySpan(List<(int Start, int End)> spans, int index)
    {
        foreach (var (start, end) in spans)
        {
            if (index >= start && index < end)
                return true;
        }

        return false;
    }

    /// <summary>Fresh-workbook (no source package) entry point -- opens its own archive.</summary>
    public static void Save(Stream packageStream, Workbook workbook)
    {
        var references = CollectDistinctReferences(workbook);
        if (references.Count == 0 && workbook.ExternalLinks.Count == 0)
            return;

        packageStream.Position = 0;
        using var archive = new ZipArchive(packageStream, ZipArchiveMode.Update, leaveOpen: true);
        Save(archive, workbook);
    }

    /// <summary>
    /// Source-package entry point -- called from <c>PreserveSourcePackageParts</c> against the
    /// already-open generated archive, right after <see cref="XlsxExternalLinkReferencePreserver"/>
    /// carries forward any pre-existing external links (so this pass's "already backed" scan sees
    /// them).
    /// </summary>
    public static void Save(ZipArchive archive, Workbook workbook)
    {
        var references = CollectDistinctReferences(workbook);
        if (references.Count == 0 && workbook.ExternalLinks.Count == 0)
            return;

        ReconcileExternalLinkModels(archive, workbook);
        if (references.Count > 0)
            Save(archive, references);
    }

    /// <summary>
    /// Makes the package's ordinal slots agree with Workbook.ExternalLinks. Models with a URI get a
    /// backed externalLink part; empty/dangling models keep their ordinal as an externalReference
    /// with a reserved but intentionally unbound relationship id. The current archive slot is the
    /// source of truth on every save: PackagePart is only refreshed after the relationship and its
    /// externalLinkPath target have been checked, so undo/save/redo can rematerialize a part whose
    /// prior PackagePart no longer exists in the current package snapshot.
    /// </summary>
    private static void ReconcileExternalLinkModels(ZipArchive archive, Workbook workbook)
    {
        var workbookEntry = archive.GetEntry("xl/workbook.xml");
        var workbookRelsEntry = archive.GetEntry("xl/_rels/workbook.xml.rels");
        if (workbookEntry is null || workbookRelsEntry is null)
            return;

        var workbookXml = XlsxPackageXmlEditor.LoadXml(workbookEntry);
        var workbookRoot = workbookXml.Root;
        if (workbookRoot is null)
            return;

        var workbookRelsXml = XlsxPackageXmlEditor.LoadXml(workbookRelsEntry);
        var externalReferences = workbookRoot.Element(WorkbookNs + "externalReferences");
        if (externalReferences is null)
        {
            externalReferences = new XElement(WorkbookNs + "externalReferences");
            workbookRoot.Add(externalReferences);
        }

        var referenceElements = externalReferences.Elements(WorkbookNs + "externalReference").ToList();
        if (referenceElements.Count > workbook.ExternalLinks.Count)
        {
            throw new InvalidDataException(
                "External workbook package ordinals outnumber the in-memory external-link models.");
        }

        var reservedIds = referenceElements
            .Select(element => element.Attribute(RelNs + "id")?.Value?.Trim())
            .Where(id => !string.IsNullOrEmpty(id))
            .Select(id => id!)
            .Concat((workbookRelsXml.Root?.Elements(PackageRelNs + "Relationship") ?? [])
                .Select(element => element.Attribute("Id")?.Value?.Trim())
                .Where(id => !string.IsNullOrEmpty(id))
                .Select(id => id!))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var reservedExternalReferenceRelIds = reservedIds.ToList();
        var nextPartNumber = GetNextExternalLinkPartNumber(archive);
        var workbookChanged = false;
        var relationshipsChanged = false;

        for (var index = 0; index < workbook.ExternalLinks.Count; index++)
        {
            var link = workbook.ExternalLinks[index];
            if (index == referenceElements.Count)
            {
                var placeholderId = MintUnusedRelationshipId(reservedIds);
                referenceElements.Add(new XElement(
                    WorkbookNs + "externalReference",
                    new XAttribute(RelNs + "id", placeholderId)));
                externalReferences.Add(referenceElements[^1]);
                reservedExternalReferenceRelIds.Add(placeholderId);
                workbookChanged = true;
            }
            else if (index > referenceElements.Count)
            {
                throw new InvalidDataException(
                    "External workbook links cannot be saved because an ordinal slot is missing.");
            }

            var reference = referenceElements[index];
            var relationshipId = reference.Attribute(RelNs + "id")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(relationshipId))
            {
                relationshipId = MintUnusedRelationshipId(reservedIds);
                reference.SetAttributeValue(RelNs + "id", relationshipId);
                reservedExternalReferenceRelIds.Add(relationshipId);
                workbookChanged = true;
            }

            var existing = ReadBackedExternalLinkAtOrdinal(
                archive,
                workbookRelsXml,
                relationshipId);
            if (string.IsNullOrWhiteSpace(link.TargetUri))
            {
                // This is a genuine missing/dangling ordinal placeholder. Keep its relationship
                // id reserved and unbound; inventing a target would make every later [n] resolve
                // against the wrong external workbook.
                link.PackagePart = existing?.PartPath ?? string.Empty;
                continue;
            }

            if (existing is { } current)
            {
                if (!string.Equals(current.TargetUri, link.TargetUri, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(current.TargetMode, link.TargetMode, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        $"External workbook ordinal {index + 1} is already backed by a different target.");
                }

                link.PackagePart = current.PartPath;
                continue;
            }

            // If PackagePart still exists elsewhere in this archive, the package and in-memory
            // lists disagree about which ordinal owns it. Do not duplicate or silently rebind it.
            if (!string.IsNullOrWhiteSpace(link.PackagePart) &&
                archive.GetEntry(link.PackagePart) is not null &&
                IsExternalLinkPartReferencedAtAnotherOrdinal(
                    archive,
                    workbookRelsXml,
                    referenceElements,
                    index,
                    link.PackagePart))
            {
                throw new InvalidDataException(
                    $"External workbook ordinal {index + 1} is out of sync with its previously saved package part.");
            }

            var partPath = $"xl/externalLinks/externalLink{nextPartNumber++}.xml";
            const string bookRelId = "rId1";
            var relId = XlsxPackageXmlEditor.EnsureRelationshipForPackagePart(
                workbookRelsXml,
                PackageRelNs,
                "xl/workbook.xml",
                partPath,
                ExternalLinkRelationshipType,
                reservedExternalReferenceRelIds);
            reservedIds.Add(relId);
            reservedExternalReferenceRelIds.Add(relId);
            reference.SetAttributeValue(RelNs + "id", relId);
            workbookChanged = true;
            relationshipsChanged = true;

            WriteExternalLinkModelPart(archive, partPath, link, bookRelId);
            XlsxPackageXmlEditor.EnsureSpecificContentType(archive, partPath, ExternalLinkContentType);
            link.PackagePart = partPath;
        }

        if (workbookChanged)
            XlsxPackageXmlEditor.ReplaceXml(archive, "xl/workbook.xml", workbookXml);
        if (relationshipsChanged)
            XlsxPackageXmlEditor.ReplaceXml(archive, "xl/_rels/workbook.xml.rels", workbookRelsXml);
    }

    private static string MintUnusedRelationshipId(HashSet<string> reservedIds)
    {
        var suffix = 1;
        string candidate;
        do
        {
            candidate = "rId" + suffix.ToString(CultureInfo.InvariantCulture);
            suffix++;
        }
        while (!reservedIds.Add(candidate));

        return candidate;
    }

    private static ExternalLinkBacking? ReadBackedExternalLinkAtOrdinal(
        ZipArchive archive,
        XDocument workbookRelsXml,
        string relationshipId)
    {
        var relationship = (workbookRelsXml.Root?.Elements(PackageRelNs + "Relationship") ?? [])
            .FirstOrDefault(element => string.Equals(
                element.Attribute("Id")?.Value?.Trim(), relationshipId, StringComparison.OrdinalIgnoreCase));
        if (relationship is null)
            return null;

        if (!string.Equals(
                relationship.Attribute("Type")?.Value?.Trim(),
                ExternalLinkRelationshipType,
                StringComparison.OrdinalIgnoreCase) ||
            string.Equals(relationship.Attribute("TargetMode")?.Value?.Trim(), "External", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"External workbook ordinal relationship '{relationshipId}' is bound to an unrelated package relationship.");
        }

        var packageTarget = relationship.Attribute("Target")?.Value;
        if (string.IsNullOrWhiteSpace(packageTarget))
            return null;

        var partPath = XlsxPackagePath.ResolveRelationshipTarget("xl/workbook.xml", packageTarget.Trim());
        if (archive.GetEntry(partPath) is null)
            return null;

        var externalRelsEntry = archive.GetEntry(XlsxPackagePath.GetRelationshipPartPath(partPath));
        if (externalRelsEntry is null)
            return null;

        var externalRelsXml = XlsxPackageXmlEditor.LoadXml(externalRelsEntry);
        var pathRelationship = (externalRelsXml.Root?.Elements(PackageRelNs + "Relationship") ?? [])
            .FirstOrDefault(element => string.Equals(
                element.Attribute("Type")?.Value?.Trim(), ExternalLinkPathRelationshipType, StringComparison.OrdinalIgnoreCase));
        var targetUri = pathRelationship?.Attribute("Target")?.Value;
        if (string.IsNullOrWhiteSpace(targetUri))
            return null;

        return new ExternalLinkBacking(
            partPath,
            targetUri,
            pathRelationship?.Attribute("TargetMode")?.Value?.Trim());
    }

    private static bool IsExternalLinkPartReferencedAtAnotherOrdinal(
        ZipArchive archive,
        XDocument workbookRelsXml,
        IReadOnlyList<XElement> references,
        int ordinal,
        string partPath)
    {
        var relationshipIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var relationship in workbookRelsXml.Root?.Elements(PackageRelNs + "Relationship") ?? [])
        {
            var target = relationship.Attribute("Target")?.Value?.Trim();
            var id = relationship.Attribute("Id")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(id))
                continue;

            string resolvedPart;
            try
            {
                resolvedPart = XlsxPackagePath.ResolveRelationshipTarget("xl/workbook.xml", target);
            }
            catch (FormatException)
            {
                continue;
            }

            if (string.Equals(resolvedPart, partPath, StringComparison.OrdinalIgnoreCase))
                relationshipIds.Add(id);
        }

        for (var index = 0; index < references.Count; index++)
        {
            if (index == ordinal)
                continue;
            var referenceId = references[index].Attribute(RelNs + "id")?.Value?.Trim();
            if (referenceId is not null && relationshipIds.Contains(referenceId) && archive.GetEntry(partPath) is not null)
                return true;
        }

        return false;
    }

    private readonly record struct ExternalLinkBacking(string PartPath, string TargetUri, string? TargetMode);

    private static void Save(ZipArchive archive, List<ExternalReferenceGroup> references)
    {
        var workbookEntry = archive.GetEntry("xl/workbook.xml");
        var workbookRelsEntry = archive.GetEntry("xl/_rels/workbook.xml.rels");
        if (workbookEntry is null || workbookRelsEntry is null)
            return;

        var workbookRelsXml = XlsxPackageXmlEditor.LoadXml(workbookRelsEntry);
        var alreadyBackedBookParts = CollectAlreadyBackedBookParts(archive, workbookRelsXml);
        var newReferences = references.Where(reference => !alreadyBackedBookParts.ContainsKey(reference.BookKey)).ToList();

        // R126-io-external-link-sheetnames-extend-1: for a book that IS already backed, make sure its
        // existing part's <sheetNames> catalog actually lists every sheet the live workbook's formulas
        // reference -- not just the sheet(s) it happened to cache at last refresh. See class doc comment.
        ExtendExistingBackedBookSheetNames(archive, alreadyBackedBookParts, references);

        var workbookXml = XlsxPackageXmlEditor.LoadXml(workbookEntry);
        var root = workbookXml.Root;
        if (root is null)
            return;

        var externalReferencesElement = root.Element(WorkbookNs + "externalReferences");

        if (newReferences.Count > 0)
        {
            if (externalReferencesElement is null)
            {
                externalReferencesElement = new XElement(WorkbookNs + "externalReferences");
                // Position doesn't need to be schema-exact here: both call sites (PreserveSourcePackageParts
                // and the fresh-workbook post-processing path) always run XlsxWorkbookSchemaNormalizer
                // afterward, which reorders every CT_Workbook child -- including externalReferences -- into
                // its required sequence position.
                root.Add(externalReferencesElement);
            }

            // R102-io-external-link-authoring-mint-collision-1: XlsxExternalLinkReferencePreserver can
            // have just written an <externalReference> whose r:id is a PLACEHOLDER -- deliberately left
            // unbacked by any Relationship element in workbookRelsXml, to mirror a dangling reference the
            // source package itself carried (see that class's own doc comment). EnsureRelationshipForPackagePart's
            // id-minting only scans workbookRelsXml's own Relationship elements, so without this it would
            // deterministically re-mint that SAME "next" id here -- minting a REAL Relationship for it and
            // leaving two sibling <externalReference> elements sharing one r:id, which the end-of-save
            // schema normalizer's dedup-by-r:id then silently collapses into a single ordinal slot.
            // Reserve every r:id already used by an existing <externalReference> element (backed or not)
            // so a freshly minted id here can never collide with one.
            var reservedExternalReferenceRelIds = externalReferencesElement
                .Elements(WorkbookNs + "externalReference")
                .Select(element => element.Attribute(RelNs + "id")?.Value?.Trim())
                .Where(id => !string.IsNullOrEmpty(id))
                .Select(id => id!)
                .ToList();

            var nextPartNumber = GetNextExternalLinkPartNumber(archive);
            foreach (var reference in newReferences)
            {
                var partPath = $"xl/externalLinks/externalLink{nextPartNumber}.xml";
                nextPartNumber++;

                var relId = XlsxPackageXmlEditor.EnsureRelationshipForPackagePart(
                    workbookRelsXml,
                    PackageRelNs,
                    "xl/workbook.xml",
                    partPath,
                    ExternalLinkRelationshipType,
                    reservedExternalReferenceRelIds);
                reservedExternalReferenceRelIds.Add(relId);
                externalReferencesElement.Add(new XElement(
                    WorkbookNs + "externalReference",
                    new XAttribute(RelNs + "id", relId)));

                WriteExternalLinkPart(archive, partPath, reference);
                XlsxPackageXmlEditor.EnsureSpecificContentType(archive, partPath, ExternalLinkContentType);
            }

            XlsxPackageXmlEditor.ReplaceXml(archive, "xl/workbook.xml", workbookXml);
            XlsxPackageXmlEditor.ReplaceXml(archive, "xl/_rels/workbook.xml.rels", workbookRelsXml);
        }

        // R104-io-external-link-formula-ordinal-1: a freshly typed external-workbook formula is still
        // sitting in the just-saved worksheet XML with its ORIGINAL quoted-filename bracket text (e.g.
        // '[Budget.xlsx]Data'!A1) -- XlsxFileAdapter.Save.cs/ClosedXML wrote that literal text verbatim,
        // with no notion of the externalReference ordinal this method just established (or already
        // found established) for that book. Real Excel never persists the filename inside a formula's
        // <f> text; it always stores the 1-based ordinal position of the matching <externalReference> in
        // workbook.xml (e.g. '[1]Data'!A1), translating to/from the friendly bracketed-filename form only
        // for formula-bar display. Left unrewritten, the saved package is internally self-contradictory
        // (workbook.xml declares external reference #1 for Budget.xlsx, but the formula that supposedly
        // drove that synthesis still spells the filename out), a shape Excel's own save path never
        // produces and is not guaranteed to load cleanly. Rewrite every such formula now that the final
        // ordinal for each book is known -- covers both a book synthesized just above AND one already
        // backed from an earlier save/source package, since either way the ordinal is now resolvable.
        if (externalReferencesElement is not null)
        {
            var bookKeyToOrdinal = BuildBookKeyOrdinals(archive, workbookRelsXml, externalReferencesElement);
            RewriteFormulaBookReferences(archive, bookKeyToOrdinal);
        }
    }

    // Resolves the final 1-based ordinal (matching Excel's '[n]' formula addressing, and
    // ExternalSheetReferenceResolver/Workbook.ExternalLinks' own 1-based indexing on load) for every
    // book backed by an <externalReference> element in the given (already-finalized-for-this-save)
    // container -- both pre-existing entries carried in from a source package/earlier save, and any
    // just appended above, since both are resolvable identically once their backing part/rels exist in
    // the archive and their r:id is registered in workbookRelsXml.
    internal static Dictionary<string, int> BuildBookKeyOrdinals(
        ZipArchive archive,
        XDocument workbookRelsXml,
        XElement externalReferencesElement)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var workbookRelationshipsById = BuildWorkbookRelationshipsById(workbookRelsXml);
        var ordinal = 0;
        foreach (var externalReference in externalReferencesElement.Elements(WorkbookNs + "externalReference"))
        {
            ordinal++;
            var relId = externalReference.Attribute(RelNs + "id")?.Value?.Trim();
            if (string.IsNullOrEmpty(relId))
                continue;

            var bookKey = ResolveBookKeyForWorkbookRelationshipId(archive, workbookRelationshipsById, relId);
            if (bookKey is not null)
                result.TryAdd(bookKey, ordinal);
        }

        return result;
    }

    private static Dictionary<string, XElement> BuildWorkbookRelationshipsById(XDocument workbookRelsXml)
    {
        var result = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var relationship in workbookRelsXml.Root?.Elements(PackageRelNs + "Relationship") ?? [])
        {
            var id = relationship.Attribute("Id")?.Value?.Trim();
            if (!string.IsNullOrEmpty(id))
            {
                // Preserve the document-order winner used by the former FirstOrDefault lookup.
                result.TryAdd(id, relationship);
            }
        }

        return result;
    }

    private static string? ResolveBookKeyForWorkbookRelationshipId(
        ZipArchive archive,
        IReadOnlyDictionary<string, XElement> workbookRelationshipsById,
        string relId)
    {
        if (!workbookRelationshipsById.TryGetValue(relId, out var relationship))
            return null;

        var target = relationship.Attribute("Target")?.Value;
        if (string.IsNullOrWhiteSpace(target))
            return null;

        var partPath = XlsxPackagePath.ResolveRelationshipTarget("xl/workbook.xml", target.Trim());
        var relsPath = XlsxPackagePath.GetRelationshipPartPath(partPath);
        var relsEntry = archive.GetEntry(relsPath);
        if (relsEntry is null)
            return null;

        var relsXml = XlsxPackageXmlEditor.LoadXml(relsEntry);
        var pathRelationship = relsXml.Root?
            .Elements(PackageRelNs + "Relationship")
            .FirstOrDefault(element => string.Equals(element.Attribute("Type")?.Value?.Trim(), ExternalLinkPathRelationshipType, StringComparison.OrdinalIgnoreCase));

        var bookTarget = pathRelationship?.Attribute("Target")?.Value;
        return string.IsNullOrWhiteSpace(bookTarget) ? null : NormalizeBookKey(bookTarget);
    }

    // Rewrites every persisted worksheet <f> whose text still carries the quoted-filename bracket form
    // for a book we can resolve an ordinal for, in place, to the numeric '[n]' form -- scans the actual
    // saved worksheet parts directly (rather than the in-memory model) since that is exactly the text
    // XlsxFileAdapter.Save.cs/ClosedXML already committed to the package and the only thing left to fix.
    private static void RewriteFormulaBookReferences(ZipArchive archive, IReadOnlyDictionary<string, int> bookKeyToOrdinal)
    {
        if (bookKeyToOrdinal.Count == 0)
            return;

        foreach (var entry in archive.Entries.Where(XlsxPackagePath.IsWorksheetXmlEntry).ToList())
        {
            var worksheetXml = XlsxPackageXmlEditor.LoadXml(entry);
            var root = worksheetXml.Root;
            if (root is null)
                continue;

            var worksheetNs = root.Name.Namespace;
            var sheetData = root.Element(worksheetNs + "sheetData");
            if (sheetData is null)
                continue;

            var changed = false;
            foreach (var formula in sheetData.Elements(worksheetNs + "row").Elements(worksheetNs + "c").Elements(worksheetNs + "f"))
            {
                var text = formula.Value;
                if (string.IsNullOrEmpty(text) || !QuotedExternalReferencePattern.IsMatch(text))
                    continue;

                var stringLiteralSpans = FindDoubleQuotedStringLiteralSpans(text);
                var rewritten = QuotedExternalReferencePattern.Replace(text, match =>
                {
                    if (IsIndexInsideAnySpan(stringLiteralSpans, match.Index))
                        return match.Value; // sits inside a string literal -- not a real reference, leave verbatim.

                    var book = match.Groups[1].Value;
                    if (book.Length == 0 || book.All(char.IsAsciiDigit))
                        return match.Value; // already the numeric-ordinal form -- leave untouched.

                    if (!bookKeyToOrdinal.TryGetValue(NormalizeBookKey(book), out var ordinal))
                        return match.Value; // no resolvable backing (shouldn't happen) -- leave verbatim.

                    return $"'[{ordinal}]{match.Groups[2].Value}'!";
                });

                if (!string.Equals(rewritten, text, StringComparison.Ordinal))
                {
                    formula.Value = rewritten;
                    changed = true;
                }
            }

            if (changed)
                XlsxPackageXmlEditor.ReplaceXml(archive, entry.FullName, worksheetXml);
        }
    }

    private static void WriteExternalLinkPart(ZipArchive archive, string partPath, ExternalReferenceGroup reference)
    {
        const string bookRelId = "rId1";
        var externalBook = new XElement(
            WorkbookNs + "externalBook",
            new XAttribute(RelNs + "id", bookRelId));

        if (reference.SheetNames.Count > 0)
        {
            externalBook.Add(new XElement(
                WorkbookNs + "sheetNames",
                reference.SheetNames.Select(name => new XElement(
                    WorkbookNs + "sheetName",
                    new XAttribute("val", name)))));
        }

        var externalLinkXml = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(
                WorkbookNs + "externalLink",
                new XAttribute(XNamespace.Xmlns + "r", RelNs),
                externalBook));
        XlsxPackageXmlEditor.ReplaceXml(archive, partPath, externalLinkXml);

        var relsPath = XlsxPackagePath.GetRelationshipPartPath(partPath);
        var relsXml = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(
                PackageRelNs + "Relationships",
                new XElement(
                    PackageRelNs + "Relationship",
                    new XAttribute("Id", bookRelId),
                    new XAttribute("Type", ExternalLinkPathRelationshipType),
                    new XAttribute("Target", reference.Book),
                    new XAttribute("TargetMode", "External"))));
        XlsxPackageXmlEditor.ReplaceXml(archive, relsPath, relsXml);
    }

    private static void WriteExternalLinkModelPart(
        ZipArchive archive,
        string partPath,
        ExternalLinkModel link,
        string bookRelationshipId)
    {
        var externalBook = new XElement(
            WorkbookNs + "externalBook",
            new XAttribute(RelNs + "id", bookRelationshipId));

        if (link.SheetNames.Count > 0)
        {
            externalBook.Add(new XElement(
                WorkbookNs + "sheetNames",
                link.SheetNames.Select(name => new XElement(
                    WorkbookNs + "sheetName",
                    new XAttribute("val", name)))));
        }

        if (link.DefinedNames.Count > 0)
        {
            externalBook.Add(new XElement(
                WorkbookNs + "definedNames",
                link.DefinedNames.Select(name => new XElement(
                    WorkbookNs + "definedName",
                    new XAttribute("name", name.Name),
                    name.RefersTo is null ? null : new XAttribute("refersTo", name.RefersTo),
                    name.SheetId is { } sheetId
                        ? new XAttribute("sheetId", sheetId.ToString(CultureInfo.InvariantCulture))
                        : null))));
        }

        var sheetData = link.CachedSheetData
            .Select(WriteExternalCachedSheetData)
            .Where(static element => element is not null)
            .Cast<XElement>()
            .ToList();
        if (sheetData.Count > 0)
        {
            externalBook.Add(new XElement(
                WorkbookNs + "sheetDataSet",
                sheetData));
        }

        var externalLinkXml = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(
                WorkbookNs + "externalLink",
                new XAttribute(XNamespace.Xmlns + "r", RelNs),
                externalBook));
        XlsxPackageXmlEditor.ReplaceXml(archive, partPath, externalLinkXml);

        var relsPath = XlsxPackagePath.GetRelationshipPartPath(partPath);
        var relationship = new XElement(
            PackageRelNs + "Relationship",
            new XAttribute("Id", bookRelationshipId),
            new XAttribute("Type", ExternalLinkPathRelationshipType),
            new XAttribute("Target", link.TargetUri!),
            string.IsNullOrWhiteSpace(link.TargetMode)
                ? null
                : new XAttribute("TargetMode", link.TargetMode));
        var relsXml = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(PackageRelNs + "Relationships", relationship));
        XlsxPackageXmlEditor.ReplaceXml(archive, relsPath, relsXml);
    }

    private static XElement? WriteExternalCachedSheetData(ExternalCachedSheetModel sheet)
    {
        var validValues = sheet.Values
            .Where(pair => pair.Key.Row is >= 1 and <= CellAddress.MaxRow &&
                           pair.Key.Col is >= 1 and <= CellAddress.MaxCol)
            .OrderBy(static pair => pair.Key.Row)
            .ThenBy(static pair => pair.Key.Col)
            .ToList();
        if (validValues.Count == 0)
            return null;

        var rows = validValues
            .GroupBy(static pair => pair.Key.Row)
            .Select(group => new XElement(
                WorkbookNs + "row",
                new XAttribute("r", group.Key.ToString(CultureInfo.InvariantCulture)),
                group.Select(pair => WriteExternalCachedCell(pair.Key.Row, pair.Key.Col, pair.Value))));

        return new XElement(
            WorkbookNs + "sheetData",
            new XAttribute("sheetId", sheet.SheetId.ToString(CultureInfo.InvariantCulture)),
            rows);
    }

    private static XElement? WriteExternalCachedCell(uint row, uint col, ScalarValue value)
    {
        var address = CellAddress.NumberToColumnName(col) + row.ToString(CultureInfo.InvariantCulture);
        return value switch
        {
            NumberValue number when double.IsFinite(number.Value) => new XElement(
                WorkbookNs + "cell",
                new XAttribute("r", address),
                new XElement(WorkbookNs + "v", number.Value.ToString("G17", CultureInfo.InvariantCulture))),
            DateTimeValue date when double.IsFinite(date.Value) => new XElement(
                WorkbookNs + "cell",
                new XAttribute("r", address),
                new XElement(WorkbookNs + "v", date.Value.ToString("G17", CultureInfo.InvariantCulture))),
            TextValue text => new XElement(
                WorkbookNs + "cell",
                new XAttribute("r", address),
                new XAttribute("t", "str"),
                new XElement(WorkbookNs + "v", text.Value)),
            BoolValue boolean => new XElement(
                WorkbookNs + "cell",
                new XAttribute("r", address),
                new XAttribute("t", "b"),
                new XElement(WorkbookNs + "v", boolean.Value ? "1" : "0")),
            ErrorValue error => new XElement(
                WorkbookNs + "cell",
                new XAttribute("r", address),
                new XAttribute("t", "e"),
                new XElement(WorkbookNs + "v", error.Code)),
            _ => null,
        };
    }

    // Returns every book already backed by an existing <externalReference>'s part, keyed by
    // NormalizeBookKey(bookTarget) -> that part's package path (e.g. "xl/externalLinks/externalLink1.xml"),
    // so callers can both test "is this book already backed" (ContainsKey) and, for R126, go straighten
    // that existing part's <sheetNames> catalog.
    private static Dictionary<string, string> CollectAlreadyBackedBookParts(ZipArchive archive, XDocument workbookRelsXml)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var externalLinkRelationships = workbookRelsXml.Root?
            .Elements(PackageRelNs + "Relationship")
            .Where(relationship =>
                string.Equals(relationship.Attribute("Type")?.Value?.Trim(), ExternalLinkRelationshipType, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(relationship.Attribute("TargetMode")?.Value?.Trim(), "External", StringComparison.OrdinalIgnoreCase))
            .ToList() ?? [];

        foreach (var relationship in externalLinkRelationships)
        {
            var target = relationship.Attribute("Target")?.Value;
            if (string.IsNullOrWhiteSpace(target))
                continue;

            var partPath = XlsxPackagePath.ResolveRelationshipTarget("xl/workbook.xml", target.Trim());
            var relsPath = XlsxPackagePath.GetRelationshipPartPath(partPath);
            var relsEntry = archive.GetEntry(relsPath);
            if (relsEntry is null)
                continue;

            var relsXml = XlsxPackageXmlEditor.LoadXml(relsEntry);
            foreach (var pathRelationship in relsXml.Root?.Elements(PackageRelNs + "Relationship") ?? [])
            {
                if (!string.Equals(pathRelationship.Attribute("Type")?.Value?.Trim(), ExternalLinkPathRelationshipType, StringComparison.OrdinalIgnoreCase))
                    continue;

                var bookTarget = pathRelationship.Attribute("Target")?.Value;
                if (!string.IsNullOrWhiteSpace(bookTarget))
                    result.TryAdd(NormalizeBookKey(bookTarget), partPath);
            }
        }

        return result;
    }

    // R126-io-external-link-sheetnames-extend-1: for every reference whose book resolves to an
    // ALREADY-backed part (bookKeyToPartPath), append any sheet name the live workbook's formulas
    // reference that the part's existing <sheetNames> doesn't already list -- always at the end, so
    // every pre-existing entry keeps its 0-based index (see class doc comment for why). References
    // for a book that is NOT already backed are silently skipped here; those get their part freshly
    // synthesized (with the full sheet list baked in from the start) by the newReferences path in Save.
    private static void ExtendExistingBackedBookSheetNames(
        ZipArchive archive,
        IReadOnlyDictionary<string, string> bookKeyToPartPath,
        List<ExternalReferenceGroup> references)
    {
        foreach (var reference in references)
        {
            if (!bookKeyToPartPath.TryGetValue(reference.BookKey, out var partPath))
                continue;

            var partEntry = archive.GetEntry(partPath);
            if (partEntry is null)
                continue;

            var partXml = XlsxPackageXmlEditor.LoadXml(partEntry);
            var externalBook = partXml.Root?.Element(WorkbookNs + "externalBook");
            if (externalBook is null)
                continue;

            var sheetNamesElement = externalBook.Element(WorkbookNs + "sheetNames");
            var existingSheetNames = sheetNamesElement?
                .Elements(WorkbookNs + "sheetName")
                .Select(element => element.Attribute("val")?.Value ?? "")
                .ToList() ?? [];

            var missingSheetNames = reference.SheetNames
                .Where(name => !existingSheetNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                .ToList();
            if (missingSheetNames.Count == 0)
                continue;

            if (sheetNamesElement is null)
            {
                sheetNamesElement = new XElement(WorkbookNs + "sheetNames");
                // ECMA-376 §18.14.9 CT_ExternalBook orders sheetNames before definedNames/sheetDataSet/
                // extLst, and this writer never emits a preceding sibling for externalBook, so the
                // freshly created sheetNames element is always schema-safe as the first child.
                externalBook.AddFirst(sheetNamesElement);
            }

            foreach (var name in missingSheetNames)
            {
                sheetNamesElement.Add(new XElement(WorkbookNs + "sheetName", new XAttribute("val", name)));
            }

            XlsxPackageXmlEditor.ReplaceXml(archive, partPath, partXml);
        }
    }

    private static int GetNextExternalLinkPartNumber(ZipArchive archive)
    {
        const string prefix = "xl/externalLinks/externalLink";
        const string suffix = ".xml";
        var highestExisting = archive.Entries
            .Select(entry => entry.FullName)
            .Where(name =>
                name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            .Select(name => int.TryParse(name[prefix.Length..^suffix.Length], NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0)
            .DefaultIfEmpty(0)
            .Max();

        return highestExisting + 1;
    }

    private static List<ExternalReferenceGroup> CollectDistinctReferences(Workbook workbook)
    {
        var order = new List<string>();
        var groups = new Dictionary<string, (string Book, List<string> SheetNames)>(StringComparer.OrdinalIgnoreCase);

        foreach (var sheet in workbook.Sheets)
        {
            foreach (var pair in sheet.GetOccupiedCellMap())
            {
                var formulaText = pair.Value.FormulaText;
                if (string.IsNullOrEmpty(formulaText))
                    continue;

                var stringLiteralSpans = FindDoubleQuotedStringLiteralSpans(formulaText);
                foreach (Match match in QuotedExternalReferencePattern.Matches(formulaText))
                {
                    // The match sits inside a double-quoted STRING LITERAL (e.g. ="'[Budget.xlsx]Data'!A1")
                    // rather than being an actual reference token -- Excel evaluates that formula to the
                    // literal text with no external link involved. Don't synthesize backing for it.
                    if (IsIndexInsideAnySpan(stringLiteralSpans, match.Index))
                        continue;

                    var book = match.Groups[1].Value;
                    var sheetName = match.Groups[2].Value.Replace("''", "'");
                    if (book.Length == 0 || sheetName.Length == 0)
                        continue;

                    // Purely-numeric bracket content ("[1]Sheet1'!A1") addresses an EXISTING external
                    // reference by 1-based position -- there is no filename to synthesize a backing
                    // part for when none exists, and when one does exist it's already backed. See the
                    // class doc comment.
                    if (book.All(char.IsAsciiDigit))
                        continue;

                    var key = NormalizeBookKey(book);
                    if (!groups.TryGetValue(key, out var group))
                    {
                        group = (book, new List<string>());
                        groups[key] = group;
                        order.Add(key);
                    }

                    if (!group.SheetNames.Contains(sheetName, StringComparer.OrdinalIgnoreCase))
                        group.SheetNames.Add(sheetName);
                }
            }
        }

        return order
            .Select(key => new ExternalReferenceGroup(key, groups[key].Book, groups[key].SheetNames))
            .ToList();
    }

    // R143-io-external-link-authoring-path-collision-1: this key MUST distinguish two different
    // external workbooks that happen to share only their filename (e.g. "C:\Data\2024\Budget.xlsx"
    // vs "C:\Data\2025\Budget.xlsx") -- they are different source books with independently cached
    // values, and must land in two separate <externalReference> ordinal slots backed by two separate
    // externalLinkN.xml parts. Stripping down to the filename here previously collapsed them into
    // one group/one part, silently repointing one book's formulas at the other book's cached data.
    // Keep the FULL book text (case-insensitive, matching every dictionary/HashSet this key feeds
    // into), only trimming incidental whitespace -- never trim away the directory.
    private static string NormalizeBookKey(string book) => book.Trim();

    private readonly record struct ExternalReferenceGroup(string BookKey, string Book, List<string> SheetNames);
}
