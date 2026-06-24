using UnityEngine;

namespace ProceduralWorld
{
    // The PLANT kingdom: photosynthetic producers as evolvable STRAINS on an N x N x B grid (B depth bands per
    // column). Each cell-band carries a plant trait-vector (light, structure, tough, toxic, growth, disperse).
    // Growth = sun (latitude x season x diel) x depth-attenuated light x traits, minus defense/structure costs.
    // Strains mutate and spread to the locally FITTEST neighbour -- fitness measured by SATURATION (biomass /
    // local capacity), which reflects grazing (grazed cells lose saturation -> defended strains win there) AND
    // depth (a light-adapted strain fills a dim band -> wins deep). So divergent lineages persist -> a plant
    // radiation. Senescence (the ungrazed surplus) is reported per cell-band as the marine-snow source.
    //
    // Perf guardrails (see 2026-06-22 optimization audit): FLAT eff[] (no jagged), ONE growth-eval per cell-band,
    // a saturation scratch read by a CLOSURE-FREE spread loop, and only ONE trait mutated per cell-band per tick.
    // The whole field is throttled by OceanColony.fieldTickEvery (Tick is NOT called every FixedUpdate).
    public class PlanktonField
    {
        public const int P_Light = 0, P_Structure = 1, P_Tough = 2, P_Toxic = 3, P_Growth = 4, P_Disperse = 5, P_Count = 6;

        readonly int n, b;
        readonly float worldSize, cell, seaY;
        readonly float[] biomass;      // [cell*b + band]
        readonly float[] eff;          // FLAT: [(cell*b + band)*P_Count + k]
        readonly float[] sat;          // scratch: saturation (biomass/cap) per cell-band, for niche-local spread
        readonly float[] baseCap, warmRow, seasonW, hemiSign;   // per-cell (n*n)
        readonly bool[] ocean;          // per-cell: is this the sea? (plankton is marine -- land cells stay empty + skipped)
        int oceanCells;                 // count of sea cells (for honest averages over the ocean only)
        readonly float[] bandDepthArr, bandLightArr;            // per-band
        public readonly float[] Loss;  // per cell-band senescence this tick -> marine snow
        readonly System.Random rng;

        public float baseGrowth = 0.4f, seedRate = 0.08f, lightK = 28f, mortality = 0.03f, photicDepth = 80f;   // lightK steeper (45->28) + photic zone pulled up to 80m (matches creature lightDepth) so the deep goes properly dark + plankton-free
        public float lightGain = 1.2f, defenseCost = 0.4f, structureCost = 0.25f, growthGain = 0.8f;
        public float seasonAmp = 0.6f, dielFloor = 0.85f;
        public float mut = 0.04f, disperseSpread = 0.06f;

        float seasonFac, diel = 1f;

        public int Bands => b;
        public int Cells => n * n;
        public float BandDepth(int band) => bandDepthArr[Mathf.Clamp(band, 0, b - 1)];
        public Vector2 CellCenter(int cellIdx) { int ix = cellIdx % n, iz = cellIdx / n; return new Vector2((ix + 0.5f) * cell, (iz + 0.5f) * cell); }
        public bool IsOcean(int cell) => cell >= 0 && cell < ocean.Length && ocean[cell];

