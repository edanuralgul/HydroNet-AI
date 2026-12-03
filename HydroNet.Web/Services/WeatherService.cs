namespace HydroNet.Web.Services;

// Yağış verisi katmanı. MGM'nin canlı akış için belgelenmiş bir API'si doğrulanmadığından iki kaynak kullanılır:
//   - SİMÜLASYON : senaryo çalışırken (ve canlı veri yoksa) simülatörün ürettiği yağış
//   - OPEN-METEO : senaryo çalışmıyorken, LiveWeatherFetcher'ın çektiği gerçek anlık yağış (mm/sa)
// Panelde kaynak her zaman rozetle gösterilir.
public static class WeatherService
{
    public static readonly string[] ZoneNames = { "", "Kağıthane Havzası", "Zeytinburnu–Kazlıçeşme Havzası", "Kurbağalıdere Havzası" };
    public static readonly double[] ZoneFactor = { 1, 1.0, 0.82, 1.12 };
    static readonly object Lk = new();
    static readonly List<(DateTime t, double mm)> Hist = new();

    // --- Canlı (Open-Meteo) veri ---
    static double? liveMm; static DateTime liveAt = DateTime.MinValue;
    public static void SetLive(double mm) { lock (Lk) { liveMm = Math.Max(0, mm); liveAt = DateTime.Now; } }
    public static bool LiveFresh { get { lock (Lk) return liveMm.HasValue && (DateTime.Now - liveAt).TotalMinutes < 45; } }
    public static string SourceTag => !SimState.Active && LiveFresh ? "OPEN-METEO" : "SİMÜLASYON";

    public static double RainAt(double tz, int zone)
    {
        if (tz < 0 && LiveFresh) { lock (Lk) return liveMm ?? 0; }
        if (tz < 0) return Math.Max(0, 0.3 + 0.25 * Math.Sin(DateTime.Now.TimeOfDay.TotalSeconds / 25.0));
        return (2 + SimState.Intensity(tz) * 46) * ZoneFactor[Math.Clamp(zone, 1, 3)];
    }

    static double ZoneT(int zone) => SimState.T < 0 ? -1 : SimState.T - SimState.ZoneDelay[zone];

    // Sunucu tarafında düğüm başına yağış gerektiğinde (gerçek veri modunda) kullanılır.
    public static double Intensity(int zone = 1) => RainAt(ZoneT(zone), zone);

    public static void Sample()
    {
        lock (Lk)
        {
            Hist.Add((DateTime.Now, Math.Round(Intensity(1), 1)));
            if (Hist.Count > 150) Hist.RemoveAt(0);
        }
    }

    public static void ClearHistory() { lock (Lk) Hist.Clear(); }

    public static object Snapshot()
    {
        double t = SimState.T;
        var zones = new List<object>();
        for (int z = 1; z <= 3; z++)
            zones.Add(new { zone = z, name = ZoneNames[z], mm = Math.Round(Intensity(z), 1) });

        var fc = new List<object>();
        for (int k = 1; k <= 8; k++)
        {
            double tt = t < 0 ? -1 : t + 30 * k;
            fc.Add(new { minutes = k * 30 * (int)SimState.Scale / 60, mm = Math.Round(RainAt(tt, 1), 1) });
        }
        lock (Lk)
            return new
            {
                source = SourceTag == "OPEN-METEO" ? "Open-Meteo (gerçek anlık yağış, İstanbul)" : "Simülasyon",
                sourceTag = SourceTag,
                station = SourceTag == "OPEN-METEO" ? "41.01N 28.97E" : "İSTANBUL-SİM-01",
                now = Math.Round(Intensity(1), 1),
                zones,
                forecast = fc,
                history = Hist.Select(h => new { time = h.t, mm = h.mm }).ToList()
            };
    }
}
