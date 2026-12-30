using System.Globalization;

namespace Free.Shared.AppServices.Printing;

public enum PrintOrientation
{
    Document,
    Portrait,
    Landscape,
}

public enum PrintPageScaling { Fit, ActualSize }

public sealed record PrintPaperSize(double WidthPoints, double HeightPoints);

/// <summary>Which sides of the paper a job prints on. <see cref="PrinterDefault"/> sends no preference.</summary>
public enum PrintSides
{
    PrinterDefault,
    OneSided,
    TwoSidedLongEdge,
    TwoSidedShortEdge,
}

public enum PrintPageRangeKind
{
    All,
    Single,
    Range,
    List,
    Current,
    Selection,
}

public sealed record PrintPageRange(PrintPageRangeKind Kind, int? FirstPage = null, int? LastPage = null)
{
    public string? PageList { get; init; }

    public static PrintPageRange All { get; } = new(PrintPageRangeKind.All);

    public static PrintPageRange Single(int page) => new(PrintPageRangeKind.Single, page, page);

    public static PrintPageRange Between(int firstPage, int lastPage) =>
        new(PrintPageRangeKind.Range, firstPage, lastPage);

    public static bool TryParseList(string? text, out PrintPageRange? range)
    {
        range = null;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 1024)
            return false;
        var parts = text.Split(',');
        if (parts.Length > 128)
            return false;
        var intervals = new List<(int First, int Last)>();
        foreach (var part in parts)
        {
            var ends = part.Split('-');
            if (ends.Length is < 1 or > 2 ||
                !int.TryParse(ends[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var first) || first < 1)
                return false;
            var last = first;
            if (ends.Length == 2 &&
                (!int.TryParse(ends[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out last) || last < first))
                return false;
            intervals.Add((first, last));
        }
        intervals.Sort((a, b) => a.First.CompareTo(b.First));
        var merged = new List<(int First, int Last)>();
        foreach (var interval in intervals)
        {
            if (merged.Count > 0 && (long)interval.First <= (long)merged[^1].Last + 1)
                merged[^1] = (merged[^1].First, Math.Max(merged[^1].Last, interval.Last));
            else
                merged.Add(interval);
        }
        range = new(PrintPageRangeKind.List)
        {
            PageList = string.Join(",", merged.Select(i => i.First == i.Last
                ? i.First.ToString(CultureInfo.InvariantCulture)
                : string.Create(CultureInfo.InvariantCulture, $"{i.First}-{i.Last}")))
        };
        return true;
    }

    public IReadOnlyList<int> ResolvePages(int totalPages)
    {
        Validate();
        var count = Math.Max(1, totalPages);
        if (Kind == PrintPageRangeKind.All)
            return Enumerable.Range(1, count).ToArray();
        if (Kind != PrintPageRangeKind.List)
        {
            var first = Math.Clamp(FirstPage!.Value, 1, count);
            var last = Math.Clamp(LastPage!.Value, first, count);
            return Enumerable.Range(first, last - first + 1).ToArray();
        }
        var pages = new List<int>();
        foreach (var part in PageList!.Split(','))
        {
            var ends = part.Split('-');
            var first = int.Parse(ends[0], CultureInfo.InvariantCulture);
            var last = ends.Length == 1 ? first : int.Parse(ends[1], CultureInfo.InvariantCulture);
            if (first <= count)
                pages.AddRange(Enumerable.Range(first, Math.Min(last, count) - first + 1));
        }
        return pages;
    }

    public void Validate()
    {
        if (Kind != PrintPageRangeKind.List && PageList is not null)
            throw new ArgumentException("Only a page list may contain a page-list expression.");
        switch (Kind)
        {
            case PrintPageRangeKind.All:
                if (FirstPage is not null || LastPage is not null)
                    throw new ArgumentException("An all-pages range cannot contain page numbers.");
                break;
            case PrintPageRangeKind.Single:
                if (FirstPage is not > 0 || LastPage != FirstPage)
                    throw new ArgumentException("A single-page range requires one positive page number.");
                break;
            case PrintPageRangeKind.Range:
                if (FirstPage is not > 0 || LastPage is not > 0 || FirstPage > LastPage)
                    throw new ArgumentException("A page range requires positive, ascending page numbers.");
                break;
            case PrintPageRangeKind.List:
                if (FirstPage is not null || LastPage is not null || !TryParseList(PageList, out var parsed) || parsed!.PageList != PageList)
                    throw new ArgumentException("A page list requires a canonical list of positive pages and ranges.");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(Kind));
        }
    }

    public string? ToCupsPageList()
    {
        Validate();
        if (Kind == PrintPageRangeKind.List)
            return PageList;
        return Kind == PrintPageRangeKind.All
            ? null
            : Kind == PrintPageRangeKind.Single
                ? FirstPage!.Value.ToString(CultureInfo.InvariantCulture)
                : $"{FirstPage!.Value}-{LastPage!.Value}";
    }
}

/// <summary>Explicit destination intent; PDF must never be inferred from a queue's display name.</summary>
public enum PrintDestinationKind
{
    Printer,
    PdfFile,
}

/// <summary>A PDF choice is a distinct UI value even when an installed queue has the same label.</summary>
public sealed record PdfPrintDestination(string DisplayName)
{
    public override string ToString() => DisplayName;
}

