using HydroNet.Web.Models;

namespace HydroNet.Web.Services;

// A/B/C yöntemlerinin kıyaslandığı deney sayacı.
public static class Experiment
{
    class Alarm
    {
        public bool On; public int Off; public int Episodes; public DateTime? First;
        public bool Update(bool v, DateTime t)
        {
            if (v)
            {
                Off = 0;
                if (!On) { On = true; Episodes++; First ??= t; return true; }
            }
            else if (On && ++Off >= 5) On = false;
            return false;
        }
    }
    class NodeRun { public DateTime? FloodAt; public bool Cleaned; public Alarm A = new(), B = new(), C = new(); }
    class Run
    {
        public int Id; public string Scenario = ""; public DateTime Start; public double Scale;
        public Dictionary<int, NodeRun> Nodes = new();
    }

    static readonly object Lk = new();
    static readonly List<Run> Runs = new();
    static readonly Dictionary<string, int> Conf = new();
    static int fftTp, fftFn, fftFp, latN; static double latSum, latMax;

    public static void NewRun(string scenario, double scale)
    {
        lock (Lk) Runs.Add(new Run { Id = Runs.Count + 1, Scenario = scenario, Start = DateTime.Now, Scale = scale });
    }

    public static void Reset()
    {
        lock (Lk) { Runs.Clear(); Conf.Clear(); fftTp = fftFn = fftFp = latN = 0; latSum = latMax = 0; }
    }

    public static void RecordWaste(string truth, string pred)
    {
        lock (Lk) { var k = truth + "|" + pred; Conf[k] = Conf.GetValueOrDefault(k) + 1; }
    }

    public static void RecordFft(bool truthClog, bool detected)
    {
        lock (Lk)
        {
            if (truthClog && detected) fftTp++;
            else if (truthClog) fftFn++;
            else if (detected) fftFp++;
        }
    }

    public static void Observe(Reading r)
    {
        lock (Lk)
        {
            if (Runs.Count == 0) { Runs.Add(new Run { Id = 1, Scenario = "Canlı veri", Start = r.Time, Scale = 1 }); }
            var run = Runs[^1];
            if (!run.Nodes.TryGetValue(r.DrainNodeId, out var nr)) run.Nodes[r.DrainNodeId] = nr = new NodeRun();

            if (nr.A.Update(r.AlarmA, r.Time)) EventLog.Add(r.DrainNodeId, "info", "Yöntem A alarmı (salt seviye ≥ %80)");
            if (nr.B.Update(r.AlarmB, r.Time)) EventLog.Add(r.DrainNodeId, "warn", "Yöntem B alarmı (seviye + yükselme hızı)");
            if (nr.C.Update(r.AlarmC, r.Time)) EventLog.Add(r.DrainNodeId, "danger", "Yöntem C (HydroNet-AI) erken uyarısı: " + r.Reason);
            if (r.Flooded && nr.FloodAt == null) nr.FloodAt = r.Time;
            if (r.Actuator == "Çalışıyor") nr.Cleaned = true;

            latN++; latSum += r.LatencyMs; latMax = Math.Max(latMax, r.LatencyMs);
        }
    }

    static double? Lead(NodeRun n, Alarm a, double scale)
    {
        if (n.FloodAt == null) return null;
        if (a.First == null || a.First > n.FloodAt) return 0;
        return Math.Round((n.FloodAt.Value - a.First.Value).TotalSeconds * scale / 60.0, 1);
    }

    static double Round(double v) => Math.Round(v, 2);

