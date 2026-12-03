namespace HydroNet.Web.Models;

public class Reading
{
    public int Id { get; set; }
    public int DrainNodeId { get; set; }
    public DateTime Time { get; set; }

    // Akustik (INMP441 + FFT)
    public double PeakFreqHz { get; set; }
    public double LowBandRatio { get; set; }
    public double NoiseDb { get; set; }
    public string SpecRaw { get; set; } = "";     // ham tayf (virgülle ayrılmış, 32 bant x 100 Hz)
    public string SpecClean { get; set; } = "";   // spektral çıkarma sonrası tayf

    // Görsel (OV2640 + FOMO)
    public double Eta { get; set; }               // birleşik ızgara geçirgenliği 0-1
    public double CamClogPct { get; set; }        // kamera tıkanma oranı 0-1
    public string Waste { get; set; } = "Yok";
    public double CamConf { get; set; }

    // Hidrolik
    public double WaterLevelPct { get; set; }
    public double RiseRate { get; set; }
    public double UpstreamFlow { get; set; }
    public double RainIntensity { get; set; }

    // Enerji / aktüatör
    public double TurbineMw { get; set; }
    public double BatteryPct { get; set; }
    public double SupercapV { get; set; }
    public string Actuator { get; set; } = "Hazır";
    public string Mode { get; set; } = "FFT Analiz";
    public double CurrentMa { get; set; }

    // Karar
    public double Risk { get; set; }
    public string Level { get; set; } = "Normal";
    public string Reason { get; set; } = "";
    public string Terms { get; set; } = "";       // α,β,γ,δ katkıları
    public bool ClogConfirmed { get; set; }
    public bool Flooded { get; set; }
    public bool AlarmA { get; set; }
    public bool AlarmB { get; set; }
    public bool AlarmC { get; set; }
    public double LatencyMs { get; set; }
}

// ESP32'nin gönderdiği paket. Sadece NodeId zorunlu; eksik alanlar sunucuda tamamlanır.
// UpstreamFlow / RainIntensity = -1 gönderilirse sunucu havza gecikmesinden / MGM servisinden doldurur.
public record ReadingDto(
    int NodeId,
    double PeakFreqHz = 1500,
    double Eta = 1,
    double WaterLevelPct = 0,
    double RiseRate = 0,
    double UpstreamFlow = -1,
    double RainIntensity = -1,
    double LowBandRatio = 0,
    double CamClogPct = -1,
    string Waste = "Yok",
    double CamConf = 0,
    double NoiseDb = 0,
    double TurbineMw = 0,
    double BatteryPct = 100,
    double SupercapV = 5.0,
    string Actuator = "Hazır",
    string Mode = "",
    string SpecRaw = "",
    string SpecClean = "",
    double LatencyMs = 0);
