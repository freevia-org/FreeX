using System.Text;
using SkiaSharp;

namespace Free.Shared.Pdf.Skia;

internal static class SkiaPdfDestinationEncoding
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static void ValidateEmittedNames(PdfContentDocument document)
    {
        // Validate the same filtered/trimmed plans the producer emits, across every page before
        // the destination stream is touched. An unused external DestinationName is not emitted.
        foreach (var page in document.Pages)
        {
            foreach (var destination in PdfAnnotationPlanner.BuildNamedDestinations(page))
                ValidateName(destination.Name);
            foreach (var link in PdfAnnotationPlanner.BuildLinkAnnotations(page))
                if (string.IsNullOrEmpty(link.Uri))
                    ValidateName(link.DestinationName!);
        }
    }

    internal static SKData CreateData(string name)
    {
        ValidateName(name);
        // Pinned native Skia expects valid UTF8 followed by exactly one terminating zero. Its
        // managed string overload instead uses ASCII. Definition and link must share exact bytes:
        // destination names are ordinal identifiers, not URIs or normalized display strings.
        var bytes = new byte[checked(StrictUtf8.GetByteCount(name) + 1)];
        StrictUtf8.GetBytes(name, bytes);
        return SKData.CreateCopy(bytes);
    }

    private static void ValidateName(string name)
    {
        if (name.Contains('\0'))
            throw new ArgumentException("PDF destination names cannot contain NUL.", nameof(name));
        _ = StrictUtf8.GetByteCount(name); // Reject invalid UTF16 instead of substituting a name.
    }
}