public sealed record PrintSelection(
    string? PrinterName = null,
    int Copies = 1,
    PrintPageRange? PageRange = null,
    PrintOrientation Orientation = PrintOrientation.Document,
    bool Collate = true,
    string? JobTitle = null)
{
    /// <summary>
    /// Init-only on purpose, not a constructor parameter: adding a parameter changes the constructor's
    /// signature, which breaks every already-compiled caller of this shared record (FreeW, FreeP and
    /// their tests) with <see cref="MissingMethodException"/> until all of them are rebuilt.
    /// </summary>
    public PrintSides Sides { get; init; } = PrintSides.PrinterDefault;

    public PrintPaperSize? Paper { get; init; }
    public PrintPageScaling Scaling { get; init; } = PrintPageScaling.Fit;

    public PrintDestinationKind DestinationKind { get; init; } = PrintDestinationKind.Printer;

    /// <summary>Render the product's captured selection instead of the full document.</summary>
    public bool SelectionOnly { get; init; }

    /// <summary>Overrides for this job only. Kept outside the positional record signature.</summary>
    public PrinterOptionSelection? PrinterOptions { get; init; }

    public PrintPageRange EffectivePageRange => PageRange ?? PrintPageRange.All;

    public void Validate()
    {
        if (Paper is { } paper && (!double.IsFinite(paper.WidthPoints) || !double.IsFinite(paper.HeightPoints) ||
            paper.WidthPoints <= 0 || paper.HeightPoints <= 0))
            throw new ArgumentOutOfRangeException(nameof(Paper));
        if (!Enum.IsDefined(Scaling) || !Enum.IsDefined(Orientation))
            throw new ArgumentOutOfRangeException(nameof(Scaling));
        if (Copies is < 1 or > 999)
            throw new ArgumentOutOfRangeException(nameof(Copies), "Copies must be between 1 and 999.");
        EffectivePageRange.Validate();
        if (SelectionOnly && EffectivePageRange.Kind != PrintPageRangeKind.All)
            throw new ArgumentException("Selection printing cannot also specify document pages.");
        if (PrinterName is not null && string.IsNullOrWhiteSpace(PrinterName))
            throw new ArgumentException("A printer name must be non-empty when supplied.", nameof(PrinterName));
    }
}

public sealed record PrinterInfo(string Name, bool IsDefault = false);

public sealed record PrinterOptionChoice(string Value, string Label);

public sealed record PrinterOptionDefinition(
    string Key,
    string Label,
    IReadOnlyList<PrinterOptionChoice> Choices,
    string? DefaultValue = null);

public sealed record PrinterOptionSelection(
    string PrinterName,
    IReadOnlyDictionary<string, string> Values);

public enum PrinterOptionsStatus
{
    Available,
    NoOptions,
    Unavailable,
    Failed,
    Cancelled,
}

public sealed record PrinterOptionsResult(
    PrinterOptionsStatus Status,
    IReadOnlyList<PrinterOptionDefinition> Options,
    string? Message = null);

/// <summary>Optional platform support for reading printer-specific options.</summary>
public interface IPlatformPrinterOptionsService
{
    Task<PrinterOptionsResult> GetOptionsAsync(
        string printerName,
        CancellationToken cancellationToken = default);
}

public enum PrinterDiscoveryStatus
{
    Available,
    NoPrinters,
    Unavailable,
    Failed,
    Cancelled,
}

public sealed record PrinterDiscoveryResult(
    PrinterDiscoveryStatus Status,
    IReadOnlyList<PrinterInfo> Printers,
    string? DefaultPrinter,
    string? Message = null)
{
    public bool IsAvailable => Status == PrinterDiscoveryStatus.Available && Printers.Count > 0;
}

public enum PrintSubmissionStatus
{
    Submitted,
    NoPrinters,
    Unavailable,
    Failed,
    Cancelled,
}

public sealed record PrintSubmissionResult(
    PrintSubmissionStatus Status,
    string? PrinterName,
    string? JobDescription = null,
    string? Message = null,
    int? NativeExitCode = null,
    int? NativeErrorCode = null,
    bool SourceFileMayStillBeInUse = false)
{
    public bool Succeeded => Status == PrintSubmissionStatus.Submitted;
}

/// <summary>
/// Platform boundary for printer discovery and submission used by the non-WPF shell adapters. The
/// print-selection model is shared with the WPF authority, while WPF continues to own its native
/// <c>PrintDialog</c>/<c>PrintQueue</c> path. Only the OS-specific queue bridge implements this contract.
/// Implementations must translate cancellation into <see cref="PrinterDiscoveryStatus.Cancelled"/> or
/// <see cref="PrintSubmissionStatus.Cancelled"/> when the operation can return a result, and must not
/// leave a child process running after cancellation.
/// </summary>
public interface IPlatformPrintService
{
    /// <summary>Whether this adapter can attempt native printer operations on the current host.</summary>
    bool IsSupported { get; }

    /// <summary>
    /// Declares whether page range and orientation are passed to the printer backend or must already
    /// be reflected in the submitted PDF. Shell-verb backends cannot express those settings.
    /// </summary>
    PrintRangeAndOrientationHandling RangeAndOrientationHandling =>
        PrintRangeAndOrientationHandling.PrinterSubmission;

    Task<PrinterDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default);

    Task<PrintSubmissionResult> SubmitAsync(
        string pdfPath,
        PrintSelection selection,
        CancellationToken cancellationToken = default);
}

public enum PrintRangeAndOrientationHandling
{
    PrinterSubmission,
    PreparedPdf,
}

public enum PrintCapabilityStatus
{
    Ready,
    NoPrinters,
    Unavailable,
    Failed,
}

public sealed record PrintDialogPlan(
    PrintCapabilityStatus Status,
    IReadOnlyList<PrinterInfo> Printers,
    string? SelectedPrinter,
    int Copies,
    PrintPageRange PageRange,
    PrintOrientation Orientation,
    string? Message = null)
{
    public bool CanSubmit => Status == PrintCapabilityStatus.Ready && SelectedPrinter is not null;
}
