# Painted Reaver icons

The Paladin and Druid icons are painted art from an image generator. The Reaver sheets drawn by
`Generate-ReaverIcons.ps1` are flat vector shapes. To bring the Reaver up to the same standard:

1. Generate each picture below with an image generator. Square output, 512 px or larger.
2. Save each one into a folder with the file name given (`.png` or `.jpg`).
3. Run `Assemble-ReaverSheets.ps1 -Source <that folder>`. It crops, resizes and places each picture
   into the two sheets the mod loads, and keeps the current icon for any file you have not made yet.
4. Rebuild and install as usual.

## Spell icons (40): match the Paladin keystone icons

Put this style text before every subject:

> Fantasy RPG ability icon, square, painted digital art in the style of classic MMORPG spell icons.
> Thick ornate polished gold rounded-square frame, dark background, one bold central subject with
> dramatic rim lighting and glowing magical energy, rich saturated colours, high detail, crisp edges,
> no text, no letters, no watermark.

Family colours: **Void** deep violet and black, **Shadow** midnight blue and silver,
**Blood** crimson and dark red, **Dread** spectral teal and bone white.

| File | Spell | Subject (add after the style text) |
|---|---|---|
| `01-void-edge.png` | Void Edge | a sword wreathed in crackling violet void energy, a dark rift trailing its edge, void family |
| `02-rift-cleave.png` | Rift Cleave | a heavy two-handed greatsword splitting the air open into a glowing violet rift, void family |
| `03-veilstep.png` | Veilstep | a hooded assassin stepping out of a swirl of blue shadow behind a silhouette, shadow family |
| `04-severing-ambush.png` | Severing Ambush | two curved daggers crossing in a flash, droplets of blood, from darkness, shadow family |
| `05-gorge.png` | Gorge | a brutal blood-soaked axe biting down, crimson mist rising, blood family |
| `06-crimson-tide.png` | Crimson Tide | a sweeping wave of blood curling like a scythe arc, blood family |
| `07-call-of-suffering.png` | Call of Suffering | a glowing teal skull howling, sound rings spreading outward, dread family |
| `08-shared-doom.png` | Shared Doom | two spectral chains linking two glowing teal skulls, dread family |
| `09-hexing-strike.png` | Hexing Strike | a blade striking through a glowing violet hex circle, void family |
| `10-unmaking.png` | Unmaking | a figure dissolving into violet void shards, a black sphere at the centre, void family |
| `11-null-mantle.png` | Null Mantle | a silver shield with a swirling violet void core, energy absorbing into it, void family |
| `12-backlash.png` | Backlash | a void-charged shield releasing a radiant violet shockwave, void family |
| `13-weave-of-ruin.png` | Weave of Ruin | strands of violet void energy woven into a cursed lattice, void family |
| `14-collapse.png` | Collapse | a violet star imploding into a black hole, debris pulled inward, void family |
| `15-void-lance.png` | Void Lance | a glowing violet spear of void energy flying forward, void family |
| `16-event-horizon.png` | Event Horizon | a black sphere ringed by a violet accretion disc on the ground, void family |
| `17-reapers-mark.png` | Reaper's Mark | a glowing blue eye inside a red targeting sigil, shadow family |
| `18-final-cut.png` | Final Cut | a reaper's scythe mid-swing with a bright silver arc, shadow family |
| `19-twin-fangs.png` | Twin Fangs | two serpent-fang daggers crossed, blue shadow smoke, shadow family |
| `20-shroud.png` | Shroud | a hooded figure fading into blue-black smoke, only glowing eyes visible, shadow family |
| `21-atrophy-blade.png` | Atrophy Blade | a dagger dripping sickly green venom, withered leaves, shadow family with green poison |
| `22-wither.png` | Wither | a dead branch blackening and crumbling, green rot spreading, shadow family with green poison |
| `23-shadow-echo.png` | Shadow Echo | a blade followed by two translucent blue shadow copies of itself, shadow family |
| `24-soul-rend.png` | Soul Rend | claws tearing a glowing blue soul wisp out of a body, shadow family |
| `25-reaving-arc.png` | Reaving Arc | a giant crimson crescent slash sweeping in a full arc, blood family |
| `26-grave-quake.png` | Grave Quake | a tombstone splitting as the ground cracks with red light, blood family |
| `27-soul-brand.png` | Soul Brand | a glowing crimson rune brand burned into a soul, blood family |
| `28-reapers-ascension.png` | Reaper's Ascension | a winged skull crowned in red light rising, souls swirling, blood family |
| `29-gravebreaker.png` | Gravebreaker | a massive maul smashing a gravestone, red sparks, blood family |
| `30-marrow-crush.png` | Marrow Crush | a bone cracking under a heavy gauntlet, crimson burst, blood family |
| `31-devour.png` | Devour | a monstrous jaw of fangs closing, crimson glow inside, blood family |
| `32-blood-pact.png` | Blood Pact | a drop of blood at the centre of a glowing pentagram seal, blood family |
| `33-dread-howl.png` | Dread Howl | a spectral wolf skull roaring teal fear outward, dread family |
| `34-instill-terror.png` | Instill Terror | a single huge teal eye glaring from darkness, spikes of light around it, dread family |
| `35-soul-barrier.png` | Soul Barrier | a ghostly teal shield formed from circling souls, dread family |
| `36-undying.png` | Undying | a golden ankh glowing teal, a soul refusing to leave, dread family |
| `37-mutual-torment.png` | Mutual Torment | two crossed spectral chains with a star of pain where they meet, dread family |
| `38-atonia.png` | Atonia | a cracked shield with a teal star, frozen fear, dread family |
| `39-dark-ritual.png` | Dark Ritual | a black candle with a teal flame on a ritual circle, dread family |
| `40-emit-vitae.png` | Emit Vitae | a glowing heart radiating teal light outward to allies, dread family |

