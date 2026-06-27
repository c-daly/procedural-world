# Emergent Linnaean Taxonomy — design

**Goal:** Replace the fixed 6-name genus lookup + `-a/-b` epithet tags with a real emergent taxonomic hierarchy: kingdom → phylum → class → order → family → genus → species, every rank an emergent clade formed by the SAME lineage + centroid + threshold mechanism, named with procedurally-generated Latin/Greek words (no letter/number tags).

## Mechanism (uniform at every rank)
The existing **species** layer already works: each creature's genome fingerprint (`GenomeVec`, 34-D: body-plan tree genes + swim/sessility/tropism scalars + eff[] trait genes + carnivory) clusters into species (`e.plan`), heritable (a newborn inherits its parent's species), centroid-tracked (clusterArch[plan] = mean fingerprint, recomputed each 8s census), budding when an individual diverges past `speciesThreshold` from its species centroid.

Generalize one level at a time:
- **species buds** when an *individual* diverges past `thr[species]` from its **species** centroid (exists).
- **genus buds** when a *species* (its centroid) diverges past `thr[genus]` from its **genus** centroid.
- **family buds** when a *genus* diverges past `thr[family]` from its **family** centroid.
- … up to **kingdom**.

A clade at rank r-1 INHERITS its rank-r parent (no floating) and only founds a new rank-r clade when its centroid has genuinely drifted past `thr[r]`. Establishment gate applies bottom-up: only established lower clades drive higher-rank splits.

## Data model
7 levels: `L0=species … L6=kingdom`.
- `centroids[L]`: List<float[GenoVecLen]> — clade centroids in genome-fingerprint space. `centroids[0]` = the existing `clusterArch`.
- `names[L]`: List<string> — generated clade names. `names[0]` = existing `clusterName`.
- `parent[L]` for L=0..5: List<int> — `parent[L][cladeId]` = the rank-(L+1) clade id containing this rank-L clade. (L6 kingdom = top, no parent.)
- A creature's lineage chain: `species = e.plan; genus = parent[0][species]; family = parent[1][genus]; …`

