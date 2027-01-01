`Simple.xls` is copied from the ExcelDataReader test data set for legacy BIFF reader coverage.

Source: https://github.com/ExcelDataReader/ExcelDataReader/blob/develop/src/TestData/xls/SIMPLE.XLS
License: MIT, matching the upstream ExcelDataReader repository.

`Simple.xlsb` is copied from the ExcelDataReader test data set (`NumDoubleDateBoolString.xlsb`)
for BIFF12 binary-workbook reader coverage. It has three sheets; the first carries mixed cell
types (number, double, date, bool, text).

Source: https://github.com/ExcelDataReader/ExcelDataReader/blob/develop/src/TestData/NumDoubleDateBoolString.xlsb
License: MIT, matching the upstream ExcelDataReader repository.

`CellGradientFillLinear.xlsx` is an Excel-authored cell gradient-fill parity fixture used to
verify the WPF gradient render against Excel ground truth. It carries three labeled gradient
blocks on sheet `Gradient`:

- `B2:E5`  — 2-stop linear, degree 0 (left->right): blue (0,70,200) -> orange (255,140,0)
- `B7:E10` — 2-stop linear, degree 90 (top->bottom): green (0,160,0) -> white (255,255,255)
- `B12:E15` — 3-stop linear, degree 0: red (220,30,30) -> yellow (255,230,0) -> blue (30,60,220)

It was produced by the `--generate-excel-cellstyle-corpus-fixtures` tool (which lays out the
labels and ranges) and then having the `<gradientFill>` elements injected into `xl/styles.xml`
deterministically (the Excel COM `Interior.Gradient` API returns null when driven headless, so
the gradient stops are written directly into the OOXML). Excel opens the file without recovery and
reads back the stop counts/degrees/colors exactly (verified via `Interior.Gradient.ColorStops`).

`EncryptedStaleBofAfterEof.xls` is a one-sheet workbook FreeX saved with a structure password, so
it is encrypted (RC4 CryptoAPI). By chance, the four bytes after the end of its Workbook stream's
last 1,024-byte block, counted from the previous block, read as a BOF header (`09 08`) followed by
a length over 8,224. NPOI 2.8.1 reads those stale bytes as another record and failed on the file
(about one encrypted file in 65,536). The file itself is valid: msoffcrypto-tool decrypts it and
xlrd reads it. Sheet1!A1 holds 1 and A5 holds 43889.

`XlsCharts.xls` was made in Excel 365 through its object model and saved as Excel 97-2003. Sheet
`Data` holds A1:C5 (Month, North, South; Jan to Apr; North 10 to 40, South 1000 to 4000). Sheet
`Charts` holds three charts and a shape: `Sales`, a clustered column of Data!A1:B5 titled "Sales",
axis titles "Month" and "Units", value axis 0 to 50, legend at the bottom; `Share`, a pie of the
same range with value and percent labels and no legend; `Both`, a column of North with South as a
line on a secondary axis; and `Box`, a rectangle reading "Note". Sheet `Bars` is a chart sheet: a
bar chart of Data!A1:B5 titled "Bars". The user name Excel wrote (WRITEACCESS and the summary
information's author fields) was overwritten with spaces; Excel opens the file and lists the same
charts.
