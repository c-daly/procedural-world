using UnityEngine;
using UnityEngine.InputSystem;

namespace ProceduralWorld
{
    /// <summary>
    /// Drives time-of-day (sun rotation, colour, sky, fog, ambient) and weather (cloudiness + rain).
    /// The scene already uses a Procedural skybox with the directional light as its sun, so rotating
    /// the sun shifts the sky through dawn/day/dusk/night automatically; we layer colour/exposure/fog
    /// on top, and weather greys + dims everything and turns on rain.
    /// Keys: hold T to fast-forward time, press G to cycle the weather.
    /// </summary>
    public class Atmosphere : MonoBehaviour
    {
        [Header("Time of day")]
        public Light sun;
        public float dayLengthSeconds = 600f;        // ROTATION PERIOD: real seconds for a full day
        [Range(0f, 1f)] public float timeOfDay = 0.30f; // 0 = midnight, .25 sunrise, .5 noon, .75 sunset
        public float sunYaw = 330f;
        public bool autoAdvance = true;

        [Header("Year / seasons")]
        public float yearLengthDays = 8f;            // game-days in a year (drives the seasons)
        [Range(0f, 0.4f)] public float seasonAmplitude = 0.22f;  // size of the seasonal temperature swing
        public float CurrentSeason { get; private set; }        // 0..1 through the year

        [Header("Weather")]
        [Range(0f, 1f)] public float cloudiness = 0f;  // 0 clear .. 1 overcast
        [Range(0f, 1f)] public float rain = 0f;        // 0 dry .. 1 downpour
        public bool autoWeather = true;
        public Vector2 holdSeconds = new Vector2(35f, 80f);

        Transform player;
        ParticleSystem rainPS;
        GameObject cloudGO;
        ParticleSystem.EmissionModule rainEmit;
        ParticleSystem.VelocityOverLifetimeModule rainVel;
        Material skybox;
        float targetCloud, targetRain, weatherTimer, weatherRng = 0.123f;
        float worldTimeDays;
        float startTimeOfDay = 0.30f;   // the scene-configured initial day-phase, captured in Awake before FixedUpdate advances it; AnchorClock() restores it
        public float WorldDays => worldTimeDays;   // for HUD / stats
        public Vector2 Wind => windWorld;
        Vector2 windWorld;
        float climateTemp = 0.5f, sunHeight;
        public float CurrentTemperature { get; private set; } = 0.5f;   // felt temp (climate + day/night + weather)
        LineRenderer bolt;
        float flash, strikeTimer = 8f, boltShow;
        WorldSampler sampler;
        float skyRefY;   // sea level: clouds/rain hold above this, and vanish when the camera goes under
        public int maxFires = 20;
        public float diurnalSwing = 0.12f;   // day/night felt-temperature swing
        public float weatherChill = 0.09f;   // cooling from rain (cloud cools a fraction of this)
        int activeFires;

        // Capture the configured start phase before the first FixedUpdate advances the clock (Awake runs
        // before any FixedUpdate), so AnchorClock() can restore the canonical seed-relative phase.
        void Awake() => startTimeOfDay = timeOfDay;

        void Start()
        {
            if (sun == null)
                foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (l.type == LightType.Directional) { sun = l; break; }
            var fpc = FindFirstObjectByType<FirstPersonController>();
            if (fpc != null) player = fpc.transform;
            var world = FindFirstObjectByType<InfiniteWorld>();
            if (world != null) { sampler = world.Sampler; skyRefY = world.seaLevelY; }
            skybox = RenderSettings.skybox;
            RenderSettings.fog = true;
            BuildRain();
            BuildClouds();
            BuildBolt();
            NextWeatherTarget();
            cloudiness = targetCloud; rain = targetRain;
        }

