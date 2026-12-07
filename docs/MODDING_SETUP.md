# Modding setup and validation

## Current community ecosystem (December 2026)

- Community Erenshor modding guide: https://steamcommunity.com/sharedfiles/filedetails/?id=3485536525
- Lunaris: the modding guide's September 2026 update describes a newer backend that replaces BepInEx for new setups and supports legacy BepInEx mods.
- Erenshor Vault: https://erenshorvault.app/ — community mod catalog mentioned in the guide.
- Existing Erenshor BepInEx variant: https://github.com/et508/Erenshor.BepInEx
- Thunderstore Erenshor community: https://thunderstore.io/c/erenshor/

These are external community resources, not code that belongs to this project. Check releases and compatibility against the user's installed game build before installation.

## Foundation checklist

1. Record the game's installed version, platform, Unity runtime and assembly layout.
2. Select Lunaris or a verified BepInEx compatibility target; avoid assuming the two have identical native APIs.
3. Create a minimal plugin that logs successful initialization.
4. Test startup and shutdown against a *backup* of the game install/saves.
5. Only then identify gameplay hooks for character progression, skills, equipment and save persistence.
6. Add off-game tests for constellation unlock rules, fusion recipes and migration.

## Design constraints

- Do not commit proprietary Erenshor assemblies or game assets.
- Avoid patches that alter character progression or save files before compatible serialization is confirmed.
- Keep mechanics separate from integration code so balance rules can be tested independently.
- Record test results and supported game versions in the repository before claiming functionality.

## Status

Project scaffold/documentation only. The mod is not yet compiled, installed or play-tested.
