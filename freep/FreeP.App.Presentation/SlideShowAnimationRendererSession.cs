using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowAnimationParagraphRangeOverlayPlan(
    ShapeAnimation Animation,
    SlideShape Shape,
    double InitialOpacity);

public sealed record SlideShowAnimationAuxiliaryOverlayPlan(
    SlideShowAnimationPlaybackTargetKind TargetKind,
    SlideShape Shape)
{
    public bool UsesOpacityMask => TargetKind == SlideShowAnimationPlaybackTargetKind.Fill;
}

public sealed record SlideShowAnimationOverlayShapePlan(
    uint ShapeId,
    SlideShape PrimaryShape,
    double InitialOpacity,
    bool SuppressBaseShape,
    SlideShape? ParagraphBackgroundShape,
    IReadOnlyList<SlideShape> ParagraphShapes,
    IReadOnlyList<SlideShowAnimationParagraphRangeOverlayPlan> ParagraphRangeShapes,
    IReadOnlyList<SlideShowAnimationAuxiliaryOverlayPlan> AuxiliaryLayers)
{
    public bool IsParagraphBuild => ParagraphShapes.Count > 0;
    public bool IsParagraphRangeBuild => ParagraphRangeShapes.Count > 0;
    public bool GroupWholeShape { get; init; }
    public IReadOnlyList<ShapeAnimation> CharacterRanges { get; init; } = [];
    public IReadOnlyDictionary<ShapeAnimation, (uint Start, uint End)>? MixedTextRanges { get; init; }
    public ShapeAnimation? BrushUnderline { get; init; }
    public ShapeAnimation? WordFade { get; init; }
}

public sealed record SlideShowAnimationOverlayPlan(
    IReadOnlyList<SlideShowAnimationOverlayShapePlan> Shapes)
{
    public IReadOnlyList<SlideShowBrushUnderlineDiagnostic> BrushDiagnostics { get; init; } = [];
    public static SlideShowAnimationOverlayPlan Empty { get; } = new(
        Array.Empty<SlideShowAnimationOverlayShapePlan>());
}

public enum SlideShowAnimationPlaybackTargetKind
{
    Primary,
    Paragraph,
    ParagraphRange,
    ParagraphRangeOriginal,
    Fill,
    Line,
    FontStyle,
    FontSize,
    WordFade,
    Fallback
}

public sealed record SlideShowAnimationPlaybackTargetAvailability(
    IReadOnlySet<uint> PrimaryShapeIds,
    IReadOnlyDictionary<uint, int> ParagraphCounts,
    IReadOnlySet<uint> FillShapeIds,
    IReadOnlySet<uint> LineShapeIds,
    IReadOnlySet<uint> FontStyleShapeIds,
    IReadOnlySet<uint> FontSizeShapeIds,
    IReadOnlySet<ShapeAnimation>? ParagraphRangeAnimations = null)
{
    public IReadOnlyDictionary<(uint ShapeId, SlideShowAnimationPlaybackTargetKind Kind), int> GroupedAuxiliaryCounts { get; init; }
        = new Dictionary<(uint, SlideShowAnimationPlaybackTargetKind), int>();
    public IReadOnlyDictionary<ShapeAnimation, IReadOnlyList<int>> BrushUnderlineOffsets { get; init; }
        = new Dictionary<ShapeAnimation, IReadOnlyList<int>>();
    public IReadOnlyDictionary<ShapeAnimation, SlideShowWordFadeTiming> WordFadeTimings { get; init; }
        = new Dictionary<ShapeAnimation, SlideShowWordFadeTiming>();
    public IReadOnlySet<ShapeAnimation> ParagraphRangeReplacements { get; init; } = new HashSet<ShapeAnimation>();
}

/// <summary>
/// Tracks the native controls materialized for a slide-show animation overlay while keeping
/// target classification, paragraph indexing, and base-reveal decisions renderer-neutral.
/// </summary>
public sealed class SlideShowAnimationTargetRegistry<TElement>
    where TElement : class
{
    private readonly Dictionary<uint, TElement> _primary = new();
    private readonly Dictionary<uint, TElement> _fill = new();
    private readonly Dictionary<uint, TElement> _line = new();
    private readonly Dictionary<uint, TElement> _fontStyle = new();
    private readonly Dictionary<uint, TElement> _fontSize = new();
    private readonly Dictionary<uint, IReadOnlyList<TElement>> _paragraphs = new();
    private readonly Dictionary<ShapeAnimation, TElement> _paragraphRanges = new();
    private readonly Dictionary<ShapeAnimation, TElement> _paragraphOriginals = new();
    private readonly Dictionary<(uint, SlideShowAnimationPlaybackTargetKind), List<TElement>> _groupedAuxiliary = new();
    private readonly Dictionary<ShapeAnimation, IReadOnlyList<int>> _brushOffsets = new();
    private readonly Dictionary<ShapeAnimation, SlideShowWordFadeTiming> _wordFades = new();

    public void Clear()
    {
        _primary.Clear();
        _fill.Clear();
        _line.Clear();
        _fontStyle.Clear();
        _fontSize.Clear();
        _paragraphs.Clear();
        _paragraphRanges.Clear();
        _paragraphOriginals.Clear();
        _groupedAuxiliary.Clear();
        _brushOffsets.Clear();
        _wordFades.Clear();
    }

    public void Register(
        uint shapeId,
        SlideShowAnimationPlaybackTargetKind targetKind,
        TElement element)
    {
        var targets = targetKind switch
        {
            SlideShowAnimationPlaybackTargetKind.Primary => _primary,
            SlideShowAnimationPlaybackTargetKind.Fill => _fill,
            SlideShowAnimationPlaybackTargetKind.Line => _line,
            SlideShowAnimationPlaybackTargetKind.FontStyle => _fontStyle,
            SlideShowAnimationPlaybackTargetKind.FontSize => _fontSize,
            _ => throw new ArgumentOutOfRangeException(nameof(targetKind), targetKind, null),
        };
        targets[shapeId] = RequireElement(element);
    }

    public void RegisterParagraphs(uint shapeId, IReadOnlyList<TElement> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        _paragraphs[shapeId] = elements;
    }

    public void RegisterParagraphRange(ShapeAnimation animation, TElement element)
    {
        ArgumentNullException.ThrowIfNull(animation);
        _paragraphRanges[animation] = RequireElement(element);
    }

    public void RegisterParagraphOriginal(ShapeAnimation animation, TElement element) =>
        _paragraphOriginals[animation] = RequireElement(element);

    public void RegisterGroupedAuxiliary(uint shapeId, SlideShowAnimationPlaybackTargetKind kind, TElement element)
    {
        var key = (shapeId, kind);
        if (!_groupedAuxiliary.TryGetValue(key, out var elements))
            _groupedAuxiliary.Add(key, elements = []);
        elements.Add(RequireElement(element));
    }

    public void RegisterBrushUnderline(ShapeAnimation animation, IReadOnlyList<int> offsets) =>
        _brushOffsets[animation] = offsets;

    public void RegisterWordFade(ShapeAnimation animation, SlideShowWordFadeTiming timing) =>
        _wordFades[animation] = timing;

    public bool CanRevealBase(uint shapeId) =>
        !_paragraphs.ContainsKey(shapeId)
        && !_paragraphRanges.Keys.Any(animation => animation.ShapeId == shapeId);

    public SlideShowAnimationPlaybackTargetAvailability BuildAvailability() =>
        new(
            _primary.Keys.ToHashSet(),
            _paragraphs.ToDictionary(pair => pair.Key, pair => pair.Value.Count),
            _fill.Keys.Concat(_groupedAuxiliary.Keys.Where(k => k.Item2 == SlideShowAnimationPlaybackTargetKind.Fill).Select(k => k.Item1)).ToHashSet(),
            _line.Keys.Concat(_groupedAuxiliary.Keys.Where(k => k.Item2 == SlideShowAnimationPlaybackTargetKind.Line).Select(k => k.Item1)).ToHashSet(),
            _fontStyle.Keys.Concat(_groupedAuxiliary.Keys.Where(k => k.Item2 == SlideShowAnimationPlaybackTargetKind.FontStyle).Select(k => k.Item1)).ToHashSet(),
            _fontSize.Keys.Concat(_groupedAuxiliary.Keys.Where(k => k.Item2 == SlideShowAnimationPlaybackTargetKind.FontSize).Select(k => k.Item1)).ToHashSet(),
            _paragraphRanges.Keys.ToHashSet())
        {
            GroupedAuxiliaryCounts = _groupedAuxiliary.ToDictionary(pair => pair.Key, pair => pair.Value.Count),
            BrushUnderlineOffsets = new Dictionary<ShapeAnimation, IReadOnlyList<int>>(_brushOffsets),
            WordFadeTimings = new Dictionary<ShapeAnimation, SlideShowWordFadeTiming>(_wordFades),
            ParagraphRangeReplacements = _paragraphOriginals.Keys.ToHashSet()
        };

    public TElement? Resolve(SlideShowAnimationPlaybackOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (_groupedAuxiliary.TryGetValue((operation.ShapeId, operation.TargetKind), out var grouped))
            return operation.TargetIndex >= 0 && operation.TargetIndex < grouped.Count ? grouped[operation.TargetIndex] : null;

        return operation.TargetKind switch
        {
            SlideShowAnimationPlaybackTargetKind.Primary =>
                _primary.GetValueOrDefault(operation.ShapeId),
            SlideShowAnimationPlaybackTargetKind.Paragraph =>
                ResolveParagraph(operation.ShapeId, operation.TargetIndex),
            SlideShowAnimationPlaybackTargetKind.ParagraphRange =>
                _paragraphRanges.GetValueOrDefault(operation.Playback.Animation),
            SlideShowAnimationPlaybackTargetKind.ParagraphRangeOriginal =>
                _paragraphOriginals.GetValueOrDefault(operation.Playback.Animation),
            SlideShowAnimationPlaybackTargetKind.Fill =>
                _fill.GetValueOrDefault(operation.ShapeId),
            SlideShowAnimationPlaybackTargetKind.Line =>
                _line.GetValueOrDefault(operation.ShapeId),
            SlideShowAnimationPlaybackTargetKind.FontStyle =>
                _fontStyle.GetValueOrDefault(operation.ShapeId),
            SlideShowAnimationPlaybackTargetKind.FontSize =>
                _fontSize.GetValueOrDefault(operation.ShapeId),
            SlideShowAnimationPlaybackTargetKind.Fallback => null,
            _ => throw new ArgumentOutOfRangeException(
                nameof(operation),
                operation.TargetKind,
                null),
        };
    }

    private TElement? ResolveParagraph(uint shapeId, int targetIndex) =>
        _paragraphs.TryGetValue(shapeId, out var paragraphs)
        && targetIndex >= 0
        && targetIndex < paragraphs.Count
            ? paragraphs[targetIndex]
            : null;

    private static TElement RequireElement(TElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element;
    }
}