        void BuildBolt()
        {
            var go = new GameObject("Lightning");
            bolt = go.AddComponent<LineRenderer>();
            bolt.useWorldSpace = true;
            bolt.material = new Material(Shader.Find("Sprites/Default"));
            var c = new Color(0.85f, 0.92f, 1f, 1f);
            bolt.startColor = c; bolt.endColor = c;
            bolt.widthMultiplier = 1.5f;
            bolt.numCapVertices = 2;
            bolt.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            bolt.positionCount = 0;
            bolt.enabled = false;
        }

        void BuildRain()
        {
            var go = new GameObject("Rain");
            rainPS = go.AddComponent<ParticleSystem>();
            var main = rainPS.main;
            main.loop = true;
            main.startLifetime = 1.3f;
            main.startSpeed = 0f;
            main.startSize = 0.03f;
            main.startColor = new Color(0.74f, 0.82f, 0.93f, 0.40f);
            main.gravityModifier = 0f;
            main.maxParticles = 9000;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var sh = rainPS.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(48f, 1f, 48f);

            var vel = rainPS.velocityOverLifetime;   // clean vertical fall, world space
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.y = new ParticleSystem.MinMaxCurve(-30f);
            rainVel = vel;                           // x/z driven by wind each frame

            rainEmit = rainPS.emission;
            rainEmit.rateOverTime = 0f;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Stretch;
            rend.lengthScale = 1.8f;
            rend.velocityScale = 0.04f;
            rend.material = new Material(Shader.Find("Sprites/Default"));
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void BuildClouds()
        {
            var go = new GameObject("Clouds");
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true; main.startLifetime = 70f; main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(70f, 360f);   // varied: wisps to fat cumulus
            main.startColor = new Color(1f, 1f, 1f, 0.92f);               // solid, not a faint wash
            main.gravityModifier = 0f; main.maxParticles = 70;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.283f);

            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(2800f, 360f, 2800f);  // spread over altitude, not a flat sheet
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 12f;

            var col = ps.colorOverLifetime; col.enabled = true;   // form, hold, then evaporate
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.18f), new GradientAlphaKey(1f, 0.62f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.material = CloudMat();
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            cloudGO = go;
        }

