using System.Globalization;
using System.Text;
using HydroNet.Web.Services;

// HydroNet-AI · hesap çekirdeği için birim testleri + duyarlılık analizi + gecikme kestirimi doğrulaması.
// Çalıştır:  dotnet run            (çıktılar ./out klasörüne CSV olarak yazılır)
var inv = CultureInfo.InvariantCulture;
int pass = 0, fail = 0;
void Check(string name, bool ok, string detail = "")
{
    if (ok) pass++; else fail++;
    Console.WriteLine($"{(ok ? "GEÇTİ " : "KALDI ")} {name} {detail}");
}
bool Near(double a, double b, double eps = 1e-9) => Math.Abs(a - b) <= eps;
var W = Weights.Default;

Console.WriteLine("== 1. Birim testleri: Ri çekirdeği ==");
Check("T1 ağırlıklar toplamı 1", Near(W.Sum, 1));
Check("T2 temiz boru (η=1, durgun, kuru) Ri=0", Near(RiskCore.Score(1, 0, 0, 0, W), 0));
Check("T3 tüm girdiler uç değer Ri=1", Near(RiskCore.Score(0, 10, 50, 50, W), 1));
Check("T4 üst sınırın ötesi kırpılır (birim bağımsız)", Near(RiskCore.Score(0, 999, 999, 999, W), RiskCore.Score(0, 10, 50, 50, W)));
Check("T5 negatif girdiler 0 sayılır", Near(RiskCore.Score(1, -5, -3, -1, W), 0));
double b0 = RiskCore.Score(0.8, 2, 10, 10, W);
Check("T6 η azalınca Ri artar", RiskCore.Score(0.4, 2, 10, 10, W) > b0);
Check("T7 yükselme hızı artınca Ri artar", RiskCore.Score(0.8, 5, 10, 10, W) > b0);
Check("T8 üst debi artınca Ri artar", RiskCore.Score(0.8, 2, 30, 10, W) > b0);
Check("T9 yağış artınca Ri artar", RiskCore.Score(0.8, 2, 10, 40, W) > b0);
Check("T10 seviye sınırları (0,329→Normal, 0,33→Uyarı)", RiskCore.Level(0.329) == "Normal" && RiskCore.Level(0.33) == "Uyarı");
Check("T11 seviye sınırları (0,659→Uyarı, 0,66→Tehlike)", RiskCore.Level(0.659) == "Uyarı" && RiskCore.Level(0.66) == "Tehlike");
Check("T12 füzyon: kamera yoksa akustik η aynen", Near(RiskCore.Fuse(0.7, -1), 0.7));
Check("T13 füzyon: 0,5·η + 0,5·(1−kamera)", Near(RiskCore.Fuse(0.6, 0.4), 0.6));
Check("T14 tek terimin payı ağırlığını aşmaz", RiskCore.Terms(0, 99, 99, 99, W).Zip(new[] { W.Alpha, W.Beta, W.Gamma, W.Delta }, (t, w) => t <= w + 1e-12).All(x => x));
Check("T15 Perturb sonrası ağırlık toplamı 1", Near(W.Perturb(0, 1.2).Sum, 1));

Console.WriteLine("\n== 2. Duyarlılık analizi (±%20 ağırlık değişimi) ==");
// 500 rastgele düğüm durumu (sabit tohum): η, yükselme, üst debi, yağış makul aralıklardan çekilir.
var rnd = new Random(42);
var states = Enumerable.Range(0, 500).Select(_ => (
    eta: rnd.NextDouble(), rise: rnd.NextDouble() * 10, flow: rnd.NextDouble() * 50, rain: rnd.NextDouble() * 50)).ToArray();