## Atlas node icons (20): match the Druid constellation medallions

Put this style text before every subject:

> Circular fantasy medallion icon, painted digital art, a single subject centred in a round dark
> starry background, soft painterly lighting, rich colour, high detail, thin dark rim,
> transparent or plain black outside the circle, no text, no letters, no watermark.

| File | Stat | Subject |
|---|---|---|
| `node-00.png` | Void damage | a violet void orb with crackling purple energy |
| `node-01.png` | Melee damage | a crossed sword and axe gleaming |
| `node-02.png` | Health | a glowing red heart wrapped in thorns |
| `node-03.png` | Armor | a dark steel breastplate with a violet gem |
| `node-04.png` | Periodic damage | a dripping blade surrounded by an hourglass glow |
| `node-05.png` | Magic resistance | a rune shield deflecting arcane sparks |
| `node-06.png` | Void resistance | a silver ward ring swallowing violet energy |
| `node-07.png` | Regeneration | a beating heart wrapped in a green-gold spiral |
| `node-08.png` | Mana | a blue crystal vial glowing with mana |
| `node-09.png` | Cast speed | a winged hourglass with blue sand |
| `node-10.png` | Buff potency | a teal soul flame on an altar |
| `node-11.png` | Poison damage | a green venom drop with a serpent |
| `node-12.png` | Poison resistance | a silver antidote vial with green leaves |
| `node-13.png` | Elemental resistance | fire, frost and lightning circling a shield |
| `node-14.png` | Reaver sigil (spare) | a violet scythe crossed with a skull |
| `node-15.png` | Unassigned node | a faint violet star |
| `node-16.png` | Strength | a clenched armoured fist |
| `node-17.png` | Endurance | a mountain inside a shield |
| `node-18.png` | Intelligence | an open eye made of starlight |
| `node-19.png` | Wisdom | an owl with glowing eyes |
