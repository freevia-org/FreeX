using System.Runtime.CompilerServices;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// "Excel Binary Workbook" (.xlsb, BIFF12) adapter. An .xlsb file is the same OPC package as an
/// .xlsm -- themes, drawings, charts, pictures, VML, document properties and the VBA project are
/// identical parts -- with the SpreadsheetML parts (workbook, worksheets, styles, shared strings,
/// comments) stored as BIFF12 record streams instead of XML.
/// <para>
/// Saving writes the workbook through the macro-preserving <see cref="XlsxFileAdapter"/> pipeline
/// and re-encodes the SpreadsheetML parts as BIFF12 (<see cref="XlsbPackageWriter"/>). Opening does
/// the reverse (<see cref="XlsbPackageReader"/>) and loads the result through the same .xlsx
/// pipeline, so formulas, styles, names, merges, validation and comments survive a round trip. A
/// file the native reader cannot decode falls back to the values-only legacy reader.
/// </para>
/// </summary>
public sealed class XlsbFileAdapter : IFileAdapter, IWarningCollectingFileAdapter
{
    private const string XlsmMainContentType = "application/vnd.ms-excel.sheet.macroEnabled.main+xml";

    private const string ValuesOnlySourceSaveMessage =
        "This workbook was opened as values only, so saving it in the Excel Binary format would " +
        "overwrite the original file's formulas and formatting. Use Save As to save a copy in another format.";

    private const string CannotSaveBackWarning =
        "[xlsb]: So that the original file keeps that content, this workbook cannot be saved back to .xlsb. " +
        "Use Save As to save a copy in another format.";

    private const string LossySourceSaveMessage =
        "This workbook was opened from an .xlsb file that has content FreeX cannot keep yet ({0}). " +
        "Saving it in the Excel Binary format would overwrite the original file without that content. " +
        "Use Save As to save a copy in another format.";

    // Workbooks whose .xlsb source had content the reader left out (see XlsbPackageReader's
    // warnings): saving them back to .xlsb would silently drop it from the original file.
    private static readonly ConditionalWeakTable<Workbook, IReadOnlyList<string>> LossySources = new();

    private readonly XlsxFileAdapter _xlsx = new();
    private readonly LegacyXlsFileAdapter _legacy = new();

    public string Extension => ".xlsb";
    public string FormatName => "Excel Binary Workbook";

    public IReadOnlyList<FileFormatDescriptor> Formats { get; } =
    [
        new FileFormatDescriptor(".xlsb", "Excel Binary Workbook", CanOpen: true, CanSave: true)
    ];

    public Workbook Load(Stream stream) => LoadWithWarnings(stream).Workbook;

    /// <summary>Loads an .xlsb workbook and returns any features that could not be read.</summary>
    public XlsxLoadResult LoadWithWarnings(Stream stream) => LoadWithWarnings(stream, inspectFeatures: false);

    public XlsxLoadResult LoadWithWarnings(Stream stream, bool inspectFeatures)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var bytes = buffer.ToArray();

        IReadOnlyList<string> readerWarnings;
        using var package = new MemoryStream();
        try
        {
            using var source = new MemoryStream(bytes, writable: false);
            readerWarnings = XlsbPackageReader.Convert(source, package);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or XlsbFormulaException
                                       or ArgumentException or InvalidOperationException
                                       or IndexOutOfRangeException or FormatException)
        {
            using var fallback = new MemoryStream(bytes, writable: false);
            return _legacy.LoadWithWarnings(fallback);
        }

        package.Position = 0;
        var result = _xlsx.LoadWithWarnings(package, inspectFeatures);
        if (readerWarnings.Count == 0)
            return result;
        LossySources.AddOrUpdate(result.Workbook, readerWarnings);
        return result with { Warnings = [.. readerWarnings, CannotSaveBackWarning, .. result.Warnings] };
    }

    /// <summary>True when the workbook came from an .xlsb file whose content FreeX could not all read.</summary>
    public static bool HasUnreadSourceContent(Workbook workbook) => LossySources.TryGetValue(workbook, out _);

    private static string DescribeLoss(IReadOnlyList<string> warnings)
    {
        // Reader warnings read "[xlsb]: <what> ... left out." -- keep the "<what>" part.
        var items = warnings
            .Select(w => w.StartsWith("[xlsb]: ", StringComparison.Ordinal) ? w["[xlsb]: ".Length..] : w)
            .Select(w => w.Split(" are not read", 2)[0].Split(" is not read", 2)[0].Split(" could not be read", 2)[0].Split(" or another sheet type", 2)[0].TrimEnd('.'))
            .Distinct(StringComparer.Ordinal)
            .Take(4);
        return string.Join("; ", items);
    }

    public void Save(Workbook workbook, Stream stream) => SaveWithWarnings(workbook, stream);

    public XlsxSaveResult SaveWithWarnings(Workbook workbook, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(stream);
        if (LegacyXlsFileAdapter.IsValuesOnly(workbook))
            throw new NotSupportedException(ValuesOnlySourceSaveMessage);
        if (LossySources.TryGetValue(workbook, out var lost))
            throw new NotSupportedException(string.Format(System.Globalization.CultureInfo.InvariantCulture, LossySourceSaveMessage, DescribeLoss(lost)));

        using var xlsx = new MemoryStream();
        var result = XlsxDerivedFormatSaveWorkflow.Save(
            _xlsx, workbook, xlsx, XlsmMainContentType, preserveVbaProject: true, collectWarnings: true);

        xlsx.Position = 0;
        using var xlsb = new MemoryStream();
        var conversionWarnings = XlsbPackageWriter.Convert(xlsx, xlsb);

        xlsb.Position = 0;
        SaveStreamPreparer.TruncateFromCurrentPosition(stream);
        xlsb.CopyTo(stream);

        if (conversionWarnings.Count == 0)
            return result;
        return new XlsxSaveResult([.. result.Warnings, .. conversionWarnings]);
    }
}
