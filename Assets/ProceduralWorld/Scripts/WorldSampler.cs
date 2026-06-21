using UnityEngine;

namespace ProceduralWorld
{
    /// <summary>
    /// All tunable parameters for world generation. Sampled in world space so that
    /// neighbouring chunks line up seamlessly and the world is deterministic per seed.
    /// </summary>
    [System.Serializable]
    public class WorldSettings
    {
        public int seed = 1337;

        [Header("Chunk")]
        public float chunkSize = 120f;
        [Range(2, 200)] public int resolution = 64;   // quads per chunk side

        [Header("Elevation")]
        public float maxHeight = 150f;       // reference height used for snow/temperature falloff
        public float elevationScale = 7000f; // continent feature size; LARGE forces real ocean basins (not scattered ponds)
        [Range(1, 8)] public int elevationOctaves = 2;
        [Range(0f, 1f)] public float persistence = 0.5f;
        public float lacunarity = 2f;

        [Header("Relief")]
        public float coastHeight = 14f;      // rise from the shoreline inland
        public float hillScale = 190f;       // rolling-hill feature size
        public float hillHeight = 45f;       // how tall the hills get
        public float mountainHeight = 255f;  // extra height in mountain regions
        public float ridgeScale = 68f;       // craggy ridge feature size (smaller = more jagged)
        public float ridgeHeight = 145f;     // height of sharp mountain ridges

        [Header("Sea")]
        [Range(0f, 1f)] public float seaLevel = 0.46f; // continent value below which is water (ocean fraction)
        public float beachHeight = 1.2f;
        public float waterDepthScale = 95f; // how deep sea basins carve below sea level (deep enough to dive)

        [Header("Ocean climate")]
        [Range(0f, 1f)] public float oceanPoleTemp = 0.12f;    // sea-surface temp at the poles (moderated, not air-cold)
        [Range(0f, 1f)] public float oceanEquatorTemp = 0.82f; // sea-surface temp at the equator
        [Range(0f, 1f)] public float deepOceanTemp = 0.10f;    // uniformly cold deep water
        [Range(0.05f, 0.9f)] public float thermoclineDepth = 0.35f; // depth fraction where surface warmth gives way to the cold deep

        [Header("Lakes")]
        public float lakeScale = 520f;   // smoothing scale for the lake water table
        public float lakeSink  = 14f;    // how far the water table sits below the smoothed ground
        public float lakeCarve = 14f;    // max lake depth (deep valleys are capped to this)

        [Header("Biomes")]
        public float biomeScale = 950f;     // temperature / moisture feature size
        public float mountainScale = 820f;  // mountain-range feature size

        [Header("Planet")]
        public float worldSize = 32000f;     // the world wraps (tiles) every this many units, both axes

        [Header("Climate")]
        public float equatorZ = 0f;          // world-Z of the equator
        public float poleDistance = 8000f;   // equator-to-pole distance; climate LOOPS past poles (no edge)
        [Range(0f, 1f)] public float latitudeWeight = 0.8f;  // latitude vs noise share of temperature
        [Range(0f, 1f)] public float altitudeCooling = 0.6f; // how strongly height cools temperature

        [Header("Weather")]
        public float frontScale  = 5000f;    // size of drifting pressure systems (highs/lows)
        public float frontDrift  = 9000f;    // units the fronts drift per game-day (prevailing wind)
        public float windStrength = 34000f;  // wind speed scale from the pressure gradient
        public Vector2 prevailingWind = new Vector2(1f, 0.2f);  // steady wind that casts rain shadows
        public float frontStrength = 2.4f;   // depth of the pressure highs/lows (storminess)
        [Range(0f, 1f)] public float thermalLow = 0.3f;     // warm latitudes run a touch low-pressure
        public float cloudAmount = 2.4f;     // how readily humid lows form cloud
        [Range(0f, 1f)] public float rainThreshold = 0.22f; // wetness needed before it rains
        public float rainAmount = 3.0f;      // how hard it rains past the threshold