public sealed record SlideShowAnimationOverlayElementPlan(
    uint ShapeId,
    SlideShowAnimationPlaybackTargetKind? TargetKind,
    double InitialOpacity,
    bool UsesOpacityMask = false)
{
    public IReadOnlyList<LayoutRect>? ClipRects { get; init; }
    public bool ExcludeClipRects { get; init; }
    public bool KeepClip { get; init; }
}

/// <summary>
/// Owns the renderer-neutral sequencing that materializes an animation overlay. Native hosts
/// provide bitmap rendering, control creation, and visual-tree insertion delegates.
/// </summary>
public static class SlideShowAnimationOverlayMaterializer
{
    public static int Materialize<TElement, TBitmap>(
        SlideShowAnimationOverlayPlan plan,
        Func<SlideShape, TBitmap?> renderShape,
        Func<TBitmap, SlideShowAnimationOverlayElementPlan, TElement> createElement,
        Action<TElement> addElement,
        SlideShowAnimationTargetRegistry<TElement> targets,
        ISet<uint> suppressedShapeIds,
        Func<uint, double, TElement>? createGroup = null,
        Action<TElement, TElement>? addGroupChild = null,
        Func<SlideShape, uint, uint, IReadOnlyList<LayoutRect>?>? measureCharacters = null,
        Action<SlideShowBrushUnderlineDiagnostic>? reportBrushDiagnostic = null)
        where TElement : class
        where TBitmap : class
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(renderShape);
        ArgumentNullException.ThrowIfNull(createElement);
        ArgumentNullException.ThrowIfNull(addElement);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(suppressedShapeIds);

        var materializedCount = 0;
        foreach (var shapePlan in plan.Shapes)
        {
            if (shapePlan.BrushUnderline is { } brush)
            {
                if (measureCharacters is not null && TryMaterializeBrushUnderline(shapePlan, brush, measureCharacters,
                    renderShape, createElement, addElement, targets, ref materializedCount))
                {
                    suppressedShapeIds.Add(shapePlan.ShapeId);
                    continue;
                }
                reportBrushDiagnostic?.Invoke(new(shapePlan.ShapeId,
                    "Brush underline cannot be measured or represented; using the existing static style fallback."));
            }
            if (shapePlan.WordFade is { } wordFade)
            {
                if (measureCharacters is not null && TryMaterializeWordFade(shapePlan, wordFade, measureCharacters,
                    renderShape, createElement, addElement, targets, ref materializedCount))
                {
                    suppressedShapeIds.Add(shapePlan.ShapeId);
                    continue;
                }
            }
            if (shapePlan.CharacterRanges.Count > 0)
            {
                if (measureCharacters is not null && TryMaterializeCharacters(shapePlan, measureCharacters,
                    renderShape, createElement, addElement, targets, ref materializedCount, createGroup, addGroupChild))
                    suppressedShapeIds.Add(shapePlan.ShapeId);
                continue;
            }
            if ((!shapePlan.GroupWholeShape || (createGroup is not null && addGroupChild is not null))
                && TryMaterializeParagraphRanges(
                    shapePlan,
                    renderShape,
                    createElement,
                    addElement,
                    targets,
                    ref materializedCount,
                    createGroup,
                    addGroupChild))
            {
                suppressedShapeIds.Add(shapePlan.ShapeId);
                continue;
            }

            if (TryMaterializeParagraphs(
                    shapePlan,
                    renderShape,
                    createElement,
                    addElement,
                    targets,
                    ref materializedCount))
            {
                suppressedShapeIds.Add(shapePlan.ShapeId);
                continue;
            }

            if (renderShape(shapePlan.PrimaryShape) is not { } primaryBitmap)
                continue;

            var primary = CreateAndAdd(
                primaryBitmap,
                new SlideShowAnimationOverlayElementPlan(
                    shapePlan.ShapeId,
                    SlideShowAnimationPlaybackTargetKind.Primary,
                    shapePlan.InitialOpacity),
                createElement,
                addElement,
                ref materializedCount);
            targets.Register(
                shapePlan.ShapeId,
                SlideShowAnimationPlaybackTargetKind.Primary,
                primary);

            foreach (var layer in shapePlan.AuxiliaryLayers)
            {
                if (renderShape(layer.Shape) is not { } layerBitmap)
                    continue;

                var element = CreateAndAdd(
                    layerBitmap,
                    new SlideShowAnimationOverlayElementPlan(
                        shapePlan.ShapeId,
                        layer.TargetKind,
                        0,
                        layer.UsesOpacityMask),
                    createElement,
                    addElement,
                    ref materializedCount);
                targets.Register(shapePlan.ShapeId, layer.TargetKind, element);
            }

            if (shapePlan.SuppressBaseShape)
                suppressedShapeIds.Add(shapePlan.ShapeId);
        }

