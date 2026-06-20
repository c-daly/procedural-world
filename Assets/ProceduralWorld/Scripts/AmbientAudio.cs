using UnityEngine;
using ProceduralWorld;

// Basic procedural ambience: wind, ocean surf, and rain, generated as seamless noise loops and
// mixed live from the weather (wind strength, rain) and whether you're near water. No audio assets.
public class AmbientAudio : MonoBehaviour
{
    AudioSource wind, surf, rain;
    Transform player; Atmosphere atmo; WorldSampler sampler;

    void Start()
    {
        var fpc = FindFirstObjectByType<FirstPersonController>(); if (fpc != null) player = fpc.transform;
        atmo = FindFirstObjectByType<Atmosphere>();
        var w = FindFirstObjectByType<InfiniteWorld>(); if (w != null) sampler = w.Sampler;

        // ensure something can hear us
        if (FindFirstObjectByType<AudioListener>() == null && Camera.main != null) Camera.main.gameObject.AddComponent<AudioListener>();

        wind = Source("Wind", Noise(6f, 0.05f, 0.55f, 4, 1.4f));    // muffled whoosh with gusts
        surf = Source("Surf", Noise(8f, 0.025f, 0.65f, 11, 1.6f));  // deep rumble, rolling swells
        rain = Source("Rain", Noise(4f, 0.40f, 0.15f, 2, 0.9f));    // bright steady hiss
    }

    void Update()
    {
        if (atmo == null) return;
        float windStr = Mathf.Clamp01(atmo.Wind.magnitude / 12f);
        wind.volume = Mathf.MoveTowards(wind.volume, 0.10f + windStr * 0.30f, Time.deltaTime * 0.5f);
        rain.volume = Mathf.MoveTowards(rain.volume, atmo.rain * 0.55f, Time.deltaTime * 0.6f);

        float near = 0f;
        if (player != null && sampler != null)
        {
            var p = player.position;
            bool w = sampler.Sample(p.x, p.z).isWater
                  || sampler.Sample(p.x + 70f, p.z).isWater || sampler.Sample(p.x - 70f, p.z).isWater
                  || sampler.Sample(p.x, p.z + 70f).isWater || sampler.Sample(p.x, p.z - 70f).isWater;
            near = w ? 1f : 0f;
        }
        surf.volume = Mathf.MoveTowards(surf.volume, near * 0.38f, Time.deltaTime * 0.4f);
    }

    AudioSource Source(string n, AudioClip c)
    {
        var go = new GameObject(n); go.transform.SetParent(transform);
        var s = go.AddComponent<AudioSource>();
        s.clip = c; s.loop = true; s.spatialBlend = 0f; s.volume = 0f; s.playOnAwake = false; s.Play();
        return s;
    }

    AudioClip Noise(float seconds, float lpAlpha, float modDepth, int modCycles, float gain)
    {
        int sr = 44100, n = (int)(seconds * sr);
        var data = new float[n]; var rng = new System.Random(99); float prev = 0f;
        for (int i = 0; i < n; i++)
        {
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            prev += lpAlpha * (white - prev);                                   // low-pass
            float mod = 1f - modDepth + modDepth * (0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * modCycles * i / n)); // seamless swell
            data[i] = Mathf.Clamp(prev * mod * gain, -1f, 1f);
        }
        var clip = AudioClip.Create(name, n, 1, sr, false); clip.SetData(data, 0); return clip;
    }
}