        [Header("Vegetation (soil water)")]
        [Range(0f, 1.2f)] public float aridity = 0.55f;         // evaporation strength (up = more desert)
        [Range(0f, 1f)] public float rainShadowStrength = 0.8f; // how dry the lee of mountains gets
        public float equatorRainWidth = 6f;  // tropical rain-belt breadth (lower = wider tropics)
        [Range(0f, 1f)] public float latRainWeight = 0.62f;     // latitude vs noise share of rainfall
        public float soilContrast = 1.4f;    // desert <-> jungle sharpness

        [Header("Surface")]
        public float snowHeight = 66f;   // world-height snow line (lower where cold)
        [Range(0f, 1f)] public float rockSlope = 0.62f;
    }

    /// <summary>Result of sampling the world at a single point.</summary>
    public struct WorldSample
    {
        public float height;       // world-space Y
        public float temperature;  // 0..1
        public float moisture;     // 0..1
        public bool  isWater;
        public float waterDepth;   // 0..1
        public float waterLevel;   // world-Y of the water surface (0 = sea, higher = inland lake)
    }

    /// <summary>Local weather derived from the climate values at a point and time.</summary>
    public struct Weather
    {
        public float temperature, humidity, pressure;  // negative pressure = a low (stormy)
        public float cloud, rain;                       // 0..1
        public Vector2 wind;                            // world-space wind on the xz plane
    }

    /// <summary>
    /// Stateless (per-seed) world function. Everything is derived from world coordinates,
    /// so any chunk can be generated independently and still match its neighbours exactly.
    /// </summary>
    public class WorldSampler
    {
        readonly WorldSettings s;
        readonly int elevSeed, tempSeed, moistSeed, mtnSeed, hillSeed, frontSeed;

        public WorldSettings Settings => s;

        public WorldSampler(WorldSettings settings)
        {
            s = settings;
            var rng = new System.Random(s.seed);
            int Seed() => rng.Next(1, 1000000);
            elevSeed  = Seed();
            tempSeed  = Seed();
            moistSeed = Seed();
            mtnSeed   = Seed();
            hillSeed  = Seed();
            frontSeed = Seed();
        }

        // GLSL-style smoothstep: maps x in [edge0,edge1] to a smooth 0..1.
        // (Unity's Mathf.SmoothStep is a smoothed Lerp, NOT this — don't use it here.)
        static float Smooth01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);
        static int Wrap(int a, int n) { int r = a % n; return r < 0 ? r + n : r; }

        // Gradient at a (wrapped) lattice corner dotted with the offset into the cell.
        static float Grad(int ix, int iz, int seed, float dx, float dz)
        {
            unchecked
            {
                uint h = (uint)ix * 374761393u + (uint)iz * 668265263u + (uint)seed * 1274126177u;
                h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
                float ang = (h & 0xFFFFu) * 9.5873799e-5f;   // (h/65535) * 2π
                return Mathf.Cos(ang) * dx + Mathf.Sin(ang) * dz;
            }
        }

        // Periodic gradient noise tiling seamlessly over an n x n lattice; returns ~[-1,1].
        static float Tiled(float lx, float lz, int n, int seed)
        {
            int xi = Mathf.FloorToInt(lx), zi = Mathf.FloorToInt(lz);
            float xf = lx - xi, zf = lz - zi;
            float u = Fade(xf), v = Fade(zf);
            int x0 = Wrap(xi, n), x1 = Wrap(xi + 1, n);
            int z0 = Wrap(zi, n), z1 = Wrap(zi + 1, n);
            float n00 = Grad(x0, z0, seed, xf, zf);
            float n10 = Grad(x1, z0, seed, xf - 1f, zf);
            float n01 = Grad(x0, z1, seed, xf, zf - 1f);
            float n11 = Grad(x1, z1, seed, xf - 1f, zf - 1f);
            return 1.45f * Mathf.Lerp(Mathf.Lerp(n00, n10, u), Mathf.Lerp(n01, n11, u), v);
        }