        return materializedCount;
    }

    private static bool TryMaterializeBrushUnderline<TElement, TBitmap>(
        SlideShowAnimationOverlayShapePlan plan, ShapeAnimation animation,
        Func<SlideShape, uint, uint, IReadOnlyList<LayoutRect>?> measure,
        Func<SlideShape, TBitmap?> render, Func<TBitmap, SlideShowAnimationOverlayElementPlan, TElement> create,
        Action<TElement> add, SlideShowAnimationTargetRegistry<TElement> targets, ref int count)
        where TElement : class where TBitmap : class
    {
        var letters = SlideShowBrushUnderlinePlanner.Plan(plan.PrimaryShape, animation, measure);
        if (letters is null || SlideShowAnimationOverlayPlanner.CreateCharacterStyleShape(plan.PrimaryShape, animation) is not { } styled)
            return false;
        var body = SlideCloner.CloneShape(plan.PrimaryShape);
        body.TextBody = null;
        var original = SlideCloner.CloneShape(plan.PrimaryShape);
        original.Fill = styled.Fill = null;
        original.Outline = styled.Outline = null;
        original.Effects = styled.Effects = null;
        if (render(body) is not { } bodyBitmap || render(original) is not { } originalBitmap ||
            render(styled) is not { } styledBitmap) return false;
        var primary = CreateAndAdd(bodyBitmap, new(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.Primary, 1),
            create, add, ref count);
        targets.Register(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.Primary, primary);
        CreateAndAdd(originalBitmap, new(plan.ShapeId, null, 1)
            { ClipRects = letters.Select(letter => letter.Bounds).ToArray(), ExcludeClipRects = true, KeepClip = true },
            create, add, ref count);
        foreach (var letter in letters)
        {
            var oldElement = CreateAndAdd(originalBitmap, new(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.FontStyle, 1)
                { ClipRects = [letter.Bounds], KeepClip = true }, create, add, ref count);
            targets.RegisterGroupedAuxiliary(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.FontStyle, oldElement);
            var element = CreateAndAdd(styledBitmap, new(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.FontStyle, 0)
                { ClipRects = [letter.Bounds], KeepClip = true }, create, add, ref count);
            targets.RegisterGroupedAuxiliary(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.FontStyle, element);
        }
        targets.RegisterBrushUnderline(animation, letters.Select(letter => letter.DelayMs).ToArray());
        return true;
    }

    private static bool TryMaterializeWordFade<TElement, TBitmap>(
        SlideShowAnimationOverlayShapePlan plan, ShapeAnimation animation,
        Func<SlideShape, uint, uint, IReadOnlyList<LayoutRect>?> measure,
        Func<SlideShape, TBitmap?> render, Func<TBitmap, SlideShowAnimationOverlayElementPlan, TElement> create,
        Action<TElement> add, SlideShowAnimationTargetRegistry<TElement> targets, ref int count)
        where TElement : class where TBitmap : class
    {
        var timing = SlideShowWordFadePlanner.Plan(plan.PrimaryShape, animation);
        if (timing is null) return false;
        var clips = new List<IReadOnlyList<LayoutRect>>();
        foreach (var word in timing.Words)
        {
            var rects = measure(plan.PrimaryShape, word.Start, word.End);
            if (rects is null || rects.Count == 0 || rects.Any(r => !double.IsFinite(r.X) || !double.IsFinite(r.Y) ||
                !double.IsFinite(r.Width) || !double.IsFinite(r.Height) || r.Width <= 0 || r.Height <= 0) ||
                rects.Any(r => clips.SelectMany(c => c).Any(previous =>
                    r.X < previous.X + previous.Width && previous.X < r.X + r.Width &&
                    r.Y < previous.Y + previous.Height && previous.Y < r.Y + r.Height)))
                return false;
            clips.Add(rects);
        }
        var body = SlideCloner.CloneShape(plan.PrimaryShape);
        body.TextBody = null;
        var text = SlideCloner.CloneShape(plan.PrimaryShape);
        text.Fill = null;
        text.Outline = null;
        text.Effects = null;
        if (render(body) is not { } bodyBitmap || render(text) is not { } textBitmap) return false;
        var primary = CreateAndAdd(bodyBitmap, new(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.Primary, 1),
            create, add, ref count);
        targets.Register(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.Primary, primary);
        CreateAndAdd(textBitmap, new(plan.ShapeId, null, 1)
            { ClipRects = clips.SelectMany(c => c).ToArray(), ExcludeClipRects = true, KeepClip = true }, create, add, ref count);
        foreach (var clip in clips)
        {
            var element = CreateAndAdd(textBitmap, new(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.WordFade,
                animation.Kind == AnimationKind.Entrance ? 0 : 1) { ClipRects = clip, KeepClip = true }, create, add, ref count);
            targets.RegisterGroupedAuxiliary(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.WordFade, element);
        }
        targets.RegisterWordFade(animation, timing);
        return true;
    }

    private static bool TryMaterializeCharacters<TElement, TBitmap>(
        SlideShowAnimationOverlayShapePlan plan,
        Func<SlideShape, uint, uint, IReadOnlyList<LayoutRect>?> measure,
        Func<SlideShape, TBitmap?> render,
        Func<TBitmap, SlideShowAnimationOverlayElementPlan, TElement> create,
        Action<TElement> add, SlideShowAnimationTargetRegistry<TElement> targets, ref int count,
        Func<uint, double, TElement>? createGroup, Action<TElement, TElement>? addGroupChild)
        where TElement : class where TBitmap : class
    {
        if (plan.GroupWholeShape && (createGroup is null || addGroupChild is null)) return false;
        if (plan.MixedTextRanges is { } mixed && plan.CharacterRanges.Count == 2 && !plan.GroupWholeShape)
        {
            var first = plan.CharacterRanges[0];
            var second = plan.CharacterRanges[1];
            var outer = mixed[first];
            var inner = mixed[second];
            if (first.Kind == AnimationKind.Entrance && second.Kind == AnimationKind.Exit && outer != inner &&
                outer.Start <= inner.Start && inner.End <= outer.End)
                return TryMaterializeContainedFade(plan, first, second, outer, inner, measure, render, create,
                    add, targets, ref count, createGroup, addGroupChild);
        }
        // Differently overlapping ranges cannot be composited independently without double painting.
        var groups = plan.CharacterRanges.GroupBy(a => plan.MixedTextRanges is { } mixed
                ? mixed[a] : (Start: a.CharacterRangeStart!.Value, End: a.CharacterRangeEnd!.Value))
            .OrderBy(g => g.Key.Start).ToArray();
        for (int i = 1; i < groups.Length; i++)
            if (groups[i].Key.Start <= groups[i - 1].Key.End) return false;
        var clips = new List<IReadOnlyList<LayoutRect>>();
        foreach (var group in groups)
        {
            var rects = measure(plan.PrimaryShape, group.Key.Start, group.Key.End);
            if (rects is null || rects.Count == 0) return false;
            clips.Add(rects);
        }
        var body = SlideCloner.CloneShape(plan.PrimaryShape);
        body.TextBody = null;
        var text = SlideCloner.CloneShape(plan.PrimaryShape);
        text.Fill = null;
        text.Outline = null;
        text.Effects = null;
        var bodyBitmap = render(body);
        var textBitmap = render(text);
        if (bodyBitmap is null || textBitmap is null) return false;
        TElement? parent = null;
        if (plan.GroupWholeShape)
        {
            parent = createGroup!(plan.ShapeId, plan.InitialOpacity);
            add(parent);
            targets.Register(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.Primary, parent);
        }
        void Add(TElement element)
        {
            if (parent is null) add(element);
            else addGroupChild!(parent, element);
        }
        if (bodyBitmap is not null)
            CreateAndAdd(bodyBitmap, new(plan.ShapeId, null, 1), create, Add, ref count);
        var all = clips.SelectMany(r => r).ToArray();
        CreateAndAdd(textBitmap, new(plan.ShapeId, null, 1) { ClipRects = all, ExcludeClipRects = true },
            create, Add, ref count);
        for (int i = 0; i < groups.Length; i++)
        {
            var ordinary = groups[i].Where(a => !SlideShowAnimationOverlayPlanner.IsCharacterStyle(a)).ToArray();
            var initial = plan.MixedTextRanges is not null && ordinary.Length > 0
                ? (ordinary[0].Kind == AnimationKind.Entrance ? 0 : 1)
                : ordinary.Any(a => a.Kind is AnimationKind.Entrance or AnimationKind.Motion && a.TriggerShapeId is null) ? 0 : 1;
            var element = CreateAndAdd(textBitmap, new(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.ParagraphRange, initial)
                { ClipRects = clips[i] }, create, Add, ref count);
            foreach (var animation in ordinary) targets.RegisterParagraphRange(animation, element);
            foreach (var animation in groups[i].Where(SlideShowAnimationOverlayPlanner.IsCharacterStyle))
            {
                var variant = SlideShowAnimationOverlayPlanner.CreateCharacterStyleShape(plan.PrimaryShape, animation);
                if (variant is null) continue;
                variant.Fill = null;
                variant.Outline = null;
                variant.Effects = null;
                if (render(variant) is not { } bitmap) continue;
                var styled = CreateAndAdd(bitmap, new(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.ParagraphRange, 0)
                    { ClipRects = clips[i] }, create, Add, ref count);
                targets.RegisterParagraphRange(animation, styled);
            }
        }
        return true;
    }

    private static bool TryMaterializeContainedFade<TElement, TBitmap>(
        SlideShowAnimationOverlayShapePlan plan, ShapeAnimation entrance, ShapeAnimation exit,
        (uint Start, uint End) outer, (uint Start, uint End) inner,
        Func<SlideShape, uint, uint, IReadOnlyList<LayoutRect>?> measure,
        Func<SlideShape, TBitmap?> render, Func<TBitmap, SlideShowAnimationOverlayElementPlan, TElement> create,
        Action<TElement> add, SlideShowAnimationTargetRegistry<TElement> targets, ref int count,
        Func<uint, double, TElement>? createGroup, Action<TElement, TElement>? addGroupChild)
        where TElement : class where TBitmap : class
    {
        if (createGroup is null || addGroupChild is null) return false;
        var outerRects = measure(plan.PrimaryShape, outer.Start, outer.End);
        var innerRects = measure(plan.PrimaryShape, inner.Start, inner.End);
        if (outerRects is null || outerRects.Count == 0 || innerRects is null || innerRects.Count == 0) return false;
        var remainder = new List<IReadOnlyList<LayoutRect>>();
        var text = plan.PrimaryShape.PlainText;
        bool AddRemainder(uint start, uint end)
        {
            while (text[(int)start] == '\n') { if (start == end) return true; start++; }
            while (text[(int)end] == '\n') { if (start == end) return true; end--; }
            var rects = measure(plan.PrimaryShape, start, end);
            if (rects is null || rects.Count == 0) return false;
            remainder.Add(rects);
            return true;
        }
        if (outer.Start < inner.Start && !AddRemainder(outer.Start, inner.Start - 1) ||
            inner.End < outer.End && !AddRemainder(inner.End + 1, outer.End)) return false;
        var body = SlideCloner.CloneShape(plan.PrimaryShape);
        body.TextBody = null;
        var textShape = SlideCloner.CloneShape(plan.PrimaryShape);
        textShape.Fill = null;
        textShape.Outline = null;
        textShape.Effects = null;
        var bodyBitmap = render(body);
        var textBitmap = render(textShape);
        if (bodyBitmap is null || textBitmap is null) return false;

        CreateAndAdd(bodyBitmap, new(plan.ShapeId, null, 1), create, add, ref count);
        CreateAndAdd(textBitmap, new(plan.ShapeId, null, 1) { ClipRects = outerRects, ExcludeClipRects = true }, create, add, ref count);
        var group = createGroup(plan.ShapeId, 0);
        add(group);
        targets.RegisterParagraphRange(entrance, group);
        void AddChild(TElement child) => addGroupChild(group, child);
        foreach (var rects in remainder)
            CreateAndAdd(textBitmap, new(plan.ShapeId, null, 1) { ClipRects = rects }, create, AddChild, ref count);
        var innerElement = CreateAndAdd(textBitmap, new(plan.ShapeId, SlideShowAnimationPlaybackTargetKind.ParagraphRange, 1)
            { ClipRects = innerRects }, create, AddChild, ref count);
        targets.RegisterParagraphRange(exit, innerElement);
        return true;
    }

    private static bool TryMaterializeParagraphRanges<TElement, TBitmap>(
        SlideShowAnimationOverlayShapePlan shapePlan,
        Func<SlideShape, TBitmap?> renderShape,
        Func<TBitmap, SlideShowAnimationOverlayElementPlan, TElement> createElement,
        Action<TElement> addElement,
        SlideShowAnimationTargetRegistry<TElement> targets,
        ref int materializedCount,
        Func<uint, double, TElement>? createGroup,
        Action<TElement, TElement>? addGroupChild)
        where TElement : class
        where TBitmap : class
    {
        if (!shapePlan.IsParagraphRangeBuild)
            return false;

        var renderedRanges = new List<(SlideShowAnimationParagraphRangeOverlayPlan Plan, TBitmap Bitmap)>();
        foreach (var range in shapePlan.ParagraphRangeShapes)
        {
            if (renderShape(range.Shape) is { } bitmap)
                renderedRanges.Add((range, bitmap));
        }

        if (renderedRanges.Count == 0)
            return false;

        TElement? group = null;
        if (shapePlan.GroupWholeShape)
        {
            group = createGroup!(shapePlan.ShapeId, shapePlan.InitialOpacity);
            addElement(group);
            targets.Register(shapePlan.ShapeId, SlideShowAnimationPlaybackTargetKind.Primary, group);
        }
        void AddLayer(TElement element)
        {
            if (group is null) addElement(element);
            else addGroupChild!(group, element);
        }

        var bodyLayers = group is null ? [] : shapePlan.AuxiliaryLayers.Where(layer =>
            layer.TargetKind is not (SlideShowAnimationPlaybackTargetKind.FontStyle or SlideShowAnimationPlaybackTargetKind.FontSize)).ToArray();
        if (bodyLayers.Length > 0 && shapePlan.ParagraphBackgroundShape is { } background)
        {
            // Separate the body from text so color overlays cannot cover either background or ranged text.
            var body = SlideCloner.CloneShape(background);
            body.TextBody = null;
            if (renderShape(body) is { } bodyBitmap)
                CreateAndAdd(bodyBitmap, new SlideShowAnimationOverlayElementPlan(shapePlan.ShapeId, null, 1),
                    createElement, AddLayer, ref materializedCount);
            foreach (var layer in bodyLayers)
            {
                if (renderShape(layer.Shape) is not { } bitmap) continue;
                var element = CreateAndAdd(bitmap, new SlideShowAnimationOverlayElementPlan(
                    shapePlan.ShapeId, layer.TargetKind, 0, layer.UsesOpacityMask),
                    createElement, AddLayer, ref materializedCount);
                targets.RegisterGroupedAuxiliary(shapePlan.ShapeId, layer.TargetKind, element);
            }
            var text = SlideCloner.CloneShape(background);
            text.Fill = null;
            text.Outline = null;
            text.Effects = null;
            if (renderShape(text) is { } textBitmap)
                CreateAndAdd(textBitmap, new SlideShowAnimationOverlayElementPlan(shapePlan.ShapeId, null, 1),
                    createElement, AddLayer, ref materializedCount);
        }
        else
        {
            AddParagraphBackground(shapePlan, renderShape, createElement, AddLayer, ref materializedCount);
        }
        if (group is not null && shapePlan.ParagraphBackgroundShape?.TextBody is not null)
        {
            AddGroupedTextAuxiliary(shapePlan, index => !shapePlan.ParagraphRangeShapes.Any(range =>
                range.Animation.ParagraphRangeStart <= (uint)index &&
                (range.Animation.ParagraphRangeEnd ?? range.Animation.ParagraphRangeStart) >= (uint)index),
                AddLayer, renderShape, createElement, targets, ref materializedCount);
        }
        foreach (var (range, bitmap) in renderedRanges)
        {
            if (!shapePlan.GroupWholeShape && shapePlan.ParagraphRangeShapes.Count == 1 &&
                range.Animation.Kind == AnimationKind.Emphasis && range.Animation.PreservedIterationXml is null &&
                range.Animation.Preset is AnimationPreset.Grow or AnimationPreset.Shrink &&
                SlideShowPlaybackPlanner.ResolveFontSizeBehavior(range.Animation) is not null &&
                SlideShowAnimationOverlayPlanner.CreateCharacterStyleShape(range.Shape, range.Animation) is { } resized &&
                renderShape(resized) is { } resizedBitmap)
            {
                var original = CreateAndAdd(bitmap, new SlideShowAnimationOverlayElementPlan(shapePlan.ShapeId, null, 1),
                    createElement, AddLayer, ref materializedCount);
                var replacement = CreateAndAdd(resizedBitmap, new SlideShowAnimationOverlayElementPlan(
                    shapePlan.ShapeId, SlideShowAnimationPlaybackTargetKind.ParagraphRange, 0),
                    createElement, AddLayer, ref materializedCount);
                targets.RegisterParagraphOriginal(range.Animation, original);
                targets.RegisterParagraphRange(range.Animation, replacement);
                continue;
            }
            // A single paragraph style effect needs a separate styled layer; animating
            // the original range's opacity would hide text instead of applying style.
            if (!shapePlan.GroupWholeShape && shapePlan.ParagraphRangeShapes.Count == 1 &&
                SlideShowAnimationOverlayPlanner.IsParagraphStyleAddition(range.Animation) &&
                SlideShowAnimationOverlayPlanner.CreateCharacterStyleShape(range.Shape, range.Animation) is { } styled &&
                renderShape(styled) is { } styledBitmap)
            {
                CreateAndAdd(bitmap, new SlideShowAnimationOverlayElementPlan(shapePlan.ShapeId, null, 1),
                    createElement, AddLayer, ref materializedCount);
                var styleElement = CreateAndAdd(styledBitmap, new SlideShowAnimationOverlayElementPlan(
                    shapePlan.ShapeId, SlideShowAnimationPlaybackTargetKind.ParagraphRange, 0),
                    createElement, AddLayer, ref materializedCount);
                targets.RegisterParagraphRange(range.Animation, styleElement);
                continue;
            }
            if (group is not null && shapePlan.AuxiliaryLayers.Any(layer =>
                layer.TargetKind is SlideShowAnimationPlaybackTargetKind.FontStyle or SlideShowAnimationPlaybackTargetKind.FontSize))
            {
                var rangeGroup = createGroup!(shapePlan.ShapeId, range.InitialOpacity);
                AddLayer(rangeGroup);
                CreateAndAdd(bitmap, new SlideShowAnimationOverlayElementPlan(
                    shapePlan.ShapeId, SlideShowAnimationPlaybackTargetKind.ParagraphRange, 1),
                    createElement, child => addGroupChild!(rangeGroup, child), ref materializedCount);
                targets.RegisterParagraphRange(range.Animation, rangeGroup);
                AddGroupedTextAuxiliary(shapePlan, index =>
                    range.Animation.ParagraphRangeStart <= (uint)index &&
                    (range.Animation.ParagraphRangeEnd ?? range.Animation.ParagraphRangeStart) >= (uint)index,
                    child => addGroupChild!(rangeGroup, child), renderShape, createElement, targets, ref materializedCount);
                continue;
            }
            var element = CreateAndAdd(
                bitmap,
                new SlideShowAnimationOverlayElementPlan(
                    shapePlan.ShapeId,
                    SlideShowAnimationPlaybackTargetKind.ParagraphRange,
                    range.InitialOpacity),
                createElement,
                AddLayer,
                ref materializedCount);
            targets.RegisterParagraphRange(range.Animation, element);
        }

        return true;
    }

    private static void AddGroupedTextAuxiliary<TElement, TBitmap>(
        SlideShowAnimationOverlayShapePlan plan, Func<int, bool> visible,
        Action<TElement> add, Func<SlideShape, TBitmap?> renderShape,
        Func<TBitmap, SlideShowAnimationOverlayElementPlan, TElement> createElement,
        SlideShowAnimationTargetRegistry<TElement> targets, ref int count)
        where TElement : class where TBitmap : class
    {
        foreach (var layer in plan.AuxiliaryLayers.Where(layer =>
            layer.TargetKind is SlideShowAnimationPlaybackTargetKind.FontStyle or SlideShowAnimationPlaybackTargetKind.FontSize))
        {
            if (layer.Shape.TextBody is not { } body || !Enumerable.Range(0, body.Paragraphs.Count).Any(visible))
                continue;
            var masked = SlideShowAnimationBuildPlanner.MaskParagraphs(layer.Shape, visible);
            masked.Fill = null;
            masked.Outline = null;
            masked.Effects = null;
            if (renderShape(masked) is not { } bitmap) continue;
            var element = CreateAndAdd(bitmap, new SlideShowAnimationOverlayElementPlan(
                plan.ShapeId, layer.TargetKind, 0), createElement, add, ref count);
            targets.RegisterGroupedAuxiliary(plan.ShapeId, layer.TargetKind, element);
        }
    }

    private static bool TryMaterializeParagraphs<TElement, TBitmap>(
        SlideShowAnimationOverlayShapePlan shapePlan,
        Func<SlideShape, TBitmap?> renderShape,
        Func<TBitmap, SlideShowAnimationOverlayElementPlan, TElement> createElement,
        Action<TElement> addElement,
        SlideShowAnimationTargetRegistry<TElement> targets,
        ref int materializedCount)
        where TElement : class
        where TBitmap : class
    {
        if (!shapePlan.IsParagraphBuild || shapePlan.ParagraphBackgroundShape is null)
            return false;

        AddParagraphBackground(
            shapePlan,
            renderShape,
            createElement,
            addElement,
            ref materializedCount);
        var paragraphElements = new List<TElement>(shapePlan.ParagraphShapes.Count);
        foreach (var paragraphShape in shapePlan.ParagraphShapes)
        {
            if (renderShape(paragraphShape) is not { } bitmap)
                continue;

            paragraphElements.Add(CreateAndAdd(
                bitmap,
                new SlideShowAnimationOverlayElementPlan(
                    shapePlan.ShapeId,
                    SlideShowAnimationPlaybackTargetKind.Paragraph,
                    shapePlan.InitialOpacity),
                createElement,
                addElement,
                ref materializedCount));
        }

        if (paragraphElements.Count == 0)
            return false;

        targets.RegisterParagraphs(shapePlan.ShapeId, paragraphElements);
        return true;
    }

    private static void AddParagraphBackground<TElement, TBitmap>(
        SlideShowAnimationOverlayShapePlan shapePlan,
        Func<SlideShape, TBitmap?> renderShape,
        Func<TBitmap, SlideShowAnimationOverlayElementPlan, TElement> createElement,
        Action<TElement> addElement,
        ref int materializedCount)
        where TElement : class
        where TBitmap : class
    {
        if (shapePlan.ParagraphBackgroundShape is not { } background ||
            renderShape(background) is not { } bitmap)
        {
            return;
        }

        CreateAndAdd(
            bitmap,
            new SlideShowAnimationOverlayElementPlan(shapePlan.ShapeId, null, 1),
            createElement,
            addElement,
            ref materializedCount);
    }

    private static TElement CreateAndAdd<TElement, TBitmap>(
        TBitmap bitmap,
        SlideShowAnimationOverlayElementPlan plan,
        Func<TBitmap, SlideShowAnimationOverlayElementPlan, TElement> createElement,
        Action<TElement> addElement,
        ref int materializedCount)
        where TElement : class
        where TBitmap : class
    {
        var element = createElement(bitmap, plan)
            ?? throw new InvalidOperationException("Animation overlay element creation returned null.");
        addElement(element);
        materializedCount++;
        return element;
    }
}

