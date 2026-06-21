using UnityEngine;

namespace ProceduralWorld
{
    // The vent bacteria mat: chemosynthetic producers standing at each hydrothermal vent. Each vent grows a
    // biomass toward a flux-powered capacity (the vent is the limitless energy source, the way the sun is for
    // plankton) and rifters graze it down. Like the plankton, each mat carries two evolving defenses --
    // toughness (mechanical) and toxicity (chemical) -- so a grazer needs crushing power vs one and detox vs
    // the other. The most successful strain (highest standing biomass) spreads its defenses between vents, so
    // the mat coevolves with its grazers just as the plankton does -- a second arms race, down in the dark.
    public class VentMat
    {
        readonly int n;
        readonly float[] biomass, cap, tough, toxic;
        readonly System.Random rng;
        public float growth = 0.25f;
        public float defenseCost = 0.4f;     // armor + toxin together slow regrowth
        public float defenseMut = 0.03f;     // mutation in each defense
        public float defenseSpread = 0.04f;  // how fast the winning strain colonizes other vents
        public float seedRate = 0.01f;       // a trickle so a grazed-flat mat can recover

        public VentMat(int vents, float capPerVent, int seed)
        {
            n = Mathf.Max(1, vents);
            biomass = new float[n]; cap = new float[n]; tough = new float[n]; toxic = new float[n];
            rng = new System.Random(seed);
            for (int i = 0; i < n; i++)
            {
                cap[i] = capPerVent;
                biomass[i] = capPerVent * 0.6f;
                tough[i] = 0.04f + 0.04f * (float)rng.NextDouble();
                toxic[i] = 0.04f + 0.04f * (float)rng.NextDouble();
            }
        }

        public void Tick(float dt)
        {
            // the best-standing mat (highest biomass fraction) is the winning strain; its defenses spread
            int best = 0; float bestR = -1f;
            for (int i = 0; i < n; i++) { float r = biomass[i] / Mathf.Max(cap[i], 1e-3f); if (r > bestR) { bestR = r; best = i; } }
            for (int i = 0; i < n; i++)
            {
                float g = growth * (1f - defenseCost * (tough[i] + toxic[i]));   // defenses cost growth
                float b = biomass[i], c = cap[i];
                b += g * b * (1f - b / Mathf.Max(c, 1e-3f)) * dt + seedRate * c * dt;
                biomass[i] = Mathf.Clamp(b, 0f, c);
                if (i != best)
                {
                    tough[i] += (tough[best] - tough[i]) * defenseSpread * dt;
                    toxic[i] += (toxic[best] - toxic[i]) * defenseSpread * dt;
                }
                tough[i] = Mathf.Clamp(tough[i] + (float)(rng.NextDouble() - 0.5) * defenseMut * dt, 0f, 1f);
                toxic[i] = Mathf.Clamp(toxic[i] + (float)(rng.NextDouble() - 0.5) * defenseMut * dt, 0f, 1f);
            }
        }

        bool Valid(int v) => v >= 0 && v < n;
        public float BiomassAt(int v) => Valid(v) ? biomass[v] : 0f;
        public float ToughAt(int v) => Valid(v) ? tough[v] : 0f;
        public float ToxicAt(int v) => Valid(v) ? toxic[v] : 0f;
        public void Deplete(int v, float amount) { if (Valid(v)) biomass[v] = Mathf.Max(0f, biomass[v] - amount); }

        public float AvgBiomass() { float s = 0f; for (int i = 0; i < n; i++) s += biomass[i]; return s / n; }
        public float AvgTough() { float s = 0f, w = 0f; for (int i = 0; i < n; i++) { s += tough[i] * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }
        public float AvgToxic() { float s = 0f, w = 0f; for (int i = 0; i < n; i++) { s += toxic[i] * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }
    }
}
