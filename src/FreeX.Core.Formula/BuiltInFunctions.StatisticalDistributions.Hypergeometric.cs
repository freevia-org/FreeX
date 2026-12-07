namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // Exact hypergeometric PMF and CDF for any population that fits HYPGEOM.DIST's int arguments.
    //
    // The PMF uses Loader's saddle-point form (Stirling-series error terms plus the bd0 deviance),
    // which keeps full double precision even when the binomial coefficients are astronomically large.
    // Taking exp of a difference of LogGamma values loses about log10(N) digits instead.
    //
    // The CDF sums the shorter tail outward from s with the term ratio p(k-1)/p(k). The terms fall
    // off geometrically away from the mode, so the loop stops once a term can no longer change the
    // sum, after a few standard deviations at most (tens of thousands of terms for N near 2^31).
    // This replaces the old normal approximation above one million terms; the result is exact.

    /// <summary>P(X = x) for x successes in a sample of n from r successes and b failures.</summary>
    internal static double HypergeomPmfExact(double x, double r, double b, double n)
    {
        if (x < 0 || x > r || n - x < 0 || n - x > b) return 0;
        double total = r + b;
        if (n == 0 || n == total) return 1; // degenerate: every draw (or none) is fixed
        double p = n / total;
        double q = (total - n) / total;
        double p1 = BinomPmfRaw(x, r, p, q);
        double p2 = BinomPmfRaw(n - x, b, p, q);
        double p3 = BinomPmfRaw(n, total, p, q);
        return p1 * p2 / p3;
    }

    /// <summary>P(X ≤ x) (or P(X &gt; x) when lowerTail is false), computed exactly.</summary>
    internal static double HypergeomCdfExact(double x, double r, double b, double n, bool lowerTail = true)
    {
        x = Math.Floor(x + 1e-7);
        // Sum whichever tail lies below the mean, where terms shrink as k moves away from x.
        if (x * (r + b) > n * r)
        {
            (r, b) = (b, r);
            x = n - x - 1;
            lowerTail = !lowerTail;
        }
        if (x < 0 || x < n - b) return lowerTail ? 0 : 1;
        if (x >= r || x >= n) return lowerTail ? 1 : 0;

        double d = HypergeomPmfExact(x, r, b, n);
        double sum = 0, term = 1;
        double k = x;
        while (k > 0 && term >= double.Epsilon && term >= 1e-17 * sum)
        {
            term *= k * (b - n + k) / (n + 1 - k) / (r + 1 - k);
            sum += term;
            k--;
        }
        double tail = d * (1 + sum);
        return lowerTail ? tail : 1 - tail;
    }

    // Loader (2000) "Fast and accurate computation of binomial probabilities": the binomial PMF
    // with q = 1 - p passed separately so it stays accurate when p is close to 1.
    private static double BinomPmfRaw(double x, double n, double p, double q)
    {
        if (p == 0) return x == 0 ? 1 : 0;
        if (q == 0) return x == n ? 1 : 0;
        if (x == 0)
        {
            if (n == 0) return 1;
            return Math.Exp(p < 0.1 ? -Bd0(n, n * q) - n * p : n * Math.Log(q));
        }
        if (x == n)
            return Math.Exp(q < 0.1 ? -Bd0(n, n * p) - n * q : n * Math.Log(p));
        if (x < 0 || x > n) return 0;

        double lc = StirlingError(n) - StirlingError(x) - StirlingError(n - x) - Bd0(x, n * p) - Bd0(n - x, n * q);
        double lf = Math.Log(2 * Math.PI) + Math.Log(x) + Math.Log(-x / n + 1);
        return Math.Exp(lc - 0.5 * lf);
    }

    // log(n!) - log(sqrt(2*pi*n) * (n/e)^n) for whole n.
    private static double StirlingError(double n)
    {
        const double S0 = 1.0 / 12, S1 = 1.0 / 360, S2 = 1.0 / 1260, S3 = 1.0 / 1680, S4 = 1.0 / 1188;
        if (n <= 15)
        {
            if (n <= 0) return 0;
            double logFactorial = 0;
            for (int i = 2; i <= (int)n; i++) logFactorial += Math.Log(i);
            return logFactorial - (n + 0.5) * Math.Log(n) + n - 0.5 * Math.Log(2 * Math.PI);
        }
        double nn = n * n;
        if (n > 500) return (S0 - S1 / nn) / n;
        if (n > 80) return (S0 - (S1 - S2 / nn) / nn) / n;
        if (n > 35) return (S0 - (S1 - (S2 - S3 / nn) / nn) / nn) / n;
        return (S0 - (S1 - (S2 - (S3 - S4 / nn) / nn) / nn) / nn) / n;
    }

    // x*log(x/np) + np - x, evaluated without cancellation when x is close to np.
    private static double Bd0(double x, double np)
    {
        if (Math.Abs(x - np) < 0.1 * (x + np))
        {
            double v = (x - np) / (x + np);
            double s = (x - np) * v;
            double ej = 2 * x * v;
            v *= v;
            for (int j = 1; j < 1000; j++)
            {
                ej *= v;
                double s1 = s + ej / (2 * j + 1);
                if (s1 == s) return s1;
                s = s1;
            }
        }
        return x * Math.Log(x / np) + np - x;
    }
}
