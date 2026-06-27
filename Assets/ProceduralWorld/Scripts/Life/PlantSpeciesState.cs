using System.Collections.Generic;
using UnityEngine;
using ProceduralWorld;   // for PlanktonField.P_Count

namespace ProceduralWorld.Life
{
    // A tracked plant TYPE as a per-species MEAN-FIELD (design 2026-06-26). Tens of these, not thousands.
    // Reuses the animal BodyGenome/Measure/BodyVecM verbatim -- ONE shared body-plan for all multicellular life.
    // Wired into NOTHING in P0: memory-only scaffold. var[]/present stay inert (all zero / empty) until P2+.
    [System.Serializable]
    public class PlantSpeciesState
    {
        public BodyGenome meanGenome;                  // the species' mean body, scored (not per-individual sim'd)
        public float[] meanEff;                        // mean trophic/defense alleles, P_Count-indexed (P_* layout)
        public float[] var;                            // per-axis within-species variance (P2 ODE); 0 here = no spread
        public float[] formVec;                        // frozen BodyVecM(Measure(), parts) at speciation (float[7])
        public int band = 0;                           // vertical band for placement / exposure lookup
        public int clusterSlot = -1;                   // cosine cluster slot (P4 speciation); -1 = unassigned (== design "plan")
        public float biomass = 0f;                     // species standing stock (P2 scoring); realized = biomass + hash*sqrt(var)
        public float bornTime = 0f;                    // sim time founded (P4 hysteresis)
        public int[] present;                          // sparse cell -> presence weight (0 = absent); empty in P0
        public string name = "";

        public PlantSpeciesState(BodyGenome mean, float[] eff, float[] form)
        {
            meanGenome = mean; meanEff = eff; formVec = form;
            var = new float[eff.Length];               // allocated, all 0f -> no variance until P2 ramps varInflate
            present = new int[0];                       // sized to the cell count when P2/P3 populate presence
        }

        // Deep clone for P4's daughter fork: copies the mean body + all per-axis arrays.
        public PlantSpeciesState Clone()
        {
            var c = new PlantSpeciesState(meanGenome.Clone(), (float[])meanEff.Clone(), (float[])formVec.Clone());
            System.Array.Copy(var, c.var, var.Length);
            c.band = band; c.clusterSlot = clusterSlot; c.biomass = biomass; c.bornTime = bornTime; c.name = name;
            c.present = (present != null) ? (int[])present.Clone() : new int[0];
            return c;
        }
    }

    // Plant side lacks TraitSchema's guard (sea-to-land D7). This catches a future P_Count miscount at boot.
    public static class PlantSpeciesNames
    {
        // ONE name per P_* allele slot, same order as PlanktonField.P_*; mirror that const if it grows (P8 adds P_Emerge).
        public static readonly string[] Names = {
            "light","structure","tough","toxic","growth","disperse","chemo","hetero"
        };

        static PlantSpeciesNames()
        {
            if (Names.Length != PlanktonField.P_Count)
                throw new System.Exception($"[PlantSpeciesNames] Names.Length {Names.Length} != P_Count {PlanktonField.P_Count}");
        }
    }
}
