using UnityEngine;

namespace ProceduralWorld
{
    /// <summary>
    /// A burning patch: flames + smoke particles and a flickering light. Burns for a set time, can
    /// spread to nearby wooded ground (asking its manager), then smoulders out. Spawned by Atmosphere
    /// when lightning strikes a wooded area.
    /// </summary>
    public class Fire : MonoBehaviour
    {
        Atmosphere mgr;
        new Light light;
        ParticleSystem flamePS, smokePS;   // keep the systems, fetch .emission fresh each use (a cached EmissionModule struct goes stale -> NullRef)
        float life, age, spreadTimer, baseLight;
        int spreadsLeft;

        public void Init(Atmosphere m, float lifeSeconds, int spreads)
        {
            mgr = m; life = lifeSeconds; spreadsLeft = spreads;
            spreadTimer = Random.Range(2.5f, 5f);
            Build();
        }

        void Build()
        {
            var flame = gameObject.AddComponent<ParticleSystem>();
            var fm = flame.main;
            fm.startLifetime = 0.7f; fm.startSpeed = 2.4f;
            fm.startSize = new ParticleSystem.MinMaxCurve(0.7f, 1.8f);
            fm.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.8f, 0.3f), new Color(1f, 0.35f, 0.06f));
            fm.simulationSpace = ParticleSystemSimulationSpace.World;
            fm.maxParticles = 220;
            var fsh = flame.shape; fsh.shapeType = ParticleSystemShapeType.Cone; fsh.angle = 12f; fsh.radius = 0.9f; fsh.rotation = new Vector3(-90f, 0f, 0f);
            flamePS = flame; var fe0 = flame.emission; fe0.rateOverTime = 70f;
            var fcol = flame.colorOverLifetime; fcol.enabled = true;
            var fg = new Gradient();
            fg.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.9f, 0.5f), 0f), new GradientColorKey(new Color(1f, 0.35f, 0.05f), 0.7f) },
                       new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.7f, 0.4f), new GradientAlphaKey(0f, 1f) });
            fcol.color = fg;
            flame.GetComponent<ParticleSystemRenderer>().material = new Material(Shader.Find("Sprites/Default"));

            var smokeGO = new GameObject("Smoke");
            smokeGO.transform.SetParent(transform, false); smokeGO.transform.localPosition = new Vector3(0f, 2.2f, 0f);
            var smoke = smokeGO.AddComponent<ParticleSystem>();
            var sm = smoke.main; sm.startLifetime = 3.2f; sm.startSpeed = 2f;
            sm.startSize = new ParticleSystem.MinMaxCurve(2.5f, 4.5f);
            sm.startColor = new Color(0.18f, 0.18f, 0.2f, 0.5f);
            sm.simulationSpace = ParticleSystemSimulationSpace.World; sm.maxParticles = 140;
            var ssh = smoke.shape; ssh.shapeType = ParticleSystemShapeType.Cone; ssh.angle = 16f; ssh.radius = 0.7f; ssh.rotation = new Vector3(-90f, 0f, 0f);
            smokePS = smoke; var se0 = smoke.emission; se0.rateOverTime = 16f;
            var scol = smoke.colorOverLifetime; scol.enabled = true;
            var sg = new Gradient();
            sg.SetKeys(new[] { new GradientColorKey(new Color(0.22f, 0.22f, 0.24f), 0f) },
                       new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.45f, 0.25f), new GradientAlphaKey(0f, 1f) });
            scol.color = sg;
            smoke.GetComponent<ParticleSystemRenderer>().material = new Material(Shader.Find("Sprites/Default"));

            light = gameObject.AddComponent<Light>();
            light.type = LightType.Point; light.color = new Color(1f, 0.6f, 0.25f); light.range = 16f;
            baseLight = 4f; light.intensity = baseLight;
            light.shadows = LightShadows.None;
        }

        void Update()
        {
            float dt = Time.deltaTime; age += dt;
            if (light) light.intensity = baseLight * (0.65f + 0.6f * Mathf.PerlinNoise(Time.time * 9f, 0.3f)) * (age > life ? Mathf.Clamp01((life + 4f - age) / 4f) : 1f);

            spreadTimer -= dt;
            if (spreadTimer <= 0f && spreadsLeft > 0 && age < life * 0.7f)
            {
                spreadTimer = Random.Range(3f, 7f);
                if (mgr != null && mgr.TrySpreadFrom(transform.position)) spreadsLeft--;
            }

            if (age > life)
            {
                if (flamePS != null) { var fe = flamePS.emission; fe.rateOverTime = 0f; }
                if (smokePS != null) { var se = smokePS.emission; se.rateOverTime = 0f; }
                if (age > life + 4.5f) { if (mgr != null) mgr.OnFireDied(); Destroy(gameObject); }
            }
        }
    }
}