## Census-window pass (each ~8s, bottom-up)
1. Recompute `centroids[0]` (species) from member creatures (exists).
2. For `L = 1..6`:
   a. Recompute `centroids[L][c]` = mean `genoVec` of every creature whose rank-L ancestor is `c` (one pass over pop, walking each creature's `parent[]` chain; cheap).
   b. For each clade `c'` at rank L-1: if `Cosine(centroids[L-1][c'], centroids[L][ parent[L-1][c'] ]) < thr[L]` AND `c'` is established → `c'` founds a NEW rank-L clade (mint `centroids[L]`=c' centroid, name it, set `parent[L-1][c']`). No floating to a neighbour.
   c. Prune rank-L clades with no member clades (free + reuse slot).
3. Establishment unchanged at species; higher ranks "exist" if they contain ≥1 established lower clade.

## Thresholds (knobs, coarsening upward — tune live)
`speciesThreshold=0.90` (exists) · `genusThreshold=0.80` · `familyThreshold=0.70` · `orderThreshold=0.60` · `classThreshold=0.50` · `phylumThreshold=0.40` · `kingdomThreshold=0.30`. Public floats (TUNE-tab sliders). NOTE: for the current animal-only colony (one starter genome, one body grammar) the top ranks (kingdom/phylum) sit near 1 until divergence deepens or the plant tier lands (plants = a 2nd kingdom).

## Naming (no `-a`/`-b` tags — uniqueness via morpheme choice)
Procedural, deterministic from each clade's centroid traits + a stable id-hash that picks among large morpheme tables (collisions resolved by choosing a different root, never a letter suffix).
- **Genus** = compound: habitat/body **prefix** (Bathy- deep[high eff F_Press], Pelago- open-water, Nivo- snow[F_Detritus], Macro-/Lepto-/Steno-/Eury- size-shape[parts/fineness/bulk], Acantho- spiny[surfFrac/jAmp], Thoraco- armored[density/F_Crack]) + form/feeding **root** (-nectes swimmer[swimFreq], -selache predator[carnivory], -don tooth[F_Crack], -pod, -soma, -rhynchus, -phagus eater) → e.g. *Bathythorax*, *Leptonectes*, *Pelagoselache*.
- **Species epithet** = lowercase Latin adjective from the species' standout trait *relative to its genus* (robusta[bulk], gracilis[fineness], velox[swimFreq], spinosa[surf], profunda[F_Press], armata[F_Crack], vorax[carnivory], pallida, toxica[F_Detox], immunis[F_Immune]).
- **Family/Order/Class/Phylum** = derived from the TYPE clade (the founding/largest lower clade) stem + a rank suffix, like real taxonomy: family `-idae` (*Bathythoracidae*), order `-iformes`, class `-ea`, phylum `-a`/`-morpha`. So higher names cascade from the genus name (type-genus naming).
- **Kingdom** = from the broadest trait: animals → *Animalia* (plants → *Plantae* when the plant tier exists). 

## Display
- Common name = **binomial** `Genus species` (replaces FullNameOf / Census naming).
- Full lineage path (`Animalia › Phylum › … › Genus species`) shown in the in-world inspect panel + RADIATION detail tip.
- RADIATION list: established species bright, incipient dimmed `(incipient)` (already done). Optionally group/indent by genus later.

## Module
New static `TaxonomyNames` class (Latin/Greek morpheme tables + the generators above). `Narrative.Name`'s eco-role genus is retired for animals (genus now emergent). The genome-fingerprint axis semantics for trait→morpheme mapping are the GenoVec layout (0-13 body-tree, 14-17 swim/sessility/tropism, 18-32 eff[F_*], 33 carnivory).

## Revisions (2026-06-26, from live design review)

**R1 — Establishment is a ONE-WAY LATCH (no demotion).** A clade becomes "established" the first time its standing membership reaches its rank's min-pop, and STAYS established for the rest of its life — it is never demoted back to incipient if its population later falls below the threshold. Only extinction (0 members → slot nulled) clears it. Implementation: a per-clade `established` latch bit (e.g. `clusterEstablished[]` parallel to `clusterArch`), set true when `count >= minPop`, reset only on slot-null/reuse. The "established count" = alive clades with the latch set; "incipient" = alive clades whose latch is still false (never yet reached min-pop). Census `Species.established` reads the latch; RADIATION styles by `established`, not by instantaneous count.

**R2 — Kingdoms are life-form DOMAINS (by life-system + metabolism), not animal-only.** The living world already spans multiple kingdoms:
- **Plantae** — PHOTOSYNTHETIC producers: the surface **phytoplankton** (the PlanktonField sunlit strains, already named with the `-phyton` "plant" suffix — *Heliophyton* etc.) TOGETHER WITH the macro-plant tier (P4). (Correction: surface plankton is a plant, not a microbe.)
- **Bacteria** (Monera) — CHEMOSYNTHETIC producers: the vent mat = a **sulphur (H₂S)-oxidizing chemoautotroph mat** (Beggiatoa-style bacterial mats are genuinely real at vents), kept under Bacteria **with proper attribution** (sulphur-oxidizing chemoautotroph — NOT a lazy "chemical = bacteria"). Methane-based producers would be **Archaea** (methanogens/methanotrophs) if/when the sim distinguishes that chemistry. The vent `Ent` rifters are **Animalia** that merely *rely on* this chemo-energy (directly or symbiotically, like tubeworms hosting chemoautotrophs) — their energy base does not make them producers. **Kingdom set RESOLVED: Plantae · Bacteria · Virus · Animalia** (Archaea reserved for methane chemistry).
- **Virus** — quasispecies.
- **Animalia** — the motile genome `Ent` consumers, INCLUDING the photo-trophy grazers (they EAT phytoplankton; they do not photosynthesize). Marine snow = detritus (a resource), not a kingdom.

Kingdom is therefore a *recognized* top category determined by an organism's life-system + metabolism — NOT an emergent genome cluster. The emergent genome-fingerprint ladder (phylum → class → order → family → genus → species) is **Animalia's internal** taxonomy, rooted at kingdom Animalia. The other kingdoms carry their own (currently flatter) internal taxonomy from their existing systems: phytoplankton strains under **Plantae** (already named — `NamePlant`: Heliophyton/…), the vent mat under **Bacteria**, virus strains under **Virus**, macro-plant species under **Plantae** (P4). Kingdom NAME is the domain word (Plantae/Bacteria/Virus/Animalia), not generated.
- **Build order:** now — Animalia's emergent ladder + the latch + the Latin/Greek namer. Then — integrate the other kingdoms into a unified cross-kingdom taxonomy VIEW (phytoplankton + macro-plants = Plantae, vent mat = Bacteria, viruses = Virus), with the macro-plant tier arriving via the plant-organism plan (P4). Each creature's full path then reads `Animalia › Phylum › … › Genus species`; a phytoplankton strain reads `Plantae › … › Heliophyton …`; etc.