        // Fractal Brownian motion that TILES over the world torus (period = worldSize on both axes),
        // so the planet wraps with no seam. Returns roughly -1..1.
        float FBM(float x, float z, float scale, int octaves, int seed)
        {
            int n = Mathf.Max(2, Mathf.RoundToInt(s.worldSize / scale));   // lattice cells across the world
            float amp = 1f, sum = 0f, max = 0f;
            for (int i = 0; i < octaves; i++)
            {
                float lx = x / s.worldSize * n;
                float lz = z / s.worldSize * n;
                sum += Tiled(lx, lz, n, seed + i * 91) * amp;
                max += amp;
                amp *= s.persistence;
                n  *= 2;                                                   // lacunarity 2 keeps the period integer
            }
            return sum / Mathf.Max(max, 0.0001f);
        }

        public WorldSample Sample(float x, float z)
        {
            WorldSample r = default;

            // Perlin clusters around 0.5, so widen the deviation before mapping to 0..1.
            float cont  = Mathf.Clamp01(FBM(x, z, s.elevationScale, s.elevationOctaves, elevSeed) * 1.4f + 0.5f);
            float t     = FBM(x, z, s.biomeScale, 4, tempSeed)  * 0.5f + 0.5f;
            float m     = FBM(x, z, s.biomeScale, 4, moistSeed) * 0.5f + 0.5f;
            // Same widening as the continent so hills/mountains use their full range.
            float mtn   = Mathf.Clamp01(FBM(x, z, s.mountainScale, 4, mtnSeed) * 1.5f + 0.5f); // 0..1
            float hills = Mathf.Clamp01(FBM(x, z, s.hillScale, 4, hillSeed)   * 1.5f + 0.5f);  // 0..1

            if (cont < s.seaLevel)
            {
                r.waterDepth = Mathf.Clamp01((s.seaLevel - cont) / Mathf.Max(s.seaLevel, 0.0001f));
                r.height     = -r.waterDepth * s.waterDepthScale; // carve a real basin below sea level
                r.isWater    = true;
                r.waterLevel = 0f;   // global sea surface
            }
            else
            {
                float land  = (cont - s.seaLevel) / Mathf.Max(1f - s.seaLevel, 0.0001f); // 0..1
                float coast = Smooth01(0f, 0.04f, land); // brief ease-in at the shoreline only

                float baseH = land * s.coastHeight;
                float hillH = hills * s.hillHeight * coast;
                float mtnMask = Mathf.Clamp01((mtn - 0.45f) / 0.55f);
                float mtnH = Mathf.Pow(mtnMask, 1.4f) * s.mountainHeight * coast;

                // Ridged noise carves craggy peaks where the mountain mask is strong.
                float ridged = 1f - Mathf.Abs(FBM(x, z, s.ridgeScale, 5, mtnSeed));
                ridged = Mathf.Pow(Mathf.Clamp01(ridged), 2.2f);
                mtnH += mtnMask * ridged * s.ridgeHeight * coast;

                float h = baseH + hillH + mtnH;

                // Inland lakes: within lake regions, valleys that sit below the local water table
                // fill with water at a flat-ish surface above the gentle base height.
                // Inland lakes: the water table is the *actual* surrounding ground, averaged over a
                // ring (so it genuinely tracks the terrain and is smooth), dropped by lakeSink. Water
                // forms only where the ground dips below that table — i.e. real hollows — so the
                // surrounding land is always at or above the surface. Lakes are contained by
                // construction; no perched water, no walls.
                if (mtnMask < 0.30f && land > 0.12f)
                {
                    // Water table = the surrounding gentle ground (ring-averaged so it tracks the
                    // terrain and is smooth), dropped by lakeSink — but never above the LOWEST nearby
                    // ground, so the surface can't perch above a low side. Lakes therefore sit in real
                    // hollows, contained, draining no higher than their lowest rim.
                    float R = s.lakeScale * 0.13f;
                    float avg = 0f;
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * 0.7853982f;
                        avg += LandLow(x + Mathf.Cos(a) * R, z + Mathf.Sin(a) * R);
                    }
                    // Water table tracks the smoothed surrounding ground, dropped by lakeSink. Lakes
                    // sit in real hollows; a downhill outflow edge may have a small lip (true flood-fill
                    // containment isn't feasible per-cell), which reads as a natural lake outlet.
                    float table = avg / 8f - s.lakeSink;
                    r.waterLevel = table;   // surface height for the mesh, set on shore cells too so the
                                            // water surface is continuous (one level *per vertex*)
                    if (h < table - 0.3f)
                    {
                        float bed = Mathf.Max(Mathf.Clamp(h, table - s.lakeCarve, table - 0.3f), 1.5f);
                        r.isWater    = true;
                        r.height     = bed;
                        r.waterDepth = Mathf.Clamp01((table - bed) / 14f);
                    }
                }
                if (!r.isWater) r.height = h;
            }

