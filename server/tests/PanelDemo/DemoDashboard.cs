using System.Net.Http.Json;
using System.Text.Json;

namespace Owlos.PanelDemo;

/// <summary>
/// The demo's dashboards, laid out through the panel's own API as a person
/// does it - so a first look finds them ready. "Home": the clock, the living
/// room's air as a number, a gauge and a day's graph, the balcony outside, the
/// sofa, the kitchen's light and the greenhouse pump as switches. "Bedroom
/// air", for the Air Quality board's own screen: its eCO2 and its night.
/// </summary>
public static class DemoDashboard
{
    /// <summary>The Home dashboard; its id.</summary>
    public static async Task<Guid> Make(HttpClient http, JsonSerializerOptions web, IReadOnlyList<DemoThing> things)
    {
        Guid Of(string key) => things.First(t => t.C.Key == key).Id;

        object[] tiles =
        {
            Tile("clock", 0, 0, 1, 1),
            Tile("value", 1, 0, 1, 1, Of("living"), "air", "temperature", title: "Living room"),
            Tile("gauge", 2, 0, 1, 1, Of("living"), "air", "humidity", title: "Living room humidity", min: 20, max: 80),
            Tile("value", 3, 0, 1, 1, Of("balcony"), "outside", "temperature", title: "Outside"),
            Tile("graph", 0, 1, 2, 2, Of("living"), "air", "temperature", title: "Living room, the day", hours: 24),
            Tile("switch", 2, 1, 1, 1, Of("kitchen"), "light", "on", title: "Worktop light"),
            Tile("value", 3, 1, 1, 1, Of("living"), "sofa", "motion", title: "Sofa"),
            Tile("text", 2, 2, 1, 1, title: "Greenhouse"),
            Tile("switch", 3, 2, 1, 1, Of("greenhouse"), "pump", "on", title: "Pump"),
        };
        return await Save(http, web, "Home", tiles);
    }

    /// <summary>The Bedroom air dashboard; its id.</summary>
    public static async Task<Guid> MakeAir(HttpClient http, JsonSerializerOptions web, IReadOnlyList<DemoThing> things)
    {
        Guid bedroom = things.First(t => t.C.Key == "bedroom").Id;
        object[] tiles =
        {
            Tile("clock", 0, 0, 1, 1),
            Tile("value", 1, 0, 1, 1, bedroom, "air", "eco2", title: "eCO2"),
            Tile("value", 2, 0, 1, 1, bedroom, "air", "tvoc", title: "TVOC"),
            Tile("value", 3, 0, 1, 1, bedroom, "climate", "temperature", title: "Bedroom"),
            Tile("graph", 0, 1, 2, 2, bedroom, "air", "eco2", title: "eCO2, the night", hours: 12),
            Tile("gauge", 2, 1, 1, 1, bedroom, "climate", "humidity", title: "Humidity", min: 20, max: 80),
            Tile("value", 3, 1, 1, 1, bedroom, "gas", "volts", title: "Gas (MQ135)"),
            Tile("value", 2, 2, 1, 1, bedroom, "co", "volts", title: "CO (MQ7)"),
            Tile("value", 3, 2, 1, 1, bedroom, "light", "volts", title: "Light"),
        };
        return await Save(http, web, "Bedroom air", tiles);
    }

    private static async Task<Guid> Save(HttpClient http, JsonSerializerOptions web, string name, object[] tiles)
    {
        HttpResponseMessage made = await http.PostAsJsonAsync("/api/dashboards", new { name }, web);
        made.EnsureSuccessStatusCode();
        using JsonDocument doc = JsonDocument.Parse(await made.Content.ReadAsStringAsync());
        Guid id = doc.RootElement.GetProperty("id").GetGuid();
        HttpResponseMessage saved = await http.PutAsJsonAsync($"/api/dashboards/{id}", new { name, columns = 4, tiles }, web);
        if (!saved.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"the demo could not lay out {name}: {(int)saved.StatusCode} {await saved.Content.ReadAsStringAsync()}");
        }

        return id;
    }

    private static object Tile(string kind, int x, int y, int w, int h, Guid? thing = null, string driver = "", string name = "",
                               string title = "", double? min = null, double? max = null, int hours = 0) =>
        new { kind, x, y, w, h, title, thing, driver, name, min, max, hours = hours == 0 ? (int?)null : hours };
}