        public PlanktonField(float worldSize, int n, int seed, float capScale, float equatorZ, float poleDistance, int bands, float seaY, WorldSampler sampler)
        {
            this.worldSize = worldSize; this.n = Mathf.Max(8, n); this.b = Mathf.Max(1, bands);
            this.seaY = seaY; cell = worldSize / this.n;
            rng = new System.Random(seed);
            int cells = this.n * this.n, cb = cells * this.b;
            biomass = new float[cb]; Loss = new float[cb]; sat = new float[cb];
            eff = new float[cb * P_Count];
            baseCap = new float[cells]; warmRow = new float[cells]; seasonW = new float[cells]; hemiSign = new float[cells];
            ocean = new bool[cells];
            bandDepthArr = new float[this.b]; bandLightArr = new float[this.b];
            for (int band = 0; band < this.b; band++)
            {
                bandDepthArr[band] = (band + 0.5f) / this.b * photicDepth;       // bands span 0..photicDepth (80m); below that is the dark, plankton-free deep for the chemo/detritus guilds
                bandLightArr[band] = Mathf.Exp(-bandDepthArr[band] / Mathf.Max(lightK, 1f));   // Beer-Lambert falloff
            }
            float ox = (float)rng.NextDouble() * 1000f, oz = (float)rng.NextDouble() * 1000f;
            const float halfPi = 1.5707963f; float pd = Mathf.Max(poleDistance, 1f);
            for (int z = 0; z < this.n; z++)
            {
                float wz = (z + 0.5f) * cell;
                float latA = (wz - equatorZ) / pd * halfPi;
                float warm = Mathf.Abs(Mathf.Cos(latA)), sw = Mathf.Abs(Mathf.Sin(latA)), hs = Mathf.Sign(wz - equatorZ);
                for (int x = 0; x < this.n; x++)
                {
                    int ci = z * this.n + x;
                    float wx = (x + 0.5f) * cell;
                    var sm = sampler.Sample(wx, wz); ocean[ci] = sm.isWater && sm.waterLevel < 2f;   // plankton only lives in the sea
                    if (ocean[ci]) oceanCells++;
                    float bloom = Mathf.PerlinNoise(ox + x * 0.05f, oz + z * 0.05f);
                    baseCap[ci] = Mathf.Lerp(0.2f, 1f, bloom) * capScale * warm;
                    warmRow[ci] = warm; seasonW[ci] = sw; hemiSign[ci] = hs;
                    for (int band = 0; band < this.b; band++)
                    {
                        int i = ci * this.b + band;
                        InitStrain(i);
                        biomass[i] = ocean[ci] ? baseCap[ci] * 0.4f * bandLightArr[band] : 0f;
                    }
                }
            }
        }

        void InitStrain(int i)
        {
            int o = i * P_Count;
            eff[o + P_Light] = 0.4f + 0.4f * (float)rng.NextDouble();
            eff[o + P_Growth] = 0.4f + 0.4f * (float)rng.NextDouble();
            eff[o + P_Structure] = 0.1f * (float)rng.NextDouble();
            eff[o + P_Tough] = 0.04f + 0.04f * (float)rng.NextDouble();
            eff[o + P_Toxic] = 0.04f + 0.04f * (float)rng.NextDouble();
            eff[o + P_Disperse] = 0.2f + 0.3f * (float)rng.NextDouble();
        }

        public void SetSun(float season, float dielDaylight)
        {
            seasonFac = Mathf.Sin(season * 6.2831853f);
            diel = Mathf.Clamp01(dielDaylight);
        }

        int CellOfXZ(float x, float z) => GridMath.CellOf(x, z, worldSize, cell, n);
        public int CellOf(float x, float z) => CellOfXZ(x, z);
        public int BandOf(float depthMeters)
        {
            float t = Mathf.Clamp01(depthMeters / photicDepth);   // same photic span as bandDepthArr -> band assignment + lookup stay consistent
            return Mathf.Clamp(Mathf.FloorToInt(t * b), 0, b - 1);
        }
        int Idx(float x, float z, int band) => CellOfXZ(x, z) * b + Mathf.Clamp(band, 0, b - 1);

        public int Rows => n;
        public void Tick(float dt) => TickRows(0, n, dt);