        Material CloudMat()
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            var px = new Color32[S * S]; Vector2 c = new Vector2(S * 0.5f, S * 0.5f);
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), c) / (S * 0.5f);
                    px[y * S + x] = new Color(1f, 1f, 1f, Mathf.SmoothStep(1f, 0f, Mathf.Clamp01(d * 1.05f)));
                }
            tex.SetPixels32(px); tex.Apply();
            return new Material(Shader.Find("Sprites/Default")) { mainTexture = tex };
        }

        void Update()
        {
            float dt = Time.deltaTime;

            // Weather EMERGES from the climate (humidity + drifting pressure) at the player's spot; it's
            // only held manually when autoWeather is off (for testing).

            // Seasons: advance through the year and push the phase to the terrain shader (which slides
            // the snow line) and into the felt temperature - opposite in each hemisphere.
            float equatorZ = sampler != null ? sampler.Settings.equatorZ : 0f;
            Shader.SetGlobalFloat("_SeasonPhase", CurrentSeason);
            Shader.SetGlobalFloat("_SeasonAmp", seasonAmplitude);
            Shader.SetGlobalFloat("_EquatorZ", equatorZ);

            if (autoWeather && sampler != null && player != null)
            {
                var w = sampler.WeatherAt(player.position.x, player.position.z, worldTimeDays);
                targetCloud = w.cloud; targetRain = w.rain; windWorld = w.wind; climateTemp = w.temperature;
            }
            cloudiness = Mathf.MoveTowards(cloudiness, targetCloud, dt * 0.12f);
            rain = Mathf.MoveTowards(rain, targetRain, dt * 0.15f);

            ApplySkyAndLight();
            ApplyRain();
            ApplyLightning(dt);

            // Felt temperature: climate baseline + season (warm summer / cold winter, by hemisphere) +
            // a day/night swing (damped under cloud) - cooling from cloud and rain. Separate from the
            // biome climate so biomes stay stable.
            float hemi = (player != null && player.position.z >= equatorZ) ? 1f : -1f;
            float seasonWarmth = Mathf.Sin(CurrentSeason * 6.2831853f) * seasonAmplitude * hemi;
            float diurnal = sunHeight * diurnalSwing * Mathf.Lerp(1f, 0.4f, cloudiness);
            CurrentTemperature = Mathf.Clamp01(climateTemp + seasonWarmth + diurnal - (cloudiness * weatherChill * 0.45f + rain * weatherChill));
        }

        // The canonical day/season clock advances on the DETERMINISTIC fixed timestep, so the sim's sun
        // forcing (FarTick -> plankton.SetSun) is frame-rate-independent and seed-reproducible. Visuals
        // (sun rotation, sky, weather) read these in Update() and stay smooth.
        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            var kb = Keyboard.current;
            bool fast = kb != null && kb.tKey.isPressed;
            if (autoAdvance) timeOfDay = Mathf.Repeat(timeOfDay + dt / Mathf.Max(dayLengthSeconds, 1f) * (fast ? 80f : 1f), 1f);
            worldTimeDays += dt / Mathf.Max(dayLengthSeconds, 1f) * (fast ? 80f : 1f);
            CurrentSeason = Mathf.Repeat(worldTimeDays / Mathf.Max(yearLengthDays, 0.01f), 1f);
        }

        /// <summary>Determinism: re-anchor the day/season clock to its canonical configured start. The
        /// simulation calls this the instant its colony seeds, so the sun forcing it reads
        /// (timeOfDay/CurrentSeason via plankton.SetSun) is SEED-RELATIVE — independent of the wall-clock-
        /// variable number of ticks the async field build took before seeding. Visual-only (sun/sky) state
        /// is untouched; it re-derives from the clock next Update().</summary>
        public void AnchorClock()
        {
            timeOfDay = startTimeOfDay;
            worldTimeDays = 0f;
            CurrentSeason = 0f;
        }

        /// <summary>Testing: jump the weather clock to a given day so a chosen front is overhead.</summary>
        public void DebugWeatherAt(Vector3 pos, float days)
        {
            worldTimeDays = days;
            if (sampler == null) return;
            var w = sampler.WeatherAt(pos.x, pos.z, days);
            targetCloud = cloudiness = w.cloud;
            targetRain = rain = w.rain;
            windWorld = w.wind; climateTemp = w.temperature;
        }

        /// <summary>Set the weather target (and optionally snap to it). Pauses auto-weather briefly.</summary>
        public void SetWeather(float cloud, float rainAmt, bool instant = false)
        {
            targetCloud = Mathf.Clamp01(cloud);
            targetRain = Mathf.Clamp01(rainAmt);
            weatherTimer = Mathf.Max(weatherTimer, 30f);
            if (instant) { cloudiness = targetCloud; rain = targetRain; }
        }

        void NextWeatherTarget()
        {
            weatherRng = Mathf.Repeat(weatherRng * 9301f + 0.49297f, 1f);   // cheap deterministic-ish
            float r = weatherRng;
            if (r < 0.45f) { targetCloud = Random.Range(0f, 0.25f); targetRain = 0f; }        // clear-ish
            else if (r < 0.75f) { targetCloud = Random.Range(0.4f, 0.7f); targetRain = 0f; }  // cloudy
            else if (r < 0.9f) { targetCloud = Random.Range(0.8f, 1f); targetRain = 0f; }     // overcast
            else { targetCloud = 1f; targetRain = Random.Range(0.5f, 1f); }                   // rain
            weatherTimer = Random.Range(holdSeconds.x, holdSeconds.y);
        }

        void ApplySkyAndLight()
        {
            if (sun == null) return;
            float pitch = timeOfDay * 360f - 90f;                 // .25->0 (sunrise), .5->90 (noon), .75->180 (sunset)
            sun.transform.rotation = Quaternion.Euler(pitch, sunYaw, 0f);
            float h = Mathf.Sin(pitch * Mathf.Deg2Rad);           // sun height: 1 noon, 0 horizon, <0 night
            sunHeight = h;
            float day = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.08f, 0.22f, h));   // 0 night .. 1 day
            float clear = 1f - cloudiness * 0.75f;

            // Sun: warm + low at the horizon, bright white high; faint blue moonlight at night.
            Color warm = new Color(1.0f, 0.50f, 0.25f);
            Color noon = new Color(1.0f, 0.96f, 0.88f);
            Color moon = new Color(0.45f, 0.55f, 0.80f);
            if (h > 0f)
            {
                sun.color = Color.Lerp(warm, noon, Mathf.InverseLerp(0.02f, 0.45f, h));
                sun.intensity = Mathf.Lerp(0.0f, 1.9f, day) * clear;
            }
            else
            {
                sun.color = moon;
                sun.intensity = 0.12f * clear;
            }

            // Sky exposure: bright day, dark night; overcast pulls it grey/dim.
            if (skybox != null && skybox.HasProperty("_Exposure"))
                skybox.SetFloat("_Exposure", Mathf.Lerp(0.12f, 1.35f, day) * Mathf.Lerp(1f, 0.45f, cloudiness));
            if (skybox != null && skybox.HasProperty("_AtmosphereThickness"))
                skybox.SetFloat("_AtmosphereThickness", Mathf.Lerp(0.6f, 1.6f, 1f - Mathf.Abs(h)) ); // redder near horizon

            // Fog: sky-tinted, greyer + thicker under cloud/rain.
            Color nightFog = new Color(0.05f, 0.07f, 0.13f);
            Color dayFog = new Color(0.62f, 0.72f, 0.82f);
            Color duskFog = new Color(0.55f, 0.40f, 0.36f);
            Color fc = Color.Lerp(nightFog, dayFog, day);
            float dusk = Mathf.Clamp01(1f - Mathf.Abs(h) / 0.25f) * day;
            fc = Color.Lerp(fc, duskFog, dusk * 0.6f);
            Color overcast = Color.Lerp(new Color(0.55f, 0.58f, 0.62f), new Color(0.32f, 0.34f, 0.38f), rain);
            fc = Color.Lerp(fc, overcast * Mathf.Lerp(0.4f, 1f, day), cloudiness);
            RenderSettings.fogColor = Color.Lerp(RenderSettings.fogColor, fc, dt6());
            RenderSettings.fogDensity = Mathf.Lerp(RenderSettings.fogDensity, Mathf.Lerp(0.0032f, 0.011f, Mathf.Max(cloudiness * 0.6f, rain)), dt6());
            RenderSettings.ambientIntensity = Mathf.Lerp(0.28f, 1.15f, day) * Mathf.Lerp(1f, 0.7f, cloudiness);
        }

        float dt6() => 1f - Mathf.Exp(-Time.deltaTime * 1.5f);   // smooth follow

        void ApplyRain()
        {
            // Weather lives in the sky. The cloud layer must hold at sky altitude instead of riding the
            // diver down past the surface, and underwater the camera should see neither clouds nor rain.
            bool aboveWater = player == null || player.position.y >= skyRefY - 3f;
            if (cloudGO != null && player != null)
            {
                if (cloudGO.activeSelf != aboveWater) cloudGO.SetActive(aboveWater);
                if (aboveWater)
                {
                    float refY = Mathf.Max(player.position.y, skyRefY);                 // hold above sea even when diving
                    cloudGO.transform.position = new Vector3(player.position.x, refY + 240f, player.position.z);
                    var cv = cloudGO.GetComponent<ParticleSystem>().velocityOverLifetime;   // fresh module (survives hot-reload)
                    cv.x = new ParticleSystem.MinMaxCurve(windWorld.x * 2.5f);              // clouds ride the real wind
                    cv.z = new ParticleSystem.MinMaxCurve(windWorld.y * 2.5f);
                }
            }
            if (rainPS == null) return;
            if (player != null)
                rainPS.transform.position = player.position + new Vector3(-windWorld.x * 0.25f, 24f, -windWorld.y * 0.25f);
            var emit = rainPS.emission; emit.rateOverTime = aboveWater ? rain * 4500f : 0f;   // no rain underwater
            var rvel = rainPS.velocityOverLifetime;                            // fresh modules (survive hot-reload)
            rvel.x = new ParticleSystem.MinMaxCurve(windWorld.x * 0.6f);       // rain slants with the wind
            rvel.z = new ParticleSystem.MinMaxCurve(windWorld.y * 0.6f);
        }

        void ApplyLightning(float dt)
        {
            // Strikes during heavier rain; flash brightens the whole sky for a moment.
            if (rain > 0.5f)
            {
                strikeTimer -= dt;
                if (strikeTimer <= 0f) Strike();
            }
            flash = Mathf.MoveTowards(flash, 0f, dt * 5f);   // ~0.2s flash
            boltShow -= dt;
            if (bolt != null) bolt.enabled = boltShow > 0f;

            if (flash > 0.001f)
            {
                RenderSettings.ambientIntensity += flash * 1.7f;
                if (sun != null) sun.intensity += flash * 1.3f;
            }
        }

        public Vector3 LastBolt { get; private set; }
        public void ForceStrike() => Strike();

        void Strike()
        {
            strikeTimer = Random.Range(4f, 14f);
            flash = 1f;
            boltShow = 0.16f;
            if (bolt == null) return;

            Vector3 b = player != null ? player.position : Vector3.zero;
            float bx = b.x + Random.Range(-150f, 150f);
            float bz = b.z + Random.Range(-150f, 150f);

            // ~45% of strikes reach the ground (and may ignite a wooded area).
            float botY = 75f;
            if (sampler != null && Random.value < 0.45f)
            {
                botY = sampler.HeightAt(bx, bz);
                Vector3 gp = new Vector3(bx, botY, bz);
                if (Vegetated(gp)) StartFire(gp, Random.Range(18f, 30f));
            }

            LastBolt = new Vector3(bx, 187f, bz);
            const int n = 11;
            bolt.positionCount = n;
            for (int i = 0; i < n; i++)
            {
                float f = i / (float)(n - 1);
                float jx = (i == 0) ? 0f : Random.Range(-14f, 14f);
                float jz = (i == 0) ? 0f : Random.Range(-14f, 14f);
                bolt.SetPosition(i, new Vector3(bx + jx, Mathf.Lerp(300f, botY, f), bz + jz));
            }
            bolt.enabled = true;
        }

        public bool Vegetated(Vector3 p)
        {
            if (sampler == null) return false;
            var s = sampler.Sample(p.x, p.z);
            if (s.isWater || s.height < 2.5f || s.height > 66f) return false;
            float forest = Mathf.PerlinNoise((p.x + 9000f) / 240f, (p.z - 9000f) / 240f);
            return s.moisture > 0.33f && forest > 0.42f;
        }

        public void StartFire(Vector3 groundPos, float lifeSeconds)
        {
            if (activeFires >= maxFires) return;
            var go = new GameObject("Fire");
            go.transform.position = groundPos + Vector3.up * 0.3f;
            float damp = Mathf.Lerp(1f, 0.45f, rain);   // rain shortens the burn
            go.AddComponent<Fire>().Init(this, lifeSeconds * damp, Random.Range(1, 4));
            activeFires++;
        }

        public bool TrySpreadFrom(Vector3 pos)
        {
            if (activeFires >= maxFires || sampler == null) return false;
            if (rain > 0.6f && Random.value < 0.5f) return false;   // heavy rain dampens spread
            for (int i = 0; i < 4; i++)
            {
                float a = Random.value * 6.28318f, d = Random.Range(4.5f, 9f);
                Vector3 np = pos + new Vector3(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d);
                if (Vegetated(np))
                {
                    np.y = sampler.HeightAt(np.x, np.z);
                    StartFire(np, Random.Range(14f, 24f));
                    return true;
                }
            }
            return false;
        }

        public void OnFireDied() => activeFires = Mathf.Max(0, activeFires - 1);
    }
}
