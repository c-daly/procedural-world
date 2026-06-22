using UnityEngine;
using ProceduralWorld;

// When the camera is below the sea surface over ocean, wash the screen blue (deeper = darker),
// so submerging actually reads as being underwater instead of flying over solid ground.
public class UnderwaterTint : MonoBehaviour
{
    WorldSampler sampler; float seaY;

    void Start()
    {
        var w = FindFirstObjectByType<InfiniteWorld>();
        if (w != null) { sampler = w.Sampler; seaY = w.seaLevelY; }
    }

    void OnGUI()
    {
        if (sampler == null || Camera.main == null) return;
        Vector3 p = Camera.main.transform.position;
        if (p.y >= seaY) return;                                  // above the surface
        var sm = sampler.Sample(p.x, p.z);
        if (!(sm.isWater && sm.waterLevel < 2f)) return;          // only under actual ocean

        GUI.depth = 100;                                          // draw BEHIND the HUD panels so they stay readable underwater
        float depth = Mathf.Clamp01((seaY - p.y) / 40f);          // darken gradually over ~40 m, not 14
        var prev = GUI.color;
        GUI.color = new Color(0.06f, 0.26f, 0.40f, Mathf.Lerp(0.12f, 0.40f, depth));   // gentle tint, never a full wash-out
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = prev;
    }
}
