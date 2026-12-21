using System.IO;
using System.Text;

using FreeX.App.Presentation.Import;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

/// <summary>Parses an already-read import snapshot without accessing worksheet or UI state.</summary>
internal static class GetDataSnapshotParser
{
    internal sealed record ParsedGetData(Workbook Workbook, IFileAdapter Adapter);

    internal static ParsedGetData Parse(byte[]? xmlBytes, string? decodedText, ImportDataOptions options)
    {
        if (xmlBytes is not null)
        {
            var adapter = new SpreadsheetXmlFileAdapter();
            using var stream = new MemoryStream(xmlBytes);
            return new ParsedGetData(adapter.Load(stream), adapter);
        }

        ArgumentNullException.ThrowIfNull(decodedText);
        var delimiter = ImportDataPlanner.ResolveDelimiter(options, decodedText);
        // An explicit delimiter must not be overridden by an embedded sep= directive.
        var allowSeparatorDirective = options.Delimiter == ImportDelimiterKind.Detect;
        var textAdapter = new DelimitedTextFileAdapter(
            ".csv", "Text", delimiter, allowSeparatorDirective, options.TreatConsecutiveDelimitersAsOne);
        // Keep the existing Get Data value-coercion path: pass decoded text through the shared
        // delimited reader using UTF-8 without a BOM.
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        using var textStream = new MemoryStream(utf8.GetBytes(decodedText));
        return new ParsedGetData(textAdapter.Load(textStream), textAdapter);
    }

    internal static Task<ParsedGetData> ParseAsync(
        byte[]? xmlBytes,
        string? decodedText,
        ImportDataOptions options,
        CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parsed = Parse(xmlBytes, decodedText, options);
            cancellationToken.ThrowIfCancellationRequested();
            return parsed;
        }, cancellationToken);
}