        // Update only rows [z0,z1) so OceanColony can amortize the full-grid update across frames (no periodic spike).
        public void TickRows(int z0, int z1, float dt)
        {
            z0 = Mathf.Clamp(z0, 0, n); z1 = Mathf.Clamp(z1, 0, n);
            float dielF = Mathf.Lerp(dielFloor, 1f, diel);
            // pass 1: growth + senescence + saturation scratch + one-trait mutation (one growth-eval per cell-band)
            for (int ci = z0 * n; ci < z1 * n; ci++)
            {
                if (!ocean[ci]) continue;   // land: no plankton (skipped -> also saves CPU)
                float seasonMul = Mathf.Clamp(1f + seasonW[ci] * seasonAmp * seasonFac * hemiSign[ci], 0.1f, 1.6f);
                float env0 = warmRow[ci] * seasonMul * dielF;
                for (int band = 0; band < b; band++)
                {
                    int i = ci * b + band, o = i * P_Count;
                    float light = env0 * bandLightArr[band];
                    float photo = light * (1f + lightGain * eff[o + P_Light]);
                    float costs = 1f - defenseCost * (eff[o + P_Tough] + eff[o + P_Toxic]) - structureCost * eff[o + P_Structure];
                    float g = baseGrowth * (1f + growthGain * eff[o + P_Growth]) * photo * Mathf.Max(0.05f, costs);
                    float capB = Mathf.Max(1e-3f, baseCap[ci] * bandLightArr[band] + 0.05f * baseCap[ci]);
                    float d = biomass[i];
                    float grow = g * d * (1f - d / capB) * dt + seedRate * capB * dt;
                    float senesce = mortality * d * (d / capB) * dt;
                    d += grow - senesce;
                    Loss[i] = senesce + Mathf.Max(0f, -grow);
                    biomass[i] = Mathf.Clamp(d, 0f, capB);
                    sat[i] = biomass[i] / capB;
                    int k = rng.Next(P_Count);
                    eff[o + k] = Mathf.Clamp01(eff[o + k] + (float)(rng.NextDouble() - 0.5) * mut);
                }
            }
            // pass 2: niche-local spread by SATURATION (closure-free, reads the sat scratch)
            for (int z = z0; z < z1; z++)
                for (int x = 0; x < n; x++)
                {
                    int ci = z * n + x;
                    if (!ocean[ci]) continue;
                    for (int band = 0; band < b; band++)
                    {
                        int i = ci * b + band;
                        int best = i; float bestv = sat[i];
                        int e1 = (z * n + (x + 1) % n) * b + band; if (sat[e1] > bestv) { bestv = sat[e1]; best = e1; }
                        int e2 = (z * n + (x - 1 + n) % n) * b + band; if (sat[e2] > bestv) { bestv = sat[e2]; best = e2; }
                        int e3 = (((z + 1) % n) * n + x) * b + band; if (sat[e3] > bestv) { bestv = sat[e3]; best = e3; }
                        int e4 = (((z - 1 + n) % n) * n + x) * b + band; if (sat[e4] > bestv) { bestv = sat[e4]; best = e4; }
                        if (band + 1 < b) { int e5 = ci * b + (band + 1); if (sat[e5] > bestv) { bestv = sat[e5]; best = e5; } }
                        if (band - 1 >= 0) { int e6 = ci * b + (band - 1); if (sat[e6] > bestv) { bestv = sat[e6]; best = e6; } }
                        if (best != i)
                        {
                            int od = i * P_Count, os = best * P_Count;
                            float rate = disperseSpread * eff[os + P_Disperse] * dt;
                            for (int kk = 0; kk < P_Count; kk++) eff[od + kk] += (eff[os + kk] - eff[od + kk]) * rate;
                        }
                    }
                }
        }

        // --- band-aware queries (grazers read/deplete the band nearest their depth) ---
        public float DensityAt(float x, float z, int band) => biomass[Idx(x, z, band)];
        public float CapAt(float x, float z, int band) { int ci = CellOfXZ(x, z); return Mathf.Max(1e-3f, baseCap[ci] * bandLightArr[Mathf.Clamp(band, 0, b - 1)]); }

