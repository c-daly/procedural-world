using UnityEngine;
using UnityEngine.InputSystem;
using ProceduralWorld;

// Player-centered minimap (top-right): the world scrolls under a fixed heading arrow at the centre,
// north-up. Oceans + biomes. The world loops, so the map wraps seamlessly. Built once at start.
public class Minimap : MonoBehaviour
{
    const int N = 128;
    public float zoom = 0.38f;   // fraction of the world visible across the minimap

    Transform player; WorldSampler sampler; Texture2D map, arrow; float worldSize; GUIStyle nLabel; OceanFood food; Camera _cam;
    AnalyticsScreen analytics;   // when its analytics view (F3) is open, the minimap hides
    Vector2[] _ventUV = System.Array.Empty<Vector2>();   // precomputed v/worldSize for each vent (static after spawn)

    void Start()
    {
        var fpc = FindFirstObjectByType<FirstPersonController>(); if (fpc != null) player = fpc.transform;
        food = FindFirstObjectByType<OceanFood>();
        analytics = FindFirstObjectByType<AnalyticsScreen>();
        var world = FindFirstObjectByType<InfiniteWorld>();
        if (world != null) { sampler = world.Sampler; worldSize = sampler.Settings.worldSize; Build(); }
        arrow = Arrow();
    }

    void Update()
    {
        if (food == null) food = FindFirstObjectByType<OceanFood>();
        if (player == null) { var fpc = FindFirstObjectByType<FirstPersonController>(); if (fpc != null) player = fpc.transform; }
        if (analytics == null) analytics = FindFirstObjectByType<AnalyticsScreen>();
        _cam = Camera.main;   // cached here; OnGUI reads _cam (no Camera.main call in the draw path)

        // precompute vent UV (v/worldSize) when the count changes — vents are static after spawn so this runs once
        if (food != null && worldSize > 0f && _ventUV.Length != food.Vents.Count)
        {
            _ventUV = new Vector2[food.Vents.Count];
            for (int i = 0; i < food.Vents.Count; i++)
                _ventUV[i] = new Vector2(food.Vents[i].x / worldSize, food.Vents[i].z / worldSize);
        }

        var kb = Keyboard.current;
        if (kb != null && kb.vKey.wasPressedThisFrame && player != null && food != null && food.Vents.Count > 0)
        {
            Vector3 p = player.position; Vector3 best = food.Vents[0]; float bd = float.MaxValue;
            foreach (var v in food.Vents) { float d = (v.x - p.x) * (v.x - p.x) + (v.z - p.z) * (v.z - p.z); if (d < bd) { bd = d; best = v; } }
            player.position = best + Vector3.up * 8f;   // just above the vent mouth, in the water with the rifters
            Debug.Log($"[MINIMAP] warped to vent ({best.x:F0}, {best.z:F0}) at y {best.y + 8f:F0}");
        }
    }

    void Build()
    {
        map = new Texture2D(N, N, TextureFormat.RGB24, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
        var cols = new Color32[N * N];
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                float x = (i + 0.5f) / N * worldSize, z = (j + 0.5f) / N * worldSize;
                var sm = sampler.Sample(x, z);
                cols[j * N + i] = (sm.isWater && sm.waterLevel < 2f)
                    ? Color.Lerp(new Color(0.32f, 0.6f, 0.85f), new Color(0.03f, 0.12f, 0.4f), Mathf.Clamp01(sm.waterDepth))
                    : Biome(sm.temperature, sm.moisture, sm.height);
            }
        map.SetPixels32(cols); map.Apply();
    }

    void OnGUI()
    {
        if (analytics != null && analytics.Showing) return;   // analytics view (F3) open -> hide the minimap
        if (map == null || player == null) return;
        if (Event.current.type != EventType.Repaint) return;

        int size = Mathf.RoundToInt(Screen.height * 0.27f);
        var r = new Rect(Screen.width - size - 14f, 14f, size, size);

        var prev = GUI.color;
        GUI.color = new Color(0, 0, 0, 0.5f); GUI.DrawTexture(new Rect(r.x - 3, r.y - 3, r.width + 6, r.height + 6), Texture2D.whiteTexture);
        GUI.color = Color.white;

        float px = Mathf.Repeat(player.position.x / worldSize, 1f);
        float pz = Mathf.Repeat(player.position.z / worldSize, 1f);
        GUI.DrawTextureWithTexCoords(r, map, new Rect(px - zoom * 0.5f, pz - zoom * 0.5f, zoom, zoom));  // centred + wrapping

        // vent markers: an orange dot at each vent's wrapped offset from the player
        // _ventUV holds precomputed v/worldSize per vent (updated in Update when count changes)
        if (_ventUV.Length > 0)
        {
            GUI.color = new Color(1f, 0.5f, 0.15f);
            float halfZoom = zoom * 0.5f;
            for (int i = 0; i < _ventUV.Length; i++)
            {
                float dx = Mathf.Repeat(_ventUV[i].x - px + 0.5f, 1f) - 0.5f;
                float dz = Mathf.Repeat(_ventUV[i].y - pz + 0.5f, 1f) - 0.5f;
                if (Mathf.Abs(dx) > halfZoom || Mathf.Abs(dz) > halfZoom) continue;
                float mx = r.x + (0.5f + dx / zoom) * r.width;
                float my = r.y + (0.5f - dz / zoom) * r.height;
                GUI.DrawTexture(new Rect(mx - 3f, my - 3f, 6f, 6f), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
        }

        // heading arrow, fixed at centre, pointing where you look
        float heading = 0f;
        if (_cam != null) { var f = _cam.transform.forward; heading = Mathf.Repeat(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 360f); }
        var ctr = new Vector2(r.center.x, r.center.y);
        var mtx = GUI.matrix; GUIUtility.RotateAroundPivot(heading, ctr);
        GUI.color = new Color(1f, 0.25f, 0.2f); GUI.DrawTexture(new Rect(ctr.x - 9, ctr.y - 11, 18, 22), arrow);
        GUI.matrix = mtx; GUI.color = prev;

        if (nLabel == null) { nLabel = new GUIStyle(GUI.skin.label) { fontSize = Mathf.Max(12, size / 12), fontStyle = FontStyle.Bold }; nLabel.normal.textColor = Color.white; }
        GUI.Label(new Rect(r.center.x - 6, r.y + 2, 24, 24), "N", nLabel);
    }

    Texture2D Arrow()
    {
        int s = 24; var t = new Texture2D(s, s, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
        var px = new Color32[s * s]; float cx = (s - 1) / 2f;
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float ny = y / (float)(s - 1);                 // 0 bottom, 1 top (apex)
                bool inside = ny >= 0.05f && Mathf.Abs(x - cx) <= (1f - ny) * (s * 0.42f);
                px[y * s + x] = inside ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
            }
        t.SetPixels32(px); t.Apply(); return t;
    }

    static Color Biome(float t, float m, float h)
    {
        if (h > 95f) return new Color(0.95f, 0.95f, 0.97f);
        if (t < 0.34f) return new Color(0.78f, 0.80f, 0.82f);
        if (t > 0.66f) return m < 0.33f ? new Color(0.82f, 0.73f, 0.46f) : m > 0.60f ? new Color(0.13f, 0.42f, 0.14f) : new Color(0.62f, 0.60f, 0.30f);
        return m < 0.35f ? new Color(0.55f, 0.62f, 0.34f) : m > 0.60f ? new Color(0.24f, 0.48f, 0.24f) : new Color(0.40f, 0.58f, 0.30f);
    }
}
