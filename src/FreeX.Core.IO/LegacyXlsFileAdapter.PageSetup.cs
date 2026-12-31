using System.Reflection;
using System.Text;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

namespace FreeX.Core.IO;

public sealed partial class LegacyXlsFileAdapter
{
    // A header or footer in BIFF8 holds at most 255 characters, codes included. Excel refuses a
    // longer one when it is typed, and so can't keep one from an .xlsx either.
    private const int BiffMaxHeaderFooterLength = 255;

    // HEADERFOOTER (0x089C) holds the first-page and even-page headers and footers, and the
    // "different first page", "different odd and even pages", "scale with document" and "align
    // with page margins" options. Its data: the future record header (12 bytes), a view GUID
    // (16 bytes, zero for the sheet itself), the options, the lengths of the even header, even
    // footer, first header and first footer, then each of those that isn't empty as a string.
    private const int HeaderFooterOptionsOffset = 28;
    private const int HeaderFooterDifferentOddEven = 0x01;
    private const int HeaderFooterDifferentFirst = 0x02;
    private const int HeaderFooterScaleWithDocument = 0x04;
    private const int HeaderFooterAlignWithMargins = 0x08;

    private static readonly FieldInfo HeaderFooterRecordField =
        typeof(PageSettingsBlock).GetField("_headerFooter", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(nameof(PageSettingsBlock), "_headerFooter");

    private static readonly FieldInfo HeaderFooterRawDataField =
        typeof(HeaderFooterRecord).GetField("_rawData", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(nameof(HeaderFooterRecord), "_rawData");

    private static readonly FieldInfo PrinterSettingsField =
        typeof(PageSettingsBlock).GetField("_plsRecords", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(nameof(PageSettingsBlock), "_plsRecords");

    private sealed record HeaderFooterOptions(
        bool DifferentOddEven,
        bool DifferentFirst,
        bool ScaleWithDocument,
        bool AlignWithMargins,
        WorksheetHeaderFooter EvenHeader,
        WorksheetHeaderFooter EvenFooter,
        WorksheetHeaderFooter FirstHeader,
        WorksheetHeaderFooter FirstFooter)
    {
        public static HeaderFooterOptions Default { get; } =
            new(false, false, true, true, EmptyHeaderFooter, EmptyHeaderFooter, EmptyHeaderFooter, EmptyHeaderFooter);

        public static HeaderFooterOptions Of(Sheet sheet) => new(
            sheet.DifferentOddEvenHeaderFooter,
            sheet.DifferentFirstPageHeaderFooter,
            sheet.HeaderFooterScaleWithDocument,
            sheet.HeaderFooterAlignWithMargins,
            sheet.EvenPageHeader,
            sheet.EvenPageFooter,
            sheet.FirstPageHeader,
            sheet.FirstPageFooter);

        public void ApplyTo(Sheet sheet)
        {
            sheet.DifferentOddEvenHeaderFooter = DifferentOddEven;
            sheet.DifferentFirstPageHeaderFooter = DifferentFirst;
            sheet.HeaderFooterScaleWithDocument = ScaleWithDocument;
            sheet.HeaderFooterAlignWithMargins = AlignWithMargins;
            sheet.EvenPageHeader = EvenHeader;
            sheet.EvenPageFooter = EvenFooter;
            sheet.FirstPageHeader = FirstHeader;
            sheet.FirstPageFooter = FirstFooter;
        }
    }

    private static readonly WorksheetHeaderFooter EmptyHeaderFooter = new("", "", "");

    private static PageSettingsBlock? FindPageSettings(HSSFSheet sheet) =>
        sheet.Sheet.Records.OfType<PageSettingsBlock>().FirstOrDefault();

    private static void LoadHeaderFooterOptions(ISheet sourceSheet, Sheet sheet)
    {
        if (sourceSheet is HSSFSheet hssfSheet)
            (ReadHeaderFooterOptions(hssfSheet) ?? DefaultHeaderFooterOptions(hssfSheet)).ApplyTo(sheet);
    }

    // With no HEADERFOOTER record, Excel aligns the header and footer with the page margins only
    // on a sheet that Excel 2007 or later saved. Older versions had no such option, and Excel
    // reads a sheet they saved, or one NPOI made, as not aligned. The sheet's BOF record says
    // which version saved it last (verLastXLSaved; 4 is Excel 2007).
    private static HeaderFooterOptions DefaultHeaderFooterOptions(HSSFSheet sheet) =>
        sheet.Sheet.Records.Count > 0 && sheet.Sheet.Records[0] is BOFRecord bof && ((bof.RequiredVersion >> 8) & 0x0F) >= 4
            ? HeaderFooterOptions.Default
            : HeaderFooterOptions.Default with { AlignWithMargins = false };

    private static HeaderFooterOptions? ReadHeaderFooterOptions(HSSFSheet sheet)
    {
        if (FindPageSettings(sheet) is not { } settings ||
            HeaderFooterRecordField.GetValue(settings) is not HeaderFooterRecord record ||
            HeaderFooterRawDataField.GetValue(record) is not byte[] data ||
            data.Length < HeaderFooterOptionsOffset + 10)
        {
            return null;
        }

        try
        {
            var options = BitConverter.ToUInt16(data, HeaderFooterOptionsOffset);
            var lengths = new int[4];
            for (var index = 0; index < lengths.Length; index++)
                lengths[index] = BitConverter.ToUInt16(data, HeaderFooterOptionsOffset + 2 + index * 2);

            var offset = HeaderFooterOptionsOffset + 10;
            var texts = new string[4];
            for (var index = 0; index < texts.Length; index++)
                texts[index] = lengths[index] == 0 ? "" : ReadUnicodeString(data, ref offset);

            return new HeaderFooterOptions(
                (options & HeaderFooterDifferentOddEven) != 0,
                (options & HeaderFooterDifferentFirst) != 0,
                (options & HeaderFooterScaleWithDocument) != 0,
                (options & HeaderFooterAlignWithMargins) != 0,
                ParseHeaderFooterRawText(texts[0]),
                ParseHeaderFooterRawText(texts[1]),
                ParseHeaderFooterRawText(texts[2]),
                ParseHeaderFooterRawText(texts[3]));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // XLUnicodeString: the character count, a flag byte (1 when each character takes two
    // bytes), then the characters.
    private static string ReadUnicodeString(byte[] data, ref int offset)
    {
        var length = BitConverter.ToUInt16(data, offset);
        var wide = (data[offset + 2] & 0x01) != 0;
        offset += 3;
        var byteCount = wide ? length * 2 : length;
        if (offset + byteCount > data.Length)
            throw new ArgumentException("The header or footer text runs past the end of its record.");
        var text = wide
            ? Encoding.Unicode.GetString(data, offset, byteCount)
            : Encoding.Latin1.GetString(data, offset, byteCount);
        offset += byteCount;
        return text;
    }

    private static void WriteUnicodeString(List<byte> data, string text)
    {
        var wide = text.Any(character => character > 0xFF);
        data.AddRange(BitConverter.GetBytes((ushort)text.Length));
        data.Add(wide ? (byte)1 : (byte)0);
        data.AddRange(wide ? Encoding.Unicode.GetBytes(text) : Encoding.Latin1.GetBytes(text));
    }

    // Excel writes each section that has text, left, center and right, each after its code,
    // with its codes as the file holds them (&P where the model shows &[Page]).
    private static string ToHeaderFooterRawText(WorksheetHeaderFooter headerFooter)
    {
        var text = new StringBuilder();
        if (!string.IsNullOrEmpty(headerFooter.Left))
            text.Append("&L").Append(XlsxWorksheetPageSetupMapper.ToHeaderFooterText(headerFooter.Left));
        if (!string.IsNullOrEmpty(headerFooter.Center))
            text.Append("&C").Append(XlsxWorksheetPageSetupMapper.ToHeaderFooterText(headerFooter.Center));
        if (!string.IsNullOrEmpty(headerFooter.Right))
            text.Append("&R").Append(XlsxWorksheetPageSetupMapper.ToHeaderFooterText(headerFooter.Right));
        return text.ToString();
    }

    private static WorksheetPrintComments ReadPrintComments(IPrintSetup printSetup) =>
        !printSetup.Notes
            ? WorksheetPrintComments.None
            : printSetup.EndNote ? WorksheetPrintComments.AtEnd : WorksheetPrintComments.AsDisplayed;

    private static int PaperCode(Sheet sheet) =>
        sheet.PaperSizeCode > 0 && !PaperSizeCodes.TryGetEnum(sheet.PaperSizeCode, out _)
            ? sheet.PaperSizeCode
            : PaperSizeCodes.GetCode(sheet.PaperSize);

    private sealed partial class BiffWorkbookWriter
    {
        // Writes the sheet's page setup where it differs from what the file's sheet has, so a
        // setting FreeX doesn't model (an exotic paper size, the printer's own settings) stays as
        // the file has it. A sheet this save created starts from NPOI's setup, which fits the
        // sheet onto one page with margins of 0.75 and 1 inch, so it gets every setting that
        // differs from that.
        private void WritePageSetup(Sheet modelSheet, HSSFSheet target)
        {
            var current = new Sheet(modelSheet.Id, modelSheet.Name);
            LoadPageLayout(target, current);
            var setup = target.PrintSetup;
            var printerSettingsChanged = false;
            var paperOrOrientationChanged = false;

            if (modelSheet.PageMargins != current.PageMargins)
            {
                target.SetMargin(MarginType.LeftMargin, modelSheet.PageMargins.Left);
                target.SetMargin(MarginType.RightMargin, modelSheet.PageMargins.Right);
                target.SetMargin(MarginType.TopMargin, modelSheet.PageMargins.Top);
                target.SetMargin(MarginType.BottomMargin, modelSheet.PageMargins.Bottom);
            }

            if (modelSheet.HeaderMargin != current.HeaderMargin)
                setup.HeaderMargin = modelSheet.HeaderMargin;
            if (modelSheet.FooterMargin != current.FooterMargin)
                setup.FooterMargin = modelSheet.FooterMargin;

            if (modelSheet.PageOrientation != current.PageOrientation)
            {
                setup.Landscape = modelSheet.PageOrientation == WorksheetPageOrientation.Landscape;
                setup.NoOrientation = false;
                printerSettingsChanged = true;
                paperOrOrientationChanged = true;
            }

            var paperCode = PaperCode(modelSheet);
            if (paperCode != PaperCode(current) && paperCode is > 0 and <= short.MaxValue)
            {
                setup.PaperSize = (short)paperCode;
                printerSettingsChanged = true;
                paperOrOrientationChanged = true;
            }

            var fit = modelSheet.FitToPage == true;
            if (fit != (current.FitToPage == true))
                target.FitToPage = fit;
            var scale = modelSheet.ScaleToFit;
            if (fit)
            {
                if (scale.FitToPagesWide != current.ScaleToFit.FitToPagesWide || scale.FitToPagesTall != current.ScaleToFit.FitToPagesTall)
                {
                    setup.FitWidth = (short)Math.Clamp(scale.FitToPagesWide ?? 0, 0, short.MaxValue);
                    setup.FitHeight = (short)Math.Clamp(scale.FitToPagesTall ?? 0, 0, short.MaxValue);
                }
            }
            else if ((scale.ScalePercent ?? 100) != (current.ScaleToFit.ScalePercent ?? 100))
            {
                setup.Scale = (short)Math.Clamp(scale.ScalePercent ?? 100, 10, 400);
                printerSettingsChanged = true;
            }

            if (modelSheet.PageOrder != current.PageOrder)
                setup.LeftToRight = modelSheet.PageOrder == WorksheetPageOrder.OverThenDown;

            if (modelSheet.FirstPageNumber != current.FirstPageNumber)
            {
                setup.UsePage = modelSheet.FirstPageNumber is not null;
                setup.PageStart = (short)Math.Clamp(modelSheet.FirstPageNumber ?? 1, short.MinValue, short.MaxValue);
            }

            if (modelSheet.PrintCopies is { } copies && copies != current.PrintCopies)
            {
                setup.Copies = (short)Math.Clamp(copies, 1, short.MaxValue);
                printerSettingsChanged = true;
            }

            if (modelSheet.PrintQualityDpi is { } dpi && dpi != current.PrintQualityDpi)
            {
                setup.HResolution = (short)Math.Clamp(dpi, 1, short.MaxValue);
                printerSettingsChanged = true;
            }

            if (modelSheet.PrintQualityVerticalDpi != current.PrintQualityVerticalDpi &&
                (modelSheet.PrintQualityVerticalDpi ?? modelSheet.PrintQualityDpi) is { } verticalDpi)
            {
                setup.VResolution = (short)Math.Clamp(verticalDpi, 1, short.MaxValue);
                printerSettingsChanged = true;
            }

            if (modelSheet.PrintBlackAndWhite != current.PrintBlackAndWhite)
                setup.NoColor = modelSheet.PrintBlackAndWhite;
            if (modelSheet.PrintDraftQuality != current.PrintDraftQuality)
                setup.Draft = modelSheet.PrintDraftQuality;
            if (modelSheet.PrintComments != current.PrintComments)
            {
                setup.Notes = modelSheet.PrintComments != WorksheetPrintComments.None;
                setup.EndNote = modelSheet.PrintComments == WorksheetPrintComments.AtEnd;
            }

            // The paper size, scale, orientation, copies and print quality count only when the
            // "settings are not valid" flag is clear.
            if (printerSettingsChanged)
                setup.ValidSettings = false;

            if (paperOrOrientationChanged)
                RemovePrinterSettings(target);

            if (modelSheet.CenterHorizontallyOnPage != current.CenterHorizontallyOnPage)
                target.HorizontallyCenter = modelSheet.CenterHorizontallyOnPage;
            if (modelSheet.CenterVerticallyOnPage != current.CenterVerticallyOnPage)
                target.VerticallyCenter = modelSheet.CenterVerticallyOnPage;
            if (modelSheet.PrintGridlines != current.PrintGridlines)
                target.IsPrintGridlines = modelSheet.PrintGridlines;
            if (modelSheet.PrintHeadings != current.PrintHeadings)
                target.IsPrintRowAndColumnHeadings = modelSheet.PrintHeadings;
            if (modelSheet.AutoPageBreaks is { } autoBreaks && autoBreaks != current.AutoPageBreaks)
                target.Autobreaks = autoBreaks;

            WriteHeadersAndFooters(modelSheet, current, target);
        }

        // A sheet saved with a printer chosen has a PLS record: the printer driver's own settings
        // (DEVMODE), which hold the orientation and paper size too, and data only that driver
        // reads. Excel rewrites it through the driver when either changes; FreeX can't, and a
        // stale one still says the old paper and orientation to the driver. It is dropped, as
        // the sheet then prints with the printer's defaults and the sheet's own settings.
        private static void RemovePrinterSettings(HSSFSheet target)
        {
            if (FindPageSettings(target) is { } settings &&
                PrinterSettingsField.GetValue(settings) is System.Collections.IList printerSettings)
            {
                printerSettings.Clear();
            }
        }

        private void WriteHeadersAndFooters(Sheet modelSheet, Sheet current, HSSFSheet target)
        {
            var tooLong = new List<string>();
            if (FindPageSettings(target) is not { } settings)
                return;

            if (modelSheet.PageHeader != current.PageHeader &&
                FitsInBiff(ToHeaderFooterRawText(modelSheet.PageHeader), "header", tooLong) is { } header)
            {
                settings.Header = new HeaderRecord(header);
            }

            if (modelSheet.PageFooter != current.PageFooter &&
                FitsInBiff(ToHeaderFooterRawText(modelSheet.PageFooter), "footer", tooLong) is { } footer)
            {
                settings.Footer = new FooterRecord(footer);
            }

            var wanted = HeaderFooterOptions.Of(modelSheet);
            var absent = DefaultHeaderFooterOptions(target);
            var existing = ReadHeaderFooterOptions(target) ?? absent;
            if (wanted != existing)
            {
                var texts = new[]
                {
                    FitsInBiff(ToHeaderFooterRawText(wanted.EvenHeader), "even page header", tooLong) ?? "",
                    FitsInBiff(ToHeaderFooterRawText(wanted.EvenFooter), "even page footer", tooLong) ?? "",
                    FitsInBiff(ToHeaderFooterRawText(wanted.FirstHeader), "first page header", tooLong) ?? "",
                    FitsInBiff(ToHeaderFooterRawText(wanted.FirstFooter), "first page footer", tooLong) ?? "",
                };
                HeaderFooterRecordField.SetValue(settings, wanted == absent
                    ? null
                    : CreateHeaderFooterRecord(wanted, texts));
            }

            if (tooLong.Count > 0)
            {
                Warnings.Add($"[{modelSheet.Name}]: The {string.Join(", ", tooLong)} {(tooLong.Count == 1 ? "is" : "are")} longer than the " +
                    $"{BiffMaxHeaderFooterLength} characters Excel 97-2003 allows, so {(tooLong.Count == 1 ? "it was" : "they were")} not saved. Save as .xlsx to keep {(tooLong.Count == 1 ? "it" : "them")}.");
            }

            if (HasHeaderFooterPictures(modelSheet))
                Warnings.Add($"[{modelSheet.Name}]: The pictures in the header or footer were not saved in the Excel 97-2003 format. Save as .xlsx to keep them.");
        }

        private static string? FitsInBiff(string rawText, string part, List<string> tooLong)
        {
            if (rawText.Length <= BiffMaxHeaderFooterLength)
                return rawText;
            tooLong.Add(part);
            return null;
        }

        private static HeaderFooterRecord CreateHeaderFooterRecord(HeaderFooterOptions options, string[] texts)
        {
            var data = new List<byte>();
            data.AddRange(BitConverter.GetBytes(HeaderFooterRecord.sid));
            data.AddRange(new byte[10 + 16]);
            var flags = (options.DifferentOddEven ? HeaderFooterDifferentOddEven : 0) |
                (options.DifferentFirst ? HeaderFooterDifferentFirst : 0) |
                (options.ScaleWithDocument ? HeaderFooterScaleWithDocument : 0) |
                (options.AlignWithMargins ? HeaderFooterAlignWithMargins : 0);
            data.AddRange(BitConverter.GetBytes((ushort)flags));
            foreach (var text in texts)
                data.AddRange(BitConverter.GetBytes((ushort)text.Length));
            foreach (var text in texts.Where(text => text.Length > 0))
                WriteUnicodeString(data, text);
            return new HeaderFooterRecord(data.ToArray());
        }

        private static bool HasHeaderFooterPictures(Sheet sheet) =>
            sheet.PageHeaderPictures != WorksheetHeaderFooterPictureSet.Empty ||
            sheet.PageFooterPictures != WorksheetHeaderFooterPictureSet.Empty ||
            sheet.FirstPageHeaderPictures != WorksheetHeaderFooterPictureSet.Empty ||
            sheet.FirstPageFooterPictures != WorksheetHeaderFooterPictureSet.Empty ||
            sheet.EvenPageHeaderPictures != WorksheetHeaderFooterPictureSet.Empty ||
            sheet.EvenPageFooterPictures != WorksheetHeaderFooterPictureSet.Empty;
    }
}
