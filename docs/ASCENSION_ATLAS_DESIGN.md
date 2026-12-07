# AscendantRealms: Grand Ascension Atlas

Proposed target, not a playable implementation. Replace the 12-node prototype with a graph of 120 nodes across 12 constellations. Each constellation has six minor nodes, three notable nodes and one keystone. Minor nodes grant small incremental bonuses; notables change specialization; keystones introduce tradeoffs or conditional mechanics. All effects require verified game hooks before activation.

| Constellation | Theme | Proposed keystone |
|---|---|---|
| Worldroot | Health, healing | Heart of the Ancient |
| Stormcaller | Lightning | Eye of the Storm |
| Wildheart | Companions | Alpha Spirit |
| Thornweaver | Poison and DoT | Endless Blight |
| Moonwarden | Mana and casting | Lunar Cycle |
| Sunfire | Direct spell offense | Solar Ascendance |
| Ironbark | Mitigation | Living Fortress |
| Spiritwalker | Recovery and utility | Beyond the Veil |
| Starweaver | Hybrid spell scaling | Astral Convergence |
| Beastlord | Companion specialization | Primal Avatar |
| Eclipse | Risk/reward | Total Eclipse |
| Eternal Grove | Endgame sustain | Seed of Eternity |

## Graph and UI
Single pan-and-zoom star atlas, central origin, inner and outer rings, branching graph prerequisites, selectable stars, larger notable and keystone symbols, detail pane, search, refund validation, visible path highlighting. Avoid copying assets from other games. Use original procedural celestial art and classic Erenshor-inspired framing.

## Progression
Provisional target: 60 earned points, one per ascension level; minor/notable/keystone costs 1/2/3. Unlock outer paths via connected nodes and milestones. XP curve and caps require balancing against actual game data. No free test points in production. Character-specific sidecar saves with versioning and atomic writes. No modification of original game saves.

## Delivery gates
1. Data-driven graph, validation and allocation tests.
2. Zoomable atlas with readable nodes and details.
3. Verified character identity, Druid restriction, XP events and persistence.
4. Verified combat hooks, caps, stacking and keystone mechanics.
5. In-game tests, balance pass and installation package.
Existing prototype remains unchanged until implementation and testing. Do not claim final gameplay functionality from UI alone.
