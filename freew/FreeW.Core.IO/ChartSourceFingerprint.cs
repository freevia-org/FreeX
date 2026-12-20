using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using FreeW.Core.Model;

namespace FreeW.Core.IO;

internal static class ChartSourceFingerprint
{
    private static readonly JsonSerializerOptions Options = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public static string Compute(Chart chart) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(chart, Options)));

    public static PreservedDrawing? OriginalDrawing(Chart? chart) =>
        chart?.Source is { } source && source.Fingerprint == Compute(chart) ? source.Drawing : null;

    public static bool CanPreserve(Chart chart, IReadOnlyList<PreservedPart> parts) =>
        OriginalDrawing(chart) is { } drawing && drawing.References.All(reference =>
            parts.Any(part => part.PartName == reference.PreservedPartName && part.RelationshipType is not null));
}
