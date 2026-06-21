# Senses & Predation — design

Status: drafted autonomously while the owner was at dinner, from a live design conversation.
Branch: `trait-architecture`. The owner should review §"Open for your call" before the near‑field
arc work; everything else is built on the decisions below.

## The thesis

**Predation is sensing.** A predator senses prey, moves up the prey gradient, and eats it — the
*same* act a grazer performs on a bloom. So instead of bolting on a predator system, we make
**sensing a real evolvable trait** and predation falls out of it. Two genes turn a herbivore into a
hunter: a tendency to eat meat (`carnivory`) and the acuity to find it (`sense`).

Nothing is seeded as a predator. Everything starts herbivorous; predation **emerges** when grazing
gets crowded and the herbivores themselves become the richest untapped food.

## Senses, grounded in morphology

Eyes are **parts on the body graph**, and three knobs are read off them:

- **Placement → arc.** The sensing cone is the union of the sensors' facing cones. Forward‑clustered
  sensors → a narrow binocular cone (a hunter's face: depth, long forward reach). Spread sensors →
  a wide panoramic arc with a rear blind spot (a prey's face: sees danger coming, can't judge range).
  The arc is never dialed; it **emerges from where evolution puts the eyes.**
- **Tuning → channels (spectra).** Each sensor is tuned to channels — *what* it can detect. Your
  sensitivity vector decides what you can even find: a creature tuned to MEAT can hunt; one tuned only
  to BLOOM cannot.
- **Range → acuity.** How far and how clearly a sensor reads a gradient.

All three cost upkeep, so nobody senses everything sharply — sensory specialization, like every other
trait here.

## Channels = fields (the "spectra")

The world's sensable signals are fields on the existing grid:

- **BLOOM** — plankton density (`PlanktonField`). Already exists.
- **MEAT** — prey/creature biomass per cell (`preyMass`, a new layer on the same grid). Added.
- *(later)* **DANGER** — local predator presence, so prey can sense and flee.
- *(later)* **VENT** — chemical plume, for rifters.

A creature navigates by reading the gradients of the channels it can sense, within arc + range, and
heads toward the one its diet wants (BLOOM if herbivore, MEAT if carnivore — weighted by `carnivory`).
A creature that can't sense its food channel can't navigate to it: it goes near‑blind and stumbles
into food by luck.

## Predation mechanics (cheap, grid‑based, O(N))

Two scratch grids, rebuilt each tick on the plankton cells:

- `preyMass[cell]`  = Σ body mass of creatures in the cell — the meat available.
- `predPressure[cell]` = Σ (`carnivory` × `sense`) of hunters in the cell — local hunting intensity.

Then, per creature:

- **Hunt (energy in):** a carnivore gains `carnivory · sense · predGain · saturate(preyMass)`. It
  grazes plankton at `(1 − carnivory)` of normal, so diet is a continuous blend, pure‑herbivore at 0.
- **Death (size as defense):** each creature suffers a predation mortality
  `predPressure[cell] · predLethality / (1 + mass + toughness)`. Small, undefended bodies die first —
  so **predation selects *for* size in prey**, reversing the metabolic race‑to‑the‑bottom into a real
  tradeoff (big enough to survive, small enough to run cheap). This is the whole point of size finally
  mattering, and it's universal, not a per‑niche feeding perk.

Energy isn't strictly conserved (the sim already has sources — sun, vents); the coupling is
"hunters eat where meat is thick, prey die where hunters are thick," which is enough for the arms race.

## The arms race, one level up

A hunter's attack is `carnivory · sense · size`; the prey's defense is `size + toughness` (and later
toxicity, sensing‑to‑flee). The *same* matched‑trait machinery as plankton ↔ grazer, now aimed at
animals — and it never settles, because every counter invites a counter.

## LOD split — the load‑bearing decision (owner: I chose (a), override me if wrong)

An arc needs a **facing**, and the LOD tiers differ:

- **Near‑field** creatures are real swimming bodies with a heading → the directional cone genuinely
  bites and is *visible* (you can watch a hunter sweep it).
- **Far data** creatures are positional, no heading → they read gradients omnidirectionally.

**(a) [CHOSEN]** Arc is a near‑field property. Far away, sensing degrades to "range + which channels,"
omnidirectional. Fits "physics only where you can see it"; costs nothing in the data tier.
**(b) [rejected for now]** Give every data creature a heading so the cone bites everywhere — truer,
but every one of ~1000 creatures must track and turn a facing every tick.

Consequence: in the data tier, sensing is **acuity + channel sensitivity** (abstract genes for now);
the **placement → arc** lives in the near‑field, where the real sensor parts exist. The abstract
`sense` gene is the data‑tier *summary* of the morphological senses; phase D grounds it in the
sensor‑part layout, the way `mass` is grounded in the body.

## Build phases

- **A — sense gene.** `sense` (acuity/range) on the data record, inherited + mutated, costs upkeep.
- **B — predation core.** `carnivory` gene (done) + prey grids (done) + hunt + size‑as‑defense death
  + diet blend. Make it *emerge* without collapsing the economy.
- **C — navigation by sense.** `Move` probes the channel its diet wants (BLOOM/MEAT by `carnivory`)
  at a range set by `sense`; sharp hunters beeline prey, blind grazers stumble.
- **D — morphological arc (near‑field).** Sensor parts on the body graph → the visible hunter's cone.
  *Most worth the owner's review — deferred to a supervised session.*
- **E — narrative.** Inspector + names describe senses and diet: *sharp‑eyed*, *panoramic*,
  *meat‑tuned*, *apex* vs *grazer*.

## Open for your call (don't need it to proceed on A–C, E)

1. **Arc LOD** — confirm (a), or do you want (b)?
2. **DANGER channel now or later** — should prey be able to *sense and flee* predators in this pass,
   or is emergent "die where hunters are thick" enough for v1?
3. **Sensor upkeep weight** — how punishing should sharp, wide, multi‑channel sensing be? (Sets how
   fast sensory specialization forces itself.)
