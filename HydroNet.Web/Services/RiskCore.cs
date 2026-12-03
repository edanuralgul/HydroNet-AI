namespace HydroNet.Web.Services;

// Ri hesabının saf (veritabanından ve ağdan bağımsız) çekirdeği. Birim testleri ve duyarlılık analizi bunu kullanır.
//   Ri = α·(1−η) + β·(dH/dt) + γ·Qüst + δ·PMGM      (her terim 0–1'e normalize edilir)
public readonly record struct Weights(double Alpha, double Beta, double Gamma, double Delta)
{
    public static readonly Weights Default = new(0.35, 0.25, 0.25, 0.15);
    public double Sum => Alpha + Beta + Gamma + Delta;

    /// <summary>idx numaralı ağırlığı factor ile çarpar, toplamı tekrar 1'e normalize eder.</summary>
    public Weights Perturb(int idx, double factor)
    {
        double[] w = { Alpha, Beta, Gamma, Delta };
        w[idx] *= factor;
        double s = w.Sum();
        return new Weights(w[0] / s, w[1] / s, w[2] / s, w[3] / s);
    }
}

public static class RiskCore
{
    public const double MaxRise = 10, MaxFlow = 50, MaxRain = 50;   // normalizasyon üst sınırları (başlangıç varsayımı)
    public const double WarnAt = 0.33, DangerAt = 0.66;

    public static double C01(double v) => Math.Clamp(v, 0, 1);

    /// <summary>Akustik η ile kamera tıkanıklığını birleştirir. cam &lt; 0 ise kamera yok demektir.</summary>
    public static double Fuse(double eta, double camClog) =>
        camClog >= 0 ? 0.5 * C01(eta) + 0.5 * (1 - C01(camClog)) : C01(eta);

    public static double[] Terms(double etaF, double rise, double flow, double rain, Weights w) => new[]
    {
        w.Alpha * (1 - C01(etaF)),
        w.Beta  * C01(rise / MaxRise),
        w.Gamma * C01(Math.Max(0, flow) / MaxFlow),
        w.Delta * C01(Math.Max(0, rain) / MaxRain),
    };

    public static double Score(double etaF, double rise, double flow, double rain, Weights w) =>
        Terms(etaF, rise, flow, rain, w).Sum();

    public static string Level(double ri) => ri < WarnAt ? "Normal" : ri < DangerAt ? "Uyarı" : "Tehlike";
}
