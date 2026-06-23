using UnityEngine;
using ProceduralWorld;

// When the camera is below the sea surface over ocean, wash the screen blue (deeper = darker),
// so submerging actually reads as being underwater instead of flying over solid ground.
public class UnderwaterTint : MonoBehaviour
{
    WorldSampler sampler; float seaY;
    bool _underOcean;

    void Start()
    {
        var w = FindFirstObjectByType<InfiniteWorld>();
        if (w != null) { sampler = w.Sampler; seaY = w.seaLevelY; }
    }

    void Update()
    {
        if (sampler == null || Camera.main == null) { _underOcean = false; return; }
        Vector3 p = Camera.main.transform.position;
        if (p.y >= seaY) { _underOcean = false; return; }
        var sm = sampler.Sample(p.x, p.z);
        _underOcean = sm.isWater && sm.waterLevel < 2f;
    }

    void OnGUI()
    {
        if (!_underOcean) return;
        if (Camera.main == null) return;

        GUI.depth = 100;                                          // draw BEHIND the HUD panels so they stay readable underwater
        float depth = Mathf.Clamp01((seaY - Camera.main.transform.position.y) / 40f);   // recompute live so tint deepens as you sink
        var prev = GUI.color;
        GUI.color = new Color(0.06f, 0.26f, 0.40f, Mathf.Lerp(0.12f, 0.40f, depth));   // gentle tint, never a full wash-out
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = prev;
    }
}