    public static object Summary(bool live)
    {
        lock (Lk)
        {
            var rows = new List<object>();
            var leadA = new List<double>(); var leadB = new List<double>(); var leadC = new List<double>();
            int missA = 0, missB = 0, missC = 0, floods = 0, averted = 0, faA = 0, faB = 0, faC = 0;

            foreach (var run in Runs)
                foreach (var (id, n) in run.Nodes)
                {
                    EventLog.Names.TryGetValue(id, out var name);
                    bool flood = n.FloodAt != null;
                    bool inProgress = live && run == Runs[^1] && !flood;   // senaryo sürerken sonuç henüz belli değil
                    bool isAverted = n.Cleaned && !flood;
                    bool any = flood || n.A.Episodes + n.B.Episodes + n.C.Episodes > 0;
                    if (!any) continue;

                    double? la = Lead(n, n.A, run.Scale), lb = Lead(n, n.B, run.Scale), lc = Lead(n, n.C, run.Scale);
                    string status;
                    if (flood)
                    {
                        floods++;
                        leadA.Add(la ?? 0); leadB.Add(lb ?? 0); leadC.Add(lc ?? 0);
                        if ((la ?? 0) == 0) missA++; if ((lb ?? 0) == 0) missB++; if ((lc ?? 0) == 0) missC++;
                        status = "Taşkın";
                    }
                    else if (inProgress) status = "İzleniyor";
                    else if (isAverted) { averted++; status = "Önlendi (rezonans)"; }
                    else { faA += n.A.Episodes; faB += n.B.Episodes; faC += n.C.Episodes; status = "Yanlış alarm"; }

                    rows.Add(new { run = run.Id, scenario = run.Scenario, node = name ?? ("Düğüm " + id), status,
                        leadA = la, leadB = lb, leadC = lc, epA = n.A.Episodes, epB = n.B.Episodes, epC = n.C.Episodes });
                }

            double? Avg(List<double> l) => l.Count == 0 ? null : Round(l.Average());
            var mA = Avg(leadA); var mB = Avg(leadB); var mC = Avg(leadC);

            double f1Sum = 0; var cls = new List<object>();
            foreach (var c in new[] { "Yaprak", "Plastik", "Balçık" })
            {
                int tp = Conf.GetValueOrDefault(c + "|" + c);
                int fp = Conf.Where(kv => kv.Key.EndsWith("|" + c) && !kv.Key.StartsWith(c + "|")).Sum(kv => kv.Value);
                int fn = Conf.Where(kv => kv.Key.StartsWith(c + "|") && !kv.Key.EndsWith("|" + c)).Sum(kv => kv.Value);
                double p = tp + fp == 0 ? 0 : (double)tp / (tp + fp);
                double rc = tp + fn == 0 ? 0 : (double)tp / (tp + fn);
                double f1 = p + rc == 0 ? 0 : 2 * p * rc / (p + rc);
                f1Sum += f1;
                cls.Add(new { name = c, precision = Round(p), recall = Round(rc), f1 = Round(f1), n = tp + fn });
            }
            int samples = Conf.Values.Sum();
            double sens = fftTp + fftFn == 0 ? 0 : (double)fftTp / (fftTp + fftFn);

            return new
            {
                runs = Runs.Count, floods, averted,
                lead = new { A = mA, B = mB, C = mC },
                missed = new { A = missA, B = missB, C = missC },
                falseAlarms = new { A = faA, B = faB, C = faC },
                leadGainVsA = mA == null || mC == null ? (double?)null : Round(mC.Value - mA.Value),
                leadGainVsB = mB == null || mC == null ? (double?)null : Round(mC.Value - mB.Value),
                falseReductionVsA = faA == 0 ? (double?)null : Round((1.0 - (double)faC / faA) * 100),
                falseReductionVsB = faB == 0 ? (double?)null : Round((1.0 - (double)faC / faB) * 100),
                tinyml = new { f1 = samples == 0 ? (double?)null : Round(f1Sum / 3), classes = cls, samples },
                fft = new { sensitivity = fftTp + fftFn == 0 ? (double?)null : Round(sens * 100), tp = fftTp, fn = fftFn, fp = fftFp },
                latency = new { meanMs = latN == 0 ? 0 : Math.Round(latSum / latN), maxMs = Math.Round(latMax) },
                rows
            };
        }
    }
}