        // The real per-tick regrowth flux at a cell-band (the same g·d·(1−d/capB) computed in TickRows,
        // exposed so grazers can split FLUX, not standing stock). Sun-state via SetSun. Pure read -- no mutation.
        public float GrowthAt(float x, float z, int band)
        {
            int ci = CellOfXZ(x, z); if (!ocean[ci]) return 0f;
            band = Mathf.Clamp(band, 0, b - 1);
            float dielF = Mathf.Lerp(dielFloor, 1f, diel);
            float seasonMul = Mathf.Clamp(1f + seasonW[ci] * seasonAmp * seasonFac * hemiSign[ci], 0.1f, 1.6f);
            float env0 = warmRow[ci] * seasonMul * dielF;
            int i = ci * b + band, o = i * P_Count;
            float light = env0 * bandLightArr[band];
            float photo = light * (1f + lightGain * eff[o + P_Light]);
            float costs = 1f - defenseCost * (eff[o + P_Tough] + eff[o + P_Toxic]) - structureCost * eff[o + P_Structure];
            float g = baseGrowth * (1f + growthGain * eff[o + P_Growth]) * photo * Mathf.Max(0.05f, costs);
            float capB = Mathf.Max(1e-3f, baseCap[ci] * bandLightArr[band] + 0.05f * baseCap[ci]);
            float d = biomass[i];
            return Mathf.Max(0f, g * d * (1f - d / capB));   // seedRate term omitted (recruitment, not grazeable flux)
        }
        public float ToughAt(float x, float z, int band) => eff[Idx(x, z, band) * P_Count + P_Tough];
        public float ToxicAt(float x, float z, int band) => eff[Idx(x, z, band) * P_Count + P_Toxic];
        public void Deplete(float x, float z, int band, float amount) { if (float.IsNaN(amount) || float.IsInfinity(amount) || amount <= 0f) return; int i = Idx(x, z, band); biomass[i] = Mathf.Max(0f, biomass[i] - amount); }   // guard: a degenerate grazer must not poison the shared field with NaN/Inf

        // for naming / census (called sparsely)
        public float[] StrainEffCopy(int cell, int band)
        {
            int o = (cell * b + Mathf.Clamp(band, 0, b - 1)) * P_Count;
            var a = new float[P_Count];
            for (int k = 0; k < P_Count; k++) a[k] = eff[o + k];
            return a;
        }

        // Sum of standing biomass in all bands of one column (cell index ci). Used by OceanColony to
        // build the per-column plankton standing signal for the marine-snow EMA supply (Task 6).
        public float ColumnBiomass(int ci)
        {
            float s = 0f; int base0 = ci * b;
            for (int band = 0; band < b; band++) s += biomass[base0 + band];
            return s;
        }

