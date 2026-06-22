using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using ProceduralWorld;

namespace ProceduralWorld.Life
{
    // LOD life -- the DATA tier. Every creature is a plain record in a registry, advanced by a cheap
    // far-field tick: it moves toward its habitat's food (the photic depth for drifters, the home vent
    // for rifters) at a cached speed, eats / pays metabolism / breeds / dies, all as data. No
    // GameObjects, no physics here. Physics lives only in the near-field around the player (Phase 2),
    // where it overwrites the cached speed with the real thing. See 2026-06-21-lod-life-design.md.
    //
    // Two tribes, two niches, survival is the only score -- exactly as before, just off the rigidbodies.
    public class OceanColony : MonoBehaviour
    {
        [Header("Population")]
        public int sites = 6, driftPerSite = 4, riftPerSite = 3, maxCount = 400, seed = 20260621;

        [Header("Energy economy")]
        public float startEnergy = 6f, reproEnergy = 13f;
        public float metabolicRate = 0.25f, mutationRate = 0.12f, energyCap = 16f, disperseBase = 0.12f, disperseCostPerM = 0.002f;

        [Header("Drifters (plankton grazers)")]
        public float feedRate = 5f;                 // legacy; grazing uses grazeBite/grazeEnergy now
        public float photicTarget = 3f;             // metres below the surface the drifters graze
        public float shadeRadius = 16f, shadeK = 0.7f;   // legacy; depletion replaced shading
        public float grazeRate = 6f, grazeImpact = 0.04f, planktonGrowth = 0.3f;   // faster regrowth so a grazed patch recovers before the colony starves (damps the boom-bust)
        public float feedAreaRef = 1.5f;   // feeding scales with surface area / this; a typical body ~ x1
        public float carnivoryMut = 0.03f, predGain = 6f, predLethality = 0.5f;   // predation: meat->energy, hunting->mortality
        public float crushMargin = 0.15f, crushRate = 2f, crushHeal = 0.4f;   // pressure CRUSH: structural damage past tolerance+margin, heals in safe water
        public float electroKill = 0.6f, lateralEvade = 0.7f;   // electroreception -> hunting bonus (pinpoint kill); lateral line -> evade the strike
        public float baroWobble = 18f;   // pressure SENSE: poor baroreception -> you can't hold your depth (drift off-layer, toward the crush)
        public float neutralDensity = 4f, buoyancyForce = 2.5f, densityCrushScale = 0.06f;   // density: buoyancy (gas floats, solid sinks) + crush resistance
        public float lightDepth = 80f;   // sunlight fades to dark by this depth -> vision dies below it, the deep must use other senses
        public float ventGrazeRate = 10f, ventGrazeImpact = 0.1f, matCap = 2.5f, matGrowth = 0.7f;   // vent bacteria mat: yield split among grazers (stable like the old flux) + depletable/evolvable
        public float effBenefit = 0.7f, effUpkeep = 0.12f, effMut = 0.04f;   // efficiency payoff per point, upkeep per point, mutation
        public float pressDepth = 180f, pressPenalty = 1.5f;                 // depth->pressure; metabolic tax for living below your tolerance
        public float driftSpeed = 1.5f;             // far-field kinematic speed (m/s) until physics refines it
        public float currentSpeed = 1.5f;           // how fast the surface wind current carries a drifting near-field body
        public float deepSpeed = 0.6f, deepBlend = 180f;   // deep thermohaline conveyor: slower than the surface, takes over below ~deepBlend metres

        [Header("Rifters (vents / flux-sharing)")]
        public float ventEnergy = 8f;               // energy/sec a vent emits, split by proximity
        public float riftSpeed = 2.0f;

        // Every function a creature performs has an evolvable efficiency (an "investment"); improvement
        // costs upkeep, so nobody is good at everything and lineages specialize. New functions add an index.
        const int F_Met = 0, F_Feed = 1, F_Loco = 2, F_Crack = 3, F_Detox = 4, F_Press = 5, F_Sense = 6, F_Photo = 7, F_Chemo = 8, F_Baro = 9, F_Smell = 10, F_Lateral = 11, F_Electro = 12, F_Count = 13;
        // F_Sense doubles as VISION (light-gated). The dark modalities: F_Smell (chemo, dark-ok, long), F_Lateral
        // (mechano, short omni), F_Electro (very short, pinpoint). Perception() = the best your conditions allow.

        // One entity = one data record. No GameObject, no Rigidbody.
        class Ent
        {
            public int id; public Vector3 pos; public float speed; public float energy; public float mass;
            public BodyGenome genome; public bool vent; public Vector3 home; public int ventIdx; public float prox; public int shade; public int parts; public float[] eff; public int gen; public float area; public float carnivory; public float integrity; public float density;
        }
        readonly List<Ent> pop = new List<Ent>();
        int nextId;
        System.Random rng;
        OceanFood food; WorldSampler sampler; float seaY;
        OceanField field; volatile bool fieldReady;
        PlanktonField plankton;
        float[] preyMass, predPressure;   // per-cell: meat available + local hunting intensity (predation reuses the plankton grid)
        VentMat ventMat;                   // the chemosynthetic producer rifters graze, one mat per vent
        float[] sumProx;
        float logTimer;

        [Header("Near-field (LOD)")]
        public float nearRadius = 110f;       // entities within this of the camera get a visible body
        public int maxAvatars = 150;          // safety cap on instantiated near-field bodies
        readonly Dictionary<int, Swimmer> avatars = new();
        readonly HashSet<int> nearIds = new();
        readonly List<int> toCull = new();
        Transform viewer;
        ParticleSystem haze;

        [Header("Inspector")]
        public float pickRadius = 55f;          // hold Left Alt + point near a creature to inspect it
        Ent picked; bool inspecting; FirstPersonController fpc; GUIStyle inspStyle;