public sealed record SlideShowAnimationPlaybackOperation(
    SlideShowAnimationPlaybackTargetKind TargetKind,
    uint ShapeId,
    int TargetIndex,
    SlideShowShapeAnimationPlaybackPlan Playback,
    bool SuppressBaseBeforePlayback,
    bool RevealBaseUsingPlaybackTiming,
    SlideShowAnimationFallbackVisibilityPlan? FallbackVisibility = null,
    SlideShowFallbackAnimationPlaybackPlan? FallbackAnimation = null)
{
    public bool IsFallback => TargetKind == SlideShowAnimationPlaybackTargetKind.Fallback;
}

public sealed record SlideShowAnimationStepRendererPlan(
    IReadOnlyList<SlideShowAnimationPlaybackOperation> Operations,
    IReadOnlyList<SlideShowAnimationStepVisualCheckpointPlan> Checkpoints,
    SlideShowAnimationStepPlaybackReadinessPlan Readiness);

public sealed record SlideShowAnimationRepeatPlan(
    double? PassCount,
    bool RepeatIndefinitely,
    bool AutoReverse)
{
    public bool HasMultiplePasses => RepeatIndefinitely || PassCount is not null and not 1;
}

public sealed record SlideShowAnimationDoubleKeyFrame(double Value, double Progress);