        public float AverageDensity() { float s = 0f; for (int i = 0; i < biomass.Length; i++) s += biomass[i]; return s / Mathf.Max(1, oceanCells * b); }   // average over the SEA only (land cells are empty)
        public float AverageTough() { float s = 0f, w = 0f; for (int i = 0; i < biomass.Length; i++) { s += eff[i * P_Count + P_Tough] * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }
        public float AverageToxic() { float s = 0f, w = 0f; for (int i = 0; i < biomass.Length; i++) { s += eff[i * P_Count + P_Toxic] * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }
        public float AverageLight() { float s = 0f, w = 0f; for (int i = 0; i < biomass.Length; i++) { s += eff[i * P_Count + P_Light] * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }

        // Mirroring AverageTough/AverageLight: biomass-weighted averages for the remaining trait columns.
        public float AverageStructure() { float s = 0f, w = 0f; for (int i = 0; i < biomass.Length; i++) { s += eff[i * P_Count + P_Structure] * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }
        public float AverageGrowth()    { float s = 0f, w = 0f; for (int i = 0; i < biomass.Length; i++) { s += eff[i * P_Count + P_Growth]    * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }
        public float AverageDisperse()  { float s = 0f, w = 0f; for (int i = 0; i < biomass.Length; i++) { s += eff[i * P_Count + P_Disperse]  * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }

        // --- analytics: per-band aggregates (design §5 PlanktonField, §11 H6) ---
        // BandStats carries a biomass-weighted summary for one depth band (ocean cells only, sparse sample).
        public struct BandStats
        {
            public int    band;
            public float  depth, biomass, frac, light, structure, tough, toxic, growth;
            public string dominant;
            public float[] domEff;
        }

        // Depth-derived band name: forward-compatible (doesn't hardcode band count).
        // <40m = surface, <90m = mid, else = deep. Negative depth = land (forward-compat label).
        public string BandName(int band)
        {
            float depth = BandDepth(band);
            if (depth < 0f)  return "land";
            if (depth < 40f) return "surface";
            if (depth < 90f) return "mid";
            return "deep";
        }

        // Ocean-masked, biomass-weighted per-band stats. Sparse: step = cells/512 (matches PlantCensus precedent).
        // Returns one BandStats per band (length == Bands). Cheap enough to call once per 0.5s scan.
        public BandStats[] PerBand()
        {
            int cells = n * n;
            int step = Mathf.Max(1, cells / 512);
            var result = new BandStats[b];
            // per-band accumulators
            float[] sumB      = new float[b];
            float[] sumLight  = new float[b];
            float[] sumStruct = new float[b];
            float[] sumTough  = new float[b];
            float[] sumToxic  = new float[b];
            float[] sumGrowth = new float[b];
            // for dominant strain: track best biomass per band + its eff copy
            float[] domBest   = new float[b];
            int[]   domCell   = new int[b];
            for (int k = 0; k < b; k++) { domCell[k] = -1; domBest[k] = -1f; }

            for (int ci = 0; ci < cells; ci += step)
            {
                if (!ocean[ci]) continue;
                for (int band = 0; band < b; band++)
                {
                    int i = ci * b + band;
                    float bm = biomass[i];
                    int o = i * P_Count;
                    sumB[band]      += bm;
                    sumLight[band]  += eff[o + P_Light]     * bm;
                    sumStruct[band] += eff[o + P_Structure] * bm;
                    sumTough[band]  += eff[o + P_Tough]     * bm;
                    sumToxic[band]  += eff[o + P_Toxic]     * bm;
                    sumGrowth[band] += eff[o + P_Growth]    * bm;
                    if (bm > domBest[band]) { domBest[band] = bm; domCell[band] = ci; }
                }
            }

            float totalBiomass = 0f;
            for (int band = 0; band < b; band++) totalBiomass += sumB[band];

            for (int band = 0; band < b; band++)
            {
                float w = sumB[band];
                var bs = new BandStats
                {
                    band      = band,
                    depth     = BandDepth(band),
                    biomass   = w,
                    frac      = totalBiomass > 1e-6f ? w / totalBiomass : 0f,
                    light     = bandLightArr[band],   // realized DEPTH-light (Beer-Lambert falloff) at this band -- the actual light RESOURCE limiting growth here, not the P_Light harvesting trait (which lives in the trait trend)
                    structure = w > 1e-6f ? sumStruct[band] / w : 0f,
                    tough     = w > 1e-6f ? sumTough[band]  / w : 0f,
                    toxic     = w > 1e-6f ? sumToxic[band]  / w : 0f,
                    growth    = w > 1e-6f ? sumGrowth[band] / w : 0f,
                };
                // dominant strain: eff copy from the heaviest sampled cell in this band
                if (domCell[band] >= 0)
                {
                    int dc = domCell[band];
                    int di = dc * b + band, dBase = di * P_Count;
                    bs.domEff = new float[P_Count];
                    for (int k = 0; k < P_Count; k++) bs.domEff[k] = eff[dBase + k];
                }
                result[band] = bs;
            }
            return result;
        }
    }
}