            // Player terraforming (dig/raise) on top of the procedural height.
            r.height += TerrainEdits.Delta(x, z);

            // Temperature is driven mostly by LATITUDE: warm at the equator, cold at the poles, and
            // periodic (|cos|) so it loops past the poles instead of ending. Altitude cools on top, and
            // a little noise keeps it from being perfectly banded.
            float warmth   = Mathf.Abs(Mathf.Cos((z - s.equatorZ) / Mathf.Max(s.poleDistance, 1f) * 1.5707963f));
            float baseTemp = Mathf.Lerp(t, warmth, s.latitudeWeight);
            r.temperature  = Mathf.Clamp01(baseTemp - r.height / Mathf.Max(s.maxHeight, 1f) * s.altitudeCooling);
            // Moisture is now SOIL WATER: climate rainfall (latitude belts + rain shadow + noise) minus
            // heat-driven evaporation. This drives the biomes and tree scatter. (Water cells: irrelevant.)
            r.moisture     = r.isWater ? m : SoilWater(x, z, r.temperature, m, r.height);
            return r;
        }

        // Gentle ground height (coast + hills, no mountains or lake carving). Averaged over a ring to
        // build a smooth, terrain-tracking water table for inland lakes.
        float LandLow(float x, float z)
        {
            float cont = Mathf.Clamp01(FBM(x, z, s.elevationScale, s.elevationOctaves, elevSeed) * 1.4f + 0.5f);
            if (cont < s.seaLevel) return 0f;
            float land  = (cont - s.seaLevel) / Mathf.Max(1f - s.seaLevel, 0.0001f);
            float coast = Smooth01(0f, 0.04f, land);
            float baseH = land * s.coastHeight;
            float hills = Mathf.Clamp01(FBM(x, z, s.hillScale, 4, hillSeed) * 1.5f + 0.5f);
            return baseH + hills * s.hillHeight * coast;
        }

        // Full land height (coast + hills + mountains, no lakes) WITHOUT recursing through Sample —
        // used to look upwind for rain-shadow barriers when computing soil water.
        float LandHeight(float x, float z)
        {
            float cont = Mathf.Clamp01(FBM(x, z, s.elevationScale, s.elevationOctaves, elevSeed) * 1.4f + 0.5f);
            if (cont < s.seaLevel) return 0f;
            float land  = (cont - s.seaLevel) / Mathf.Max(1f - s.seaLevel, 0.0001f);
            float coast = Smooth01(0f, 0.04f, land);
            float baseH = land * s.coastHeight;
            float hillH = Mathf.Clamp01(FBM(x, z, s.hillScale, 4, hillSeed) * 1.5f + 0.5f) * s.hillHeight * coast;
            float mtn   = Mathf.Clamp01(FBM(x, z, s.mountainScale, 4, mtnSeed) * 1.5f + 0.5f);
            float mtnMask = Mathf.Clamp01((mtn - 0.45f) / 0.55f);
            float ridged = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(FBM(x, z, s.ridgeScale, 5, mtnSeed))), 2.2f);
            float mtnH = Mathf.Pow(mtnMask, 1.4f) * s.mountainHeight * coast + mtnMask * ridged * s.ridgeHeight * coast;
            return baseH + hillH + mtnH;
        }

        // Soil water that vegetation reads. Climate rainfall = latitude belts (wet equator + mid-latitudes,
        // dry subtropics + poles) blended with local noise, dried by the upwind rain shadow; then heat-driven
        // evaporation is subtracted (hot ground loses water), leaving a 0..1 soil-water budget.
        float SoilWater(float x, float z, float temp, float mNoise, float localH)
        {
            float latA = Mathf.Abs(z - s.equatorZ) / Mathf.Max(s.poleDistance, 1f) * 1.5707963f;   // 0 eq .. ~π/2 pole
            float eq  = Mathf.Exp(-latA * latA * s.equatorRainWidth);       // ITCZ rain belt at the equator
            float mid = Mathf.Exp(-(latA - 1.0f) * (latA - 1.0f) * 4f) * 0.6f;  // mid-latitude storm belt
            float latRain = Mathf.Clamp01(eq + mid + 0.12f);               // dry subtropics (~30°) + poles between

            Vector2 w = s.prevailingWind.sqrMagnitude > 0.0001f ? s.prevailingWind.normalized : new Vector2(1f, 0f);
            float up = Mathf.Max(LandHeight(x - w.x * 700f, z - w.y * 700f), LandHeight(x - w.x * 1400f, z - w.y * 1400f));
            float shadow = Mathf.Clamp01((up - localH) / 200f);            // dry leeward of an upwind barrier

            float precip = Mathf.Clamp01((latRain * s.latRainWeight + mNoise * (1f - s.latRainWeight)) * (1f - shadow * s.rainShadowStrength));
            float evap   = temp * s.aridity;                               // hot climates lose more
            float soil   = precip - evap + 0.24f;                          // + soil retention buffer
            return Mathf.Clamp01((soil - 0.45f) * s.soilContrast + 0.45f); // stretch contrast (clearer deserts/jungles)
        }

        public float HeightAt(float x, float z) => Sample(x, z).height;

        // ---------- ocean temperature ----------
        // Sea-surface temperature is latitude-driven like the air, but MODERATED (water's thermal inertia
        // gives milder extremes than the air swings). Below the thermocline the deep is uniformly cold.
        public float SeaSurfaceTemp(float x, float z)
        {
            float warmth = Mathf.Abs(Mathf.Cos((z - s.equatorZ) / Mathf.Max(s.poleDistance, 1f) * 1.5707963f));
            return Mathf.Lerp(s.oceanPoleTemp, s.oceanEquatorTemp, warmth);
        }

        // depthFrac: 0 = surface, 1 = deepest. The warm surface gives way to the cold deep across the thermocline.
        public float OceanTempAt(float x, float z, float depthFrac)
        {
            float sst = SeaSurfaceTemp(x, z);
            float w = Mathf.Max(s.thermoclineDepth * 0.5f, 0.02f);
            float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(s.thermoclineDepth - w, s.thermoclineDepth + w, depthFrac));
            return Mathf.Lerp(sst, s.deepOceanTemp, blend);
        }

        // ---------- climate / weather ----------
        // Emergent weather: humidity (moisture + evaporation off water) and a drifting pressure field
        // (fronts that move with time, plus a thermal low over warm latitudes) combine into clouds,
        // rain and wind. Cheap enough to query per-frame at the player.

        float Humidity(float x, float z, in WorldSample sm)
        {
            if (sm.isWater) return 0.92f;
            float coast = 0f;
            for (int i = 0; i < 6; i++)
            {
                float a = i * 1.0471976f;
                if (Sample(x + Mathf.Cos(a) * 90f, z + Mathf.Sin(a) * 90f).isWater) coast += 1f / 6f;
            }
            // Soil water already bakes in the latitude rainfall + rain shadow; air humidity adds the
            // moisture coming off any nearby open water.
            return Mathf.Clamp01(sm.moisture * 0.85f + coast * 0.5f);
        }

        float Pressure(float x, float z, float temp, float timeDays)
        {
            float drift  = timeDays * s.frontDrift;                            // fronts march downwind over time
            float fronts = FBM(x - drift, z, s.frontScale, 3, frontSeed) * s.frontStrength; // depth of highs/lows
            float thermal = -(temp - 0.5f) * s.thermalLow;                     // warm latitudes run a touch low
            return fronts + thermal;                                           // negative = low (stormy)
        }

        Vector2 Wind(float x, float z, float timeDays)
        {
            const float e = 60f;
            float drift = timeDays * s.frontDrift;
            float pxm = FBM(x - e - drift, z, s.frontScale, 3, frontSeed);
            float pxp = FBM(x + e - drift, z, s.frontScale, 3, frontSeed);
            float pzm = FBM(x - drift, z - e, s.frontScale, 3, frontSeed);
            float pzp = FBM(x - drift, z + e, s.frontScale, 3, frontSeed);
            // wind blows from high to low pressure (-gradient), rotated slightly for a swirling feel
            Vector2 g = new Vector2(pxp - pxm, pzp - pzm) / (2f * e);
            Vector2 w = new Vector2(-g.x, -g.y) * s.windStrength;
            return new Vector2(w.x - w.y * 0.3f, w.y + w.x * 0.3f);
        }

        /// <summary>Local weather at a point and game-time (days), derived from the climate values.</summary>
        public Weather WeatherAt(float x, float z, float timeDays)
        {
            var sm = Sample(x, z);
            Vector2 wind = Wind(x, z, timeDays);
            float humidity = Humidity(x, z, sm);
            float pressure = Pressure(x, z, sm.temperature, timeDays);
            float lowP = Mathf.Clamp01(-pressure * 1.2f);   // 0 high-pressure .. 1 deep low
            float wet  = lowP * humidity;
            Weather w;
            w.temperature = sm.temperature;
            w.humidity = humidity;
            w.pressure = pressure;
            w.cloud = Mathf.Clamp01(wet * s.cloudAmount);
            w.rain  = Mathf.Clamp01((wet - s.rainThreshold) * s.rainAmount);
            w.wind  = wind;
            return w;
        }

        public float SlopeAt(float x, float z)
        {
            const float e = 2f;
            float hl = HeightAt(x - e, z), hr = HeightAt(x + e, z);
            float hd = HeightAt(x, z - e), hu = HeightAt(x, z + e);
            Vector3 n = new Vector3(hl - hr, 2f * e, hd - hu).normalized;
            return 1f - n.y; // 0 flat, 1 vertical
        }

        /// <summary>Surface normal of the height field — used to seat rocks flush on slopes.</summary>
        public Vector3 NormalAt(float x, float z)
        {
            const float e = 2f;
            float hl = HeightAt(x - e, z), hr = HeightAt(x + e, z);
            float hd = HeightAt(x, z - e), hu = HeightAt(x, z + e);
            return new Vector3(hl - hr, 2f * e, hd - hu).normalized;
        }

        // ---------- one ground API ----------
        // Everything that needs to touch the ground (player floor, animals, scattered props,
        // placed buildings) should go through these instead of re-deriving heights itself.

        /// <summary>Canonical ground query: the world-space surface point and normal at (x,z).</summary>
        public void GroundAt(float x, float z, out Vector3 point, out Vector3 normal)
        {
            float h = HeightAt(x, z);
            point = new Vector3(x, h, z);
            normal = NormalAt(x, z);
        }

        /// <summary>
        /// Seat an instantiated object so its lowest rendered point rests on the ground at its x/z.
        /// Optionally tilt it to lie flush with the slope (rocks) — leave off for upright things
        /// (trees, animals, buildings).
        /// </summary>
        public void SeatOnGround(Transform t, bool alignToSlope = false)
        {
            GroundAt(t.position.x, t.position.z, out var p, out var n);
            if (alignToSlope)
                t.rotation = Quaternion.FromToRotation(Vector3.up, n) * Quaternion.Euler(0f, t.eulerAngles.y, 0f);
            t.position = new Vector3(t.position.x, p.y, t.position.z);
            var rends = t.GetComponentsInChildren<Renderer>();
            if (rends.Length == 0) return;
            Bounds b = rends[0].bounds;
            for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
            t.position += new Vector3(0f, p.y - b.min.y, 0f);
        }

        /// <summary>
        /// Spiral outward from <paramref name="from"/> until a pleasant patch of land is found
        /// (above water, not too high), so the player never starts marooned in open ocean.
        /// </summary>
        public Vector3 FindLandSpawn(Vector2 from)
        {
            const float step = 24f;
            for (int ring = 0; ring < 300; ring++)
            {
                float rad = ring * step;
                int count = Mathf.Max(1, ring * 6);
                for (int i = 0; i < count; i++)
                {
                    float ang = i / (float)count * Mathf.PI * 2f;
                    float x = from.x + Mathf.Cos(ang) * rad;
                    float z = from.y + Mathf.Sin(ang) * rad;
                    WorldSample p = Sample(x, z);
                    if (!p.isWater && p.height > 20f && p.height < 55f)
                        return new Vector3(x, p.height + 2f, z);
                }
            }
            return new Vector3(from.x, HeightAt(from.x, from.y) + 3f, from.y);
        }

        // ---------- biome palette ----------
        static readonly Color Tundra       = new Color(0.52f, 0.51f, 0.44f);
        static readonly Color Taiga        = new Color(0.26f, 0.36f, 0.24f);
        static readonly Color Plains       = new Color(0.46f, 0.54f, 0.26f);
        static readonly Color Grass        = new Color(0.33f, 0.50f, 0.22f);
        static readonly Color Forest       = new Color(0.20f, 0.38f, 0.18f);
        static readonly Color Desert       = new Color(0.74f, 0.66f, 0.42f);
        static readonly Color Savanna      = new Color(0.58f, 0.55f, 0.28f);
        static readonly Color Jungle       = new Color(0.16f, 0.36f, 0.16f);
        static readonly Color Sand         = new Color(0.70f, 0.64f, 0.46f);
        static readonly Color Rock         = new Color(0.38f, 0.36f, 0.34f);
        static readonly Color Snow         = new Color(0.83f, 0.85f, 0.88f);
        static readonly Color WaterDeep    = new Color(0.04f, 0.13f, 0.28f);
        static readonly Color WaterShallow = new Color(0.10f, 0.34f, 0.46f);

        // Whittaker-style lookup: temperature (cold->hot) x moisture (dry->wet).
        static Color Biome(float t, float m)
        {
            if (t < 0.33f)
                return m < 0.45f ? Tundra : Taiga;
            if (t < 0.66f)
            {
                if (m < 0.33f) return Plains;
                if (m < 0.66f) return Grass;
                return Forest;
            }
            if (m < 0.33f) return Desert;
            if (m < 0.60f) return Savanna;
            return Jungle;
        }

        public Color ColorAt(in WorldSample p, Vector3 normal)
        {
            if (p.isWater)
            {
                // Sandy/muddy lakebed (a real water surface is rendered separately above it).
                Color bed = Color.Lerp(Sand, new Color(0.26f, 0.28f, 0.22f), p.waterDepth);
                bed.a = 0f;
                return bed;
            }

            Color col = Biome(p.temperature, p.moisture);

            // Sandy beaches just above the waterline.
            if (p.height < s.beachHeight)
            {
                float bf = Mathf.InverseLerp(s.beachHeight, 0f, p.height);
                col = Color.Lerp(col, Sand, bf);
            }

            // Exposed rock on steep slopes.
            float slope = 1f - Mathf.Clamp01(normal.y);
            float rockF = Smooth01(s.rockSlope - 0.08f, s.rockSlope + 0.08f, slope);
            col = Color.Lerp(col, Rock, rockF);

            // Snow at altitude, descending lower where it is cold.
            float snowStart = s.snowHeight * Mathf.Lerp(1.2f, 0.6f, 1f - p.temperature);
            float snowF = Smooth01(snowStart, snowStart + 8f, p.height) * (1f - rockF * 0.5f);
            col = Color.Lerp(col, Snow, snowF);

            col.a = 0f;              // land
            return col;
        }
    }
}
