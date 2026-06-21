# Senses & Predation — what I built while you were at dinner

Spec: `2026-06-21-senses-predation-design.md`. Branch `trait-architecture`. Everything compiles,
runs at 50 fps, committed. The sim is left **running clean** (no predators seeded — carnivory 0).

## The short version

**Predation works, and it does the one thing you said it would: it makes size matter.** I built it
as *sensing* (a predator senses prey, swims up the prey gradient, eats it — the grazer loop pointed
at meat), so it reuses the movement and gradient‑reading that already existed. Two genes turn a
herbivore into a hunter, and nothing is seeded as a predator — it has to evolve.

## What's in (phases A–C of the spec)

- **`carnivory` gene** — diet tendency ∈ [0,1]. 0 = pure herbivore (everyone starts here). It only
  climbs if hunting out‑earns grazing, so predators **emerge** rather than being authored.
- **`sense` gene** — acuity, added as a new dimension of the `eff` vector (so it auto‑mutates and pays
  upkeep like every other trait). Sharper senses read the gradient from further off — this is the
  "observance" trait you expected and were right to expect.
- **Prey layer on the plankton grid** — each tick, creatures deposit their mass (the *meat*) and
  hunters deposit `carnivory·sense` (the *hunting intensity*) into their cell. No new structure, no
  O(N²) search — it's the plankton grid with two more channels.
- **The hunt** — a carnivore grazes at `(1−carnivory)` and eats meat from its cell, saturating in
  local prey density, competing with the other hunters there.
- **Size as defense** — predation mortality = `local_hunting / (1 + mass)`. Small, light bodies die
  first; big ones shrug it off. *This is the counterweight to the race‑to‑the‑bottom we'd been missing.*
- **Sensing drives movement** — hunters climb the prey gradient, grazers the bloom, each at a range
  set by `sense`. A blind creature only tastes its own cell.

## Validation (a stress test, since natural emergence is slow)

I injected 30% of the population as committed hunters (`carn 0.8, sense 0.5`) and watched:

```
              population      mean mass
before   D 200  R 67          2.0
after    D  70  R 12          4.2     <- nearly doubled
```

The population **thinned to a new equilibrium** (D recovered 50→70, never went extinct), and **mean
mass nearly doubled** because predation eats the small ones — survivors are the big ones. Carnivory
held itself at ~0.5 (hunting paid), sense climbed to ~0.35. Exactly the dynamic you predicted:
*size's biggest advantage is predators*, and now it's a universal defense, not a fiddly feeding perk.

The debug injector is `Temp/PWSeedPred.cs` (calls `OceanColony.DebugSeedCarnivory`) — re‑run it any
time to watch predation engage live, then hold **Left Alt** and point at a survivor: the inspector now
shows its **diet** (grazer / omnivore / apex predator), **sense**, and **carnivory**.

## Deferred for your review (didn't want to build these without you)

- **Near‑field directional arc** (phase D) — sensors as body‑graph *parts*, placement → cone (forward
  for hunters, panoramic for prey). This is the morphological grounding of senses and the part most
  worth a supervised pass. Until then, `sense` is the data‑tier *summary* (acuity + channel), which is
  decision **(a)** from the spec.
- **Multi‑channel spectra** — right now "what you sense" is picked by diet (bloom vs meat); the full
  per‑spectrum sensitivity vector you described is the next layer.

## Open questions waiting on you (from the spec)

1. **Arc LOD** — I went with **(a)** near‑field cone + far‑field omnidirectional. Confirm or flip?
2. **DANGER channel** — should prey be able to *sense and flee* predators in the next pass, or is
   "die where hunters are thick" enough for now?
3. **Emergence speed** — natural carnivory climbs slowly (random walk off 0 until a hunter gets lucky
   in dense prey). Leave it slow and patient, nudge `carnivoryMut`, or seed a *few* founders carnivorous
   to light the fuse? You wanted emergent, so I left it slow — your call on patience vs spectacle.
4. **Predation strength** — `predLethality 0.5` thins hard under the stress test. Gentler?

## Also fixed

- **Clouds underwater** — the cloud layer was pinned to `player.y + 240`, so diving past the surface
  dragged it underwater with you. Now it holds at sky altitude (`max(playerY, seaLevel) + 240`), and
  both clouds and rain are suppressed when the camera is below the surface. (Couldn't self‑verify the
  view from underwater — give it a dive and confirm.)
