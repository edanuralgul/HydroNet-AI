using HydroNet.Web.Data;
using HydroNet.Web.Models;
using HydroNet.Web.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite("Data Source=hydronet-v2.db"));
builder.Services.AddHostedService<StormSimulator>();
builder.Services.AddHostedService<LiveWeatherFetcher>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
    if (!await db.Nodes.AnyAsync())
    {
        // Koordinatlar örnektir (İstanbul). Kendi test bölgenle değiştirebilirsin.
        db.Nodes.AddRange(
            new DrainNode { Name = "H1 · Kağıthane Yukarı Besleme", Lat = 41.0905, Lng = 28.9800, Role = "Havza", ZoneNo = 1, Zone = "Kağıthane Havzası" },
            new DrainNode { Name = "M1 · Kağıthane Alt Geçit", Lat = 41.0805, Lng = 28.9735, Role = "Menfez", ZoneNo = 1, Zone = "Kağıthane Havzası", UpstreamNodeId = 1, DelaySec = 360 },
            new DrainNode { Name = "M2 · Çağlayan Köprü Altı", Lat = 41.0732, Lng = 28.9835, Role = "Menfez", ZoneNo = 1, Zone = "Kağıthane Havzası", UpstreamNodeId = 1, DelaySec = 420 },
            new DrainNode { Name = "M3 · Gürsel Kavşağı", Lat = 41.0685, Lng = 28.9680, Role = "Menfez", ZoneNo = 1, Zone = "Kağıthane Havzası", UpstreamNodeId = 1, DelaySec = 480 },
            new DrainNode { Name = "H2 · Zeytinburnu Yukarı Besleme", Lat = 41.0085, Lng = 28.9005, Role = "Havza", ZoneNo = 2, Zone = "Zeytinburnu–Kazlıçeşme Havzası" },
            new DrainNode { Name = "M4 · Zeytinburnu Alt Geçit", Lat = 40.9990, Lng = 28.9100, Role = "Menfez", ZoneNo = 2, Zone = "Zeytinburnu–Kazlıçeşme Havzası", UpstreamNodeId = 5, DelaySec = 360 },
            new DrainNode { Name = "M5 · Kazlıçeşme Dere Girişi", Lat = 40.9915, Lng = 28.9255, Role = "Menfez", ZoneNo = 2, Zone = "Zeytinburnu–Kazlıçeşme Havzası", UpstreamNodeId = 5, DelaySec = 450 },
            new DrainNode { Name = "H3 · Kurbağalıdere Yukarı Besleme", Lat = 40.9995, Lng = 29.0555, Role = "Havza", ZoneNo = 3, Zone = "Kurbağalıdere Havzası" },
            new DrainNode { Name = "M6 · Kadıköy Alt Geçit", Lat = 40.9885, Lng = 29.0440, Role = "Menfez", ZoneNo = 3, Zone = "Kurbağalıdere Havzası", UpstreamNodeId = 8, DelaySec = 360 },
            new DrainNode { Name = "M7 · Kozyatağı Köprü Altı", Lat = 40.9775, Lng = 29.0610, Role = "Menfez", ZoneNo = 3, Zone = "Kurbağalıdere Havzası", UpstreamNodeId = 8, DelaySec = 480 });
        db.SaveChanges();
    }
    EventLog.Names[0] = "Sistem";
    foreach (var n in await db.Nodes.ToListAsync()) EventLog.Names[n.Id] = n.Name;
}

// İsteğe bağlı API anahtarı: appsettings.json içine "ApiKey": "gizli" yazılırsa ESP32 X-Api-Key başlığı göndermelidir.
string apiKey = app.Configuration["ApiKey"] ?? "";

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/nodes", async (AppDbContext db) =>
{
    var list = new List<object>();
    foreach (var n in await db.Nodes.ToListAsync())
    {
        var last = await db.Readings.Where(r => r.DrainNodeId == n.Id).OrderByDescending(r => r.Id).FirstOrDefaultAsync();
        list.Add(new
        {
            n.Id, n.Name, n.Lat, n.Lng, n.Role, n.ZoneNo, n.Zone, n.UpstreamNodeId,
            DelayMin = Math.Round(n.DelaySec / 60.0, 1), Last = last
        });
    }
    return list;
});