public sealed record SlideShowAnimationColorKeyFrame(SrgbColor Value, double Progress);

public sealed record SlideShowAnimationColorTrackPlan(
    IReadOnlyList<SlideShowAnimationColorKeyFrame> Colors,
    IReadOnlyList<SlideShowAnimationDoubleKeyFrame> Opacities);

/// <summary>
/// Owns renderer-neutral slideshow animation overlay state and playback routing.
/// Native hosts materialize the planned shape variants and execute framework animations.
/// </summary>
public sealed class SlideShowAnimationRendererSession
{
    private readonly Presentation _presentation;

    public SlideShowAnimationRendererSession(Presentation presentation) =>
        _presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));

    public SlideShowAnimationOverlayPlan OverlayPlan { get; private set; } =
        SlideShowAnimationOverlayPlan.Empty;

    public SlideShowShapeAnimationVisualFramePlan? LastFrame { get; private set; }

    public SlideShowAnimationStepRendererPlan? LastStep { get; private set; }

    public SlideShowAnimationOverlayPlan PlanOverlay(Slide slide)
    {
        ArgumentNullException.ThrowIfNull(slide);
        OverlayPlan = SlideShowAnimationOverlayPlanner.Build(_presentation, slide);
        LastFrame = null;
        LastStep = null;
        return OverlayPlan;
    }

    public SlideShowAnimationStepRendererPlan PlanStep(
        AnimationStep step,
        int slideIndex,
        double slideWidthDip,
        double slideHeightDip,
        SlideShowAnimationPlaybackTargetAvailability targets,
        IReadOnlyDictionary<string, string>? effectiveColorMap = null)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(targets);

        var operations = SlideShowAnimationStepRendererPlanner.BuildOperations(
            step,
            _presentation,
            targets,
            effectiveColorMap);
        var checkpoints = SlideShowPlaybackFramePlanner.PlanAnimationStepCheckpoints(
            step,
            slideWidthDip,
            slideHeightDip);
        var readiness = SlideShowPlaybackFramePlanner.BuildAnimationStepPlaybackReadinessPlan(
            step,
            slideIndex,
            stepIndex: 0,
            slideWidthDip,
            slideHeightDip);
        LastStep = new SlideShowAnimationStepRendererPlan(operations, checkpoints, readiness);
        return LastStep;
    }

    public SlideShowShapeAnimationVisualFramePlan PlanFrame(
        SlideShowShapeAnimationPlaybackPlan plan,
        int elapsedMs,
        double slideWidthDip,
        double slideHeightDip)
    {
        LastFrame = SlideShowPlaybackFramePlanner.PlanFrame(
            plan,
            elapsedMs,
            slideWidthDip,
            slideHeightDip);
        return LastFrame;
    }

    public int ExecuteStep<TElement>(
        SlideShowAnimationStepRendererPlan plan,
        Func<SlideShowAnimationPlaybackOperation, TElement?> resolveTarget,
        Action<SlideShowAnimationPlaybackOperation> playFallback,
        Action<TElement, SlideShowAnimationPlaybackOperation> prepareTarget,
        Action<TElement, SlideShowAnimationPlaybackOperation> playTarget)
        where TElement : class
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(resolveTarget);
        ArgumentNullException.ThrowIfNull(playFallback);
        ArgumentNullException.ThrowIfNull(prepareTarget);
        ArgumentNullException.ThrowIfNull(playTarget);

        var executedCount = 0;
        foreach (var operation in plan.Operations)
        {
            if (operation.IsFallback)
            {
                playFallback(operation);
                executedCount++;
                continue;
            }

            if (resolveTarget(operation) is not { } element)
            {
                continue;
            }

            if (operation.SuppressBaseBeforePlayback)
            {
                prepareTarget(element, operation);
            }

            playTarget(element, operation);
            executedCount++;
        }

        return executedCount;
    }

    public SlideShowAnimationEffectTrackPlan PlanEffectTracks(
        SlideShowShapeAnimationPlaybackPlan plan) =>
        SlideShowAnimationEffectTrackPlanner.Build(plan)
        ?? throw new ArgumentException(
            $"{plan.EffectKind} does not use portable scalar effect tracks.",
            nameof(plan));

    // Zero-length passes have no repeat interval. Render one pass without
    // scheduling zero-delay repeat callbacks.
    public SlideShowShapeAnimationPlaybackPlan ResolveInstantPlayback(
        SlideShowShapeAnimationPlaybackPlan plan,
        IReadOnlyDictionary<string, string>? effectiveColorMap = null)
    {
        if (plan.DurationMs != 0)
            return plan;

        // A zero simple duration has no repeat interval; render one instantaneous pass.
        var pass = PlanRepeatPass(plan, 0, effectiveColorMap);
        return pass with { DelayMs = plan.DelayMs };
    }

    public SlideShowShapeAnimationPlaybackPlan PlanRepeatPass(
        SlideShowShapeAnimationPlaybackPlan plan,
        int passIndex,
        IReadOnlyDictionary<string, string>? effectiveColorMap = null,
        double progressLimit = 1)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var pass = passIndex == 0 ? plan : plan with { DelayMs = 0 };
        var passDuration = SlideShowRepeatTiming.DurationMs(plan.DurationMs, progressLimit);
        pass = pass with { DurationMs = passDuration, PassProgressLimit = progressLimit };
        if (SlideShowRepeatTiming.HasMixedBehaviors(plan))
        {
            return pass with
            {
                RepeatCount = null,
                RepeatIndefinitely = false,
                AutoReverse = false,
                ReverseBehaviorPass = passIndex % 2 == 1
            };
        }
        if (passIndex % 2 == 0 || !plan.AutoReverse)
        {
            return pass with
            {
                RepeatCount = null,
                RepeatIndefinitely = false,
                AutoReverse = false
            };
        }

        // Scalar tracks can be non-monotonic; reverse their sampling clock, not their endpoints.
        if (SlideShowAnimationEffectTrackPlanner.Build(plan) is not null)
        {
            return pass with
            {
                RepeatCount = null,
                RepeatIndefinitely = false,
                AutoReverse = false,
                ReverseScalarPass = true
            };
        }

        var reversedAnimation = PresentationAnimationCommandPlanner.CloneAnimation(plan.Animation);
        reversedAnimation.Kind = reversedAnimation.Kind switch
        {
            AnimationKind.Entrance => AnimationKind.Exit,
            AnimationKind.Exit => AnimationKind.Entrance,
            _ => AnimationKind.Emphasis
        };
        var reverse = SlideShowPlaybackPlanner.PlanShapeAnimation(
            reversedAnimation,
            0,
            _presentation,
            effectiveColorMap);
        return reverse with
        {
            DurationMs = passDuration,
            PassProgressLimit = progressLimit,
            Acceleration = plan.Deceleration,
            Deceleration = plan.Acceleration,
            RepeatCount = null,
            RepeatIndefinitely = false,
            AutoReverse = false,
            FromOpacity = plan.ToOpacity,
            ToOpacity = plan.FromOpacity,
            FromScale = plan.ToScale,
            ToScale = plan.FromScale,
            FromScaleX = plan.ToScaleX,
            FromScaleY = plan.ToScaleY,
            ToScaleX = plan.FromScaleX,
            ToScaleY = plan.FromScaleY,
            OffsetXFactor = -plan.OffsetXFactor,
            OffsetYFactor = -plan.OffsetYFactor,
            MotionKeyFrames = SlideShowPlaybackPlanner.ReverseMotionPathKeyFrames(plan.MotionKeyFrames)
        };
    }
}

