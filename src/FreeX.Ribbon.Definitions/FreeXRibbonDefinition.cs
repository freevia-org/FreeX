using Free.Shared.Ribbon;
using Ico = Free.Shared.Ribbon.RibbonCommandIconKind;

namespace FreeX.Ribbon.Definitions;

/// <summary>
/// The complete FreeX ribbon authored declaratively, generated from the catalog structure of
/// the original MainWindow.xaml ribbon (all main tabs + contextual tabs). Stable command ids
/// bind directly to the host's typed command registry.
/// </summary>
public static class FreeXRibbonDefinition
{
    public static RibbonDefinition Build() => new RibbonDefinitionBuilder()
        .Tab("InsertTab", "Insert", "N", tab => tab
            .Group("InsertTablesGroup", "Tables", null, priority: 200,
                g => g
                .Large("PivotTable", "PivotTable", Ico.PivotTable, "V", menu: m => m
                    .Item(FreeXRibbonCommandIds.InsertRecommendedPivotTables, "Recommended PivotTables", "RP"))
                .Large(FreeXRibbonCommandIds.PivotChartInsert, "PivotChart", Ico.ChartColumn, "SZ")
                .Large("Table", "Table", Ico.Table, "T"))
            .Group("InsertChartsGroup", "Charts", null, priority: 60,
                g => g
                .Large("Recommended Charts", "Recommended Charts", Ico.ChartColumn, "K")
                .Medium("Column Chart", "Column", Ico.ChartColumn, "CC")
                .Medium("Stacked Column Chart", "Stacked Column", Ico.ChartColumn, "SC")
                .Medium("100% Stacked Column Chart", "100% Stacked Column", Ico.ChartColumn, "PCC")
                .Medium("Bar Chart", "Bar", Ico.ChartColumn, "BC")
                .Medium("Stacked Bar Chart", "Stacked Bar", Ico.ChartColumn, "SB")
                .Medium("100% Stacked Bar Chart", "100% Stacked Bar", Ico.ChartColumn, "PB")
                .Medium("Line Chart", "Line", Ico.ChartLine, "LC")
                .Medium("Area Chart", "Area", Ico.ChartArea, "AC")
                .Medium("Stock Chart", "Stock", Ico.ChartLine, "ST")
                .Medium("Pie Chart", "Pie", Ico.ChartPie, "PY")
                .Medium("Doughnut Chart", "Doughnut", Ico.ChartPie, "DO")
                .Medium("Scatter Chart", "Scatter", Ico.ChartScatter, "SX")
                .Medium("Bubble Chart", "Bubble", Ico.ChartScatter, "BU")
                .Medium("Radar Chart", "Radar", Ico.ChartArea, "RD")
                .Medium("Select Data Source", "Select Data Source", Ico.Search, "DS"))
            .Group("InsertSparklinesGroup", "Sparklines", null, priority: 120,
                g => g
                .Medium("Line Sparkline", "Line Sparkline", Ico.Sparkline, "SL")
                .Medium("Column Sparkline", "Column Sparkline", Ico.Sparkline, "SO")
                .Medium("Win/Loss Sparkline", "Win/Loss Sparkline", Ico.Sparkline, "SW"))
            .Group("InsertFiltersGroup", "Filters", null, priority: 110,
                g => g
                .Large("Insert Slicer", "Insert Slicer", Ico.Filter, "IS")
                .Large("Insert Timeline", "Insert Timeline", Ico.Date, "IT"))
            .Group("InsertControlsGroup", "Controls", null, priority: 105,
                g => g
                .Large(FreeXRibbonCommandIds.InsertFormControls, "Form Controls", Ico.Insert, "FC", menu: m => m
                    .Item(FreeXRibbonCommandIds.InsertFormControlCheckBox, "Check Box", "C")
                    .Item(FreeXRibbonCommandIds.InsertFormControlOptionButton, "Option Button", "O")
                    .Item(FreeXRibbonCommandIds.InsertFormControlButton, "Button", "B")
                    .Separator()
                    .Item(FreeXRibbonCommandIds.InsertFormControlDropDown, "Drop-Down", "D")
                    .Item(FreeXRibbonCommandIds.InsertFormControlListBox, "List Box", "L")
                    .Item(FreeXRibbonCommandIds.InsertFormControlSpinner, "Spin Button", "S")
                    .Item(FreeXRibbonCommandIds.InsertFormControlScrollBar, "Scroll Bar", "R")))
            .Group("InsertLinksGroup", "Links", null, priority: 100,
                g => g
                .Large("Insert Link", "Insert Link", Ico.Link, "I2"))
            .Group("InsertCommentsGroup", "Comments", null, priority: 90,
                g => g
                .Large("Comment", "Comment", Ico.Comment, "CM"))
            .Group("InsertTextGroup", "Text", null, priority: 80,
                g => g
                .Large("Text Box", "Text Box", Ico.TextBox, "X")
                .Large("Object", "Object", Ico.Insert, "J")
                .Large("Header & Footer", "Header & Footer", Ico.HeaderFooter, "H1"))
            .Group("InsertSymbolsGroup", "Symbols", null, priority: 70,
                g => g
                .Large("Symbol", "Symbol", Ico.Symbol, "U"))
        )
        .Tab("DrawTab", "Draw", "J", tab => tab
            .Group("DrawIllustrationsGroup", "Illustrations", null, priority: 180,
                g => g
                .Large("Pictures", "Pictures", Ico.Picture, "IP")
                .Large("Shapes", "Shapes", Ico.RibbonShape, "SH"))
            .Group("DrawArrangeGroup", "Arrange", null, priority: 70,
                g => g
                .Large("Bring Forward", "Bring Forward", Ico.BringForward, "BF")
                .Large("Send Backward", "Send Backward", Ico.SendBackward, "SB")
                .Large(FreeXRibbonCommandIds.DrawingSelectionPane, "Selection Pane", Ico.List, "SP")
                .Large("Rotate Object", "Rotate Object", Ico.Rotate, "RO")
                .Large("Object Size", "Object Size", Ico.Size, "SZ"))
            .Group("DrawFormatGroup", "Format", null, priority: 160,
                g => g
                .Medium("Shape Fill", "Shape Fill", Ico.RibbonShape, "OF")
                .Medium("Object Outline", "Object Outline", Ico.Border, "OO")
                .Medium("Crop Picture", "Crop Picture", Ico.Picture, "C", menu: m => m.Item(FreeXRibbonCommandIds.DrawingCrop, "Crop...", "C").Item(FreeXRibbonCommandIds.DrawingResetCrop, "Reset Crop", "R"))
                .Medium("Shape Gradient", "Shape Gradient", Ico.RibbonShape, "G")
                .Medium("Shape Effects", "Shape Effects", Ico.RibbonShape, "FX", menu: AddShapeEffectMenuItems))
        )
        .Tab("PageLayoutTab", "Page Layout", "P", tab => tab
            .Group("PageLayoutThemesGroup", "Themes", null, priority: 110,
                g => g
                .Large("Themes", "Themes", Ico.Theme, "TH", menu: m => m.Item(FreeXRibbonCommandIds.PageLayoutThemeOffice, "Office", "O").Item(FreeXRibbonCommandIds.PageLayoutThemeColorful, "FreeX Colorful", "C").Item(FreeXRibbonCommandIds.PageLayoutThemeGrayscale, "Grayscale", "G").Item(FreeXRibbonCommandIds.PageLayoutThemeBrowse, "Browse for Themes...", "B").Item(FreeXRibbonCommandIds.PageLayoutThemeCustomize, "Customize...", "U"))
                .Large("Theme Colors", "Theme Colors", Ico.Theme, "TC", menu: m => m.Item(FreeXRibbonCommandIds.PageLayoutThemeColorsOffice, "Office", "O").Item(FreeXRibbonCommandIds.PageLayoutThemeColorsColorful, "FreeX Colorful", "C").Item(FreeXRibbonCommandIds.PageLayoutThemeColorsGrayscale, "Grayscale", "G").Item(FreeXRibbonCommandIds.PageLayoutThemeColorsCustomize, "Customize Colors...", "U"))
                .Large("Theme Fonts", "Theme Fonts", Ico.Font, "TF", menu: m => m.Item(FreeXRibbonCommandIds.PageLayoutThemeFontsOffice, "Office", "O").Item(FreeXRibbonCommandIds.PageLayoutThemeFontsArial, "Arial", "A").Item(FreeXRibbonCommandIds.PageLayoutThemeFontsTimesNewRoman, "Times New Roman", "T").Item(FreeXRibbonCommandIds.PageLayoutThemeFontsCustomize, "Customize Fonts...", "U"))
                .Large("Theme Effects", "Theme Effects", Ico.Effects, "TE", menu: m => m.Item(FreeXRibbonCommandIds.PageLayoutThemeEffectsOffice, "Office", "O").Item(FreeXRibbonCommandIds.PageLayoutThemeEffectsSubtle, "Subtle", "S").Item(FreeXRibbonCommandIds.PageLayoutThemeEffectsRefined, "Refined", "R").Item(FreeXRibbonCommandIds.PageLayoutThemeEffectsCustomize, "Customize Effects...", "U")))
            .Group("PageLayoutPageSetupGroup", "Page Setup", null, priority: 200,
                g => g
                .Sizing(RibbonGroupSizing.Default with { MaximumRowsPerColumn = 2 })
                .DialogLauncher("Page Setup", "Page Setup", "Open the Page Setup dialog.", "SP")
                .Medium("Margins", "Margins", Ico.Margins, "M", menu: m => m.Item(FreeXRibbonCommandIds.PageLayoutMarginsNormal, "Normal", "N").Item(FreeXRibbonCommandIds.PageLayoutMarginsWide, "Wide", "W").Item(FreeXRibbonCommandIds.PageLayoutMarginsNarrow, "Narrow", "R").Item(FreeXRibbonCommandIds.PageLayoutMarginsCustom, "Custom Margins...", "A"))
                .Medium("Page Orientation", "Orientation", Ico.Orientation, "O", menu: m => m.Item(FreeXRibbonCommandIds.PageLayoutOrientationPortrait, "Portrait", "P").Item(FreeXRibbonCommandIds.PageLayoutOrientationLandscape, "Landscape", "L"))
                .Medium("Paper Size", "Size", Ico.Page, "SZ", menu: m => m.Item(FreeXRibbonCommandIds.PageLayoutPaperSizeLetter, "Letter", "L").Item(FreeXRibbonCommandIds.PageLayoutPaperSizeLegal, "Legal", "G").Item(FreeXRibbonCommandIds.PageLayoutPaperSizeExecutive, "Executive", "E").Item(FreeXRibbonCommandIds.PageLayoutPaperSizeStatement, "Statement", "S").Item(FreeXRibbonCommandIds.PageLayoutPaperSizeTabloid, "Tabloid", "T").Item(FreeXRibbonCommandIds.PageLayoutPaperSizeA4, "A4", "A").Item(FreeXRibbonCommandIds.PageLayoutPaperSizeA3, "A3", "3").Item(FreeXRibbonCommandIds.PageLayoutPaperSizeA5, "A5", "5").Item(FreeXRibbonCommandIds.PageLayoutPaperSizeB4Jis, "B4 (JIS)", "B4").Item(FreeXRibbonCommandIds.PageLayoutPaperSizeB5Jis, "B5 (JIS)", "B5").Item(FreeXRibbonCommandIds.PageLayoutPaperSizeMore, "More Paper Sizes...", "M"))
                .Medium("Print Area", "Print Area", Ico.Print, "R", menu: m => m.Item(FreeXRibbonCommandIds.PageLayoutPrintAreaSet, "Set Print Area", "S").Item(FreeXRibbonCommandIds.PageLayoutPrintAreaClear, "Clear Print Area", "C"))
                .Medium("Breaks", "Breaks", Ico.PageBreak, "B", menu: m => m.Item(FreeXRibbonCommandIds.PageLayoutBreakInsert, "Insert Page Break", "I").Item(FreeXRibbonCommandIds.PageLayoutBreakRemove, "Remove Page Break", "R").Item(FreeXRibbonCommandIds.PageLayoutBreakResetAll, "Reset All Page Breaks", "A"))
                .Medium("Background", "Background", Ico.Picture, "G", menu: m => m.Item(FreeXRibbonCommandIds.PageLayoutBackgroundChoose, "Choose Background...", "C").Item(FreeXRibbonCommandIds.PageLayoutBackgroundDelete, "Delete Background", "D"))
                .Medium("Print Titles", "Print Titles", Ico.Print, "I"))
            .Group("PageLayoutScaleToFitGroup", "Scale To Fit", null, priority: 90,
                g => g
                .ComboBox("Scale Width", "Scale Width", c => c with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Scale), Width = 96, Items = new[] { "Automatic", "1 page", "2 pages" }, KeyTip = "W" })
                .ComboBox("Scale Height", "Scale Height", c => c with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Scale), Width = 96, Items = new[] { "Automatic", "1 page", "2 pages" }, KeyTip = "H" })
                .ComboBox("Scale Percent", "Scale Percent", c => c with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Percent), Width = 70, Items = new[] { "100%", "90%", "80%", "75%", "50%" }, KeyTip = "X" })
                .Large("Scale to Fit", "Scale to Fit", Ico.Scale, "ZC"))
            .Group("PageLayoutSheetOptionsGroup", "Sheet Options", null, priority: 80,
                g => g
                .CheckBox("View Gridlines", "View Gridlines", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Grid), KeyTip = "VG" })
                .CheckBox("Print Gridlines", "Print Gridlines", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Grid), KeyTip = "PG" })
                .CheckBox("View Headings", "View Headings", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Grid), KeyTip = "VH" })
                .CheckBox("Print Headings", "Print Headings", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Grid), KeyTip = "PH" }))
        )
        .Tab("FormulasTab", "Formulas", "M", tab => tab
            .Group("FormulasFunctionLibraryGroup", "Function Library", null, priority: 200,
                g => g
                .Sizing(new RibbonGroupSizing(
                    RibbonGroupSizing.Default.SupportedVariants,
                    Hints: new RibbonWidthHints(522, 522, 522, 64)))
                .Large(FreeXRibbonCommandIds.FormulasAutoSum, "AutoSum", Ico.Sum, "U", menu: m => m.Item(FreeXRibbonCommandIds.FormulasAutoSumSum, "Sum", "S").Item(FreeXRibbonCommandIds.FormulasAutoSumAverage, "Average", "A").Item(FreeXRibbonCommandIds.FormulasAutoSumCountNumbers, "Count Numbers", "C").Item(FreeXRibbonCommandIds.FormulasAutoSumCountAll, "Count All", "T").Item(FreeXRibbonCommandIds.FormulasAutoSumMax, "Max", "M").Item(FreeXRibbonCommandIds.FormulasAutoSumMin, "Min", "I").Item(FreeXRibbonCommandIds.FormulasAutoSumMoreFunctions, "More Functions...", "F"))
                .Medium("Recently Used", "Recently Used", Ico.Function, "R")
                .Medium("Financial", "Financial", Ico.Financial, "I")
                .Medium("Logical Functions", "Logical Functions", Ico.Logical, "L")
                .Medium("Text Functions", "Text Functions", Ico.TextFunction, "TF")
                .Medium("Date & Time", "Date & Time", Ico.Date, "E")
                .Medium("Lookup & Reference", "Lookup & Reference", Ico.Search, "O")
                .Medium("Math & Trig", "Math & Trig", Ico.Math, "G")
                .Medium(FreeXRibbonCommandIds.FormulasMoreFunctions, "More Functions", Ico.Function, "Q"))
            .Group("FormulasDefinedNamesGroup", "Defined Names", null, priority: 130,
                g => g
                .Sizing(RibbonGroupSizing.OfficeIconAdaptive with
                {
                    CompactPresentationMinimumWidth = 900,
                    CompactPresentationMaximumWidth = 1150
                })
                .Large("Name Manager", "Name Manager", Ico.Label, "N")
                .Large("Define Name", "Define Name", Ico.Label, "M", menu: m => m.Item(FreeXRibbonCommandIds.FormulasDefineNameDefine, "Define Name...", "D"))
                .Large("Use in Formula", "Use in Formula", Ico.Function, "S")
                .Large("Create from Selection", "Create from Selection", Ico.Label, "C"))
            .Group("FormulasFormulaAuditingGroup", "Formula Auditing", null, priority: 90,
                g => g
                .Medium("Trace Precedents", "Trace Precedents", Ico.Link, "P")
                .Medium("Trace Dependents", "Trace Dependents", Ico.Link, "D")
                .Medium(FreeXRibbonCommandIds.FormulasRemoveArrows, "Remove Arrows", Ico.Clear, "A", menu: m => m.Item(FreeXRibbonCommandIds.FormulasRemoveAllArrows, "Remove Arrows", "A").Item(FreeXRibbonCommandIds.FormulasRemovePrecedentArrows, "Remove Precedent Arrows", "P").Item(FreeXRibbonCommandIds.FormulasRemoveDependentArrows, "Remove Dependent Arrows", "D"))
                .IconToggle("Show Formulas", "Show Formulas", Ico.Function, "H")
                .Medium("Error Checking", "Error Checking", Ico.Warning, "K", menu: m => m.Item(FreeXRibbonCommandIds.FormulasErrorCheckingRun, "Error Checking...", "K").Item(FreeXRibbonCommandIds.FormulasErrorCheckingOptions, "Error Checking Options...", "O"))
                .Medium("Evaluate Formula", "Evaluate Formula", Ico.Function, "V")
                .Medium("Watch Window", "Watch Window", Ico.Watch, "W"))
            .Group("FormulasCalculationGroup", "Calculation", null, priority: 120,
                g => g
                .Sizing(RibbonGroupSizing.OfficeIconAdaptive with
                {
                    CompactPresentationMinimumWidth = 900,
                    CompactPresentationMaximumWidth = 1150
                })
                .Large("Calculate Now", "Calculate Now", Ico.Refresh, "B")
                .Large("Calculate Sheet", "Calculate Sheet", Ico.Refresh, "J")
                .Large("Calculation Options", "Calculation Options", Ico.Refresh, "X", menu: m => m.Item(FreeXRibbonCommandIds.FormulasCalculationAutomatic, "Automatic", "A", isChecked: false).Item(FreeXRibbonCommandIds.FormulasCalculationAutomaticExceptDataTables, "Automatic Except Data Tables", "E", isChecked: false).Item(FreeXRibbonCommandIds.FormulasCalculationManual, "Manual", "M", isChecked: false)))
        )
        .Tab("DataTab", "Data", "A", tab => tab
            .Group("DataGetTransformGroup", "Get Transform", null, priority: 180,
                g => g
                .Large("Get Data", "Get Data", Ico.GetData, "PN"))
            .Group("DataQueriesConnectionsGroup", "Queries Connections", null, priority: 170,
                g => g
                // Excel's Refresh All is reached with Alt, A, R, A (R opens its split menu).
                .Large("Refresh All", "Refresh All", Ico.Refresh, "RA"))
            .Group("DataSortFilterGroup", "Sort Filter", null, priority: 160,
                g => g
                .Medium(FreeXRibbonCommandIds.DataSortAscending, "Sort A to Z", Ico.SortAscending, "SA")
                .Medium(FreeXRibbonCommandIds.DataSortDescending, "Sort Z to A", Ico.SortDescending, "SD")
                .Medium("Sort", "Sort", Ico.Sort, "SS")
                .Large(FreeXRibbonCommandIds.DataFilter, "Filter", Ico.Filter, "T")
                .Medium(FreeXRibbonCommandIds.DataClearFilter, "Clear", Ico.Clear, "C")
                .Medium("Advanced", "Advanced", Ico.Filter, "Q")
                .Medium("Reapply", "Reapply", Ico.Refresh, "Y"))
            .Group("DataToolsGroup", "Tools", null, priority: 150,
                g => g
                .Sizing(RibbonGroupSizing.OfficeIconAdaptive)
                .Large("Text to Columns", "Text to Columns", Ico.TextColumns, "E")
                .Large("Flash Fill", "Flash Fill", Ico.Flash, "FF")
                .Large(FreeXRibbonCommandIds.DataRemoveDuplicates, "Remove Duplicates", Ico.Delete, "M")
                .Large(FreeXRibbonCommandIds.DataValidation, "Data Validation", Ico.List, "V", menu: m => m.Item(FreeXRibbonCommandIds.DataValidation, "Data Validation...", "V").Item(FreeXRibbonCommandIds.DataValidationCircleInvalid, "Circle Invalid Data", "I").Item(FreeXRibbonCommandIds.DataValidationClearCircles, "Clear Validation Circles", "R"))
                .Large("Consolidate", "Consolidate", Ico.Date, "N"))
            .Group("DataForecastGroup", "Forecast", null, priority: 80,
                g => g
                .Large("What-If Analysis", "What-If Analysis", Ico.Function, "W", menu: m => m.Item(FreeXRibbonCommandIds.DataWhatIfScenarioManager, "Scenario Manager...", "S").Item(FreeXRibbonCommandIds.DataWhatIfGoalSeek, "Goal Seek...", "G").Item(FreeXRibbonCommandIds.DataWhatIfDataTable, "Data Table...", "T"))
                .Large("Forecast Sheet", "Forecast Sheet", Ico.ChartLine, "FC"))
            .Group("DataOutlineGroup", "Outline", null, priority: 70,
                g => g
                .SplitButton(
                    FreeXRibbonCommandIds.DataOutlineGroup,
                    "Group",
                    new RibbonMenu([
                        new RibbonMenuItem("Group", FreeXRibbonCommandIds.DataOutlineGroupRows, "G", "G"),
                        new RibbonMenuItem("Auto Outline", FreeXRibbonCommandIds.DataOutlineAutoOutline, "A", "A"),
                    ]),
                    control => control with
                    {
                        PreferredLayout = RibbonCommandLayoutKind.Large,
                        Icon = new RibbonCommandIcon(Ico.Group),
                        KeyTip = "G",
                    })
                .SplitButton(
                    FreeXRibbonCommandIds.DataOutlineUngroup,
                    "Ungroup",
                    new RibbonMenu([
                        new RibbonMenuItem("Ungroup", FreeXRibbonCommandIds.DataOutlineUngroupRows, "U", "U"),
                        RibbonMenuItem.Separator(),
                        new RibbonMenuItem("Clear Outline", FreeXRibbonCommandIds.DataOutlineClear, "C", "C"),
                    ]),
                    control => control with
                    {
                        PreferredLayout = RibbonCommandLayoutKind.Large,
                        Icon = new RibbonCommandIcon(Ico.Group),
                        KeyTip = "U",
                    })
                .Large("Subtotal", "Subtotal", Ico.Sum, "B")
                .Medium("Hide Detail", "Hide Detail", Ico.List, "H")
                .Medium("Show Detail", "Show Detail", Ico.List, "J"))
            .Group("DataAnalysisGroup", "Analysis", null, priority: 60,
                g => g
                .Large(FreeXRibbonCommandIds.DataAnalysis, "Data Analysis", Ico.ChartColumn, "Y2"))
        )
        .Tab("ReviewTab", "Review", "R", tab => tab
            .Group("ReviewProofingGroup", "Proofing", null, priority: 200,
                g => g
                .Large("Spelling", "Spelling", Ico.Spelling, "S")
                .Large(FreeXRibbonCommandIds.ReviewTranslate, "Translate", Ico.Translate, "L")
                .Large(FreeXRibbonCommandIds.ReviewCheckPerformance, "Check Performance", Ico.Warning, "K")
                .Large("Workbook Statistics", "Workbook Statistics", Ico.Info, "B"))
            .Group("ReviewAccessibilityGroup", "Accessibility", null, priority: 120,
                g => g
                .Large("Check Accessibility", "Check Accessibility", Ico.Accessibility, "A")
                .Medium("Alt Text", "Alt Text", Ico.Label, "Y"))
            .Group("ReviewChangesGroup", "Changes", null, priority: 110,
                g => g
                .Large(FreeXRibbonCommandIds.ReviewShowChanges, "Show Changes", Ico.History, "G"))
            .Group("ReviewCommentsGroup", "Comments", null, priority: 90,
                g => g
                .Large("New Comment", "New Comment", Ico.Comment, "C")
                .Medium("Delete Comment", "Delete Comment", Ico.Comment, "D")
                .Medium("Previous Comment", "Previous Comment", Ico.Comment, "V")
                .Medium("Next Comment", "Next Comment", Ico.Comment, "N")
                .Large("Show Comments", "Show Comments", Ico.Comment, "H1"))
            .Group("ReviewNotesGroup", "Notes", null, priority: 80,
                g => g
                .Medium("New Note", "New Note", Ico.Comment, "TN")
                .Medium("Edit Note", "Edit Note", Ico.Comment, "TE")
                .Medium("Delete Note", "Delete Note", Ico.Comment, "TD")
                .Medium("Previous Note", "Previous Note", Ico.Comment, "TP")
                .Medium("Next Note", "Next Note", Ico.Comment, "TX")
                .Medium("Show Notes", "Show Notes", Ico.Comment, "TA")
                .Medium("Convert to Comments", "Convert to Comments", Ico.Comment, "TC"))
            .Group("ReviewProtectGroup", "Protect", null, priority: 70,
                g => g
                .Large(FreeXRibbonCommandIds.ReviewProtectSheet, "Protect Sheet", Ico.Protect, "PS")
                .Large("Protect Workbook", "Protect Workbook", Ico.Protect, "PW")
                .Medium("Allow Users to Edit Ranges", "Allow Users to Edit Ranges", Ico.Protect, "U1")
                .Medium("Share", "Share", Ico.Share, "I"))
        )
        .Tab("ViewTab", "View", "W", tab => tab
            .Group("ViewWorkbookViewsGroup", "Workbook Views", null, priority: 200,
                g => g
                .Sizing(RibbonGroupSizing.OfficeAdaptive with { CompactPresentationMaximumWidth = 1000 })
                .Large(FreeXRibbonCommandIds.ViewNormal, "Normal", Ico.View, "L")
                .Large("Page Break Preview", "Page Break Preview", Ico.PageBreak, "I")
                .Large("Page Layout", "Page Layout", Ico.Page, "P")
                .Large("Custom Views", "Custom Views", Ico.View, "C"))
            .Group("ViewShowGroup", "Show", null, priority: 180,
                g => g
                .CheckBox("Gridlines", "Gridlines", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Grid), KeyTip = "VG" })
                .CheckBox("Headings", "Headings", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Grid), KeyTip = "VH" })
                .CheckBox("Ruler", "Ruler", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Ruler), KeyTip = "R" })
                .CheckBox("Formula Bar", "Formula Bar", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Function), KeyTip = "VF" }))
            .Group("ViewZoomGroup", "Zoom", null, priority: 110,
                g => g
                .Sizing(RibbonGroupSizing.OfficeAdaptive with { CompactPresentationMaximumWidth = 1000 })
                .Large("Zoom", "Zoom", Ico.Zoom, "Q")
                .Large(FreeXRibbonCommandIds.ViewZoom100, "100%", Ico.Zoom, "J")
                .Large("Zoom to Selection", "Zoom to Selection", Ico.Zoom, "G"))
            .Group("ViewWindowGroup", "Window", null, priority: 90,
                g => g
                .Medium("New Window", "New Window", Ico.Window, "N")
                .Medium("Arrange All", "Arrange All", Ico.Grid, "A")
                .Medium(FreeXRibbonCommandIds.ViewFreezePanes, "Freeze Panes", Ico.Freeze, "F", menu: m => m.Item(FreeXRibbonCommandIds.ViewFreezeAtSelection, "Freeze Panes", "F").Item(FreeXRibbonCommandIds.ViewFreezeTopRow, "Freeze Top Row", "R").Item(FreeXRibbonCommandIds.ViewFreezeFirstColumn, "Freeze First Column", "C").Separator().Item(FreeXRibbonCommandIds.ViewUnfreezePanes, "Unfreeze Panes", "U"))
                .IconToggle("Split", "Split", Ico.Window, "S")
                .IconToggle("View Side by Side", "View Side by Side", Ico.Window, "B")
                .IconToggle("Synchronous Scrolling", "Synchronous Scrolling", Ico.Window, "VS")
                .Medium("Switch Windows", "Switch Windows", Ico.Window, "W")
                .Medium("Hide", "Hide", Ico.View, "H")
                .Medium("Unhide", "Unhide", Ico.View, "U")
                .Medium("Reset Window Position", "Reset Window Position", Ico.Window, "T"))
        )
        .Tab("HelpTab", "Help", "Y", tab => tab
            .Group("HelpHelpGroup", "Help", null, priority: 200,
                g => g
                .Large(FreeXRibbonCommandIds.HelpOnline, "Help Online", Ico.Help, "H")
                .Large(FreeXRibbonCommandIds.HelpFeedback, "Feedback", Ico.Comment, "K")
                .Large(FreeXRibbonCommandIds.HelpCopyDiagnostics, "Copy Diagnostics", Ico.List, "D")
                .Large(FreeXRibbonCommandIds.HelpTestCrashReporting, "Test Crash Reporting", Ico.Info, "T")
                .Large(FreeXRibbonCommandIds.HelpCheckForUpdates, "Check for Updates", Ico.Refresh, "U")
                .Large(FreeXRibbonCommandIds.HelpAbout, "About FreeX", Ico.Info, "A")
                .Large(FreeXRibbonCommandIds.HelpLegalNotices, "Legal Notices", Ico.Book, "L"))
        )
        .ContextualTab("ChartDesignTab", "Chart Design", new RibbonTabContext("chart.selected", "Chart Design", RibbonContextColor.Green, KeyTip: "JC", DisplayOrder: 2), tab => tab
            .Group("ChartDesignLayoutsGroup", "Layouts", null, priority: 180,
                g => g
                .Medium("Chart Titles", "Chart Titles", Ico.ChartTitle, "T")
                .Medium("Data Labels", "Data Labels", Ico.Label, "D")
                .Medium("Data Label Position", "Data Label Position", Ico.Align, "P")
                .Medium("Trendline", "Trendline", Ico.Trendline, "R")
                .Medium("Error Bars", "Error Bars", Ico.ErrorBars, "E")
                .Medium("Secondary Axis", "Secondary Axis", Ico.SecondaryAxis, "S")
                .Medium("Secondary Axis Series", "Secondary Axis Series", Ico.SecondaryAxis, "SS"))
            .Group("ChartDesignStylesGroup", "Styles", null, priority: 170,
                g => g
                .Medium("Chart Styles", "Chart Styles", Ico.Theme, "Y"))
            .Group("ChartDesignDataGroup", "Data", null, priority: 160,
                g => g
                .Medium("Select Data Source", "Select Data Source", Ico.Search, "A"))
            .Group("ChartDesignTypeGroup", "Type", null, priority: 150,
                g => g
                .Medium(FreeXRibbonCommandIds.ChartChangeType, "Change Chart Type", Ico.ChartColumn, "CT")
                .Medium("Combo Chart", "Combo Chart", Ico.ComboChart, "CO")
                .Medium("Combo Chart Series", "Combo Chart Series", Ico.ComboChart, "CS"))
            .Group("ChartDesignLocationGroup", "Location", null, priority: 140,
                g => g
                .Medium("Move Chart", "Move Chart", Ico.MoveChart, "M"))
        )
        .ContextualTab("ChartFormatTab", "Format", new RibbonTabContext("chart.selected", "Chart Format", RibbonContextColor.Green, KeyTip: "JF", DisplayOrder: 3), tab => tab
            .Group("ChartFormatCurrentSelectionGroup", "Current Selection", null, priority: 180,
                g => g
                .Medium("Format Chart Area", "Format Chart Area", Ico.ChartColumn, "F")
                .Medium("Format Bar/Column", "Format Bar/Column", Ico.ChartColumn, "B")
                .Medium("Format Pie/Doughnut", "Format Pie/Doughnut", Ico.ChartPie, "P")
                .Medium("Format Bubble Chart", "Format Bubble Chart", Ico.ChartScatter, "U")
                .Medium("Format Stock Chart", "Format Stock Chart", Ico.ChartLine, "S"))
            .Group("ChartFormatShapeStylesGroup", "Shape Styles", null, priority: 170,
                g => g
                .Medium("Chart Area Fill", "Chart Area Fill", Ico.Fill, "AF")
                .Medium("Plot Area Fill", "Plot Area Fill", Ico.Fill, "V")
                .Medium("Plot Area Border", "Plot Area Border", Ico.Border, "O")
                .Medium("Series Color", "Series Color", Ico.Color, "C")
                .Medium("Series Width", "Series Width", Ico.Size, "W")
                .Medium("Series Dash", "Series Dash", Ico.Line, "R")
                .Medium("Series Marker", "Series Marker", Ico.Marker, "K")
                .Medium("Marker Size", "Marker Size", Ico.Marker, "Z"))
            .Group("ChartFormatTextGroup", "Text", null, priority: 80,
                g => g
                .Medium("Chart Title Color", "Chart Title Color", Ico.FontColor, "TC")
                .Medium("Chart Title Size", "Chart Title Size", Ico.Font, "TS")
                .Medium("Axis Title Color", "Axis Title Color", Ico.FontColor, "AC")
                .Medium("Axis Title Size", "Axis Title Size", Ico.Font, "AS")
                .Medium("Legend Text", "Legend Text", Ico.Legend, "LT")
                .Medium("Legend Font Size", "Legend Font Size", Ico.Legend, "LS")
                .Medium("Data Label Text", "Data Label Text", Ico.Label, "DT")
                .Medium("Data Label Fill", "Data Label Fill", Ico.Fill, "DF")
                .Medium("Data Label Border", "Data Label Border", Ico.Border, "DB"))
            .Group("ChartFormatAxesGroup", "Axes", null, priority: 150,
                g => g
                .Medium("X Axis Bounds", "X Axis Bounds", Ico.AxisBounds, "XB")
                .Medium("Y Axis Bounds", "Y Axis Bounds", Ico.AxisBounds, "YB")
                .Medium("X Axis Gridlines", "X Axis Gridlines", Ico.Grid, "XG")
                .Medium("Y Axis Gridlines", "Y Axis Gridlines", Ico.Grid, "YG")
                .Medium("X Axis Labels", "X Axis Labels", Ico.Label, "XA")
                .Medium("Y Axis Labels", "Y Axis Labels", Ico.Label, "YA"))
            .Group("ChartFormatLegacyAxesGroup", "Axis Options", null, priority: 145,
                g => g
                .Medium("X Axis Ticks", "X Axis Ticks", Ico.AxisBounds, "XT")
                .Medium("Y Axis Ticks", "Y Axis Ticks", Ico.AxisBounds, "YT")
                .Medium("X Axis Label Font", "X Axis Label Font", Ico.Font, "XF")
                .Medium("Y Axis Label Font", "Y Axis Label Font", Ico.Font, "YF")
                .Medium("X Axis Label Angle", "X Axis Label Angle", Ico.Rotate, "XLA")
                .Medium("Y Axis Label Angle", "Y Axis Label Angle", Ico.Rotate, "YLA")
                .Medium("X Axis Line", "X Axis Line", Ico.Line, "XL")
                .Medium("Y Axis Line", "Y Axis Line", Ico.Line, "YL")
                .Medium("X Axis Number Format", "X Axis Number Format", Ico.Number, "XNF")
                .Medium("Y Axis Number Format", "Y Axis Number Format", Ico.Number, "YNF")
                .Medium("X Gridline Style", "X Gridline Style", Ico.Grid, "XGS")
                .Medium("Y Gridline Style", "Y Gridline Style", Ico.Grid, "YGS")
                .Medium("X Log Scale", "X Log Scale", Ico.Scale, "XLS")
                .Medium("Y Log Scale", "Y Log Scale", Ico.Scale, "YLS"))
        )
        .ContextualTab("PictureFormatTab", "Picture Format", new RibbonTabContext("picture.selected", "Picture Format", RibbonContextColor.Teal, KeyTip: "JP", DisplayOrder: 1), tab => tab
            .Group("PictureFormatFormatGroup", "Format", null, priority: 180,
                g => g
                .Medium("Format Picture", "Format Picture", Ico.Picture, "FP")
                .Medium("Crop Picture", "Crop Picture", Ico.Picture, "C", menu: m => m.Item(FreeXRibbonCommandIds.DrawingCrop, "Crop...", "C").Item(FreeXRibbonCommandIds.DrawingResetCrop, "Reset Crop", "R")))
            .Group("PictureFormatArrangeGroup", "Arrange", null, priority: 70,
                g => g
                .Large("Bring Forward", "Bring Forward", Ico.BringForward, "BF")
                .Large("Send Backward", "Send Backward", Ico.SendBackward, "SB")
                .Large(FreeXRibbonCommandIds.DrawingSelectionPane, "Selection Pane", Ico.List, "SP")
                .Large("Rotate Object", "Rotate Object", Ico.Rotate, "RO")
                .Large("Object Size", "Object Size", Ico.Size, "SZ"))
            .Group("PictureFormatAccessibilityGroup", "Accessibility", null, priority: 120,
                g => g
                .Medium("Alt Text", "Alt Text", Ico.Label, "AT"))
        )
        .ContextualTab("ShapeFormatTab", "Shape Format", new RibbonTabContext("shape.selected", "Shape Format", RibbonContextColor.Purple, KeyTip: "JS", DisplayOrder: 0), tab => tab
            .Group("ShapeFormatShapeStylesGroup", "Shape Styles", null, priority: 180,
                g => g
                .Medium("Shape Fill", "Shape Fill", Ico.RibbonShape, "F")
                .Medium("Object Outline", "Object Outline", Ico.Border, "O")
                .Medium("Shape Gradient", "Shape Gradient", Ico.RibbonShape, "G")
                .Medium("Shape Effects", "Shape Effects", Ico.RibbonShape, "E", menu: AddShapeEffectMenuItems))
            .Group("ShapeFormatArrangeGroup", "Arrange", null, priority: 70,
                g => g
                .Large("Bring Forward", "Bring Forward", Ico.BringForward, "BF")
                .Large("Send Backward", "Send Backward", Ico.SendBackward, "SB")
                .Large(FreeXRibbonCommandIds.DrawingSelectionPane, "Selection Pane", Ico.List, "SP")
                .Large("Rotate Object", "Rotate Object", Ico.Rotate, "RO")
                .Large("Object Size", "Object Size", Ico.Size, "SZ"))
            .Group("ShapeFormatAccessibilityGroup", "Accessibility", null, priority: 120,
                g => g
                .Medium("Alt Text", "Alt Text", Ico.Label, "AT"))
        )
        .ContextualTab("TableDesignTab", "Table Design", new RibbonTabContext("table.active", "Table Design", RibbonContextColor.Blue, KeyTip: "JT", DisplayOrder: 4), tab => tab
            .Group("TableDesignPropertiesGroup", "Properties", null, priority: 180,
                g => g
                .Medium("Table Name", "Table Name", Ico.Table, "A")
                .Medium("Resize Table", "Resize Table", Ico.Scale, "I"))
            // The hint keeps the last button visible: Avalonia measures a group before its buttons are styled.
            .Group("TableDesignToolsGroup", "Tools", null, priority: 170,
                g => g
                .Sizing(new RibbonGroupSizing(
                    RibbonGroupSizing.Default.SupportedVariants,
                    Hints: new RibbonWidthHints(470, 470, 470, 64)))
                .Medium("Summarize with PivotTable", "Summarize with PivotTable", Ico.PivotTable, "V")
                .Large(FreeXRibbonCommandIds.TableRemoveDuplicates, "Remove Duplicates", Ico.Delete, "M")
                .Medium("Convert to Range", "Convert to Range", Ico.Refresh, "G")
                .Large("Insert Slicer", "Insert Slicer", Ico.Filter, "F"))
            .Group("TableDesignStyleOptionsGroup", "Style Options", null, priority: 160,
                g => g
                .CheckBox("Header Row", "Header Row", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Table), KeyTip = "O" })
                .CheckBox("Total Row", "Total Row", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Sum), KeyTip = "T" })
                .CheckBox("First Column", "First Column", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Table), KeyTip = "C" })
                .CheckBox("Last Column", "Last Column", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Table), KeyTip = "N" })
                .CheckBox(FreeXRibbonCommandIds.TableBandedRows, "Banded Rows", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Table), KeyTip = "R" })
                .CheckBox(FreeXRibbonCommandIds.TableBandedColumns, "Banded Columns", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Table), KeyTip = "U" })
                .CheckBox("Filter Button", "Filter Button", b => b with { Icon = new RibbonCommandIcon(RibbonCommandIconKind.Filter), KeyTip = "B" }))
            .Group("TableDesignStylesGroup", "Styles", null, priority: 150,
                g => g
                .Medium("Table Styles", "Table Styles", Ico.Theme, "S"))
        )
        .ContextualTab("PivotTableAnalyzeTab", "PivotTable Analyze", new RibbonTabContext("pivot.active", "PivotTable Analyze", RibbonContextColor.Orange, KeyTip: "JT", DisplayOrder: 5), tab => tab
            .Group("PivotTableAnalyzePivotTableGroup", "Pivot Table", null, priority: 180,
                g => g
                .Medium("PivotTable Name", "PivotTable Name", Ico.PivotTable, "N")
                .Medium("PivotTable Options", "PivotTable Options", Ico.PivotTable, "T"))
            .Group("PivotTableAnalyzeActiveFieldGroup", "Active Field", null, priority: 170,
                g => g
                .Medium("Show Details", "Show Details", Ico.List, "D")
                .Medium("Field Settings", "Field Settings", Ico.Label, "G"))
            .Group("PivotTableAnalyzeGroupGroup", "Group", null, priority: 160,
                g => g
                .Medium("Group Field", "Group Field", Ico.Group, "R")
                .Large(FreeXRibbonCommandIds.PivotUngroup, "Ungroup", Ico.Group, "U"))
            .Group("PivotTableAnalyzeFilterGroup", "Filter", null, priority: 150,
                g => g
                .Large("Insert Slicer", "Insert Slicer", Ico.Filter, "SF")
                .Large("Insert Timeline", "Insert Timeline", Ico.Date, "ST"))
            .Group("PivotTableAnalyzeDataGroup", "Data", null, priority: 140,
                g => g
                // Excel: Alt, J, T, F opens the Refresh menu (R Refresh, A Refresh All).
                .Medium("Refresh", "Refresh", Ico.Refresh, "F", menu: m => m
                    .Item(FreeXRibbonCommandIds.PivotRefresh, "Refresh", "R")
                    .Item(FreeXRibbonCommandIds.PivotRefreshAll, "Refresh All", "A"))
                .Medium("Change Data Source", "Change Data Source", Ico.GetData, "I"))
            .Group("PivotTableAnalyzeActionsGroup", "Actions", null, priority: 130,
                g => g
                .Medium(FreeXRibbonCommandIds.PivotClear, "Clear", Ico.Clear, "E", menu: m => m
                    .Item(FreeXRibbonCommandIds.PivotClearAll, "Clear All", "C")
                    .Item(FreeXRibbonCommandIds.PivotClear, "Clear Filters", "F"))
                .Medium("Select", "Select", Ico.Search, "W", menu: m => m
                    .Item(FreeXRibbonCommandIds.PivotSelectEntire, "Entire PivotTable", "T"))
                .Medium("Move PivotTable", "Move PivotTable", Ico.PivotTable, "V"))
            .Group("PivotTableAnalyzeCalculationsGroup", "Calculations", null, priority: 120,
                g => g
                .Medium("Calculated Field", "Calculated Field", Ico.Refresh, "CF")
                .Medium("Calculated Item", "Calculated Item", Ico.Refresh, "CI"))
            .Group("PivotTableAnalyzeToolsGroup", "Tools", null, priority: 110,
                g => g
                .Medium(FreeXRibbonCommandIds.PivotChartInsert, "PivotChart", Ico.ChartColumn, "C2")
                .Medium(FreeXRibbonCommandIds.PivotChartChangeType, "Change Chart Type", Ico.ChartColumn, "CT")
                .Medium("PivotChart Options", "PivotChart Options", Ico.ChartColumn, "CO"))
            .Group("PivotTableAnalyzeShowGroup", "Show", null, priority: 180,
                g => g
                .Medium("Field List", "Field List", Ico.Label, "L")
                .Medium("+/- Buttons", "+/- Buttons", Ico.Expand, "B")
                .Large("Field Headers", "Field Headers", Ico.HeaderFooter, "H"))
        )
        .ContextualTab("PivotTableDesignTab", "Design", new RibbonTabContext("pivot.active", "PivotTable Design", RibbonContextColor.Orange, KeyTip: "JY", DisplayOrder: 6), tab => tab
            .Group("PivotTableDesignLayoutGroup", "Layout", null, priority: 180,
                g => g
                // Excel's Layout menus and their key tips (Alt, J, Y, then G / T / P / B).
                .Medium("Grand Totals", "Grand Totals", Ico.Sum, "G", menu: m => m
                    .Item(FreeXRibbonCommandIds.PivotGrandTotalsOff, "Off for Rows and Columns", "F")
                    .Item(FreeXRibbonCommandIds.PivotGrandTotalsOn, "On for Rows and Columns", "N")
                    .Item(FreeXRibbonCommandIds.PivotGrandTotalsRowsOnly, "On for Rows Only", "R")
                    .Item(FreeXRibbonCommandIds.PivotGrandTotalsColumnsOnly, "On for Columns Only", "C"))
                .Large("Subtotals", "Subtotals", Ico.Sum, "T", menu: m => m
                    .Item(FreeXRibbonCommandIds.PivotSubtotalsNone, "Do Not Show Subtotals", "D")
                    .Item(FreeXRibbonCommandIds.PivotSubtotalsBottom, "Show all Subtotals at Bottom of Group", "B")
                    .Item(FreeXRibbonCommandIds.PivotSubtotalsTop, "Show all Subtotals at Top of Group", "T"))
                .Medium("Report Layout", "Report Layout", Ico.List, "P", menu: m => m
                    .Item(FreeXRibbonCommandIds.PivotLayoutCompact, "Show in Compact Form", "C")
                    .Item(FreeXRibbonCommandIds.PivotLayoutOutline, "Show in Outline Form", "O")
                    .Item(FreeXRibbonCommandIds.PivotLayoutTabular, "Show in Tabular Form", "T")
                    .Separator()
                    .Item(FreeXRibbonCommandIds.PivotLayoutRepeatLabels, "Repeat All Item Labels", "R")
                    .Item(FreeXRibbonCommandIds.PivotLayoutNoRepeatLabels, "Do Not Repeat Item Labels", "N"))
                .Medium("Blank Rows", "Blank Rows", Ico.List, "B", menu: m => m
                    .Item(FreeXRibbonCommandIds.PivotBlankRowsInsert, "Insert Blank Line after Each Item", "I")
                    .Item(FreeXRibbonCommandIds.PivotBlankRowsRemove, "Remove Blank Line after Each Item", "R")))
            .Group("PivotTableDesignStyleOptionsGroup", "Style Options", null, priority: 170,
                g => g
                .Medium(FreeXRibbonCommandIds.PivotBandedRows, "Banded Rows", Ico.Table, "R")
                .Medium(FreeXRibbonCommandIds.PivotBandedColumns, "Banded Columns", Ico.Table, "U")
                .Large("Row Headers", "Row Headers", Ico.HeaderFooter, "W")
                .Large("Column Headers", "Column Headers", Ico.HeaderFooter, "H"))
            .Group("PivotTableDesignStylesGroup", "Styles", null, priority: 160,
                g => g
                .Medium("PivotTable Styles", "PivotTable Styles", Ico.PivotTable, "S"))
        )
        .Build();

    private static void AddShapeEffectMenuItems(RibbonMenuBuilder menu)
    {
        menu
            .Item(FreeXRibbonCommandIds.DrawingShapeEffectNone, "No Effect", "N", isChecked: false)
            .Separator()
            .Item(FreeXRibbonCommandIds.DrawingShapeEffectShadow, "Shadow", "S", isChecked: false)
            .Item(FreeXRibbonCommandIds.DrawingShapeEffectInnerShadow, "Inner Shadow", "I", isChecked: false)
            .Item(FreeXRibbonCommandIds.DrawingShapeEffectReflection, "Reflection", "R", isChecked: false)
            .Item(FreeXRibbonCommandIds.DrawingShapeEffectGlow, "Glow", "G", isChecked: false)
            .Item(FreeXRibbonCommandIds.DrawingShapeEffectSoftEdges, "Soft Edges", "E", isChecked: false)
            .Item(FreeXRibbonCommandIds.DrawingShapeEffectBevel, "Bevel", "B", isChecked: false)
            .Item(FreeXRibbonCommandIds.DrawingShapeEffectThreeDRotation, "3-D Rotation", "D", isChecked: false);
    }
}
