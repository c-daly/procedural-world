using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // What Warper reads from the colony. Kept tiny + read-mostly: population to scan, naming for the
    // [WARP] log + name matching, nearRadius (WarpToPlant bumps it so the destination instantiates bodies),
    // and a plant stand-point resolver (keeps the plant-census/plankton lookup inside OceanColony so Warper
    // stays decoupled from those types).
    internal interface IWarpHost
    {
        List<Ent> Pop { get; }
        float NearRadius { get; set; }
        string FullNameOf(Ent e);
        string GenusNameOf(Ent e);
        // Resolve a clicked plant strain name to an in-ocean stand point (just under the surface above its
        // cell). Returns false if the name isn't in the current plant census.
        bool TryPlantStandPoint(string name, out Vector3 standPos, out int band);
    }

    // The observer-mobility / world-teleport utility. Today its only consumer is the player warping to
    // analytics targets (genus / species / plant / outlier row clicks); PlaceAt is deliberately general so
    // other things (camera rig, an eventual agent body) can be moved later with no rewrite. Moved out of
    // OceanColony 2026-06-27 (A0 inert extraction, sibling of ColonyAvatars). PURE NAVIGATION: draws no
    // simulation rng and mutates no Ent state, so the [LIFE] census (and the golden master) is unaffected.
    internal class Warper
    {
        readonly IWarpHost _host;
        FirstPersonController _fpc;
        // The body we move. Found lazily (same pattern the old WarpToEnt used); it's the single scene FPC.
        FirstPersonController Fpc => _fpc != null ? _fpc : (_fpc = Object.FindFirstObjectByType<FirstPersonController>());

        public Warper(IWarpHost host) { _host = host; }

        // --- The reusable primitive ---
        // Teleport `mover` to `standPos`; if `lookAt` is given, yaw to face it (flattened to horizontal).
        // A CharacterController overrides direct transform writes, so it is toggled off across the move
        // (exactly as the original WarpToEnt/WarpToPlant did).
        public void PlaceAt(Transform mover, Vector3 standPos, Vector3? lookAt = null)
        {
            if (mover == null) return;
            var cc = mover.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            mover.position = standPos;
            if (lookAt.HasValue)
            {
                Vector3 look = lookAt.Value - standPos; look.y = 0f;
                if (look.sqrMagnitude > 1e-3f) mover.rotation = Quaternion.LookRotation(look);
            }
            if (cc != null) cc.enabled = true;
        }

        // Fly the player to a few metres back from a creature, facing it. (Was OceanColony.WarpToEnt.)
        void WarpToEnt(Ent c)
        {
            var fpc = Fpc;
            if (fpc != null) PlaceAt(fpc.transform, c.pos + new Vector3(0f, 1f, -12f), c.pos);
            // No nearRadius inflation: the player lands ~12 m from the target, well within nearRadius, so it
            // instantiates normally. (Permanently inflating it crowded the view to 200+ bodies and broke inspection.)
            Debug.Log($"[WARP] -> {_host.FullNameOf(c)} at ({c.pos.x:F0},{c.pos.y:F0},{c.pos.z:F0})");
        }

        // Linear scan for a living entity by id; on hit warps and returns true; false if the id is no longer
        // in pop (click-time liveness check, M1). Ent.id is nextId++ -- never reused, so no ABA problem.
        public bool WarpToId(int id)
        {
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++)
            {
                if (pop[i].id != id) continue;
                WarpToEnt(pop[i]);
                Debug.Log($"[WARP] -> #{id}");
                return true;
            }
            return false;   // creature is dead or was never in pop; caller greys the row (M1)
        }

        // 2-arg match: back-compat for any legacy/plant-adjacent caller.
        public bool WarpTo(string genus, string species)
        {
            string full = genus + " " + species;
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (Narrative.Name(c.eff, c.carnivory) != full) continue;
                WarpToEnt(c);
                return true;
            }
            return false;
        }

        // 3-key warp: matches the full name (genus + eff-epithet + cluster-epithet) shown in the Evolution panel.
        public bool WarpTo(string genus, string species, int plan)
        {
            string full = genus + " " + species;
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (_host.FullNameOf(c) != full) continue;
                WarpToEnt(c);
                return true;
            }
            return false;
        }

        // Warp to any living member of a given genus name.
        public bool WarpToGenus(string genus)
        {
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (_host.GenusNameOf(c) == genus) { WarpToEnt(c); return true; }
            }
            return false;
        }

        // Warp to any living member of the species = (genus, cosine body-plan cluster). Used by RADIATION row
        // clicks and OUTLIERS species-extreme warp (Census keys on genus x plan).
        public bool WarpToSpecies(string genus, int plan)
        {
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (c.plan != plan) continue;
                if (_host.GenusNameOf(c) == genus) { WarpToEnt(c); return true; }
            }
            return false;
        }

        // Fly the player to where a clicked plant strain lives (a representative cell-band of that genus).
        public bool WarpToPlant(string name)
        {
            if (!_host.TryPlantStandPoint(name, out Vector3 dst, out int band)) return false;
            var fpc = Fpc;
            if (fpc != null) PlaceAt(fpc.transform, dst);   // no facing: drop in just under the surface, swim down to the band
            _host.NearRadius = Mathf.Max(_host.NearRadius, 120f);
            Debug.Log($"[WARP] -> plant {name} at ({dst.x:F0},{dst.z:F0}) band {band}");
            return true;
        }

        // Warp to an arbitrary world XZ, KEEPING the current altitude — the SPATIAL map is top-down, so a
        // click sets XZ only. No facing change. Same PlaceAt primitive as the creature/plant warps.
        public bool WarpToPosition(float worldX, float worldZ)
        {
            var fpc = Fpc;
            if (fpc == null) return false;
            Vector3 cur = fpc.transform.position;
            PlaceAt(fpc.transform, new Vector3(worldX, cur.y, worldZ));   // keep current y
            Debug.Log($"[WARP] -> map ({worldX:F0},{worldZ:F0}) y{cur.y:F0}");
            return true;
        }
    }
}
