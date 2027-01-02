namespace FreeW.App.Presentation.DocumentView;

/// <summary>A floating table's page-local bounds and optional Word overlap setting.</summary>
public sealed record FloatingTableCollisionItem(int PageIndex, DocumentFloatRect Rect, bool? AllowsOverlap = null);

/// <summary>Resolves floating tables in document order without changing their horizontal position or size.</summary>
public static class FloatingTableCollisionPlanner
{
    /// <summary>
    /// Returns placements in input order. An absent overlap setting permits overlap. When either table
    /// disallows it, the later table moves down past earlier tables on the same page.
    /// </summary>
    public static IReadOnlyList<FloatingTableCollisionItem> Resolve(IReadOnlyList<FloatingTableCollisionItem> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);
        var resolved = new List<FloatingTableCollisionItem>(tables.Count);
        for (var index = 0; index < tables.Count; index++)
        {
            var table = tables[index] ?? throw new ArgumentException("A table cannot be null.", nameof(tables));
            if (table.PageIndex < 0 || !IsValid(table.Rect))
                throw new ArgumentOutOfRangeException(nameof(tables), "Tables require a nonnegative page and finite, positive bounds.");

            resolved.Add(ResolveNext(table, resolved));
        }

        return resolved;
    }

    internal static FloatingTableCollisionItem ResolveNext(
        FloatingTableCollisionItem table, IReadOnlyList<FloatingTableCollisionItem> resolved)
    {
        var rect = table.Rect;
        while (true)
        {
            var nextY = rect.YDip;
            foreach (var prior in resolved)
            {
                if (prior.PageIndex != table.PageIndex || (prior.AllowsOverlap != false && table.AllowsOverlap != false)
                    || !Intersects(rect, prior.Rect))
                    continue;

                nextY = Math.Max(nextY, prior.Rect.YDip + prior.Rect.HeightDip);
            }

            if (nextY == rect.YDip)
                break;

            // Each move passes at least one prior bottom, so a finite set cannot cycle.
            rect = rect with { YDip = nextY };
            if (!IsValid(rect))
                throw new InvalidOperationException("The displaced table bounds cannot be represented.");
        }

        return table with { Rect = rect };
    }

    internal static bool IsValid(DocumentFloatRect? rect) => rect is not null
        && double.IsFinite(rect.XDip) && double.IsFinite(rect.YDip)
        && double.IsFinite(rect.WidthDip) && double.IsFinite(rect.HeightDip)
        && rect.WidthDip > 0 && rect.HeightDip > 0
        && double.IsFinite(rect.XDip + rect.WidthDip) && rect.XDip + rect.WidthDip > rect.XDip
        && double.IsFinite(rect.YDip + rect.HeightDip) && rect.YDip + rect.HeightDip > rect.YDip;

    internal static bool Intersects(DocumentFloatRect a, DocumentFloatRect b) =>
        a.XDip < b.XDip + b.WidthDip && b.XDip < a.XDip + a.WidthDip
        && a.YDip < b.YDip + b.HeightDip && b.YDip < a.YDip + a.HeightDip;
}

/// <summary>One layout pass of single-page, page- or margin-anchored floating tables.</summary>
public sealed class FloatingTablePlacementSession
{
    private readonly List<FloatingTableCollisionItem> _placed = [];

    public DocumentFloatingObjectPlacementPlan Place(
        DocumentViewSurfacePlan surface,
        DocumentFloatingObjectPlacementPlan placement,
        double widthDip,
        double heightDip,
        DocumentTableFloatingPositionPlan position)
    {
        // Text-relative anchors and cross-page tables need the final pagination geometry.
        if (!surface.IsPrintLayout || position.VerticalAnchor is not (FreeW.Core.Model.TableVerticalAnchor.Page
            or FreeW.Core.Model.TableVerticalAnchor.Margin))
            return placement;

        var rect = new DocumentFloatRect(placement.XDip, placement.YDip, widthDip, heightDip);
        var pageTop = surface.PageTopDip(placement.AnchorPageIndex);
        var pageBottom = pageTop + surface.PageHeightDip;
        if (placement.AnchorPageIndex < 0 || !FloatingTableCollisionPlanner.IsValid(rect)
            || rect.TopDip < pageTop || rect.BottomDip > pageBottom)
            return placement;

        var item = new FloatingTableCollisionItem(placement.AnchorPageIndex, rect, position.AllowsOverlap);
        var resolved = FloatingTableCollisionPlanner.ResolveNext(item, _placed);
        // Prefer a free slot above the anchor if moving down would cross the page boundary.
        if (resolved.Rect.BottomDip > pageBottom)
        {
            var candidate = rect;
            while (true)
            {
                var nextY = candidate.YDip;
                foreach (var prior in _placed)
                {
                    if (prior.PageIndex != item.PageIndex
                        || (prior.AllowsOverlap != false && item.AllowsOverlap != false)
                        || !FloatingTableCollisionPlanner.Intersects(candidate, prior.Rect))
                        continue;
                    nextY = Math.Min(nextY, prior.Rect.TopDip - candidate.HeightDip);
                }

                if (nextY == candidate.YDip)
                {
                    resolved = item with { Rect = candidate };
                    break;
                }
                if (nextY < pageTop || !double.IsFinite(nextY))
                {
                    // No same-page slot exists; retain the authored placement.
                    resolved = item;
                    break;
                }
                candidate = candidate with { YDip = nextY };
            }
        }
        _placed.Add(resolved);
        return placement with { YDip = resolved.Rect.YDip };
    }
}
