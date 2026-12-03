namespace HydroNet.Web.Models;

public class DrainNode
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public double Lat { get; set; }
    public double Lng { get; set; }
    public string Role { get; set; } = "Menfez";   // "Havza" veya "Menfez"
    public int ZoneNo { get; set; }                // 1, 2, 3 (havza bölgesi)
    public string Zone { get; set; } = "";
    public int? UpstreamNodeId { get; set; }       // bu menfezi besleyen yukarı havza düğümü
    public double DelaySec { get; set; }           // yukarıdan aşağıya su geliş gecikmesi (gerçek saniye)
}
