# Phase 2: Druid Ascension

The first increment implements a standalone progression model with 12 talents, five ranks each, one point per rank, and three prerequisite ranks to unlock subsequent talents. Reset refunds allocated points. Effect descriptions are proposals only; no combat modifiers are applied.

## Integration gates

- Verify Phase 1 initialization in the game log.
- Inspect actual game APIs for class identity, spell damage, healing, companions, and character identity.
- Define point earning and per-character persistence with the player before enabling them.
- Add an in-game interface and validate allocation, reset, and save isolation.
- Apply combat modifiers individually with tests for stacking, caps, and non-Druid characters.

The initial values are provisional balance choices, not verified Erenshor mechanics. The progression model is not connected to the plugin lifecycle yet. No original saves are modified.
