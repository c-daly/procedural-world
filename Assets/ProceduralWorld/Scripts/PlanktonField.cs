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
        // Metabolism alleles APPENDED at the tail (P_Chemo, P_Hetero) so the existing indices are untouched and
        // every P_Count-symbolic loop (mutation rng.Next(P_Count), disperse kk<P_Count, StrainEffCopy, PerBand)
        // auto-covers the new alleles with no extra code. The deep terms stay inert until chemGain/heteroGain>0.
        public const int P_Light = 0, P_Structure = 1, P_Tough = 2, P_Toxic = 3, P_Growth = 4, P_Disperse = 5, P_Chemo = 6, P_Hetero = 7, P_Count = 8;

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

        // --- evolvable deep-production dials (ALL default behavior-neutral: deep production OFF) ---
        // chemGain/heteroGain/metMaintCost = 0 -> the chemo/hetero income terms and the maintenance penalty
        // vanish, so growth collapses to today's photic-only formula (byte-identical). chemFloor/chemMaxFrac
        // shape the per-band chemo RESOURCE (a depth constant, never biomass-derived). snowRef normalizes the
        // organic read. fieldDepth extends the band column below the photic zone for the deep bands.
        public float chemGain = 0f, heteroGain = 0f, metMaintCost = 0f;   // deep production OFF by default
        public float chemFloor = 0.04f, chemMaxFrac = 0.30f, snowRef = 2f, fieldDepth = 320f;
        public int photicBands = 3, deepBands = 2;

        float seasonFac, diel = 1f;
        readonly float[] chemFracArr;        // per-band chemo resource fraction (constant; precomputed in ctor)
        float[] snowColumn;                  // READ-ONLY marine-snow per-column reference (set via SetSnowColumn); never depleted here

        public int Bands => b;
        public int Cells => n * n;
        public float BandDepth(int band) => bandDepthArr[Mathf.Clamp(band, 0, b - 1)];
        public Vector2 CellCenter(int cellIdx) { int ix = cellIdx % n, iz = cellIdx / n; return new Vector2((ix + 0.5f) * cell, (iz + 0.5f) * cell); }
        public bool IsOcean(int cell) => cell >= 0 && cell < ocean.Length && ocean[cell];

        public PlanktonField(float worldSize, int n, int seed, float capScale, float equatorZ, float poleDistance, int bands, float seaY, WorldSampler sampler)
        {
            this.worldSize = worldSize; this.n = Mathf.Max(8, n);
            // Band count is now photicBands + deepBands (the `bands` param is kept in the signature for ABI but the
            // two-segment geometry below owns the count). photicBands=3 reproduces today's 3-band 13/40/67m centers.
            this.b = Mathf.Max(1, photicBands + deepBands);
            this.seaY = seaY; cell = worldSize / this.n;
            rng = new System.Random(seed);
            int cells = this.n * this.n, cb = cells * this.b;
            biomass = new float[cb]; Loss = new float[cb]; sat = new float[cb];
            eff = new float[cb * P_Count];
            baseCap = new float[cells]; warmRow = new float[cells]; seasonW = new float[cells]; hemiSign = new float[cells];
            ocean = new bool[cells];
            bandDepthArr = new float[this.b]; bandLightArr = new float[this.b]; chemFracArr = new float[this.b];
            float deepSpan = Mathf.Max(1e-3f, fieldDepth - photicDepth);
            for (int band = 0; band < this.b; band++)
            {
                // TWO-SEGMENT depth map: photic bands keep today's exact (band+0.5)/photicBands*photicDepth centers;
                // deep bands tile photicDepth..fieldDepth (centers ~140/260m at the 3+2 default).
                if (band < photicBands)
                    bandDepthArr[band] = (band + 0.5f) / photicBands * photicDepth;
                else
                    bandDepthArr[band] = photicDepth + (band - photicBands + 0.5f) / deepBands * deepSpan;
                bandLightArr[band] = Mathf.Exp(-bandDepthArr[band] / Mathf.Max(lightK, 1f));   // Beer-Lambert falloff (UNCHANGED formula)
                // chemo RESOURCE per band: ~chemFloor in the photic zone, ramping (smoothstep) to ~chemFloor+chemMaxFrac at the floor.
                // A pure depth CONSTANT -- never biomass-derived -- so it cannot create a feedback bloom.
                float ct = Mathf.Clamp01((bandDepthArr[band] - photicDepth) / deepSpan);
                float ss = ct * ct * (3f - 2f * ct);   // smoothstep01
                chemFracArr[band] = Mathf.Clamp01(chemFloor + chemMaxFrac * ss);
            }
            // assert: the first deep band is DARK so deep income is chemo/hetero only, never meaningful photo.
            // NOTE on the threshold: at the default geometry (band3 center 140m, lightK 28) bandLight = exp(-5) ~ 6.7e-3,
            // i.e. <1% of the surface and ~7% of the shallowest band -- effectively dark, but NOT below a literal 1e-3.
            // So the check is RELATIVE (deep < 10% of the shallowest band) to avoid a false warning at spec geometry,
            // while still catching a misconfiguration that would let real photosynthesis leak into the deep.
            if (photicBands < this.b && bandLightArr[photicBands] >= 0.1f * bandLightArr[0])
                Debug.LogWarning($"[PlanktonField] deep band {photicBands} (depth {bandDepthArr[photicBands]:F0}m) is not dark: bandLight={bandLightArr[photicBands]:E2} vs surface {bandLightArr[0]:E2}. Check lightK/photicDepth/fieldDepth.");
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
            // World starts phototroph-dominated: seed the deep metabolism alleles LOW (P_Light stays high above).
            // Deep strains must be SELECTED later once chemGain/heteroGain are turned on.
            eff[o + P_Chemo] = eff[o + P_Hetero] = 0.02f + 0.04f * (float)rng.NextDouble();
        }

        // Set the READ-ONLY marine-snow column reference (organic resource for the hetero allele). PlanktonField
        // NEVER depletes this -- snow is owned by the consumer side; reading it avoids double-counting.
        public void SetSnowColumn(float[] column) => snowColumn = column;
        // Organic resource fraction at a column, normalized by snowRef and clamped to [0,1]. 0 when unwired.
        float OrganicFrac(int ci) => snowColumn != null && ci < snowColumn.Length ? Mathf.Clamp01(snowColumn[ci] / Mathf.Max(1e-4f, snowRef)) : 0f;

        public void SetSun(float season, float dielDaylight)
        {
            seasonFac = Mathf.Sin(season * 6.2831853f);
            diel = Mathf.Clamp01(dielDaylight);
        }

        int CellOfXZ(float x, float z) => GridMath.CellOf(x, z, worldSize, cell, n);
        public int CellOf(float x, float z) => CellOfXZ(x, z);
        public int BandOf(float depthMeters)
        {
            // Piecewise inverse of the two-segment forward map (see ctor). Photic zone keeps today's assignment;
            // below photicDepth maps into the deep bands. Final clamp guards the floor/edges.
            int band;
            if (depthMeters < photicDepth)
                band = Mathf.FloorToInt(Mathf.Clamp01(depthMeters / photicDepth) * photicBands);
            else
            {
                float deepSpan = Mathf.Max(1e-3f, fieldDepth - photicDepth);
                band = photicBands + Mathf.Clamp(Mathf.FloorToInt((depthMeters - photicDepth) / deepSpan * deepBands), 0, deepBands - 1);
            }
            return Mathf.Clamp(band, 0, b - 1);
        }
        int Idx(float x, float z, int band) => CellOfXZ(x, z) * b + Mathf.Clamp(band, 0, b - 1);

        // SINGLE SOURCE OF TRUTH for per-cell-band growth + cap, shared by TickRows (standing) and GrowthAt (flux)
        // so the two paths can never desync. Generalizes the single light term into an ADDITIVE trait*resource
        // income (photo + chemo + hetero).
        //
        // BYTE-IDENTITY (chemGain=heteroGain=metMaintCost=0):
        //  * The photo income is kept VERBATIM as today: photoP = light*(1f+lightGain*eff[P_Light]). The chemo/hetero
        //    terms are 0 (gains 0), so metab == photoP == today's `photo` exactly -- no `0.05f+` floor is introduced.
        //  * metCost = 1 (metMaintCost 0), so Max(0.05f, costs*metCost) == today's Max(0.05f, costs).
        //  * resB's chemo/organic contributions are GATED on chemGain>0/heteroGain>0, so at default resB ==
        //    bandLightArr[band] => capB is bit-identical regardless of whether the snow column is wired.
        void EvalGrowth(float env0, int band, int ci, int o, out float g, out float capB)
        {
            float light  = env0 * bandLightArr[band];
            float photoP = light * (1f + lightGain * eff[o + P_Light]);       // VERBATIM today's photo term (the "1+" preserved)
            float chemoP = chemFracArr[band] * chemGain   * eff[o + P_Chemo];  // 0 at default (chemGain=0)
            float heteroP = OrganicFrac(ci)  * heteroGain * eff[o + P_Hetero]; // 0 at default (heteroGain=0)
            float metab  = photoP + chemoP + heteroP;                          // == photoP at default
            float mAlloc = eff[o + P_Light] + eff[o + P_Chemo] + eff[o + P_Hetero];
            float metCost = 1f - metMaintCost * Mathf.Max(0f, mAlloc - 1f);    // == 1f at default (metMaintCost=0)
            float costs  = 1f - defenseCost * (eff[o + P_Tough] + eff[o + P_Toxic]) - structureCost * eff[o + P_Structure];   // unchanged
            g = baseGrowth * (1f + growthGain * eff[o + P_Growth]) * metab * Mathf.Max(0.05f, costs * metCost);
            // resource ceiling: light always counts; the deep resources only widen the cap when their gain is ON,
            // so the photic cap stays exactly today's baseCap*bandLight + 0.05*baseCap at default.
            float resB = bandLightArr[band];
            if (chemGain   > 0f) resB = Mathf.Max(resB, chemFracArr[band]);
            if (heteroGain > 0f) resB = Mathf.Max(resB, OrganicFrac(ci));
            capB = Mathf.Max(1e-3f, baseCap[ci] * resB + 0.05f * baseCap[ci]);
        }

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
                    EvalGrowth(env0, band, ci, o, out float g, out float capB);   // shared growth/cap (byte-identical at default deep gains)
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
        // FORAGING gradient read: bilinear-interpolate standing biomass across the 4 neighbouring cells
        // (wrap-torus) so a CONTINUOUS sub-cell gradient exists. DensityAt (above) stays cell-quantized for
        // the graze/deplete path (conservation). This smooth read is what FoodHeadingCore probes -- so a
        // forage probe SMALLER than one cell still reads a real slope and can climb toward richer water,
        // instead of sampling one flat cell and steering nowhere.
        public float DensityBilinearAt(float x, float z, int band)
        {
            band = Mathf.Clamp(band, 0, b - 1);
            // fractional position measured from CELL CENTRES (centre of column i sits at (i+0.5)*cell)
            float gx = Mathf.Repeat(x, worldSize) / cell - 0.5f;
            float gz = Mathf.Repeat(z, worldSize) / cell - 0.5f;
            int fi = Mathf.FloorToInt(gx), fj = Mathf.FloorToInt(gz);
            float tx = gx - fi, tz = gz - fj;
            int i0 = ((fi % n) + n) % n, i1 = (((fi + 1) % n) + n) % n;   // wrap columns onto the torus
            int j0 = ((fj % n) + n) % n, j1 = (((fj + 1) % n) + n) % n;   // wrap rows onto the torus
            float d00 = biomass[(j0 * n + i0) * b + band], d10 = biomass[(j0 * n + i1) * b + band];
            float d01 = biomass[(j1 * n + i0) * b + band], d11 = biomass[(j1 * n + i1) * b + band];
            return Mathf.Lerp(Mathf.Lerp(d00, d10, tx), Mathf.Lerp(d01, d11, tx), tz);
        }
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
            EvalGrowth(env0, band, ci, o, out float g, out float capB);   // SAME helper as TickRows -> flux + standing can't desync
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

        // Metabolism-spectrum averages (biomass-weighted), so the photo<->chemo<->hetero radiation is visible in analytics.
        public float AverageChemo()  { float s = 0f, w = 0f; for (int i = 0; i < biomass.Length; i++) { s += eff[i * P_Count + P_Chemo]  * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }
        public float AverageHetero() { float s = 0f, w = 0f; for (int i = 0; i < biomass.Length; i++) { s += eff[i * P_Count + P_Hetero] * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }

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
