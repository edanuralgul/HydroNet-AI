namespace HydroNet.Web.Services;

// Yukarı ve aşağı düğüm debileri arasındaki gecikmeyi (τ) çapraz korelasyonla kestirir.
//   r(τ) = Pearson( Qüst(t − τ), Qalt(t) ),  τ = 0..maxLag örnek
public static class DelayEstimator
{
    public readonly record struct Result(int LagSamples, double R, bool Accepted);

    public static Result Estimate(double[] up, double[] down, int maxLag, double minR = 0.5)
    {
        int n = Math.Min(up.Length, down.Length);
        int bestLag = 0; double bestR = double.NegativeInfinity;
        for (int lag = 0; lag <= Math.Min(maxLag, n - 3); lag++)
        {
            double r = Pearson(up, 0, down, lag, n - lag);
            if (r > bestR) { bestR = r; bestLag = lag; }
        }
        if (double.IsNegativeInfinity(bestR)) return new Result(0, 0, false);
        return new Result(bestLag, bestR, bestR >= minR);
    }

    // x[xs .. xs+len) ile y[ys .. ys+len) arasındaki Pearson korelasyonu
    static double Pearson(double[] x, int xs, double[] y, int ys, int len)
    {
        double mx = 0, my = 0;
        for (int i = 0; i < len; i++) { mx += x[xs + i]; my += y[ys + i]; }
        mx /= len; my /= len;
        double sxy = 0, sxx = 0, syy = 0;
        for (int i = 0; i < len; i++)
        {
            double a = x[xs + i] - mx, b = y[ys + i] - my;
            sxy += a * b; sxx += a * a; syy += b * b;
        }
        return sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : 0;
    }

    /// <summary>(zaman, değer) örneklerini sabit adımlı bir ızgaraya taşır (her ızgara noktasında son bilinen değer).</summary>
    public static double[] Resample(IReadOnlyList<(DateTime t, double v)> pts, DateTime start, int steps, double stepSec)
    {
        var o = new double[steps]; int j = 0; double last = pts.Count > 0 ? pts[0].v : 0;
        for (int i = 0; i < steps; i++)
        {
            var t = start.AddSeconds(i * stepSec);
            while (j < pts.Count && pts[j].t <= t) { last = pts[j].v; j++; }
            o[i] = last;
        }
        return o;
    }
}
