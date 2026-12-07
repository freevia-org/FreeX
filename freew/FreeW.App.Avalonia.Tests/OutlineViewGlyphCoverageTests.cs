using System.Linq;
using FreeW.App.Presentation.Editing;
using SkiaSharp;

namespace FreeW.App.Avalonia.Tests;

/// <summary>
/// The Avalonia outline view shows the same toolbar glyphs and row markers as WPF (both come from
/// <see cref="OutlineViewPlanner"/>). Avalonia has no embedded face for the geometric-shape glyphs, so they only
/// render when the platform font fallback (Skia <see cref="SKFontManager.MatchCharacter(int)"/>, which is what
/// Avalonia's Skia font manager calls) resolves a face that really contains each code point. The headless
/// drawing backend used by the other tests substitutes a stub font manager and cannot detect tofu, so this goes
/// straight to Skia and fails on any platform whose fallback chain leaves a glyph unresolved.
/// </summary>
public sealed class OutlineViewGlyphCoverageTests
{
    private static string[] SharedGlyphs() =>
        Enum.GetValues<OutlineCommand>()
            .Select(OutlineViewPlanner.CommandGlyph)
            .Concat([OutlineViewPlanner.RowMarkers.ExpandedHeading, OutlineViewPlanner.RowMarkers.CollapsedHeading])
            .Select(glyph => glyph.Trim())
            .Distinct()
            .ToArray();

    /// <summary>
    /// Returns a description of every glyph for which the platform fallback chain does not resolve a face that
    /// contains the code point. This is the assertion seam: it takes the glyph list so a test can prove it reports
    /// an uncoverable glyph without editing the production planner data.
    /// </summary>
    private static string[] FindUncoveredGlyphs(IEnumerable<string> glyphs, Func<int, bool> isCovered)
    {
        var uncovered = new List<string>();
        foreach (var glyph in glyphs)
        {
            var codePoint = char.ConvertToUtf32(glyph, 0);
            if (!isCovered(codePoint))
            {
                uncovered.Add($"U+{codePoint:X4} ({glyph}) needs a platform fallback face or it renders as tofu");
            }
        }

        return uncovered.ToArray();
    }

    /// <summary>The real resolver: the platform fallback chain must yield a face that really contains the code point.</summary>
    private static bool IsCoveredByPlatformFallback(int codePoint)
    {
        using var matched = SKFontManager.Default.MatchCharacter(codePoint);
        if (matched is null)
            return false;
        using var font = new SKFont(matched);
        return font.ContainsGlyph(codePoint);
    }

    [Fact]
    public void Planner_glyphs_resolve_to_a_real_face_through_the_platform_fallback_chain()
    {
        FindUncoveredGlyphs(SharedGlyphs(), IsCoveredByPlatformFallback).Should().BeEmpty();
    }

    [Fact]
    public void Coverage_check_reports_exactly_the_code_points_the_resolver_calls_uncovered()
    {
        // A fake resolver keeps this independent of installed fonts (macOS Last Resort covers even U+10FFFF).
        var uncoveredCodePoint = 0x25B2;
        var glyphs = new[] { "⟪", "▲", "▼" };

        var uncovered = FindUncoveredGlyphs(glyphs, codePoint => codePoint != uncoveredCodePoint);

        uncovered.Should().ContainSingle().Which.Should().Contain("U+25B2");
    }

    [Fact]
    public void Coverage_check_reports_nothing_when_the_resolver_covers_every_code_point()
    {
        FindUncoveredGlyphs(["⟪", "▲", "▼"], _ => true).Should().BeEmpty();
    }
}
