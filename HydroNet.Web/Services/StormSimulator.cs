using System.Globalization;
using HydroNet.Web.Data;
using HydroNet.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace HydroNet.Web.Services;

public static class SimState
{
    public static volatile bool Active;
    public static string Scenario = "storm";
    public static DateTime Start;
    public static int Gen;                          // her yeni çalıştırmada artar (düğüm durumlarını sıfırlamak için)
    public const double Scale = 12;                 // 1 sn simülasyon = 12 sn gerçek zaman
    public static readonly double[] ZoneDelay = { 0, 0, 25, 50 };   // fırtına bölgeler arasında ilerler

    public static double Duration => Scenario == "splash" ? 170 : 330;
    public static double T => Active ? (DateTime.Now - Start).TotalSeconds : -1;

    static double Smooth(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    // 0-1 arası fırtına şiddeti (bölge yerel zamanına göre)
    public static double Intensity(double t)
    {
        if (t < 0) return 0;
        if (Scenario == "splash") return 0.2;
        if (t < 70) return Smooth(t / 70);
        if (t < 210) return 1;
        return Math.Max(0.25, 1 - (t - 210) / 160);
    }

    public static void Begin(string scenario)
    {
        Scenario = scenario == "splash" ? "splash" : "storm";
        Start = DateTime.Now; Active = true; Gen++;
        Experiment.NewRun(Scenario == "splash" ? "Köpük/çamur sıçraması" : "Fırtına + tıkanma", Scale);
    }
}

// Donanım yokken ESP32 düğümlerini taklit eder: akustik tayf, kamera, enerji, rezonans temizliği, havza gecikmesi.
public class StormSimulator : BackgroundService
{
    readonly IServiceScopeFactory _scopes;
    public StormSimulator(IServiceScopeFactory scopes) => _scopes = scopes;

    record Prof(string Waste, double Start, double Ramp, double Clean, double FlowF);
    static readonly Dictionary<int, Prof> P = new()
    {
        [1] = new("", 0, 1, 0, 1.00), [5] = new("", 0, 1, 0, 0.85), [8] = new("", 0, 1, 0, 1.10),
        [2] = new("Yaprak", 90, 110, 0.90, 1), [3] = new("Plastik", 85, 100, 0.45, 1), [4] = new("Balçık", 80, 90, 0.00, 1),
        [6] = new("Plastik", 90, 100, 0.12, 1), [7] = new("Yaprak", 105, 110, 0.85, 1),
        [9] = new("Balçık", 78, 90, 0.05, 1), [10] = new("Yaprak", 100, 110, 0.90, 1),
    };
    static readonly Dictionary<int, (double a, double b)> Splash = new()
    {
        [2] = (30, 40), [7] = (62, 72), [3] = (95, 105), [10] = (130, 140), [6] = (150, 158),
    };
    static readonly string[] Classes = { "Yaprak", "Plastik", "Balçık", "Yok" };

    class NS
    {
        public int Gen = -1;
        public double Level = 14, Prev = 14, Removed, ActUntil = -1, NextFire, Cap = 5.0, Bat = 72, Traffic = 0.35;
        public int Cleanings; public bool WasAct, LastConfirmed;
    }
    static readonly Dictionary<int, NS> State = new();

    static double Noise(double a) => (Random.Shared.NextDouble() - 0.5) * 2 * a;
    static double Cl(double v, double lo, double hi) => Math.Min(hi, Math.Max(lo, v));
    static string Inv(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        int tick = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                double t = SimState.T;
                if (SimState.Active && t > SimState.Duration) { SimState.Active = false; t = -1; EventLog.Add(0, "info", "Simülasyon senaryosu tamamlandı"); }

                var nodes = await db.Nodes.ToListAsync(ct);
                var byId = nodes.ToDictionary(n => n.Id);
                int lastId = 0;
                foreach (var n in nodes)
                {
                    var dto = Make(n, t, byId);
                    var r = await IngestService.Process(dto, db, t >= 0);
                    State[n.Id].LastConfirmed = r.ClogConfirmed;
                    lastId = r.Id;
                }
                WeatherService.Sample();

                if (++tick % 60 == 0 && lastId > 7000)
                {
                    var cut = lastId - 6000;
                    await db.Readings.Where(r => r.Id < cut).ExecuteDeleteAsync(ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Console.WriteLine("Simülatör hatası: " + e.Message); }

            try { await Task.Delay(2000, ct); } catch (OperationCanceledException) { }
        }
    }