double[] Scores(Weights w) => states.Select(s => RiskCore.Score(s.eta, s.rise, s.flow, s.rain, w)).ToArray();
double[] Ranks(double[] v)
{
    var idx = Enumerable.Range(0, v.Length).OrderBy(i => v[i]).ToArray(); var r = new double[v.Length];
    for (int i = 0; i < idx.Length; i++) r[idx[i]] = i; return r;
}
double Spearman(double[] a, double[] b)
{
    var ra = Ranks(a); var rb = Ranks(b); int n = a.Length;
    double d2 = 0; for (int i = 0; i < n; i++) d2 += Math.Pow(ra[i] - rb[i], 2);
    return 1 - 6 * d2 / (n * ((double)n * n - 1));
}
var baseS = Scores(W);
string[] wn = { "α (tıkanıklık)", "β (yükselme hızı)", "γ (üst debi)", "δ (yağış)" };
var sb = new StringBuilder("agirlik,degisim,spearman,seviye_degisen_yuzde,alarmC_degisen_yuzde\n");
double minRho = 1;
for (int k = 0; k < 4; k++)
    foreach (var f in new[] { 0.8, 1.2 })
    {
        var ps = Scores(W.Perturb(k, f));
        double rho = Spearman(baseS, ps);
        double lvl = Enumerable.Range(0, states.Length).Count(i => RiskCore.Level(baseS[i]) != RiskCore.Level(ps[i])) * 100.0 / states.Length;
        double al = Enumerable.Range(0, states.Length).Count(i => (baseS[i] >= 0.45) != (ps[i] >= 0.45)) * 100.0 / states.Length;
        minRho = Math.Min(minRho, rho);
        Console.WriteLine($"{wn[k],-20} x{f:0.0}  Spearman={rho:0.000}  seviye değişen=%{lvl:0.0}  C eşiği değişen=%{al:0.0}");
        sb.AppendLine(string.Join(",", wn[k].Replace(",", ""), (f - 1).ToString("+0.0;-0.0", inv), rho.ToString("0.000", inv), lvl.ToString("0.0", inv), al.ToString("0.0", inv)));
    }
Check("T16 ±%20 ağırlık değişiminde sıralama korunur (ρ ≥ 0,95)", minRho >= 0.95, $"(en düşük ρ={minRho:0.000})");
Directory.CreateDirectory("out");
File.WriteAllText("out/duyarlilik.csv", sb.ToString());

Console.WriteLine("\n== 3. Gecikme kestirimi doğrulaması (çapraz korelasyon) ==");
// Sentetik: yukarı düğüm seviyesi = yağış dalgası; aşağı düğüm = aynı dalganın bilinen gecikmeli, gürültülü kopyası.
var sc = new StringBuilder("gercek_gecikme_sn,gurultu,kestirilen_sn,r,kabul\n");
double maxErr = 0, maxErrNoisy = 0; int total = 0;
foreach (int trueLag in new[] { 12, 30, 60, 120 })       // 2 sn adımla örnek sayısı değil, saniye: aşağıda /2
    foreach (double noise in new[] { 0.0, 0.05, 0.15 })
    {
        var r2 = new Random(trueLag * 31 + (int)(noise * 1000));
        int n = 600; double step = 2;
        double Wave(double t) => 20 + 55 * Math.Exp(-Math.Pow((t - 500) / 140, 2)) + 12 * Math.Exp(-Math.Pow((t - 760) / 90, 2));
        var up = new double[n]; var down = new double[n];
        for (int i = 0; i < n; i++)
        {
            up[i] = Wave(i * step) + (r2.NextDouble() - 0.5) * 2 * noise * 60;
            down[i] = Wave(i * step - trueLag) + (r2.NextDouble() - 0.5) * 2 * noise * 60;
        }
        var res = DelayEstimator.Estimate(up, down, 90);
        double est = res.LagSamples * step; double err = Math.Abs(est - trueLag);
        if (noise <= 0.05) maxErr = Math.Max(maxErr, err); else maxErrNoisy = Math.Max(maxErrNoisy, err);
        total++;
        Console.WriteLine($"gerçek τ={trueLag,4} sn  gürültü=%{noise * 100,3:0}  kestirilen={est,4:0} sn  r={res.R:0.000}  hata={err:0} sn");
        sc.AppendLine(string.Join(",", trueLag, noise.ToString("0.00", inv), est.ToString("0", inv), res.R.ToString("0.000", inv), res.Accepted));
    }
Check("T17 gürültü ≤ %5 iken gecikme hatası ≤ 2 sn (8 senaryo)", maxErr <= 2, $"(en büyük hata={maxErr:0} sn)");
Check("T17b gürültü %15 iken gecikme hatası ≤ 20 sn (4 senaryo, bilinen sınır)", maxErrNoisy <= 20, $"(en büyük hata={maxErrNoisy:0} sn)");
// ilişkisiz seriler reddedilmeli
var r3 = new Random(7);
var u = Enumerable.Range(0, 600).Select(_ => r3.NextDouble()).ToArray(); var d = Enumerable.Range(0, 600).Select(_ => r3.NextDouble()).ToArray();
var rej = DelayEstimator.Estimate(u, d, 90);
Check("T18 ilişkisiz seriler kabul edilmez (r < 0,5)", !rej.Accepted, $"(r={rej.R:0.000})");
File.WriteAllText("out/gecikme.csv", sc.ToString());

Console.WriteLine($"\nSonuç: {pass} geçti, {fail} kaldı.");
return fail == 0 ? 0 : 1;
