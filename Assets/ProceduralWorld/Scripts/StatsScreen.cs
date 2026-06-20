using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using ProceduralWorld;

// Live on-screen readout of the simulation at the player: time, climate, weather, ocean.
// Makes the invisible systems legible. Toggle with F1.
public class StatsScreen : MonoBehaviour
{
    Transform player; Atmosphere atmo; WorldSampler sampler;
    bool show = true; string text = ""; float lastLog; GUIStyle style;

    void Start()
    {
        var fpc = FindFirstObjectByType<FirstPersonController>(); if (fpc != null) player = fpc.transform;
        atmo = FindFirstObjectByType<Atmosphere>();
        var world = FindFirstObjectByType<InfiniteWorld>(); if (world != null) sampler = world.Sampler;
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.f1Key.wasPressedThisFrame) show = !show;
        text = Build();
        if (Time.time - lastLog > 5f) { lastLog = Time.time; Debug.Log("[STATS] " + text.Replace("\n", " | ").Replace("<b>", "").Replace("</b>", "")); }
    }

    string Build()
    {
        if (player == null || sampler == null) return "stats: waiting for world…";
        Vector3 p = player.position;
        var sm = sampler.Sample(p.x, p.z);
        float t = atmo != null ? atmo.WorldDays : 0f;
        var w = sampler.WeatherAt(p.x, p.z, t);
        bool water = sm.isWater && sm.waterLevel < 2f;
        bool north = p.z >= sampler.Settings.equatorZ;

        var sb = new StringBuilder();
        if (atmo != null)
        {
            sb.AppendLine($"<b>day</b> {atmo.timeOfDay:F2}   <b>season</b> {atmo.CurrentSeason:F2} ({Season(atmo.CurrentSeason, north)})   yr-day {t:F1}");
            sb.AppendLine($"<b>felt temp</b> {atmo.CurrentTemperature:F2}");
        }
        sb.AppendLine($"<b>{(water ? "Ocean" : Biome(sm.temperature, sm.moisture))}</b>   pos ({p.x:F0}, {p.z:F0})");
        var cam = Camera.main;
        if (cam != null) { float hd = Mathf.Repeat(Mathf.Atan2(cam.transform.forward.x, cam.transform.forward.z) * Mathf.Rad2Deg, 360f); sb.AppendLine($"<b>facing {Compass(hd)}</b> ({hd:F0}°)"); }
        sb.AppendLine($"climate temp {sm.temperature:F2}   soil water {sm.moisture:F2}");
        sb.AppendLine($"humidity {w.humidity:F2}   pressure {w.pressure:+0.00;-0.00}");
        sb.AppendLine($"cloud {w.cloud:F2}   rain {w.rain:F2}   wind {w.wind.magnitude:F1}");
        if (water)
            sb.AppendLine($"sea-surf temp {sampler.SeaSurfaceTemp(p.x, p.z):F2}   depth {sm.waterDepth:F2}");
        return sb.ToString().TrimEnd();
    }

    void OnGUI()
    {
        if (!show) return;
        int fs = Mathf.Max(18, Mathf.RoundToInt(Screen.height / 38f));   // scales with resolution
        if (style == null || style.fontSize != fs)
        {
            style = new GUIStyle(GUI.skin.label) { fontSize = fs, richText = true, wordWrap = false, padding = new RectOffset(16, 14, 14, 14) };
            style.normal.textColor = Color.white;
        }
        var content = new GUIContent(text);
        float w = fs * 17f, h = style.CalcHeight(content, w);
        var rect = new Rect(14, 14, w, h);
        var prev = GUI.color; GUI.color = new Color(0f, 0f, 0f, 0.62f); GUI.DrawTexture(rect, Texture2D.whiteTexture); GUI.color = prev;
        GUI.Label(rect, content, style);
    }

    static string Biome(float temp, float moist)
    {
        if (temp < 0.34f) return moist > 0.4f ? "Taiga" : "Tundra";
        if (temp > 0.66f) return moist < 0.33f ? "Desert" : moist > 0.60f ? "Jungle" : "Savanna";
        return moist < 0.35f ? "Plains" : moist > 0.60f ? "Forest" : "Grassland";
    }

    static string Compass(float h)
    {
        string[] d = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        return d[Mathf.RoundToInt(h / 45f) % 8];
    }

    static string Season(float s, bool north)
    {
        float ph = north ? s : Mathf.Repeat(s + 0.5f, 1f);
        return ph < 0.25f ? "spring" : ph < 0.5f ? "summer" : ph < 0.75f ? "autumn" : "winter";
    }
}
