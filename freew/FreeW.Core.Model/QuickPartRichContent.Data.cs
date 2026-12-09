namespace FreeW.Core.Model;

/// <summary>Detached interchange data, not an accepted immutable payload. Import through TryCreate.</summary>
public sealed record QuickPartFragmentData(int Version,
    IReadOnlyList<QuickPartParagraphData> Paragraphs, QuickPartContextData Context)
{
    /// <summary>Version3 only. The tagged block sequence is authoritative; Paragraphs must be empty.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<QuickPartBlockData>? Blocks { get; init; }
}

public enum QuickPartBlockKind { Paragraph, Table }
public sealed record QuickPartBlockData(QuickPartBlockKind Kind, QuickPartParagraphData? Paragraph,
    QuickPartTableData? Table);
public sealed record QuickPartTableData(IReadOnlyList<double> ColumnWidthsPt,
    IReadOnlyList<QuickPartTableRowData> Rows, TableFormatting Formatting, string? TableStyleId,
    TableBorders? Borders, double? PreferredWidthPt, double? PreferredWidthPercent,
    TableAlignment Alignment, double? IndentFromLeftPt, bool RightToLeft,
    TableCellMargins? DefaultCellMargins, double? CellSpacingPt, AutoFitMode AutoFit);
public sealed record QuickPartTableRowData(IReadOnlyList<QuickPartTableCellData> Cells,
    double? HeightPt, TableRowHeightRule HeightRule, bool AllowBreakAcrossPages, bool IsRepeatingHeader);
public sealed record QuickPartTableCellData(IReadOnlyList<QuickPartParagraphData> Paragraphs,
    TableCellPreferredWidth? PreferredWidth, TableCellVerticalAlignment VerticalAlignment,
    TableCellMargins? Margins, CellBorders? Borders, string? ShadingColorHex,
    CellTextDirection TextDirection, bool WrapText, bool FitText);

public sealed record QuickPartParagraphData(IReadOnlyList<QuickPartRunData> Runs,
    ParagraphFormatting Formatting, string? StyleId, QuickPartSelectedMarkData? SelectedMark);
public sealed record QuickPartRunData(string Text, RunFormatting Formatting, string? StyleId)
{
    /// <summary>Version2 only. Cached Text is source data, never an instruction to evaluate a field.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public QuickPartSimpleFieldData? SimpleField { get; init; }
}
public sealed record QuickPartSimpleFieldData(RunFieldKind Kind, bool Locked, bool CodeVisible);

/// <summary>Null wrapper means unselected. A present wrapper with null Formatting owns an unformatted mark.</summary>
public sealed record QuickPartSelectedMarkData(RunFormatting? Formatting);

public sealed record QuickPartContextData(RunFormatting DefaultRun, ParagraphFormatting DefaultParagraph,
    IReadOnlyList<DocumentStyle> Styles, QuickPartThemeData Theme, ThemeScriptFonts? ThemeScriptFonts,
    IReadOnlyList<EmbeddedFont> EmbeddedFonts, QuickPartDocumentDefaultsData? DocumentDefaults,
    bool UseWordApplicationDefaultRunFormatting, bool UseWordApplicationDefaultLineSpacing,
    int CompatibilityMode, IReadOnlyList<string> CompatibilityFlags,
    IReadOnlyDictionary<string, string> ContentTypeDefaults);

/// <summary>Theme values and owned OPC bytes, without NativeThemeResource serializer dependencies.</summary>
public sealed record QuickPartThemeData(string Name, string HeadingFont, string BodyFont,
    string EffectSetName, ThemeColorScheme ColorScheme, string? NativeThemeXml,
    string? NativeThemePartName, IReadOnlyList<PreservedPart> NativeResources);
public sealed record QuickPartDocumentDefaultsData(string? OriginalXml, string? RunProjectionXml,
    string? ParagraphProjectionXml);

public enum QuickPartRichIssueKind { InvalidData, UnsupportedStructure, UnsupportedRevision, MissingResource }
public sealed record QuickPartRichIssue(QuickPartRichIssueKind Kind, string Code);
public enum QuickPartRichCaptureStatus { Captured, InvalidSelection, Unsupported }
public sealed record QuickPartRichCaptureResult(QuickPartRichCaptureStatus Status,
    QuickPartRichContent? Content, IReadOnlyList<QuickPartRichIssue> Issues);

/// <summary>Source owners are invocation-local capture inputs, never retained in saved content.</summary>
public sealed record QuickPartParagraphSelection(Paragraph Paragraph, int From, int To, bool IncludesParagraphMark)
{
    /// <summary>Optional exact endpoints. Both must be supplied and match From/To; required to
    /// distinguish before/after a zero-width atomic node without inventing numeric affinity.</summary>
    public StoryParagraphRangePoint? SourceStart { get; init; }
    public StoryParagraphRangePoint? SourceEnd { get; init; }
}

/// <summary>Invocation-local physical BODY block owner. A table is selected whole, never by cached text.</summary>
public sealed record QuickPartBlockSelection(Block Block, QuickPartParagraphSelection? ParagraphSelection = null);

/// <summary>Each materialization owns its complete graph. Marks remain explicit; pPr alone is not mark authority.</summary>
public sealed record QuickPartMaterializedFragment(TextDocument Document,
    IReadOnlyList<QuickPartSelectedMarkData?> SelectedMarks);