    static ReadingDto Make(DrainNode n, double t, Dictionary<int, DrainNode> byId)
    {
        if (!State.TryGetValue(n.Id, out var s)) State[n.Id] = s = new NS();
        if (s.Gen != SimState.Gen)       // yeni çalıştırma: düğümü temiz haline getir
        {
            s.Gen = SimState.Gen; s.Removed = 0; s.ActUntil = -1; s.NextFire = 0; s.Cleanings = 0;
            s.WasAct = false; s.LastConfirmed = false; s.Cap = 5.0; s.Level = 14; s.Prev = 14;
        }
        if (t < 0) { s.Removed = 0; s.Cleanings = 0; }

        bool havza = n.Role == "Havza";
        P.TryGetValue(n.Id, out var prof);
        prof ??= new Prof("Yaprak", 100, 70, 0.5, 1);
        double tz = t < 0 ? -1 : t - SimState.ZoneDelay[n.ZoneNo];
        double S = tz < 0 ? 0 : SimState.Intensity(tz);
        bool splashSc = SimState.Scenario == "splash" && t >= 0;

        // --- Hidrolik: debi (havza gecikmesi dahil) ---
        double flow;
        if (havza) flow = 1.5 + S * 36 * prof.FlowF + Noise(1.2);
        else
        {
            double fF = n.UpstreamNodeId is int up && P.TryGetValue(up, out var pu) ? pu.FlowF : 1;
            double delaySim = n.DelaySec / SimState.Scale;                       // gerçek sn → simülasyon sn
            double tUp = tz < 0 ? -1 : tz - delaySim;
            double SUp = tUp < 0 ? 0 : SimState.Intensity(tUp);
            flow = 1.5 + SUp * 36 * fF + Noise(1.2);
        }
        flow = Cl(flow, 0, 60);

        // --- Rezonans aktüatörü: karar ve etkisi ---
        bool running = t >= 0 && t < s.ActUntil;
        if (t >= 0 && !running && s.LastConfirmed && t >= s.NextFire && s.Cap >= 4.5 && s.Cleanings < 4 && !havza && !splashSc)
        {
            s.ActUntil = t + 8; s.NextFire = t + 35; s.Cleanings++; running = true; s.WasAct = true;
        }
        if (s.WasAct && !running)
        {
            s.Removed = 1 - (1 - s.Removed) * (1 - prof.Clean);   // temizlik etkisi atık türüne göre
            s.WasAct = false;
        }

        // --- Tıkanma ---
        double baseClog = (t < 0 || havza || splashSc) ? 0 : Cl((tz - prof.Start) / prof.Ramp, 0, 1);
        double clog = baseClog * (1 - s.Removed);

        // --- Su seviyesi ---
        double target = havza ? 12 + flow * 0.55 : 12 + S * 18 + clog * clog * (35 + S * 45);
        target = Math.Min(100, target);
        s.Prev = s.Level;
        bool splashNow = splashSc && Splash.TryGetValue(n.Id, out var w) && t >= w.a && t <= w.b;
        if (splashNow) s.Level = 82 + Random.Shared.NextDouble() * 8;   // geçici sıçrama: A/B tetiklenir ama taşkın eşiğine (%92) varmaz
        else s.Level += (target - s.Level) * (splashSc ? 0.6 : 0.25) + Noise(0.4);
        s.Level = Cl(s.Level, 0, 100);
        double rise = Cl((s.Level - s.Prev) * 1.1 + Noise(0.15), 0, 12);

        // --- Yağış (MGM bölge verisi) ---
        double rain = Cl(WeatherService.RainAt(tz, n.ZoneNo) + Noise(1.5), 0, 70);
        if (splashSc) rain = Cl(6 + Noise(1.5), 0, 20);

        // --- Akustik tayf (32 bant x 100 Hz) + adaptif gürültü çıkarma ---
        s.Traffic = Cl(s.Traffic + Noise(0.03), 0.2, 0.5);
        var raw = new double[32]; var clean = new double[32];
        double flowAmp = (0.25 + 0.75 * Math.Min(1, flow / 40.0)) * Math.Pow(1 - clog, 1.3) * 0.85;
        double reson = clog * 0.95;
        double fc = 1800 + Noise(150);
        double sumClean = 0, sumLow = 0; int peakIdx = 0;
        for (int i = 0; i < 32; i++)
        {
            double f = i * 100 + 50;
            double sig = flowAmp * Math.Exp(-Math.Pow((f - fc) / 700, 2)) + reson * Math.Exp(-Math.Pow((f - 200) / 70, 2));
            double traffic = s.Traffic * Math.Exp(-f / 450);
            double rainBand = 0.05 * S * Math.Exp(-f / 1500);
            raw[i] = Math.Max(0, sig + traffic + rainBand + Noise(0.015));
            double est = (traffic + rainBand) * (0.9 + Random.Shared.NextDouble() * 0.1);   // öğrenilmiş ortam profili
            clean[i] = Math.Max(0, raw[i] - est);
            sumClean += clean[i]; if (i < 3) sumLow += clean[i];
            if (clean[i] > clean[peakIdx]) peakIdx = i;
        }
        double peak = peakIdx * 100 + 50;
        double lowRatio = sumClean < 1e-6 ? 0 : sumLow / sumClean;
        double etaAc = Cl(1 - lowRatio, 0.03, 1);

        // --- Kamera + TinyML (FOMO) ---
        string truth = clog > 0.2 && !havza ? prof.Waste : "Yok";
        string pred = truth; double conf;
        if (Random.Shared.NextDouble() < (truth == "Yok" ? 0.03 : 0.08))
        {
            var alt = Classes.Where(c => c != truth).ToArray();
            pred = alt[Random.Shared.Next(alt.Length)]; conf = 0.45 + Random.Shared.NextDouble() * 0.25;
        }
        else conf = 0.75 + Random.Shared.NextDouble() * 0.22;
        double cam = Cl(clog * 0.97 + Noise(0.03), 0, 1);
        if (!havza && t >= 0) Experiment.RecordWaste(truth, pred);
        if (!havza && t >= 0) Experiment.RecordFft(clog > 0.5, peak < 300);

        // --- Enerji: Pelton + LiFePO4 + süperkapasitör ---
        double mw = Math.Max(0, flow * 2.8 * (1 - 0.4 * clog) + Noise(0.5));
        bool awake = !(rain < 1 && flow < 3 && s.Level < 25);
        s.Bat = Cl(s.Bat + mw * 0.0016 - (awake ? 0.02 : 0.002) - (running ? 0.25 : 0), 5, 100);
        if (running) s.Cap = Math.Max(2.6, s.Cap - 0.45);
        else s.Cap = Math.Min(5.0, s.Cap + 0.06 + mw * 0.004);
        string act = running ? "Çalışıyor" : s.Cap < 4.6 ? "Şarj" : "Hazır";

        double latency = Random.Shared.NextDouble() < 0.03 ? 4000 + Random.Shared.NextDouble() * 5000 : 300 + Random.Shared.NextDouble() * 1500;

        return new ReadingDto(
            NodeId: n.Id, PeakFreqHz: peak, Eta: Math.Round(etaAc, 3),
            WaterLevelPct: Math.Round(s.Level, 1), RiseRate: Math.Round(rise, 2),
            UpstreamFlow: Math.Round(flow, 1), RainIntensity: Math.Round(rain, 1),
            LowBandRatio: Math.Round(lowRatio, 3), CamClogPct: Math.Round(cam, 3),
            Waste: pred, CamConf: Math.Round(conf, 2),
            NoiseDb: Math.Round(48 + s.Traffic * 40 + S * 8 + (splashNow ? 14 : 0) + Noise(1), 1),
            TurbineMw: Math.Round(mw, 1), BatteryPct: Math.Round(s.Bat, 1), SupercapV: Math.Round(s.Cap, 2),
            Actuator: act, Mode: "",
            SpecRaw: string.Join(",", raw.Select(Inv)), SpecClean: string.Join(",", clean.Select(Inv)),
            LatencyMs: Math.Round(latency));
    }
}
