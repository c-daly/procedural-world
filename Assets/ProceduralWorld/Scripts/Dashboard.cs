using UnityEngine;
using UnityEngine.InputSystem;

namespace ProceduralWorld
{
    /// <summary>
    /// F2: the in-sim ORIENTATION HUD -- spatial / now info you glance at while exploring (global bar +
    /// where-you-are + guild counts). The deep time-series analytics (population/vital-rates, traits-over-time,
    /// lifespans, the radiation, the economy) live on the full-screen F3 AnalyticsScreen.
    /// </summary>
    public class Dashboard : MonoBehaviour
    {
        public float panelScale = 1.3f;   // live-tunable with = / - keys
        bool show = true;

        Life.OceanColony colony; Atmosphere atmo; OceanFood food; StatsScreen stats;
        GUIStyle head, body;
        GUIContent _statsContent = new GUIContent();

        void Start()
        {
            colony = FindFirstObjectByType<Life.OceanColony>();
            atmo = FindFirstObjectByType<Atmosphere>();
            food = FindFirstObjectByType<OceanFood>();
            stats = FindFirstObjectByType<StatsScreen>();
            if (stats != null) stats.standalone = false;   // fold its local readout into this panel; one panel, not two
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.f2Key.wasPressedThisFrame) show = !show;
            if (kb.equalsKey.wasPressedThisFrame) panelScale = Mathf.Min(2.5f, panelScale + 0.1f);
            if (kb.minusKey.wasPressedThisFrame) panelScale = Mathf.Max(0.6f, panelScale - 0.1f);
        }

        void OnGUI()
        {
            if (!show) return;
            int fs = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 40f * panelScale), 16, 44);
            if (body == null || body.fontSize != fs)
            {
                body = new GUIStyle(GUI.skin.label) { fontSize = fs, richText = true }; body.normal.textColor = Color.white;
                head = new GUIStyle(body) { fontStyle = FontStyle.Bold, fontSize = fs + 2 };
            }

            float lineH = body.fontSize + 6f;
            float w = Mathf.Clamp(fs * 22f, 400f, Screen.width - 28f);
            float x = Screen.width - w - 14f, y = Screen.height * 0.29f + 8f;   // sits below the minimap

            // measure stats.Readout ONCE: reuse the same GUIContent + CalcHeight for the panel-height pre-measure and the draw
            float sh = lineH * 8f;
            if (stats != null) { _statsContent.text = stats.Readout; sh = body.CalcHeight(_statsContent, w); }
            float panelH = (head.fontSize + 6f) + lineH + sh + lineH * 2.2f + 24f;

            var prev = GUI.color; GUI.color = new Color(0f, 0f, 0f, 0.66f);
            GUI.DrawTexture(new Rect(x - 10, y - 8, w + 20, panelH), Texture2D.whiteTexture); GUI.color = prev;

            // ---- GLOBAL BAR ----
            int alive = colony != null ? colony.Population : 0;
            float days = atmo != null ? atmo.WorldDays : 0f, temp = atmo != null ? atmo.CurrentTemperature : 0f;
            float fps = 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-5f);
            GUI.Label(new Rect(x, y, w, lineH), "<b>OCEAN SIM</b>", head); y += head.fontSize + 6f;
            GUI.Label(new Rect(x, y, w, lineH), $"creatures <b>{alive}</b>    day {days:F1}    {Mathf.Lerp(-20f, 40f, temp):F0}°C    fps {fps:F0}", body); y += lineH;

            // ---- WHERE YOU ARE (local environment readout, folded in from StatsScreen) ----
            if (stats != null)
            {
                GUI.Label(new Rect(x, y, w, sh), _statsContent, body); y += sh + 2f;
            }
            bool cur = colony != null && colony.CurrentsReady;
            int vents = food != null ? food.Vents.Count : 0, cols = colony != null ? colony.Colonies : 0;
            GUI.Label(new Rect(x, y, w, lineH), $"<color=#8cffa6>currents</color> {(cur ? "flowing" : "warming up")}    vents <b>{vents}</b>    colonies <b>{cols}</b>", body); y += lineH;

            // ---- GUILD COUNTS (glanceable) ----
            int surf = colony != null ? colony.Drifters : 0, deep = colony != null ? colony.Rifters : 0, snowEat = colony != null ? colony.Detritivores : 0;
            GUI.Label(new Rect(x, y, w, lineH), $"<color=#8cffa6>drifters {surf}</color>   <color=#ff9e4d>rifters {deep}</color>   <color=#d2d8e2>snow {snowEat}</color>   <color=#67727f>[F3 analytics]</color>", body); y += lineH;
        }
    }
}
