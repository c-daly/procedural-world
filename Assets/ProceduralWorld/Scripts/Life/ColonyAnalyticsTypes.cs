using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Analytics/observation DATA TYPES, relocated out of OceanColony 2026-06-27 (ColonyAnalytics phase-2
    // SP2.1) so the analytics unit can reference them unqualified. Pure data — no sim state, no logic.
    // Order: enums first, then their record/struct, then the snapshot aggregates, then census classes.

    public enum OutDim { Speed, Mass, Bulk, Mouth, Lifespan, Generation, Carnivory }

    public enum Notable { Oldest, Fastest, Biggest, MostArmored, MostFecund, Deepest, ApexHunter, FirstOfGenus, FirstPredator }
    public struct NotableRec
    {
        public EntSnap snap;
        public float   score;
        public string  why;
        public float   recordedAt;
    }

    // --- EntSnap: by-value snapshot of a creature (design §5, §11 C5) ---
    // Never holds an Ent reference (Ents are recycled via swap-remove).
    // eff is POOLED -- allocated once per slot by the consumer arrays; SnapInto copies in place (no Clone()).
    // name is rebuilt only on identity change to avoid per-sample Narrative.Name allocation.
    public struct EntSnap
    {
        public int    id;
        public int    parts, gen, births;
        public bool   alive, vent;
        public Vector3 pos;
        // morpho floats (14 fields matching Ent)
        public float  energy, mass, area, carnivory, density, mouth, bulk;
        public float  fineness, girth, propArea, asymmetry, compactness, swimProxy, agility;
        public float  bornTime;   // Time.time at birth; used to compute age-at-capture (FIX 2)
        public float[] eff;   // length F_Count; pooled -- do NOT replace or Clone, only copy into
        public string  name;
    }

    public enum LogKind { Info, Birth, Death, Bloom, Crash, Emerge, Extinct, Record, Milestone }
    public struct LogEntry { public float t, day; public LogKind kind; public int sev, linkId; public string disp; }

    public struct GEvent { public float t; public string msg; public int cat; }   // cat: 0 info, 1 good, 2 predation, 3 bad

    // --- MorphAgg: per-guild accumulator for ratio-of-averages (design §5, M6) ---
    // All fields are sums; the computed properties divide once at the end of the scan.
    public struct MorphAgg
    {
        public int   count;
        public float sumMass, sumBulk, sumMouth, sumArea, sumParts, sumEnergy, sumCarnivory;
        public float sumFineness, sumPropArea, sumAsymmetry, sumSwimProxy;
        public float sumDensity;  // real evolved Ent.density (not the mass/area proxy) -> Density property
        public float sumInvest;   // InvestSum(eff)

        // Ratio-of-averages (M6): computed once after the scan pass, not per entity.
        public float AvgMass      => count > 0 ? sumMass      / count : 0f;
        public float AvgBulk      => count > 0 ? sumBulk      / count : 0f;
        public float AvgMouth     => count > 0 ? sumMouth     / count : 0f;
        public float AvgArea      => count > 0 ? sumArea      / count : 0f;
        public float AvgParts     => count > 0 ? sumParts     / count : 0f;
        public float AvgEnergy    => count > 0 ? sumEnergy    / count : 0f;
        public float AvgCarnivory => count > 0 ? sumCarnivory / count : 0f;
        public float AvgFineness  => count > 0 ? sumFineness  / count : 0f;
        public float AvgPropArea  => count > 0 ? sumPropArea  / count : 0f;
        public float AvgAsymmetry => count > 0 ? sumAsymmetry / count : 0f;
        public float AvgSwimProxy => count > 0 ? sumSwimProxy / count : 0f;
        public float Density      => count > 0 ? sumDensity   / count : 0f;   // real aggregated Ent.density (not mass/area proxy)
        public float AvgInvest    => count > 0 ? sumInvest    / count : 0f;
        // SegSurf: ratio-of-averages of parts/area (M6: one division at end, not per entity)
        public float SegSurf      => sumArea > 0f ? sumParts / sumArea : 0f;
    }

    // --- Snapshot: the colony's analytics census captured each 0.5s scan (design §5) ---
    // Counts + reused avgEff buffer + 4 guild MorphAggs (overall/drift/rift/detritivore).
    // Per-0.5s birth/death/starve/pred/press deltas computed in the scan (single clock, M5).
    public struct Snapshot
    {
        public int pop, drifters, rifters, detritivores;
        // per-0.5s delta counters (births/deaths on the single 0.5s clock)
        public int bornDelta, diedDelta, starvedDelta, predDiedDelta, crushDiedDelta, ageDiedDelta, lysisDiedDelta;
        public float[] avgEff;        // length F_Count; reused buffer (allocated once)
        public MorphAgg[] guild;      // length 4: [0]=overall [1]=drift [2]=rift [3]=detritivore
    }

    // --- MOBILITY snapshot (read by AnalyticsScreen MOBILITY tab; pure copy, byte-neutral to sim) ---
    // Relocated out of OceanColony 2026-06-29 (ColonyAnalytics phase-2 SP2.6) with the trophy publish.
    public struct TrophyStats
    {
        public int dietPhoto, dietChemo, dietSnow;     // realized-diet guild counts (who actually eats what this window)
        public int traitPhoto, traitChemo, traitSnow;  // trait/tribe guild counts (genetic trophy; "born as")
        public int inTransit;                          // creatures whose realized diet-guild != their trait trophy
        public float mixPhoto, mixDeep, mixChemo, mixSnow, mixHunt, mixBacteria;  // population intake-fraction by source (sums to ~1)
        // purity = 1 - meanMix where meanMix is the per-creature mean Herfindahl mixotrophy index
        // (meanMix = 0 → pure specialists; higher → broader diets).  purity 1.0 = pure specialists; lower = generalists.
        public float purity;
        public int[] trans;   // length 9, row-major 3×3 parent-trophy -> child-trophy (0=photo,1=chemo,2=detritus); alloc once
        public int switches;  // off-diagonal sum this window (= lineage crossings)
        public int births;    // denominator = sum of all trans[] entries (total births recorded in trophTrans this window)
    }

    // MorphLink: one row of the morph->function map. All values interpolated from live public dials
    // so the display can never desync from behavior (invariant §14.3, design §11 M2).
    public struct MorphLink
    {
        public string trait;     // e.g. "bulk"
        public string function;  // e.g. "predation defense"
        public float  funcVal;   // computed value using live field + Snap mean
        public string morph;     // coefficient-embedded label, e.g. "bulk 0.38 -> 1+2.5*bulk" (live dials baked into the formula)
        public float  morphVal;  // the input trait value fed into the function (the aggregated mean)
        public string pressure;  // opposing-pressure label (from Snap deltas)
        public float  lo, hi;    // reference range for display normalisation
    }

    public class PlantSpecies { public string name; public int count; public float frac; public float[] avgEff; public int cell, band; }

    public class Species
    {
        public string genus, species, desc; public int count; public bool vent; public int plan;   // Leg C: bauplan code for this key
        public bool established;   // R1 latch: true once this species has ever reached speciesMinPop members
        public float[] avgEff; public float avgMass, avgEnergy, avgDensity, avgSpeed, avgGen, avgCarn;
        public float avgFineness, avgPropArea, avgAsymmetry, avgSwimProxy;   // Leg C morpho averages (for Area-3 Morphology view)
        public float avgMouth, avgBulk, avgArea, avgParts, avgAge;           // Area-3 Phase 3.1: backs Lifespan extreme (H5) + DetailTip
    }

    // Read-only, non-escaping view over one Ent (ColonyAnalytics phase-2 SP2.4). A readonly ref struct
    // cannot be boxed, stored in a field/array, or captured -- so neither the view nor the Ent ref can
    // escape the call frame: callers may READ but never mutate or retain. Eff is a span over the live
    // eff[] (no copy). Field set = the Census-builder subset; SP2.5 widens it for the scan loop.
    // internal (not public): Ent is internal, so a public ctor taking an Ent would be inconsistent-accessibility.
    internal readonly ref struct EntView
    {
        readonly Ent _e;
        public EntView(Ent e) { _e = e; }
        public int    Plan       => _e.plan;
        public ReadOnlySpan<float> Eff => _e.eff;
        // Legacy-Narrative bridge: Narrative.Name/Describe take float[] (not ReadOnlySpan). The moved Census
        // builder passes this live eff[] straight through to those UNCHANGED APIs -> byte-identical naming.
        // Read-only by contract (the builder never writes it); internal so only same-assembly builders reach it.
        // (Minimal byte-identical fix for the span/array signature wrinkle, SP2.4 Task 0.)
        internal float[] EffArray => _e.eff;
        public float  Carnivory  => _e.carnivory;
        public bool   Vent       => _e.vent;
        public float  Mass       => _e.mass;
        public float  Energy     => _e.energy;
        public float  Density    => _e.density;
        public float  Speed      => _e.speed;
        public int    Gen        => _e.gen;       // Ent.gen is int -> getter typed int (byte-identical int->float promotion in the sum)
        public float  Fineness   => _e.fineness;
        public float  PropArea   => _e.propArea;
        public float  Asymmetry  => _e.asymmetry;
        public float  SwimProxy  => _e.swimProxy;
        public float  Mouth      => _e.mouth;
        public float  Bulk       => _e.bulk;
        public float  Area       => _e.area;
        public int    Parts      => _e.parts;     // Ent.parts is int -> getter typed int
        public float  BornTime   => _e.bornTime;
        // SP2.5 scan-loop widening: identity/birth count/position + the morpho scalars the outlier/notable
        // argmax + SnapInto + CapRatios read. Int-typed getters stay int (byte-identical int->float promotion).
        public int     Id          => _e.id;
        public int     Births      => _e.births;
        public Vector3 Pos         => _e.pos;
        public float   Girth       => _e.girth;
        public float   Compactness => _e.compactness;
        public float   Agility     => _e.agility;
        public float   IntakeThisTick => _e.intakeThisTick;
        public float   BurnThisTick   => _e.burnThisTick;
    }
}