public static class SlideShowAnimationOverlayPlanner
{
    internal static bool IsParagraphStyleAddition(ShapeAnimation animation)
    {
        if (animation.Kind != AnimationKind.Emphasis || animation.PreservedIterationXml is not null ||
            animation.Preset is not (AnimationPreset.Bold or AnimationPreset.Underline or AnimationPreset.ChangeFontStyle))
            return false;
        var style = SlideShowPlaybackPlanner.ResolveFontStyleBehavior(animation);
        return style.Italic != false && style.Bold != false && style.Underline != false &&
            (style.Italic == true || style.Bold == true || style.Underline == true ||
             animation.Preset is AnimationPreset.Bold or AnimationPreset.Underline);
    }

    internal static bool IsCharacterStyle(ShapeAnimation animation) =>
        animation.Preset is AnimationPreset.ChangeFontStyle or AnimationPreset.Bold or AnimationPreset.Underline
        || (animation.Preset is AnimationPreset.Grow or AnimationPreset.Shrink
            && SlideShowPlaybackPlanner.ResolveFontSizeBehavior(animation) is not null);

    internal static SlideShape? CreateCharacterStyleShape(SlideShape shape, ShapeAnimation animation) =>
        animation.Preset is AnimationPreset.Grow or AnimationPreset.Shrink
            ? BuildFontSizeShape(shape, [animation], animation.HasCharacterRange ? animation : null)
            : BuildFontStyleShape(shape, [animation], animation.HasCharacterRange ? animation : null);

    public static SlideShowAnimationOverlayPlan Build(Presentation presentation, Slide slide)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ArgumentNullException.ThrowIfNull(slide);

        var entranceShapeIds = new HashSet<uint>();
        var shapesById = new Dictionary<uint, SlideShape>();
        foreach (var shape in SlideShapeTraversal.EnumerateDepthFirst(slide))
            shapesById.TryAdd(shape.Id, shape);
        var animatedShapeIds = new List<uint>();
        var animatedShapeIdSet = new HashSet<uint>();
        var animationsByShapeId = new Dictionary<uint, List<ShapeAnimation>>();
        foreach (var animation in slide.Animations)
        {
            if (animation.HasUnsupportedTextTarget)
                continue;
            if (animation.HasCharacterRange &&
                (!shapesById.TryGetValue(animation.ShapeId, out var characterShape) ||
                 !SlideShowCharacterRangeGeometry.IsValid(characterShape, animation.CharacterRangeStart!.Value, animation.CharacterRangeEnd!.Value)))
                continue;
            if (animation.ParagraphRangeStart is uint start &&
                (!shapesById.TryGetValue(animation.ShapeId, out var target) ||
                 !SlideShowAnimationBuildPlanner.IsValidParagraphRange(target, start, animation.ParagraphRangeEnd ?? start)))
                continue;
            if (!animationsByShapeId.TryGetValue(animation.ShapeId, out var shapeAnimations))
            {
                shapeAnimations = [];
                animationsByShapeId.Add(animation.ShapeId, shapeAnimations);
            }
            shapeAnimations.Add(animation);

            if ((animation.Kind is AnimationKind.Entrance or AnimationKind.Motion)
                && animation.TriggerShapeId is null)
            {
                entranceShapeIds.Add(animation.ShapeId);
            }

            if (animation.Kind is AnimationKind.Entrance
                    or AnimationKind.Motion
                    or AnimationKind.Emphasis
                    or AnimationKind.Exit
                && animatedShapeIdSet.Add(animation.ShapeId))
            {
                animatedShapeIds.Add(animation.ShapeId);
            }
        }

        if (animatedShapeIds.Count == 0)
            return SlideShowAnimationOverlayPlan.Empty;

        var paragraphBuildShapeIds = SlideShowAnimationBuildPlanner.ReadParagraphBuildShapeIds(slide);
        var plans = new List<SlideShowAnimationOverlayShapePlan>(animatedShapeIds.Count);
        var brushDiagnostics = new List<SlideShowBrushUnderlineDiagnostic>();

        foreach (var shapeId in animatedShapeIds)
        {
            if (!shapesById.TryGetValue(shapeId, out var shape))
            {
                continue;
            }

            var shapeAnimations = animationsByShapeId[shapeId];
            bool hasBrush = shapeAnimations.Any(a => a.Preset == AnimationPreset.Underline && a.PreservedIterationXml is not null);
            if (hasBrush && shapeAnimations.Count != 1)
                brushDiagnostics.Add(new(shapeId, "Brush underline cannot be combined with other shape animations; using the existing style fallback."));
            var characterRanges = shapeAnimations.Where(a => a.HasCharacterRange).ToArray();
            var rangedAnimations = shapeAnimations
                .Where(animation => animation.ParagraphRangeStart.HasValue)
                .ToArray();
            var wholeAnimations = shapeAnimations.Where(animation => !animation.ParagraphRangeStart.HasValue && !animation.HasCharacterRange).ToArray();
            IReadOnlyDictionary<ShapeAnimation, (uint Start, uint End)>? mixedRanges = null;
            if (characterRanges.Length == 0 && rangedAnimations.Length == 2 && wholeAnimations.Length == 0)
            {
                mixedRanges = SlideShowMixedTextFadePlanner.Plan(shape, [], rangedAnimations, shapeAnimations);
                if (mixedRanges is not null)
                {
                    characterRanges = rangedAnimations;
                    rangedAnimations = [];
                }
            }
            if (characterRanges.Length > 0 && rangedAnimations.Length > 0)
            {
                mixedRanges = SlideShowMixedTextFadePlanner.Plan(shape, characterRanges, rangedAnimations, shapeAnimations);
                if (mixedRanges is null) continue;
                characterRanges = shapeAnimations.Where(a => a.HasCharacterRange || a.ParagraphRangeStart.HasValue).ToArray();
                rangedAnimations = [];
            }
            var auxiliary = BuildAuxiliaryLayers(presentation, slide.ColorMapOverride, shape, wholeAnimations);
            if (characterRanges.Length > 0 && auxiliary.Count > 0)
                continue;
            // Whole-shape effects target the parent; ranges remain independently addressable children.
            var groupWholeShape = (rangedAnimations.Length > 0 || characterRanges.Length > 0) && wholeAnimations.Length > 0;
            var paragraphRangeShapes = rangedAnimations.Length > 0
                ? rangedAnimations
                    .Select(animation =>
                    {
                        var start = animation.ParagraphRangeStart!.Value;
                        var rangeShape = SlideShowAnimationBuildPlanner.CreateParagraphRangeShape(
                            shape,
                            start,
                            animation.ParagraphRangeEnd ?? start);
                        return rangeShape is null
                            ? null
                            : new SlideShowAnimationParagraphRangeOverlayPlan(
                                animation,
                                rangeShape,
                                animation.Kind is AnimationKind.Entrance or AnimationKind.Motion ? 0 : 1);
                    })
                    .Where(plan => plan is not null)
                    .Select(plan => plan!)
                    .ToArray()
                : Array.Empty<SlideShowAnimationParagraphRangeOverlayPlan>();
            var paragraphShapes = paragraphRangeShapes.Length == 0 && paragraphBuildShapeIds.Contains(shapeId)
                ? SlideShowAnimationBuildPlanner.CreateParagraphShapes(shape)
                : Array.Empty<SlideShape>();
            SlideShape? paragraphBackground = null;
            if (paragraphRangeShapes.Length > 0 || paragraphShapes.Count > 0)
            {
                paragraphBackground = paragraphRangeShapes.Length > 0
                    ? SlideShowAnimationBuildPlanner.MaskParagraphs(shape, index => !rangedAnimations.Any(animation =>
                        animation.ParagraphRangeStart <= (uint)index &&
                        (animation.ParagraphRangeEnd ?? animation.ParagraphRangeStart) >= (uint)index))
                    : SlideCloner.CloneShape(shape);
                if (paragraphRangeShapes.Length == 0) paragraphBackground.TextBody = null;
            }

            plans.Add(new SlideShowAnimationOverlayShapePlan(
                shapeId,
                shape,
                groupWholeShape ? (wholeAnimations.Any(animation => animation.TriggerShapeId is null &&
                    animation.Kind is AnimationKind.Entrance or AnimationKind.Motion) ? 0 : 1)
                    : entranceShapeIds.Contains(shapeId) ? 0 : 1,
                SuppressBaseShape: shapeAnimations.Any(animation =>
                    animation.Kind is AnimationKind.Entrance or AnimationKind.Motion),
                paragraphBackground,
                paragraphShapes,
                paragraphRangeShapes,
                auxiliary)
            {
                GroupWholeShape = groupWholeShape,
                CharacterRanges = characterRanges,
                MixedTextRanges = mixedRanges,
                BrushUnderline = hasBrush && shapeAnimations.Count == 1
                    ? shapeAnimations[0] : null,
                WordFade = shapeAnimations.Count == 1 && SlideShowWordFadePlanner.Plan(shape, shapeAnimations[0]) is not null
                    ? shapeAnimations[0] : null
            });
        }

