using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // Concatenation, T, and hyperlink text functions.

    private static ScalarValue Concat(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var arg in args)
        {
            if (arg is ErrorValue err) return err;
            if (arg is RangeValue range)
            {
                foreach (var cell in range.Flatten())
                {
                    if (cell is ErrorValue cellError) return cellError;
                    sb.Append(ToText(cell));
                }

                continue;
            }

            sb.Append(ToText(arg));
        }
        return TextResult(sb.ToString());
    }

    private static ScalarValue Concatenate(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        // Excel's dynamic-array CONCATENATE broadcasts range/array arguments element-wise
        // via MapScalarArgs, including #N/A padding on unequal axes. Evaluate errors in argument
        // order for each cell, even when a later argument is a scalar error.
        return MapScalarArgs(args, scalarArgs =>
        {
            if (FirstError(scalarArgs) is { } cellError) return cellError;

            var sb = new System.Text.StringBuilder();
            foreach (var value in scalarArgs)
                sb.Append(ToText(value));
            return TextResult(sb.ToString());
        });
    }

    private static ScalarValue TFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        // A range of cells gives its first cell, as for N (see NFunc).
        if (FirstReferencedCell(args[0]) is { } first)
            return TScalar(first);
        if (args[0] is RangeValue range) return MapUnaryTextRange(range, TScalar);
        return TScalar(args[0]);
    }

    private static ScalarValue TScalar(ScalarValue value) =>
        value switch
        {
            ErrorValue e => e,
            TextValue t => TextResult(t.Value),
            DirectTextLiteralValue t => TextResult(t.Value),
            _ => new TextValue("")
        };

    private static ScalarValue Hyperlink(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args.Count > 1 && args[1] is ErrorValue e1) return e1;
        if (args.Count > 1 && args[0] is RangeValue && args[1] is RangeValue)
            return MapBinaryMathArgs(args[0], args[1], HyperlinkScalar);
        if (args.Count > 1 && args[1] is RangeValue friendlyRange)
            return MapUnaryTextRange(friendlyRange, value => HyperlinkScalar(args[0], value));
        if (args[0] is RangeValue linkRange)
            return MapUnaryTextRange(linkRange, value => HyperlinkScalar(value, args.Count > 1 ? args[1] : null));

        return HyperlinkScalar(args[0], args.Count > 1 ? args[1] : null);
    }

    private static ScalarValue HyperlinkScalar(ScalarValue link, ScalarValue? friendlyName)
    {
        if (link is ErrorValue linkError) return linkError;
        if (friendlyName is ErrorValue friendlyError) return friendlyError;
        // friendlyName is null only when the argument slot was genuinely omitted (see call
        // sites above, which pass `args.Count > 1 ? args[1] : null`); in that case Excel falls
        // back to displaying the link location. A present-but-blank friendly_name (e.g. a
        // reference to an empty cell) is NOT the same as omitted: real Excel coerces the blank
        // like an ordinary numeric argument and displays "0" (the documented HYPERLINK quirk,
        // worked around by wrapping the argument as `cell&""`), it does not fall back to the link.
        // Real Excel returns the NUMBER 0 here (the cached <v>0</v> is untyped, not t="str"), so keep it numeric.
        // Excel rejects a link_location longer than 255 characters with #VALUE! (255 is accepted).
        if (link is not (ErrorValue or BlankValue or RangeValue) && ToText(link).Length > 255)
            return ErrorValue.Value;

        if (friendlyName is BlankValue)
            return new NumberValue(0);

        // Excel preserves numeric and logical friendly names as their original
        // value types, so downstream arithmetic and TYPE see the same value.
        if (friendlyName is NumberValue or DateTimeValue or BoolValue)
            return friendlyName;

        var display = friendlyName switch
        {
            null => ToText(link),
            _ => ToText(friendlyName)
        };
        return TextResult(display);
    }

}
