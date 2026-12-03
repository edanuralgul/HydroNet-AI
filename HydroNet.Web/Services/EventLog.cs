namespace HydroNet.Web.Services;

public record Ev(int Id, DateTime Time, int NodeId, string Node, string Sev, string Text);

// Panelin "olay akışı" ve ses alarmı için bellek içi olay günlüğü.
public static class EventLog
{
    static readonly object Lk = new();
    static readonly List<Ev> L = new();
    static int _id;
    public static readonly Dictionary<int, string> Names = new();

    public static void Add(int nodeId, string sev, string text)
    {
        lock (Lk)
        {
            Names.TryGetValue(nodeId, out var n);
            L.Add(new Ev(++_id, DateTime.Now, nodeId, n ?? ("Düğüm " + nodeId), sev, text));
            if (L.Count > 400) L.RemoveRange(0, 100);
        }
    }

    public static List<Ev> Latest(int count)
    {
        lock (Lk) return L.AsEnumerable().Reverse().Take(count).ToList();
    }

    public static void Clear() { lock (Lk) L.Clear(); }
}