        return plans.Count == 0
            ? SlideShowAnimationOverlayPlan.Empty
            : new SlideShowAnimationOverlayPlan(plans) { BrushDiagnostics = brushDiagnostics };
    }

    public static bool TryParseColor(string? value, out SrgbColor color)
    {
        if (DrawingMlRgbColor.TryParseHexRgb(value, out var rgb))
        {
            color = new SrgbColor(rgb.R, rgb.G, rgb.B);
            return true;
        }

        color = SrgbColor.Black;
        return false;
    }

    private static IReadOnlyList<SlideShowAnimationAuxiliaryOverlayPlan> BuildAuxiliaryLayers(
        Presentation presentation,
        IReadOnlyDictionary<string, string>? effectiveColorMap,
        SlideShape shape,
        IReadOnlyList<ShapeAnimation> animations)
    {
        var layers = new List<SlideShowAnimationAuxiliaryOverlayPlan>(4);
        AddLayer(
            layers,
            SlideShowAnimationPlaybackTargetKind.Fill,
            BuildFillMaskShape(shape, animations));
        AddLayer(
            layers,
            SlideShowAnimationPlaybackTargetKind.Line,
            BuildLineColorShape(presentation, effectiveColorMap, shape, animations));
        AddLayer(
            layers,
            SlideShowAnimationPlaybackTargetKind.FontStyle,
            BuildFontStyleShape(shape, animations));
        AddLayer(
            layers,
            SlideShowAnimationPlaybackTargetKind.FontSize,
            BuildFontSizeShape(shape, animations));
        return layers;
    }

    private static void AddLayer(
        ICollection<SlideShowAnimationAuxiliaryOverlayPlan> layers,
        SlideShowAnimationPlaybackTargetKind targetKind,
        SlideShape? shape)
    {
        if (shape is not null)
            layers.Add(new SlideShowAnimationAuxiliaryOverlayPlan(targetKind, shape));
    }

    private static SlideShape? BuildFillMaskShape(
        SlideShape shape,
        IReadOnlyList<ShapeAnimation> animations)
    {
        if (shape.Fill is ShapeFill.None
            || !animations.Any(animation => animation.Preset == AnimationPreset.ChangeFillColor))
        {
            return null;
        }

        var fillMask = SlideCloner.CloneShape(shape);
        fillMask.TextBody = null;
        fillMask.Outline = null;
        return fillMask;
    }

    private static SlideShape? BuildLineColorShape(
        Presentation presentation,
        IReadOnlyDictionary<string, string>? effectiveColorMap,
        SlideShape shape,
        IReadOnlyList<ShapeAnimation> animations)
    {
        var animation = animations.FirstOrDefault(candidate =>
            candidate.Preset == AnimationPreset.ChangeLineColor);
        if (animation is null
            || shape.Outline is not ShapeOutline.Visible outline)
        {
            return null;
        }

        var playback = SlideShowPlaybackPlanner.PlanShapeAnimation(
            animation,
            startDelayMs: 0,
            presentation,
            effectiveColorMap);
        if (!TryParseColor(playback.ColorToHex, out var lineColor))
        {
            return null;
        }

        var lineShape = SlideCloner.CloneShape(shape);
        lineShape.TextBody = null;
        lineShape.Fill = null;
        lineShape.Outline = new ShapeOutline.Visible(
            lineColor,
            outline.WidthPt,
            outline.Dash,
            outline.BeginLineEnd,
            outline.EndLineEnd);
        return lineShape;
    }

    private static SlideShape? BuildFontStyleShape(
        SlideShape shape,
        IReadOnlyList<ShapeAnimation> animations,
        ShapeAnimation? characterTarget = null)
    {
        var animation = animations.FirstOrDefault(candidate =>
            candidate.Preset is AnimationPreset.ChangeFontStyle
                or AnimationPreset.Bold
                or AnimationPreset.Underline);
        var runs = shape.TextBody?.Paragraphs.SelectMany(paragraph => paragraph.Runs).ToArray();
        if (animation is null || runs is not { Length: > 0 })
        {
            return null;
        }

        var style = SlideShowPlaybackPlanner.ResolveFontStyleBehavior(animation);
        if (style.Italic is null && style.Bold is null && style.Underline is null)
            style = animation.Preset switch
            {
                AnimationPreset.Bold => style with { Bold = true },
                AnimationPreset.Underline => style with { Underline = true },
                _ => style
            };
        if (style.Italic is null && style.Bold is null && style.Underline is null)
        {
            return null;
        }

        var fontStyleShape = SlideCloner.CloneShape(shape);
        var styledRuns = characterTarget is null
            ? fontStyleShape.TextBody!.Paragraphs
                .Where((paragraph, index) => animation.ParagraphRangeStart is not uint start ||
                    ((uint)index >= start && (uint)index <= (animation.ParagraphRangeEnd ?? start)))
                .SelectMany(paragraph => paragraph.Runs)
            : TextBodyRunMutator.SplitRunsAtSelection(fontStyleShape.TextBody!,
                (int)characterTarget.CharacterRangeStart!.Value, (int)characterTarget.CharacterRangeEnd!.Value + 1);
        foreach (var run in styledRuns)
        {
            if (style.Italic is bool italic)
            {
                run.Italic = italic;
            }
            if (style.Bold is bool bold)
            {
                run.Bold = bold;
            }
            if (style.Underline is bool underline)
            {
                run.Underline = underline;
            }
        }

        return fontStyleShape;
    }

    private static SlideShape? BuildFontSizeShape(
        SlideShape shape,
        IReadOnlyList<ShapeAnimation> animations,
        ShapeAnimation? characterTarget = null)
    {
        var animation = animations.FirstOrDefault(candidate =>
            candidate.Preset is AnimationPreset.Grow or AnimationPreset.Shrink
            && SlideShowPlaybackPlanner.ResolveFontSizeBehavior(candidate) is not null);
        var runs = shape.TextBody?.Paragraphs.Where((paragraph, index) =>
            animation?.ParagraphRangeStart is not uint start ||
            ((uint)index >= start && (uint)index <= (animation.ParagraphRangeEnd ?? start)))
            .SelectMany(paragraph => paragraph.Runs).ToArray();
        var size = animation is null
            ? null
            : SlideShowPlaybackPlanner.ResolveFontSizeBehavior(animation);
        if (animation is null
            || size is null
            || runs is not { Length: > 0 }
            || runs.Any(run => run.FontSizePt is not > 0))
        {
            return null;
        }

        var fontSizeShape = SlideCloner.CloneShape(shape);
        var sizedRuns = characterTarget is null
            ? fontSizeShape.TextBody!.Paragraphs.Where((paragraph, index) =>
                animation.ParagraphRangeStart is not uint start ||
                ((uint)index >= start && (uint)index <= (animation.ParagraphRangeEnd ?? start)))
                .SelectMany(paragraph => paragraph.Runs)
            : TextBodyRunMutator.SplitRunsAtSelection(fontSizeShape.TextBody!,
                (int)characterTarget.CharacterRangeStart!.Value, (int)characterTarget.CharacterRangeEnd!.Value + 1);
        foreach (var run in sizedRuns)
        {
            run.FontSizePt = run.FontSizePt!.Value * size.Multiplier;
        }

        return fontSizeShape;
    }
}

