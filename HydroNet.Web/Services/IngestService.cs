using System.Collections.Concurrent;
using HydroNet.Web.Data;
using HydroNet.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace HydroNet.Web.Services;

// ESP32'den de simülatörden de gelen her paket buradan geçer: tamamla → risk hesapla → kaydet → deney/olay güncelle.
public static class IngestService
{
    class Prev { public string Level = "Normal", Mode = "", Actuator = "Hazır"; public bool Flooded; }
    static readonly ConcurrentDictionary<int, Prev> Last = new();

    public static async Task<Reading> Process(ReadingDto dto, AppDbContext db, bool track = true)
    {
        var node = await db.Nodes.FirstOrDefaultAsync(n => n.Id == dto.NodeId);

        double rain = dto.RainIntensity, flow = dto.UpstreamFlow;
        if (rain < 0) rain = WeatherService.Intensity(node?.ZoneNo ?? 1);   // PMGM
        if (flow < 0)
        {
            flow = 0;
            if (node?.UpstreamNodeId is int up)
            {
                // Havza gecikmesi: yukarı düğümün debisi DelaySec kadar önceki ölçümden alınır.
                var cutoff = DateTime.Now.AddSeconds(-node.DelaySec);
                var past = await db.Readings.Where(r => r.DrainNodeId == up && r.Time <= cutoff)
                                            .OrderByDescending(r => r.Id).FirstOrDefaultAsync()
                           ?? await db.Readings.Where(r => r.DrainNodeId == up)
                                               .OrderByDescending(r => r.Id).FirstOrDefaultAsync();
                if (past != null) flow = past.UpstreamFlow;
            }
        }

        var r2 = RiskService.Build(dto with { RainIntensity = rain, UpstreamFlow = flow }, DateTime.Now);
        db.Readings.Add(r2);
        await db.SaveChangesAsync();

        Track(r2);
        if (track) Experiment.Observe(r2);   // sakin hava (senaryo dışı) ölçümleri deneye katılmaz
        return r2;
    }

    static void Track(Reading r)
    {
        var p = Last.GetOrAdd(r.DrainNodeId, _ => new Prev());
        int id = r.DrainNodeId;

        if (r.Level != p.Level)
        {
            if (r.Level == "Tehlike") EventLog.Add(id, "danger", $"TEHLİKE seviyesi (Ri {r.Risk:0.00}) · {r.Reason}");
            else if (r.Level == "Uyarı") EventLog.Add(id, "warn", $"Uyarı seviyesi (Ri {r.Risk:0.00}) · {r.Reason}");
            else EventLog.Add(id, "ok", "Normale döndü");
        }
        if (r.Flooded && !p.Flooded) EventLog.Add(id, "danger", $"TAŞKIN: su seviyesi %{r.WaterLevelPct:0}");
        if (!r.Flooded && p.Flooded) EventLog.Add(id, "ok", "Taşkın çekildi");
        if (r.Actuator == "Çalışıyor" && p.Actuator != "Çalışıyor")
            EventLog.Add(id, "warn", $"Rezonans temizliği başladı (8 sn darbeli titreşim, atık: {r.Waste})");
        if (r.Actuator != "Çalışıyor" && p.Actuator == "Çalışıyor")
            EventLog.Add(id, "ok", $"Rezonans temizliği bitti · η = {r.Eta:0.00}");
        if (p.Mode == "Derin Uyku" && r.Mode != "Derin Uyku")
            EventLog.Add(id, "info", "Derin uykudan uyandı (Pelton türbini kesmesi)");

        p.Level = r.Level; p.Mode = r.Mode; p.Actuator = r.Actuator; p.Flooded = r.Flooded;
    }

    public static void ResetTracking() => Last.Clear();
}
