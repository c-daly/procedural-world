using UnityEngine;
using ProceduralWorld;

// Whole-world minimap (oceans + biomes) in the upper-right, with the player's position marked.
// The world loops, so the marker wraps. Built once at start (the world geometry is fixed).
public class Minimap : MonoBehaviour
{
    Transform player; WorldSampler sampler; Texture2D map; float worldSize;
    const int N = 80;

    void Start()
    {
        var fpc = FindFirstObjectByType<FirstPersonController>(); if (fpc != null) player = fpc.transform;
        var world = FindFirstObjectByType<InfiniteWorld>();
        if (world != null) { sampler = world.Sampler; worldSize = sampler.Settings.worldSize; Build(); }
    }

    void Build()
    {
        map = new Texture2D(N, N, TextureFormat.RGB24, false) { filterMode = FilterMode.Point };
        var cols = new Color32[N * N];
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                float x = (i + 0.5f) / N * worldSize, z = (j + 0.5f) / N * worldSize;
                var sm = sampler.Sample(x, z);
                cols[j * N + i] = (sm.isWater && sm.waterLevel < 2f)
                    ? Color.Lerp(new Color(0.32f, 0.6f, 0.85f), new Color(0.04f, 0.13f, 0.4f), Mathf.Clamp01(sm.waterDepth))
                    : Biome(sm.temperature, sm.moisture, sm.height);
            }
        map.SetPixels32(cols); map.Apply();
        Debug.Log($"[MINIMAP] built {N}x{N}");
    }

    void OnGUI()
    {
        if (map == null || player == null) return;
        int size = Mathf.RoundToInt(Screen.height * 0.26f);
        float mx = Screen.width - size - 14f, my = 14f;
        GUI.color = new Color(0, 0, 0, 0.5f); GUI.DrawTexture(new Rect(mx - 3, my - 3, size + 6, size + 6), Texture2D.whiteTexture);
        GUI.color = Color.white; GUI.DrawTexture(new Rect(mx, my, size, size), map);

        float px = Mathf.Repeat(player.position.x / worldSize, 1f);
        float pz = Mathf.Repeat(player.position.z / worldSize, 1f);
        float markX = mx + px * size, markY = my + (1f - pz) * size;
        GUI.color = Color.red; GUI.DrawTexture(new Rect(markX - 4, markY - 4, 8, 8), Texture2D.whiteTexture);
        GUI.color = Color.white;
    }

    static Color Biome(float t, float m, float h)
    {
        if (h > 95f) return new Color(0.95f, 0.95f, 0.97f);                       // snow peaks
        if (t < 0.34f) return new Color(0.78f, 0.80f, 0.82f);                     // tundra / taiga
        if (t > 0.66f) return m < 0.33f ? new Color(0.82f, 0.73f, 0.46f)          // desert
                            : m > 0.60f ? new Color(0.13f, 0.42f, 0.14f)          // jungle
                                        : new Color(0.62f, 0.60f, 0.30f);         // savanna
        return m < 0.35f ? new Color(0.55f, 0.62f, 0.34f)                         // plains
             : m > 0.60f ? new Color(0.24f, 0.48f, 0.24f)                         // forest
                         : new Color(0.40f, 0.58f, 0.30f);                        // grassland
    }
}