public static class SlideShowAnimationStepRendererPlanner
{
    public static IReadOnlyList<SlideShowAnimationPlaybackOperation> BuildOperations(
        AnimationStep step,
        Presentation presentation,
        SlideShowAnimationPlaybackTargetAvailability targets,
        IReadOnlyDictionary<string, string>? effectiveColorMap = null)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(presentation);
        ArgumentNullException.ThrowIfNull(targets);

        var operations = new List<SlideShowAnimationPlaybackOperation>();
        foreach (var playback in SlideShowPlaybackPlanner.PlanAnimationStep(
            step,
            presentation,
            effectiveColorMap))
        {
            if (playback.Animation.HasUnsupportedTextTarget)
                continue;
            var shapeId = playback.Animation.ShapeId;
            if (targets.WordFadeTimings.TryGetValue(playback.Animation, out var timing) &&
                targets.GroupedAuxiliaryCounts.TryGetValue(
                (shapeId, SlideShowAnimationPlaybackTargetKind.WordFade), out var wordCount) &&
                wordCount == timing.Words.Count)
            {
                for (int index = 0; index < wordCount; index++)
                    operations.Add(BuildOperation(SlideShowAnimationPlaybackTargetKind.WordFade,
                        playback with { DelayMs = (int)Math.Min(int.MaxValue, (long)playback.DelayMs + timing.Words[index].OffsetMs) }, index));
                continue;
            }
            if (targets.BrushUnderlineOffsets.TryGetValue(playback.Animation, out var offsets))
            {
                for (int index = 0; index < offsets.Count; index++)
                {
                    int delay = (int)Math.Min(int.MaxValue, (long)playback.DelayMs + offsets[index]);
                    operations.Add(BuildOperation(SlideShowAnimationPlaybackTargetKind.FontStyle,
                        playback with { DelayMs = delay, BrushUnderlineHideOriginal = true }, index * 2));
                    operations.Add(BuildOperation(SlideShowAnimationPlaybackTargetKind.FontStyle,
                        playback with { DelayMs = delay }, index * 2 + 1));
                }
                continue;
            }
            if (targets.ParagraphRangeAnimations?.Contains(playback.Animation) == true)
            {
                if (targets.ParagraphRangeReplacements.Contains(playback.Animation))
                    operations.Add(BuildOperation(SlideShowAnimationPlaybackTargetKind.ParagraphRangeOriginal,
                        playback with { HideOriginalTextLayer = true }));
                operations.Add(BuildOperation(
                    SlideShowAnimationPlaybackTargetKind.ParagraphRange,
                    playback));
                continue;
            }
            // An unmaterialized text range must never broaden to the entire shape.
            if (playback.Animation.ParagraphRangeStart.HasValue || playback.Animation.HasCharacterRange)
                continue;

            if (targets.ParagraphCounts.TryGetValue(shapeId, out var paragraphCount)
                && paragraphCount > 0)
            {
                for (var index = 0; index < paragraphCount; index++)
                {
                    operations.Add(BuildOperation(
                        SlideShowAnimationPlaybackTargetKind.Paragraph,
                        playback with { DelayMs = playback.DelayMs + index * playback.DurationMs },
                        index));
                }
                continue;
            }

            if (!targets.PrimaryShapeIds.Contains(shapeId))
            {
                operations.Add(new SlideShowAnimationPlaybackOperation(
                    SlideShowAnimationPlaybackTargetKind.Fallback,
                    shapeId,
                    TargetIndex: 0,
                    playback,
                    SuppressBaseBeforePlayback: false,
                    RevealBaseUsingPlaybackTiming: false,
                    SlideShowPlaybackPlanner.PlanFallbackVisibility(playback.Animation),
                    SlideShowPlaybackPlanner.PlanFallbackAnimation(
                        playback.Animation,
                        playback.DelayMs)));
                continue;
            }

            if (playback.EffectKind == SlideShowShapeAnimationEffectKind.ChangeFillColor
                && targets.FillShapeIds.Contains(shapeId))
            {
                AddAuxiliaryOperations(operations, targets, SlideShowAnimationPlaybackTargetKind.Fill, playback);
                continue;
            }
            if (playback.EffectKind == SlideShowShapeAnimationEffectKind.ChangeLineColor
                && targets.LineShapeIds.Contains(shapeId))
            {
                AddAuxiliaryOperations(operations, targets, SlideShowAnimationPlaybackTargetKind.Line, playback);
                continue;
            }
            if ((playback.EffectKind is SlideShowShapeAnimationEffectKind.ChangeFontStyle
                    or SlideShowShapeAnimationEffectKind.Bold
                    or SlideShowShapeAnimationEffectKind.Underline)
                && targets.FontStyleShapeIds.Contains(shapeId))
            {
                AddAuxiliaryOperations(operations, targets, SlideShowAnimationPlaybackTargetKind.FontStyle, playback);
                continue;
            }
            if (playback.EffectKind == SlideShowShapeAnimationEffectKind.ChangeFontSize)
            {
                if (targets.FontSizeShapeIds.Contains(shapeId))
                    AddAuxiliaryOperations(operations, targets, SlideShowAnimationPlaybackTargetKind.FontSize, playback);
                else
                    operations.Add(BuildOperation(
                        SlideShowAnimationPlaybackTargetKind.Primary,
                        playback with { EffectKind = SlideShowShapeAnimationEffectKind.GrowShrink }));
                continue;
            }

            operations.Add(BuildOperation(
                SlideShowAnimationPlaybackTargetKind.Primary,
                playback,
                suppressBase: playback.Animation.Kind is AnimationKind.Entrance
                    or AnimationKind.Motion
                    or AnimationKind.Exit,
                revealBase: playback.Animation.Kind is AnimationKind.Entrance or AnimationKind.Motion));
        }

        return operations;
    }

    public static SlideShowAnimationRepeatPlan BuildRepeatPlan(
        SlideShowShapeAnimationPlaybackPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new SlideShowAnimationRepeatPlan(
            plan.RepeatIndefinitely ? null : SlideShowRepeatTiming.PassCount(plan.RepeatCount),
            plan.RepeatIndefinitely,
            plan.AutoReverse);
    }

    private static void AddAuxiliaryOperations(
        ICollection<SlideShowAnimationPlaybackOperation> operations,
        SlideShowAnimationPlaybackTargetAvailability targets,
        SlideShowAnimationPlaybackTargetKind kind,
        SlideShowShapeAnimationPlaybackPlan playback)
    {
        var count = targets.GroupedAuxiliaryCounts.GetValueOrDefault((playback.Animation.ShapeId, kind), 1);
        for (var index = 0; index < count; index++)
            operations.Add(BuildOperation(kind, playback, index));
    }

    private static SlideShowAnimationPlaybackOperation BuildOperation(
        SlideShowAnimationPlaybackTargetKind targetKind,
        SlideShowShapeAnimationPlaybackPlan playback,
        int targetIndex = 0,
        bool suppressBase = false,
        bool revealBase = false) =>
        new(
            targetKind,
            playback.Animation.ShapeId,
            targetIndex,
            playback,
            suppressBase,
            revealBase);
}

public static class SlideShowAnimationColorTrackPlanner
{
    public static SlideShowAnimationColorTrackPlan? BuildAuthoredColorOverlay(
        SlideShowShapeAnimationPlaybackPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!SlideShowAnimationOverlayPlanner.TryParseColor(plan.ColorFromHex, out var from)
            || !SlideShowAnimationOverlayPlanner.TryParseColor(plan.ColorToHex, out var to))
        {
            return null;
        }

        if (plan.EffectKind == SlideShowShapeAnimationEffectKind.ColorWave)
        {
            return new SlideShowAnimationColorTrackPlan(
                [
                    new(from, 0),
                    new(to, 0.25),
                    new(from, 0.5),
                    new(to, 0.75),
                    new(from, 1)
                ],
                [
                    new(0, 0),
                    new(0.65, 0.25),
                    new(0, 0.5),
                    new(0.65, 0.75),
                    new(0, 1)
                ]);
        }

        // Change Color is a destination change, not a returning pulse. Keep the
        // authored destination fully visible at the end of the behavior.
        if (plan.EffectKind == SlideShowShapeAnimationEffectKind.ChangeColor)
        {
            return new SlideShowAnimationColorTrackPlan(
                [new(from, 0), new(to, 1)],
                [new(0, 0), new(1, 1)]);
        }

        return new SlideShowAnimationColorTrackPlan(
            [new(from, 0), new(to, 0.5), new(from, 1)],
            [new(0, 0), new(0.65, 0.5), new(0, 1)]);
    }

    public static SlideShowAnimationColorTrackPlan? BuildFillColor(
        SlideShowShapeAnimationPlaybackPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return SlideShowAnimationOverlayPlanner.TryParseColor(plan.ColorFromHex, out var from)
            && SlideShowAnimationOverlayPlanner.TryParseColor(plan.ColorToHex, out var to)
            ? new SlideShowAnimationColorTrackPlan(
                [new(from, 0), new(to, 1)],
                [new(0, 0), new(1, 1)])
            : null;
    }
}
