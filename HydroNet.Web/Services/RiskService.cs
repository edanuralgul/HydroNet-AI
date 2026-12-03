using System.Globalization;
using HydroNet.Web.Models;

namespace HydroNet.Web.Services;

// Ri = α·(1−η) + β·(dH/dt) + γ·Qüst + δ·PMGM   (terimler 0-1'e normalize edilir)
public static class RiskService
{
    const double Alpha = 0.35, Beta = 0.25, Gamma = 0.25, Delta = 0.15;
    const double MaxRise = 10, MaxFlow = 50, MaxRain = 50;
    public const double FloodLevel = 92;

    static double C01(double v) => Math.Clamp(v, 0, 1);
    static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    public static Reading Build(ReadingDto d, DateTime now)
    {
        double eta = C01(d.Eta);
        double cam = d.CamClogPct;
        double etaF = cam >= 0 ? 0.5 * eta + 0.5 * (1 - C01(cam)) : eta;   // akustik + görsel füzyon

        bool acoustic = d.PeakFreqHz < 300;                 // <300 Hz boğuk rezonans
        bool visual = cam >= 0.35;
        bool confirmed = acoustic && (cam < 0 || visual);   // çift modlu teyit

        double flow = Math.Max(0, d.UpstreamFlow);
        double rain = Math.Max(0, d.RainIntensity);

        var terms = new[]
        {
            Alpha * (1 - etaF),
            Beta  * C01(d.RiseRate / MaxRise),
            Gamma * C01(flow / MaxFlow),
            Delta * C01(rain / MaxRain),
        };
        string[] names = { "ızgara tıkanıklığı", "su yükselme hızı", "yukarı havza debisi", "yağış yoğunluğu" };

        double risk = terms.Sum();
        string level = risk < 0.33 ? "Normal" : risk < 0.66 ? "Uyarı" : "Tehlike";
        bool flooded = d.WaterLevelPct >= FloodLevel;

        int top = Array.IndexOf(terms, terms.Max());
        double share = risk > 0 ? terms[top] / risk * 100 : 0;
        string reason = $"Ana etken: {names[top]} (%{share.ToString("0", CultureInfo.InvariantCulture)})";
        if (confirmed) reason += $" · <300 Hz rezonans + kamera teyidi ({d.Waste})";
        if (flooded) reason = "TAŞKIN · " + reason;

        bool a = d.WaterLevelPct >= 80;                                     // Yöntem A
        bool b = d.WaterLevelPct >= 55 && d.RiseRate >= 2.5;                // Yöntem B
        bool c = risk >= 0.45 && (etaF < 0.7 || flow / MaxFlow >= 0.5);    // Yöntem C

        string mode = d.Mode;
        if (string.IsNullOrEmpty(mode))
        {
            if (d.Actuator == "Çalışıyor") mode = "Rezonans";
            else if (c) mode = "GIS Alarm";
            else if (acoustic) mode = "TinyML Teyit";
            else if (rain < 1 && flow < 3 && d.WaterLevelPct < 25) mode = "Derin Uyku";
            else mode = "FFT Analiz";
        }
        double mA = mode switch { "Derin Uyku" => 0.012, "FFT Analiz" => 38, "TinyML Teyit" => 142, "Rezonans" => 310, _ => 180 };

        return new Reading
        {
            DrainNodeId = d.NodeId, Time = now,
            PeakFreqHz = d.PeakFreqHz, LowBandRatio = d.LowBandRatio, NoiseDb = d.NoiseDb,
            SpecRaw = d.SpecRaw, SpecClean = d.SpecClean,
            Eta = Math.Round(etaF, 3), CamClogPct = cam, Waste = d.Waste, CamConf = d.CamConf,
            WaterLevelPct = d.WaterLevelPct, RiseRate = d.RiseRate, UpstreamFlow = flow, RainIntensity = rain,
            TurbineMw = d.TurbineMw, BatteryPct = d.BatteryPct, SupercapV = d.SupercapV,
            Actuator = d.Actuator, Mode = mode, CurrentMa = mA,
            Risk = Math.Round(risk, 3), Level = level, Reason = reason,
            Terms = string.Join(",", terms.Select(t => F(t))),
            ClogConfirmed = confirmed, Flooded = flooded,
            AlarmA = a, AlarmB = b, AlarmC = c, LatencyMs = d.LatencyMs
        };
    }
}