        void Start()
        {
            rng = new System.Random(seed);
            food = FindFirstObjectByType<OceanFood>();
            var world = FindFirstObjectByType<InfiniteWorld>();
            if (world == null) { Debug.LogWarning("[LIFE] no InfiniteWorld; disabling"); enabled = false; return; }
            sampler = world.Sampler; seaY = world.seaLevelY;
            var oldPlankton = FindFirstObjectByType<Plankton>();
            if (oldPlankton != null) oldPlankton.enabled = false;   // this registry replaces the old player-tied plankton
            fpc = FindFirstObjectByType<FirstPersonController>();    // disabled while inspecting so the mouse is a pointer
            System.Threading.Tasks.Task.Run(() => { var f = new OceanField(sampler, sampler.Settings); field = f; fieldReady = true; });
            plankton = new PlanktonField(sampler.Settings.worldSize, 256, seed + 7, 1f) { growth = planktonGrowth };
            preyMass = new float[plankton.Cells]; predPressure = new float[plankton.Cells];
            BuildHaze();
            // Seeding deferred (OceanFood places vents in its own Start; component order isn't guaranteed).
        }

        bool seeded; float seedWait;

        void SeedColony()
        {
            int nv = (food != null) ? food.Vents.Count : 0;
            sumProx = new float[Mathf.Max(1, nv)];
            ventMat = new VentMat(Mathf.Max(1, nv), matCap, seed + 11) { growth = matGrowth };
            int s = Mathf.Clamp(nv > 0 ? nv : 1, 1, sites);
            for (int k = 0; k < s; k++)
            {
                Vector3 v = (nv > 0) ? food.Vents[k] : new Vector3(1739f, 0f, 8696f);
                Vector3 photic = new Vector3(v.x, seaY - photicTarget, v.z);
                for (int i = 0; i < driftPerSite; i++)
                    Add(BodyGenome.Random(rng), photic + new Vector3(Rand(22f), Rand(6f), Rand(22f)), startEnergy, false, Vector3.zero, StarterEff(F_Photo));
                for (int i = 0; i < riftPerSite; i++)
                    Add(BodyGenome.Random(rng), v + new Vector3(Rand(6f), 3f + Rand(2f), Rand(6f)), startEnergy, true, v, VentFounderEff());
            }
            Debug.Log($"[LIFE] seeded {s} founder sites ({driftPerSite} drifters + {riftPerSite} rifters each) across {nv} vents; sea y={seaY:F0}");
        }

        float Rand(float a) => (float)(rng.NextDouble() - 0.5) * 2f * a;

        // pick a nearby vent (nearest of a few samples) so dispersal is a survivable local hop
        Vector3 NearbyVent(Vector3 from)
        {
            int n = food.Vents.Count, best = rng.Next(n); float bestD = float.MaxValue;
            for (int t = 0; t < 6; t++) { int idx = rng.Next(n); float d = (food.Vents[idx] - from).sqrMagnitude; if (d < bestD) { bestD = d; best = idx; } }
            return food.Vents[best];
        }

        float[] StarterEff(int trophy) { var e = new float[F_Count]; e[trophy] = 1f; return e; }   // founders born specialized in one energy base
        float[] VentFounderEff() { var e = new float[F_Count]; e[F_Chemo] = 1f; e[F_Press] = 0.9f; return e; }   // vent natives are born deep-adapted

        SwimEval swimEval;

        Ent Add(BodyGenome g, Vector3 at, float energy, bool vent, Vector3 home, float[] eff = null, int gen = 0, float carnivory = 0f, float speedSeed = -1f)
        {
            if (swimEval == null) swimEval = gameObject.AddComponent<SwimEval>();
            var e = new Ent
            {
                id = nextId++, pos = at, energy = energy, genome = g, vent = vent, home = home,
                mass = g.EstimateMass(), parts = g.PartCount(), eff = eff ?? new float[F_Count], gen = gen, area = g.SurfaceArea(), carnivory = carnivory, integrity = 1f, density = g.AvgDensity(),
                speed = vent ? riftSpeed : driftSpeed   // flat, stable data-tier speed (swim-eval decoupled); the body still physically swims, it just doesn't gate survival yet
            };
            pop.Add(e);
            swimEval.Enqueue(g, s => { });   // DECOUPLED: still measure/log swim speed, but don't let it drive the data-tier speed (that was destabilizing the colony to extinction)
            return e;
        }

        float[] MutateEff(float[] src)
        {
            var e = (float[])src.Clone();
            for (int i = 0; i < e.Length; i++) e[i] = Mathf.Max(0f, e[i] + Rand(effMut));
            return e;
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (!seeded)
            {
                seedWait += dt;
                if ((food != null && food.Vents.Count > 0) || seedWait > 3f) { SeedColony(); seeded = true; }
                return;
            }
            FarTick(dt);
            logTimer += dt;
            if (logTimer >= 4f) { logTimer = 0f; Log(); }
        }

