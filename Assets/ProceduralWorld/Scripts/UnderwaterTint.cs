using UnityEngine;
using ProceduralWorld;

// When the camera is below the sea surface over ocean, wash the screen blue (deeper = darker),
// so submerging actually reads as being underwater instead of flying over solid ground.
public class UnderwaterTint : MonoBehaviour
{
    WorldSampler sampler; float seaY;
    bool _underOcean;
    Camera _cam;   // cached once per Update; OnGUI reads the cached ref (no Camera.main call per frame)
    float _camY;   // camera Y captured in Update; OnGUI recomputes depth alpha from this live value

    void Start()
    {
        var w = FindFirstObjectByType<InfiniteWorld>();
        if (w != null) { sampler = w.Sampler; seaY = w.seaLevelY; }
    }

    void Update()
    {
        _cam = Camera.main;   // cache once per frame
        if (sampler == null || _cam == null) { _underOcean = false; return; }
        Vector3 p = _cam.transform.position;
        _camY = p.y;   // capture Y so OnGUI can recompute the depth-alpha without touching the transform
        if (p.y >= seaY) { _underOcean = false; return; }
        // sampler.Sample called ONCE per Update (not in OnGUI) — single sample per frame regardless of IMGUI passes
        var sm = sampler.Sample(p.x, p.z);
        _underOcean = sm.isWater && sm.waterLevel < 2f;
    }

    void OnGUI()
    {
        if (!_underOcean || _cam == null) return;

        GUI.depth = 100;                                          // draw BEHIND the HUD panels so they stay readable underwater
        float depth = Mathf.Clamp01((seaY - _camY) / 40f);   // cheap arithmetic from cached Y; no Sample/Camera.main here
        var prev = GUI.color;
        GUI.color = new Color(0.06f, 0.26f, 0.40f, Mathf.Lerp(0.12f, 0.40f, depth));   // gentle tint, never a full wash-out
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = prev;
    }
}