app.MapPost("/api/readings", async (ReadingDto dto, HttpRequest req, AppDbContext db) =>
{
    if (apiKey != "" && req.Headers["X-Api-Key"] != apiKey) return Results.Unauthorized();
    return Results.Ok(await IngestService.Process(dto, db));
});

app.MapGet("/api/readings/{nodeId:int}", async (int nodeId, int? count, AppDbContext db) =>
    await db.Readings.Where(r => r.DrainNodeId == nodeId).OrderByDescending(r => r.Id).Take(Math.Clamp(count ?? 60, 1, 300)).ToListAsync());

app.MapGet("/api/events", (int? count) => EventLog.Latest(Math.Clamp(count ?? 40, 1, 200)));
app.MapGet("/api/weather", () => WeatherService.Snapshot());

// Havza gecikmesi: bir düğümün son ölçümleri ile yukarı düğümünün ölçümleri arasındaki gecikmeyi çapraz korelasyonla kestirir.
app.MapGet("/api/delay/{nodeId:int}", async (int nodeId, AppDbContext db) =>
{
    var node = await db.Nodes.FirstOrDefaultAsync(n => n.Id == nodeId);
    if (node?.UpstreamNodeId is not int up) return Results.BadRequest("Bu düğümün yukarı düğümü yok.");
    var b = (await db.Readings.Where(r => r.DrainNodeId == nodeId).OrderByDescending(r => r.Id).Take(300).ToListAsync()).AsEnumerable().Reverse().Select(r => (r.Time, r.UpstreamFlow)).ToList();
    if (b.Count < 30) return Results.Ok(new { ready = false, message = "Kestirim için en az 30 ölçüm gerekir." });
    // İki düğümün debi (L/s) serisi karşılaştırılır; ortak ızgara 2 sn.
    var upLevel = (await db.Readings.Where(r => r.DrainNodeId == up).OrderByDescending(r => r.Id).Take(300).ToListAsync()).AsEnumerable().Reverse().Select(r => (r.Time, r.UpstreamFlow)).ToList();
    if (upLevel.Count < 30) return Results.Ok(new { ready = false, message = "Kestirim için en az 30 ölçüm gerekir." });
    var start = new[] { upLevel[0].Time, b[0].Time }.Max();
    var end = new[] { upLevel[^1].Time, b[^1].Time }.Min();
    int steps = (int)((end - start).TotalSeconds / 2);
    if (steps < 30) return Results.Ok(new { ready = false, message = "Ortak zaman aralığı çok kısa." });
    var xu = DelayEstimator.Resample(upLevel.Select(p => (p.Time, (double)p.UpstreamFlow)).ToList(), start, steps, 2);
    var xd = DelayEstimator.Resample(b.Select(p => (p.Time, (double)p.UpstreamFlow)).ToList(), start, steps, 2);
    var res = DelayEstimator.Estimate(xu, xd, Math.Min(steps / 3, 60));
    double realSec = res.LagSamples * 2;
    return Results.Ok(new
    {
        ready = true,
        estimatedRealSec = realSec,
        estimatedSimSec = Math.Round(realSec * SimState.Scale),
        configuredSimSec = node.DelaySec,
        r = Math.Round(res.R, 3),
        accepted = res.Accepted
    });
});
app.MapGet("/api/experiment", () => Experiment.Summary(SimState.Active));
app.MapPost("/api/experiment/reset", () => { Experiment.Reset(); EventLog.Clear(); IngestService.ResetTracking(); return Results.Ok(); });

app.MapPost("/api/sim/start", (string? scenario) => { SimState.Begin(scenario ?? "storm"); EventLog.Add(0, "info", SimState.Scenario == "splash" ? "Senaryo başladı: köpük/çamur sıçraması (yanlış alarm testi)" : "Senaryo başladı: fırtına + ızgara tıkanması"); return Results.Ok(); });
app.MapPost("/api/sim/stop", () => { SimState.Active = false; return Results.Ok(); });
app.MapGet("/api/sim/status", () => new
{
    active = SimState.Active,
    scenario = SimState.Scenario,
    elapsed = SimState.Active ? Math.Round(SimState.T) : 0,
    duration = SimState.Duration,
    scale = SimState.Scale
});

app.Run();