        // Near-field LOD: entities within nearRadius of the camera get a visible body that follows their
        // data record; it's despawned when they leave. Only the near handful exist as GameObjects --
        // everyone else stays pure data. (Kinematic avatars for now; real near-field physics is next.)
        void Update()
        {
            if (!seeded) return;
            if (viewer == null) { var cam = Camera.main; if (cam == null) return; viewer = cam.transform; }
            Vector3 center = viewer.position; float r2 = nearRadius * nearRadius;

            nearIds.Clear();
            for (int i = 0; i < pop.Count; i++)
            {
                var e = pop[i];
                if ((e.pos - center).sqrMagnitude >= r2) continue;
                nearIds.Add(e.id);
                if (avatars.TryGetValue(e.id, out var sw)) { if (sw != null) { e.pos = SwimCenter(sw); float over = e.pos.y - (seaY - 1f); if (over > 0f) { for (int k = 0; k < sw.drags.Count; k++) if (sw.drags[k].rb != null) sw.drags[k].rb.position -= new Vector3(0f, over, 0f); e.pos.y = seaY - 1f; } sw.desiredHeading = FoodHeading(e); sw.waterVel = CurrentVel(e.pos); } }   // physics drives position; the current CARRIES the body (drift) and the gait pushes against the water (swim)
                else if (avatars.Count < maxAvatars) avatars[e.id] = MakeAvatar(e);
            }

            if (avatars.Count > nearIds.Count)
            {
                toCull.Clear();
                foreach (var kv in avatars) if (!nearIds.Contains(kv.Key)) toCull.Add(kv.Key);
                for (int i = 0; i < toCull.Count; i++)
                {
                    var id = toCull[i]; var sw = avatars[id];
                    if (sw != null) Destroy(sw.gameObject);
                    avatars.Remove(id);
                }
            }

            // plankton haze around the player -- thicker where the bloom is richer
            if (haze != null)
            {
                haze.transform.position = new Vector3(center.x, seaY - 4f, center.z);
                var em = haze.emission; em.rateOverTime = plankton.DensityAt(center.x, center.z) * 700f;
                float tg = plankton.ToughAt(center.x, center.z), tx = plankton.ToxicAt(center.x, center.z);
                Color hc = new Color(0.42f, 0.85f, 0.5f, 0.5f);                  // soft green
                hc = Color.Lerp(hc, new Color(0.60f, 0.66f, 0.72f, 0.55f), tg);  // grey = tough
                hc = Color.Lerp(hc, new Color(0.72f, 0.40f, 0.78f, 0.55f), tx);  // purple = toxic
                var hm = haze.main; hm.startColor = hc;
            }
            UpdateInspector();
        }

        // Hold Left Alt: free the cursor (disable the FPC) and turn the mouse into a pointer that picks
        // the nearest creature on screen, showing its name, generation, and full evolved trait profile.
        void UpdateInspector()
        {
            var kb = Keyboard.current; var ms = Mouse.current;
            if (kb == null || ms == null) return;
            bool want = kb.leftAltKey.isPressed;
            if (want != inspecting)
            {
                inspecting = want;
                if (fpc != null) fpc.enabled = !inspecting;
                Cursor.lockState = inspecting ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = inspecting;
                if (!inspecting) picked = null;
            }
            if (inspecting) picked = PickNearest(ms.position.ReadValue());
        }

        Ent PickNearest(Vector2 screenPos)
        {
            var cam = Camera.main; if (cam == null) return null;
            Vector3 center = viewer != null ? viewer.position : cam.transform.position;
            float r2 = nearRadius * nearRadius, bestD = pickRadius * pickRadius; Ent best = null;
            for (int i = 0; i < pop.Count; i++)
            {
                var e = pop[i];
                if ((e.pos - center).sqrMagnitude >= r2) continue;
                Vector3 sp = cam.WorldToScreenPoint(e.pos);
                if (sp.z <= 0f) continue;
                float dd = (new Vector2(sp.x, sp.y) - screenPos).sqrMagnitude;
                if (dd < bestD) { bestD = dd; best = e; }
            }
            return best;
        }

