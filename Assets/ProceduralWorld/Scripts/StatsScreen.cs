using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using ProceduralWorld;

// Live on-screen readout of the simulation at the player: time, climate, weather, ocean.
// Makes the invisible systems legible. Toggle with F1.
public class StatsScreen : MonoBehaviour
{
    Transform player; Atmosphere atmo; WorldSampler sampler;
    bool show = true; public bool standalone = true; GUIStyle style; float seaY;
    float _buildTimer;
    readonly StringBuilder _sb = new StringBuilder();   // reused every Build(); never re-allocated
    string _readout = "";
    public string Readout => _readout;   // the unified panel's World tab draws this instead of a second panel

    void Start()
    {
        var fpc = FindFirstObjectByType<FirstPersonController>(); if (fpc != null) player = fpc.transform;
        atmo = FindFirstObjectByType<Atmosphere>();
        var world = FindFirstObjectByType<InfiniteWorld>(); if (world != null) { sampler = world.Sampler; seaY = world.seaLevelY; }
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.f1Key.wasPressedThisFrame) show = !show;
        _buildTimer += Time.deltaTime;
        if (_buildTimer >= 0.3f) { _buildTimer = 0f; Build(); }
    }

    void Build()
    {
        if (player == null || sampler == null) { _readout = "stats: waiting for world…"; return; }
        Vector3 p = player.position;
        var sm = sampler.Sample(p.x, p.z);
        float t = atmo != null ? atmo.WorldDays : 0f;
        var w = sampler.WeatherAt(p.x, p.z, t);
        bool water = sm.isWater && sm.waterLevel < 2f;
        bool north = p.z >= sampler.Settings.equatorZ;

        _sb.Clear();   // reuse the single StringBuilder — no re-allocation
        if (atmo != null)
        {
            _sb.AppendLine($"<b>day</b> {atmo.timeOfDay:F2}   <b>season</b> {atmo.CurrentSeason:F2} ({Season(atmo.CurrentSeason, north)})   yr-day {t:F1}");
            _sb.AppendLine($"<b>felt temp</b> {AirC(atmo.CurrentTemperature):F0}°C");
        }
        _sb.AppendLine($"<b>{(water ? "Ocean" : Biome(sm.temperature, sm.moisture))}</b>   pos ({p.x:F0}, {p.z:F0})");
        float elev = p.y - seaY;
        _sb.AppendLine(elev >= 0f ? $"<b>elevation</b> {elev:F0} m" : $"<b>depth</b> {-elev:F0} m below sea");
        var cam = Camera.main;
        if (cam != null) { float hd = Mathf.Repeat(Mathf.Atan2(cam.transform.forward.x, cam.transform.forward.z) * Mathf.Rad2Deg, 360f); _sb.AppendLine($"<b>facing {Compass(hd)}</b> ({hd:F0}°)"); }
        _sb.AppendLine($"climate temp {AirC(sm.temperature):F0}°C   soil water {sm.moisture:F2}");
        _sb.AppendLine($"humidity {w.humidity:F2}   pressure {w.pressure:+0.00;-0.00}");
        _sb.AppendLine($"cloud {w.cloud:F2}   rain {w.rain:F2}   wind {w.wind.magnitude:F1}");
        if (water)
            _sb.AppendLine($"sea-surf temp {SeaC(sampler.SeaSurfaceTemp(p.x, p.z)):F0}°C   seabed {sm.waterDepth * sampler.Settings.waterDepthScale:F0} m down");
        _readout = _sb.ToString().TrimEnd();
    }

    void OnGUI()
    {
        if (!show || !standalone) return;   // subsumed into the Dashboard's World tab when not standalone
        int fs = Mathf.Max(18, Mathf.RoundToInt(Screen.height / 38f));   // scales with resolution
        if (style == null || style.fontSize != fs)
        {
            style = new GUIStyle(GUI.skin.label) { fontSize = fs, richText = true, wordWrap = false, padding = new RectOffset(16, 14, 14, 14) };
            style.normal.textColor = Color.white;
        }
        var content = new GUIContent(_readout);
        Vector2 sz = style.CalcSize(content);   // size to the actual content (incl. padding) so nothing clips on the right
        var rect = new Rect(14, 14, Mathf.Min(sz.x, Screen.width - 28f), sz.y);
        var prev = GUI.color; GUI.color = new Color(0f, 0f, 0f, 0.62f); GUI.DrawTexture(rect, Texture2D.whiteTexture); GUI.color = prev;
        GUI.Label(rect, content, style);
    }

    // The sim carries temperature as a 0..1 index; map it to approximate degrees for display.
    static float AirC(float t) => Mathf.Lerp(-20f, 40f, Mathf.Clamp01(t));
    static float SeaC(float t) => Mathf.Lerp(-2f, 30f, Mathf.Clamp01(t));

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
