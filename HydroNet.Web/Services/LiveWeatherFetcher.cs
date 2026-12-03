using System.Globalization;
using System.Text.Json;

namespace HydroNet.Web.Services;

// Open-Meteo'dan (anahtarsız, ticari olmayan kullanım için ücretsiz; CC-BY 4.0) İstanbul için anlık yağışı çeker.
// appsettings.json içinde "Weather": { "Live": false } yazılırsa kapatılır. Ağ yoksa sessizce simülasyona düşer.
public class LiveWeatherFetcher : BackgroundService
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    readonly bool enabled;
    public LiveWeatherFetcher(IConfiguration cfg) => enabled = !string.Equals(cfg["Weather:Live"], "false", StringComparison.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!enabled) return;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var url = "https://api.open-meteo.com/v1/forecast?latitude=41.01&longitude=28.97&current=precipitation&timezone=Europe%2FIstanbul";
                using var doc = JsonDocument.Parse(await Http.GetStringAsync(url, ct));
                var mm = doc.RootElement.GetProperty("current").GetProperty("precipitation").GetDouble();
                WeatherService.SetLive(mm);
            }
            catch { /* ağ yok / servis kapalı: son değer 45 dk sonra eskir, simülasyona dönülür */ }
            try { await Task.Delay(TimeSpan.FromMinutes(10), ct); } catch (OperationCanceledException) { }
        }
    }
}
