# HydroNet-AI · Web Katmanı

TÜBİTAK 1002 projesi **HydroNet-AI** için ASP.NET Core REST API, hidrolik Risk İndeksi motoru ve Leaflet.js tabanlı belediye kriz paneli.

> **Not:** Panelde görülen tüm ölçümler şu an **simülasyondur**. Eşikler (Ri ≥ 0.45, %80, %55 vb.) başlangıç varsayımıdır; test kanalı verisiyle kalibre edilmelidir. Deney sekmesindeki hedef rozetleri bilimsel kanıt değildir.

## Çalıştırma
```
cd HydroNet.Web
dotnet run
```
Çıkan `http://localhost:XXXX` adresini tarayıcıda aç. Gereksinim: .NET 8 SDK.

## Panel
- **Kriz Haritası:** 3 havza / 10 düğüm, risk halesi, havza akış hatları, yağış efekti, olay akışı, sesli alarm
- **Düğüm Analizi:** 5 aşamalı hat, Ri göstergesi, FFT tayfı (ham/filtreli), kamera + FOMO, Ri bileşenleri, enerji hasadı
- **Havza & Meteoroloji:** yağış katmanı, tahmin, havza gecikme korelasyonu
- **A/B/C Deney:** salt seviye / seviye+hız / HydroNet-AI karşılaştırması

Risk formülü: `Ri = α(1−η) + β·dH/dt + γ·Qüst + δ·P_MGM`

## ESP32 veri sözleşmesi
```
POST /api/readings
{"nodeId":4,"peakFreqHz":150,"eta":0.2,"waterLevelPct":72,"riseRate":5.5,
 "camClogPct":0.8,"waste":"Balçık","camConf":0.9,
 "turbineMw":40,"batteryPct":80,"supercapV":5.0,"actuator":"Hazır"}
```
Yalnızca `nodeId` zorunludur. `upstreamFlow` gönderilmezse sunucu besleyen havza düğümünün gecikmeli debisini kullanır; `rainIntensity` gönderilmezse `Services/WeatherService.cs` verir (MGM entegrasyonu için tek değişecek dosya).

Basit koruma: `appsettings.json` içine `"ApiKey": "gizli"` eklenirse istekler `X-Api-Key` başlığı taşımalıdır.

## Yapı
```
HydroNet.Web/
├── Models/     DrainNode, Reading, ReadingDto
├── Data/       AppDbContext (SQLite)
├── Services/   RiskService, IngestService, StormSimulator, WeatherService, Experiment, EventLog
├── wwwroot/    index.html, style.css, app.js
└── Program.cs
```

## Testler ve analizler (HydroNet.Checks)

Ek paket gerektirmeyen bir konsol projesi; web projesindeki saf hesap sınıflarını (`RiskCore`, `DelayEstimator`) derleyip çalıştırır.

```
cd HydroNet.Checks
dotnet run
```

- 15 birim testi: Ri normalizasyonu, uç değerler, monotonluk, seviye sınırları, η füzyonu.
- Duyarlılık analizi: Ri ağırlıkları ±%20 değiştirildiğinde sıralamanın ve alarm eşiğinin ne kadar değiştiği (`out/duyarlilik.csv`).
- Gecikme kestirimi: çapraz korelasyonla havza gecikmesi, sentetik serilerde doğrulama (`out/gecikme.csv`).

Sunucu çalışırken `GET /api/delay/{nodeId}` aynı kestirimi canlı ölçümlerden yapar.

## Yağış kaynağı

Senaryo çalışırken yağış simülasyondan gelir; senaryo yokken Open-Meteo'dan (ücretsiz, ticari olmayan kullanım, CC-BY 4.0) çekilen anlık yağış kullanılır. Üstteki rozet kaynağı (`SİMÜLASYON` / `OPEN-METEO`) gösterir. Kapatmak için `appsettings.json` içine `"Weather": { "Live": false }` yazın.
