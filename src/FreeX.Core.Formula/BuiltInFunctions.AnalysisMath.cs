using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    /// <summary>
    /// Public entry points onto the worksheet functions' numeric kernels, so tools that compute
    /// outside a formula (the Data Analysis ToolPak) produce exactly the numbers the matching
    /// worksheet functions (T.DIST, F.INV, NORM.S.INV, IMSUM's text format, ...) would.
    /// </summary>
    public static class AnalysisMath
    {
        /// <summary>Student-t lower-tail CDF, as T.DIST(t, df, TRUE).</summary>
        public static double StudentTCdf(double t, double df) => TCdf(t, df);

        /// <summary>Student-t quantile, as T.INV(p, df).</summary>
        public static double StudentTInv(double p, double df) => TInv(p, df);

        /// <summary>F lower-tail CDF, as F.DIST(x, d1, d2, TRUE).</summary>
        public static double FCdf(double x, double d1, double d2) => BuiltInFunctions.FCdf(x, d1, d2);

        /// <summary>F quantile, as F.INV(p, d1, d2).</summary>
        public static double FInv(double p, double d1, double d2) => BuiltInFunctions.FInv(p, d1, d2);

        /// <summary>Standard normal CDF, as NORM.S.DIST(z, TRUE).</summary>
        public static double NormalCdf(double z) => NormSCdf(z);

        /// <summary>Standard normal quantile, as NORM.S.INV(p).</summary>
        public static double NormalInv(double p) => NormSInv(p);

        /// <summary>
        /// Parses a value the way IMSUM and friends read a complex argument ("3+4i", "2j", 5, blank).
        /// </summary>
        public static bool TryParseComplex(ScalarValue value, out double real, out double imaginary, out string suffix)
        {
            var parsed = ParseComplexArgument(value);
            real = parsed.Real;
            imaginary = parsed.Imaginary;
            suffix = parsed.Suffix;
            return parsed.Error is null;
        }

        /// <summary>Formats a complex number as COMPLEX() would ("3+4i", "-2i", "5").</summary>
        public static string FormatComplex(double real, double imaginary, string suffix = "i") =>
            BuiltInFunctions.FormatComplex(real, imaginary, suffix);
    }
}
