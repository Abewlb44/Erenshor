# AscendantRealms

An experimental, community-made Erenshor mod project focused on Druid ascension, constellation progression, equipment fusion, and challenging solo gameplay.

> **Status: early foundation.** No playable mod is available yet. This repository does not include Erenshor game assets or assemblies, and gameplay hooks have **not** been verified against a particular game version.

## Development roadmap

1. Establish and verify the game's supported mod-loading approach, runtime, and API/assembly compatibility.
2. Implement a minimal loadable plugin and safe configuration/logging.
3. Build a data-driven Druid constellation system with configurable unlock requirements.
4. Add equipment fusion, validation, and save-data migration.
5. Prototype solo progression balancing and a native-feeling interface.

## Proposed project layout

- `docs/` - design notes, reverse-engineering boundaries, and compatibility checks.
- `src/AscendantRealms/` - C# mod source, after a compatible game/mod-loader target is confirmed.
- `tests/` - logic tests for progression, fusion, and save data.

## Compatibility and safety

Keep backup copies of saves before testing. Avoid bundling or redistributing copyrighted game assemblies and assets. Plugin frameworks and game-specific classes must be verified before wiring gameplay patches; speculative hooks are deliberately not included.

## First milestone

Confirm the installed Erenshor version, whether it uses a Mono or IL2CPP Unity runtime, and an appropriate mod loader (Lunaris (current community backend) or BepInEx for compatibility). Once verified, implement and test the smallest loadable plugin before modifying character stats or saves.

This is an unofficial fan-made project and is not affiliated with the game developer.