        void OnGUI()
        {
            if (!inspecting) return;
            int fs = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 30f), 24, 46);
            if (inspStyle == null || inspStyle.fontSize != fs)
            {
                inspStyle = new GUIStyle(GUI.skin.box) { richText = true, alignment = TextAnchor.UpperLeft, fontSize = fs, padding = new RectOffset(14, 14, 12, 12) };
                inspStyle.normal.textColor = Color.white;
            }
            GUI.Label(new Rect(12, Screen.height - 30, 420, 26), "<b>INSPECT</b>  point at a creature  (release Alt to fly)", inspStyle);
            if (picked == null) return;
            var ms = Mouse.current; if (ms == null) return;
            Vector2 m = ms.position.ReadValue();
            var e = picked;
            string diet = e.carnivory > 0.66f ? "apex predator" : e.carnivory > 0.25f ? "omnivore" : "grazer";
            string body =
                $"<b>{Narrative.Name(e.eff, e.carnivory)}</b>\n" +
                $"gen {e.gen}   {(e.vent ? "rifter" : "drifter")} · {diet}   energy {e.energy:F1}   mass {e.mass:F2}   hull {(e.integrity * 100f):F0}%\n" +
                $"density {e.density:F1} ({(e.density < 3.4f ? "buoyant" : e.density > 5f ? "dense" : "neutral")})\n" +
                $"{Narrative.Describe(e.eff, e.vent)}\n" +
                $"met {e.eff[F_Met]:F2}  feed {e.eff[F_Feed]:F2}  loco {e.eff[F_Loco]:F2}\n" +
                $"crack {e.eff[F_Crack]:F2}  detox {e.eff[F_Detox]:F2}  press {e.eff[F_Press]:F2}\n" +
                $"baro {e.eff[F_Baro]:F2}  carnivory {e.carnivory:F2}\n" +
                $"senses ({SeesBy(e)}) — eye {e.eff[F_Sense]:F2} nose {e.eff[F_Smell]:F2} line {e.eff[F_Lateral]:F2} spark {e.eff[F_Electro]:F2}";
            var content = new GUIContent(body);
            Vector2 sz = inspStyle.CalcSize(content);
            float gx = Mathf.Min(m.x + 18f, Screen.width - sz.x - 6f);
            float gy = Mathf.Min(Screen.height - m.y + 18f, Screen.height - sz.y - 6f);
            GUI.Label(new Rect(gx, gy, sz.x, sz.y), content, inspStyle);
        }

        // a swimmer's true position is the centroid of its articulated parts (the root holds no rigidbody)
        Vector3 SwimCenter(Swimmer sw)
        {
            Vector3 c = Vector3.zero; int n = 0;
            for (int i = 0; i < sw.drags.Count; i++) if (sw.drags[i].rb != null) { c += sw.drags[i].rb.position; n++; }
            return n > 0 ? c / n : sw.transform.position;
        }

        Swimmer MakeAvatar(Ent e)
        {
            var go = SwimmerBuilder.Develop(e.genome, e.pos, out var sw);   // real articulated physics swimmer -- self-propels, the colony only steers it
            go.name = e.vent ? "Rifter~" : "Drifter~";
            go.transform.SetParent(transform, true);
            Tint(go, e.vent ? new Color(1f, 0.5f, 0.2f) : new Color(0.45f, 0.85f, 0.55f));
            return sw;
        }

        void Tint(GameObject go, Color c)
        {
            var mpb = new MaterialPropertyBlock();
            mpb.SetColor("_BaseColor", c);
            foreach (var mr in go.GetComponentsInChildren<MeshRenderer>()) mr.SetPropertyBlock(mpb);
        }

        // The plankton made visible: a drifting green haze of motes in the surface layer around the
        // player, emitted thicker where the bloom is richer. This is the food the grazers swim through.
        void BuildHaze()
        {
            var go = new GameObject("PlanktonHaze");
            go.transform.SetParent(transform, false);
            haze = go.AddComponent<ParticleSystem>();
            var main = haze.main;
            main.loop = true; main.startLifetime = 4.5f; main.startSpeed = 0.25f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 1.3f);
            main.startColor = new Color(0.42f, 0.85f, 0.5f, 0.5f);   // green plankton motes
            main.maxParticles = 1400;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = 0f;
            var sh = haze.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(150f, 16f, 150f);
            var em = haze.emission; em.rateOverTime = 0f;
            var rend = haze.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.material = HazeSprite();
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        static Material _hazeMat;
        static Material HazeSprite()
        {
            if (_hazeMat != null) return _hazeMat;
            const int S = 16; var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            var px = new Color32[S * S]; Vector2 ctr = new Vector2(S * 0.5f, S * 0.5f);
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), ctr) / (S * 0.5f);
                px[y * S + x] = new Color(1f, 1f, 1f, Mathf.SmoothStep(1f, 0f, Mathf.Clamp01(d)));
            }
            tex.SetPixels32(px); tex.Apply();
            return _hazeMat = new Material(Shader.Find("Sprites/Default")) { mainTexture = tex };
        }

        void FarTick(float dt)
        {
            plankton.Tick(dt);
            if (ventMat != null) ventMat.Tick(dt);
            if (sumProx != null) for (int k = 0; k < sumProx.Length; k++) sumProx[k] = 0f;

            // PASS 1 -- rifters stake their vent (proximity-weighted flux). Drifters now compete by
            // DEPLETION (grazing the plankton down), so there is no O(N^2) shading pass.
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                float chemo0 = c.eff[F_Chemo];
                if (chemo0 <= 0.01f) { c.ventIdx = -1; continue; }   // only the chemosynthetic seek a vent
                c.ventIdx = (food != null) ? food.NearestVent(c.pos.x, c.pos.y, c.pos.z, out c.prox) : -1;   // which mat you're grazing
                if (c.ventIdx >= 0 && c.ventIdx < sumProx.Length) sumProx[c.ventIdx] += c.prox * c.area * chemo0;   // claims at this vent
            }

            // PASS 1b -- build the predation layers on the plankton grid: meat available + local hunting intensity
            if (preyMass != null)
            {
                System.Array.Clear(preyMass, 0, preyMass.Length);
                System.Array.Clear(predPressure, 0, predPressure.Length);
                for (int i = 0; i < pop.Count; i++)
                {
                    var c = pop[i];
                    int cell = plankton.CellOf(c.pos.x, c.pos.z);
                    preyMass[cell] += c.mass;
                    predPressure[cell] += c.carnivory * (0.4f + Perception(c) + electroKill * c.eff[F_Electro]);   // tendency x acuity
                }
            }

            // PASS 2 -- move (toward food) + feed + birth/death
            for (int i = pop.Count - 1; i >= 0; i--)
            {
                var c = pop[i];
                if (!avatars.ContainsKey(c.id)) Move(c, dt);   // far bodies move by the gradient; the visible near bodies move by their OWN physics -- the whole point

                float fe = 1f + effBenefit * c.eff[F_Feed];   // general feeding efficiency
                float herb = 1f - c.carnivory;                // carnivores draw less from producers
                float photo = c.eff[F_Photo], chemo = c.eff[F_Chemo];
                float feedArea = 0.6f + 0.4f * c.area / feedAreaRef;   // surface bonus, used by both energy bases

                // PHOTOSYNTHETIC base -- graze the sunlit plankton, gated by how phototrophic you are
                if (photo > 0.01f)
                {
                    float dens = plankton.DensityAt(c.pos.x, c.pos.z);
                    float crack = Mathf.Clamp01(c.eff[F_Crack]), detox = Mathf.Clamp01(c.eff[F_Detox]);
                    float palat = (1f - plankton.ToughAt(c.pos.x, c.pos.z) * (1f - crack))      // crushing vs armor
                                * (1f - plankton.ToxicAt(c.pos.x, c.pos.z) * (1f - detox));     // detox vs poison
                    c.energy += grazeRate * dens * palat * photo * fe * feedArea * herb * dt;
                    plankton.Deplete(c.pos.x, c.pos.z, grazeImpact * palat * photo * feedArea * herb * dt);
                }
                // CHEMOSYNTHETIC base -- graze the standing vent bacteria mat (a depletable producer the vent
                // regrows), gated by chemotrophy. The mat evolves armor + toxin too, so rifters need crack/detox.
                if (chemo > 0.01f && c.ventIdx >= 0 && ventMat != null && sumProx[c.ventIdx] > 1e-4f)
                {
                    int v = c.ventIdx;
                    float B = ventMat.BiomassAt(v);
                    float crack = Mathf.Clamp01(c.eff[F_Crack]), detox = Mathf.Clamp01(c.eff[F_Detox]);
                    float palat = (1f - ventMat.ToughAt(v) * (1f - crack)) * (1f - ventMat.ToxicAt(v) * (1f - detox));
                    float share = (c.prox * c.area * chemo) / sumProx[v];   // the mat's yield is SPLIT among its grazers -> smooth density-dependence, no boom-bust
                    c.energy += ventGrazeRate * B * share * palat * fe * herb * dt;
                    ventMat.Deplete(v, ventGrazeImpact * B * share * palat * dt);
                }

                // HUNT: a carnivore eats meat from its cell, competing with the other hunters there.
                if (c.carnivory > 0.01f && preyMass != null)
                {
                    int hc = plankton.CellOf(c.pos.x, c.pos.z);
                    float hunt = c.carnivory * (0.4f + Perception(c) + electroKill * c.eff[F_Electro]);            // tendency x acuity
                    float avail = preyMass[hc];
                    float bite = hunt * predGain * (avail / (avail + 4f)) * dt;    // saturating in local prey density
                    c.energy += bite;
                    preyMass[hc] = Mathf.Max(0f, avail - bite);                    // leaves less for the next hunter
                }

                float invest = c.eff[F_Met] + c.eff[F_Feed] + c.eff[F_Loco] + c.eff[F_Crack] + c.eff[F_Detox] + c.eff[F_Press] + c.eff[F_Sense] + c.eff[F_Photo] + c.eff[F_Chemo] + c.eff[F_Baro] + c.eff[F_Smell] + c.eff[F_Lateral] + c.eff[F_Electro];
                float metBase = 1f / (1f + 0.5f * c.eff[F_Met]);                                  // metabolic efficiency lowers the burn
                float pressure = Mathf.Clamp01((seaY - c.pos.y) / pressDepth);                    // deep water crushes
                float pressTax = 1f + pressPenalty * Mathf.Max(0f, pressure - Mathf.Clamp01(c.eff[F_Press]));   // pay until you tolerate the depth
                c.energy -= metabolicRate * c.mass * (metBase + effUpkeep * invest) * pressTax * dt;
                if (c.energy > energyCap) c.energy = energyCap;

                if (c.energy <= 0f) { pop.RemoveAt(i); diedSince++; continue; }

                // PRESSURE CRUSH: past your depth tolerance the body itself fails -- structural damage no amount
                // of feeding can offset. Heals in shallower water; at zero integrity the body implodes.
                float crush = pressure - Mathf.Clamp01(c.eff[F_Press]) - densityCrushScale * (c.density - neutralDensity) - crushMargin;   // dense bodies resist, gas implodes
                if (crush > 0f) c.integrity -= crushRate * crush * dt;
                else if (c.integrity < 1f) c.integrity += crushHeal * dt;
                if (c.integrity <= 0f) { pop.RemoveAt(i); diedSince++; crushDiedSince++; continue; }

                // PREDATION DEATH: the other hunters in this cell thin the prey; size (a big body) is the defense.
                if (predPressure != null)
                {
                    int pc = plankton.CellOf(c.pos.x, c.pos.z);
                    float others = predPressure[pc] - c.carnivory * (0.4f + Perception(c) + electroKill * c.eff[F_Electro]);   // you don't fall to your own jaws
                    float risk = Mathf.Max(0f, others) * predLethality * dt / (1f + c.mass);
                    risk *= 1f - Mathf.Clamp01(lateralEvade * c.eff[F_Lateral]);   // the lateral line feels the strike coming -> you dodge
                    if (risk > 0f && rng.NextDouble() < risk) { pop.RemoveAt(i); diedSince++; predDiedSince++; continue; }
                }

                if (c.energy >= reproEnergy && pop.Count < maxCount) Reproduce(c);
            }
        }

        // The ocean current as a world-space drift velocity at a position -- carries the near-field bodies (passive drift).
        // Depth-stratified: wind-driven gyres at the surface, a slow thermohaline conveyor toward the equator down deep.
        Vector3 CurrentVel(Vector3 pos)
        {
            if (!fieldReady || field == null) return Vector3.zero;
            Vector2 sc = field.CurrentAt(pos.x, pos.z);
            Vector3 surf = new Vector3(sc.x, 0f, sc.y) * currentSpeed;        // surface: wind gyres
            var cfg = sampler.Settings;                                       // deep: thermohaline return flow toward the warm equator,
            float latA = (pos.z - cfg.equatorZ) / Mathf.Max(cfg.poleDistance, 1f) * 1.5707963f;   // driven by the pole-to-equator temperature gradient
            Vector3 deep = new Vector3(0f, 0f, -Mathf.Sign(pos.z - cfg.equatorZ) * Mathf.Abs(Mathf.Sin(latA))) * deepSpeed;
            float t = Mathf.Clamp01((seaY - pos.y) / Mathf.Max(deepBlend, 1f));   // 0 at the surface -> 1 in the deep
            return Vector3.Lerp(surf, deep, t);
        }

        // The horizontal heading toward food: a chemotroph aims at its vent, everyone else climbs the
        // plankton (or prey) gradient by probing the four neighbours, nudged by the current. Used both to
        // step the far-field data AND to steer the near-field bodies -- this is the navigation, not the engine.
        Vector3 FoodHeading(Ent c)
        {
            if (c.eff[F_Chemo] > c.eff[F_Photo] && c.ventIdx >= 0 && food != null)
            {
                Vector3 d = food.Vents[c.ventIdx] - c.pos; d.y = 0f;
                return d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.zero;
            }
            Vector3 p = c.pos;
            float probe = 35f + 60f * Mathf.Clamp01(Perception(c));
            bool hunt = c.carnivory > 0.5f;
            float best = Sense(hunt, p.x, p.z); Vector3 dir = Vector3.zero;
            float e = Sense(hunt, p.x + probe, p.z); if (e > best) { best = e; dir = new Vector3(1, 0, 0); }
            float w = Sense(hunt, p.x - probe, p.z); if (w > best) { best = w; dir = new Vector3(-1, 0, 0); }
            float nn = Sense(hunt, p.x, p.z + probe); if (nn > best) { best = nn; dir = new Vector3(0, 0, 1); }
            float ss = Sense(hunt, p.x, p.z - probe); if (ss > best) { dir = new Vector3(0, 0, -1); }
            if (fieldReady && field != null) { Vector2 cur = field.CurrentAt(p.x, p.z); dir += new Vector3(cur.x, 0f, cur.y) * 0.4f; }
            return dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.zero;
        }

        // Far-field motion: rifters hold their vent; drifters climb the plankton gradient toward richer
        // water, and the depletion they leave behind keeps pushing them on to fresh blooms.
        void Move(Ent c, float dt)
        {
            Vector3 target;
            bool seekVent = c.eff[F_Chemo] > c.eff[F_Photo] && c.ventIdx >= 0 && food != null;
            if (seekVent)
            {
                target = food.Vents[c.ventIdx];   // a chemotroph holds to its vent (deep); everyone else roams the food gradient
            }
            else
            {
                float probe = 35f + 60f * Mathf.Clamp01(Perception(c));
                Vector3 h = FoodHeading(c);
                target = new Vector3(c.pos.x + h.x * probe, seaY - photicTarget, c.pos.z + h.z * probe);
            }
            Vector3 to = target - c.pos;
            float step = c.speed * (1f + effBenefit * c.eff[F_Loco]) * dt;   // locomotion efficiency
            c.pos = (to.sqrMagnitude > step * step) ? c.pos + to.normalized * step : target;
            c.pos += CurrentVel(c.pos) * dt;   // the SAME current carries the far creature -- both tiers drift on the identical depth-stratified field
            c.pos.y += Rand((1f - Mathf.Clamp01(c.eff[F_Baro])) * baroWobble) * dt;   // without a depth sense you can't hold your layer; sharp baroreception pins it
            c.pos.y += (neutralDensity - c.density) * buoyancyForce * dt;             // gas-light bodies float up, dense ones sink -- a force you swim against to leave your zone
            c.pos.y = Mathf.Clamp(c.pos.y, seaY - 320f, seaY - 1f);                   // stay in the water column -- never breach the surface
        }

        float Sense(bool hunt, float x, float z) => hunt ? PreyAt(x, z) : plankton.DensityAt(x, z);
        float PreyAt(float x, float z) => (preyMass != null) ? preyMass[plankton.CellOf(x, z)] : 0f;

        // What you can FIND at range -- only the long-range finders: sight (needs light) or smell (dark-ok).
        // Lateral line + electroreception are short-range and earn their keep elsewhere (evasion / the kill).
        float Perception(Ent c)
        {
            float light = Mathf.Clamp01(1f - (seaY - c.pos.y) / lightDepth);
            float vision = c.eff[F_Sense] * light;   // eyes, long range, but only in the light
            float smell = c.eff[F_Smell] * 0.8f;     // chemoreception, dark-ok -- the deep's finder
            return Mathf.Max(vision, smell);
        }

        string SeesBy(Ent c)
        {
            float light = Mathf.Clamp01(1f - (seaY - c.pos.y) / lightDepth);
            float[] s = { c.eff[F_Sense] * light, c.eff[F_Smell], c.eff[F_Lateral], c.eff[F_Electro] };
            string[] w = { "sight", "smell", "lateral line", "electroreception" };
            int b = 0; for (int i = 1; i < s.Length; i++) if (s[i] > s[b]) b = i;
            return s[b] > 0.05f ? w[b] : "near-blind";
        }

        void Reproduce(Ent c)
        {
            c.energy *= 0.5f;
            bornSince++;
            var child = c.genome.Mutate(rng, mutationRate);
            float[] ce = MutateEff(c.eff);   // the child's efficiency profile, mutated
            float cv = Mathf.Clamp01(c.carnivory + Rand(carnivoryMut));   // tendency toward predation drifts; climbs only if hunting pays
            bool chemo = ce[F_Chemo] > ce[F_Photo];   // the CHILD's evolved energy base decides where it belongs
            float pressure = chemo
                ? (c.ventIdx >= 0 && c.ventIdx < sumProx.Length ? sumProx[c.ventIdx] * 0.1f : 0f)   // crowded vent -> pioneer leaves to colonize another
                : (1f - plankton.DensityAt(c.pos.x, c.pos.z) / Mathf.Max(plankton.CapAt(c.pos.x, c.pos.z), 1e-3f)) * 0.2f;   // grazed-out water -> pioneer leaves
            int nvCount = (food != null) ? food.Vents.Count : 0;
            if (nvCount > 0 && rng.NextDouble() < disperseBase + pressure)
            {
                Vector3 dest = NearbyVent(c.pos);
                float arriveE = c.energy - Vector3.Distance(c.pos, dest) * disperseCostPerM;   // burned crossing the food-less deep
                if (arriveE > 0.5f)
                {
                    if (chemo) Add(child, dest + new Vector3(Rand(6f), 3f + Rand(2f), Rand(6f)), arriveE, true, dest, ce, c.gen + 1, cv, c.speed);
                    else Add(child, new Vector3(dest.x + Rand(20f), seaY - photicTarget, dest.z + Rand(20f)), arriveE, false, Vector3.zero, ce, c.gen + 1, cv, c.speed);
                }
                // else: the pioneer starved on the way
            }
            else Add(child, c.pos + new Vector3(Rand(3f), Rand(2f), Rand(3f)), c.energy, chemo, c.home, ce, c.gen + 1, cv, c.speed);
        }

        // --- event stream (the EVENTS tab reads this) ---
        public struct GEvent { public float t; public string msg; public int cat; }   // cat: 0 info, 1 good, 2 predation, 3 bad
        public readonly List<GEvent> Events = new List<GEvent>();
        int bornSince, diedSince, predDiedSince, crushDiedSince, prevD = -1, prevR = -1;
        HashSet<string> knownGenera;
        void Emit(string msg, int cat) { Events.Add(new GEvent { t = Time.time, msg = msg, cat = cat }); if (Events.Count > 120) Events.RemoveAt(0); }

        void Log()
        {
            var d = pop.Where(c => !c.vent).ToList();
            var r = pop.Where(c => c.vent).ToList();
            string ds = d.Count > 0 ? $"D {d.Count,3} e{d.Average(c => c.energy),4:F1} m{d.Average(c => c.mass):F2} p{(float)d.Average(c => c.parts):F1}" : "D   0 (extinct)";
            string rs = r.Count > 0 ? $"R {r.Count,3} e{r.Average(c => c.energy),4:F1} m{r.Average(c => c.mass):F2} p{(float)r.Average(c => c.parts):F1}" : "R   0 (extinct)";
            var occ = new HashSet<int>(); foreach (var c in r) if (c.ventIdx >= 0) occ.Add(c.ventIdx);
            float invAvg = pop.Count > 0 ? pop.Average(c => c.eff[F_Met] + c.eff[F_Feed] + c.eff[F_Loco] + c.eff[F_Crack] + c.eff[F_Detox] + c.eff[F_Press] + c.eff[F_Sense] + c.eff[F_Photo] + c.eff[F_Chemo] + c.eff[F_Baro] + c.eff[F_Smell] + c.eff[F_Lateral] + c.eff[F_Electro]) : 0f;
            float crAvg = d.Count > 0 ? d.Average(c => c.eff[F_Crack]) : 0f, dxAvg = d.Count > 0 ? d.Average(c => c.eff[F_Detox]) : 0f;
            float rpAvg = r.Count > 0 ? r.Average(c => c.eff[F_Press]) : 0f;
            float carnAvg = pop.Count > 0 ? pop.Average(c => c.carnivory) : 0f, carnMax = pop.Count > 0 ? pop.Max(c => c.carnivory) : 0f;
            float snsAvg = pop.Count > 0 ? pop.Average(c => c.eff[F_Sense]) : 0f;
            float dPho = d.Count > 0 ? d.Average(c => c.eff[F_Photo]) : 0f, dChm = d.Count > 0 ? d.Average(c => c.eff[F_Chemo]) : 0f;
            float rPho = r.Count > 0 ? r.Average(c => c.eff[F_Photo]) : 0f, rChm = r.Count > 0 ? r.Average(c => c.eff[F_Chemo]) : 0f;
            float vb = ventMat != null ? ventMat.AvgBiomass() : 0f, vt = ventMat != null ? ventMat.AvgTough() : 0f, vx = ventMat != null ? ventMat.AvgToxic() : 0f;
            float dDen = d.Count > 0 ? d.Average(c => c.density) : 0f, rDen = r.Count > 0 ? r.Average(c => c.density) : 0f;
            float dPlk = d.Count > 0 ? (float)d.Average(c => plankton.DensityAt(c.pos.x, c.pos.z)) : 0f, dCap = d.Count > 0 ? (float)d.Average(c => plankton.CapAt(c.pos.x, c.pos.z)) : 0f;   // is there food WHERE the drifters are?
            float dCur = d.Count > 0 ? (float)d.Average(c => CurrentVel(c.pos).magnitude) : 0f;   // avg current the far drifters are now carried by
            Debug.Log($"[LIFE] {ds}  |  {rs}  | plk t{plankton.AverageTough():F2} x{plankton.AverageToxic():F2} vent b{vb:F2} t{vt:F2} x{vx:F2} | Dfood {dPlk:F2}/{dCap:F2} Dcur {dCur:F2} | crack {crAvg:F2} detox {dxAvg:F2} R-press {rpAvg:F2} | inv {invAvg:F2} | carn {carnAvg:F2}/{carnMax:F2} sns {snsAvg:F2} | troph Dp{dPho:F2} Dc{dChm:F2} Rp{rPho:F2} Rc{rChm:F2} den D{dDen:F1} R{rDen:F1} | fps {1f / Mathf.Max(Time.smoothDeltaTime, 1e-4f):F0}");
            if (d.Count > 0 && r.Count > 0)
            {
                var de = AvgEff(d); var re = AvgEff(r);
                float dCarn = d.Average(c => c.carnivory), rCarn = r.Average(c => c.carnivory);
                Debug.Log($"[NAME] photic ~ {Narrative.Name(de, dCarn)} ({Narrative.Describe(de, false)})  |  vent ~ {Narrative.Name(re, rCarn)} ({Narrative.Describe(re, true)})  |  plankton {Narrative.DescribePlankton(plankton.AverageTough(), plankton.AverageToxic())}");
            }

            // --- emit events for the feed ---
            if (bornSince > 0 || diedSince > 0)
            {
                string m = $"+{bornSince} born, −{diedSince} died";
                if (predDiedSince > 0) m += $"  ·  {predDiedSince} to hunters";
                if (crushDiedSince > 0) m += $"  ·  {crushDiedSince} crushed by the deep";
                Emit(m, predDiedSince > 0 ? 2 : 0);
            }
            bornSince = diedSince = predDiedSince = crushDiedSince = 0;
            var genera = new HashSet<string>();
            foreach (var sp in Census()) genera.Add(sp.genus);
            if (knownGenera != null)
            {
                foreach (var g in genera) if (!knownGenera.Contains(g)) Emit($"{g} has emerged", 1);
                foreach (var g in knownGenera) if (!genera.Contains(g)) Emit($"{g} has died out", 3);
            }
            knownGenera = genera;
            if (prevD > 0 && d.Count == 0) Emit("the surface drifters are extinct", 3);
            if (prevR > 0 && r.Count == 0) Emit("the vent rifters are extinct", 3);
            prevD = d.Count; prevR = r.Count;
        }

        float[] AvgEff(List<Ent> list)
        {
            var a = new float[F_Count];
            if (list.Count == 0) return a;
            foreach (var c in list) for (int i = 0; i < F_Count; i++) a[i] += c.eff[i];
            for (int i = 0; i < F_Count; i++) a[i] /= list.Count;
            return a;
        }

        public int Population => pop.Count;
        public int Drifters { get { int n = 0; for (int i = 0; i < pop.Count; i++) if (!pop[i].vent) n++; return n; } }
        public int Rifters { get { int n = 0; for (int i = 0; i < pop.Count; i++) if (pop[i].vent) n++; return n; } }
        public float AvgEnergy { get { if (pop.Count == 0) return 0f; float e = 0f; for (int i = 0; i < pop.Count; i++) e += pop[i].energy; return e / pop.Count; } }
        public bool CurrentsReady => fieldReady;
        public int Colonies { get { var s = new HashSet<int>(); for (int i = 0; i < pop.Count; i++) if (pop[i].vent && pop[i].ventIdx >= 0) s.Add(pop[i].ventIdx); return s.Count; } }
        public float DrifterMass { get { float m = 0f; int n = 0; for (int i = 0; i < pop.Count; i++) if (!pop[i].vent) { m += pop[i].mass; n++; } return n > 0 ? m / n : 0f; } }
        public float RifterMass { get { float m = 0f; int n = 0; for (int i = 0; i < pop.Count; i++) if (pop[i].vent) { m += pop[i].mass; n++; } return n > 0 ? m / n : 0f; } }

        // debug: turn a fraction of the population carnivorous, to watch predation engage without waiting for it to evolve
        public void DebugSeedCarnivory(float frac, float carn, float sense)
        {
            int k = 0;
            for (int i = 0; i < pop.Count; i++)
                if (rng.NextDouble() < frac) { pop[i].carnivory = carn; pop[i].eff[F_Sense] = sense; k++; }
            Debug.Log($"[PRED] seeded {k} carnivores (carn {carn}, sense {sense})");
        }

        // Fly the player next to a living individual of a given Linnaean form (clicked in the Evolution panel).
        public bool WarpTo(string genus, string species)
        {
            string full = genus + " " + species;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (Narrative.Name(c.eff, c.carnivory) != full) continue;
                if (fpc == null) fpc = FindFirstObjectByType<FirstPersonController>();
                if (fpc != null)
                {
                    Vector3 dst = c.pos + new Vector3(0f, 1f, -12f);   // a few metres back and facing it
                    var cc = fpc.GetComponent<CharacterController>();
                    if (cc != null) cc.enabled = false;
                    fpc.transform.position = dst;
                    Vector3 look = c.pos - dst; look.y = 0f;
                    if (look.sqrMagnitude > 1e-3f) fpc.transform.rotation = Quaternion.LookRotation(look);
                    if (cc != null) cc.enabled = true;
                }
                nearRadius = Mathf.Max(nearRadius, 240f);   // make sure it instantiates as a visible body
                Debug.Log($"[WARP] -> {full} at ({c.pos.x:F0},{c.pos.y:F0},{c.pos.z:F0})");
                return true;
            }
            return false;
        }

        // --- HUD data (read on the panel's sample timer, not per-frame) ---
        public float AvgCarnivory => pop.Count > 0 ? pop.Average(c => c.carnivory) : 0f;
        public float MaxCarnivory => pop.Count > 0 ? pop.Max(c => c.carnivory) : 0f;
        public float PlanktonDensity => plankton != null ? plankton.AverageDensity() : 0f;
        public float PlanktonTough => plankton != null ? plankton.AverageTough() : 0f;
        public float PlanktonToxic => plankton != null ? plankton.AverageToxic() : 0f;
        public float[] AvgEffAll() => AvgEff(pop);
        public string[] TraitNames => new[] { "metabolism", "feeding", "locomotion", "jaws", "detox", "pressure", "senses" };
        public float AvgInvest { get { if (pop.Count == 0) return 0f; float s = 0f; foreach (var c in pop) for (int i = 0; i < F_Count; i++) s += c.eff[i]; return s / pop.Count; } }

        // A live census grouped by Linnaean name -- the radiation as it stands, sorted by abundance.
        public class Species
        {
            public string genus, species, desc; public int count; public bool vent;
            public float[] avgEff; public float avgMass, avgEnergy, avgDensity, avgSpeed, avgGen, avgCarn;
        }
        public List<Species> Census()
        {
            var map = new Dictionary<string, Species>();
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                string full = Narrative.Name(c.eff, c.carnivory);
                if (!map.TryGetValue(full, out var s))
                {
                    int sp = full.IndexOf(' ');
                    s = new Species { genus = sp > 0 ? full.Substring(0, sp) : full, species = sp > 0 ? full.Substring(sp + 1) : "", vent = c.vent, desc = Narrative.Describe(c.eff, c.vent), avgEff = new float[F_Count] };
                    map[full] = s;
                }
                s.count++;
                s.avgMass += c.mass; s.avgEnergy += c.energy; s.avgDensity += c.density; s.avgSpeed += c.speed; s.avgGen += c.gen; s.avgCarn += c.carnivory;
                for (int k = 0; k < F_Count; k++) s.avgEff[k] += c.eff[k];
            }
            var list = new List<Species>(map.Values);
            foreach (var s in list)
            {
                float n = Mathf.Max(1, s.count);
                s.avgMass /= n; s.avgEnergy /= n; s.avgDensity /= n; s.avgSpeed /= n; s.avgGen /= n; s.avgCarn /= n;
                for (int k = 0; k < F_Count; k++) s.avgEff[k] /= n;
            }
            list.Sort((a, b) => b.count - a.count);
            return list;
        }
    }
}
