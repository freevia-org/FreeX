namespace FreeP.App.Compositor;

/// <summary>Finite repeat counts measure passes; auto-reverse alternates their direction.</summary>
public static class SlideShowRepeatTiming
{
    public static double ElapsedProgress(double elapsedMs, int durationMs) =>
        durationMs <= 0 ? 1 : Math.Clamp(elapsedMs / durationMs, 0, 1);

    public static bool HasMixedBehaviors(SlideShowShapeAnimationPlaybackPlan plan) =>
        plan.Animation.BehaviorAutoReverse is { } flags
        && flags.Any(flag => flag.Enabled) && flags.Any(flag => !flag.Enabled);

    public static bool BehaviorAutoReverses(SlideShowShapeAnimationPlaybackPlan plan, string? elementName)
    {
        if (!HasMixedBehaviors(plan))
            return plan.AutoReverse;

        // A portable track cannot distinguish multiple occurrences of the same behavior.
        var matches = plan.Animation.BehaviorAutoReverse!
            .Where(flag => flag.ElementName == elementName).ToArray();
        return matches.Length > 0 && matches.All(flag => flag.Enabled);
    }

    public static string? ScalarBehavior(SlideShowAnimationScalarPropertyKind property) => property switch
    {
        SlideShowAnimationScalarPropertyKind.ScaleX or SlideShowAnimationScalarPropertyKind.ScaleY
            or SlideShowAnimationScalarPropertyKind.HorizontalScale => "animScale",
        SlideShowAnimationScalarPropertyKind.RotationDegrees => "animRot",
        SlideShowAnimationScalarPropertyKind.TranslateXFactor => "animMotion",
        SlideShowAnimationScalarPropertyKind.Opacity => "anim",
        _ => null
    };

    public static double BehaviorProgress(SlideShowShapeAnimationPlaybackPlan plan, double progress, string? elementName)
    {
        var position = ScalarProgress(plan, progress);
        return plan.ReverseBehaviorPass && BehaviorAutoReverses(plan, elementName) ? 1 - position : position;
    }

    public static bool AllBehaviorsReachEnd(SlideShowShapeAnimationPlaybackPlan plan)
    {
        if (!HasMixedBehaviors(plan))
            return EndProgress(plan.RepeatCount, plan.AutoReverse) == 1;

        return plan.Animation.BehaviorAutoReverse!.All(flag =>
            EndProgress(plan.RepeatCount, flag.Enabled) == 1);
    }

    public static double PassCount(double? count) =>
        count is > 0 && double.IsFinite(count.Value) ? count.Value : 1;

    public static int DurationMs(int passDurationMs, double? count) =>
        (int)Math.Min(int.MaxValue, Math.Ceiling(Math.Max(0, passDurationMs) * PassCount(count)));

    public static double ScalarProgress(SlideShowShapeAnimationPlaybackPlan plan, double progress)
    {
        var position = Math.Clamp(progress, 0, 1) * plan.PassProgressLimit;
        return plan.ReverseScalarPass ? 1 - position : position;
    }

    public static double EndProgress(double? count, bool autoReverse)
    {
        var passes = PassCount(count);
        var whole = Math.Floor(passes);
        var fraction = passes - whole;
        // At an integer boundary the preceding pass owns the endpoint.
        if (fraction == 0)
            return autoReverse && whole % 2 == 0 ? 0 : 1;
        return autoReverse && whole % 2 == 1 ? 1 - fraction : fraction;
    }
}
