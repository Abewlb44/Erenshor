# Ascendant Realms

Ascendant Realms 0.7.62 is a Lunaris mod for Erenshor. It adds the Grand Atlas, Druid and Paladin keystones, spell mastery and rebirth, equipment and scroll fusion, enchanting, inventory bags, Heroic progression, dungeon loot and clearance chests, a combat meter, and Well Travel.

## Build and install

Use your local Windows Erenshor installation, Lunaris, the .NET SDK, and a compatible Harmony assembly. Set `HarmonyPath` to your local `0Harmony.dll`. Heroic progression can use the installed Heroic Evolution Slots provider. To embed the engine as in the tested build, set `HeroicEnginePath` to your local copy of that engine.

```powershell
dotnet build src/AscendantRealms/AscendantRealms.csproj -c Release "-p:HarmonyPath=$env:HarmonyPath"
```

The default game path is the Steam installation under Program Files (x86). Pass `-p:GameDir=...` for a different installation. The build outputs `src/AscendantRealms/bin/Release/net48/AscendantRealms.dll`. With Erenshor closed, install that DLL under the game's `plugins` directory, or run `BuildAndInstall.bat` with the same environment variables.

The source includes the mod art and its Nunito font license. Game assemblies and third-party mod binaries are supplied by your local installation.

## 0.7.62 verification

Isolated ErenTest checks covered keystone Resonance, spell fusion, mastery rebirth, regeneration, enchantments, the combat meter, Heroic scroll drops, cross-zone Well Travel, Druid and Paladin combat, and 460 Heroic items. The `PALADIN_FIXTURE` and `KRAKENGARD_FIXTURE` build symbols enable the corresponding in-game test drivers. Use those builds with a dedicated ErenTest profile.

This is an unofficial fan-made project.
