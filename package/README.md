# The Gods Forgotten

A large overhaul of Valheim, from the loading screens to the HUD, with a modern, clean look.
Every feature can be switched on or off and tuned in the config.

## Features

### Start and loading screens
The Gods Forgotten pictures behind the main menu, world list and credits, and on the loading screen
when you enter a world, respawn or teleport. You get a different picture each time: in turn (Rotate),
at random, or always the same one (Fixed). The Valheim logo is hidden on the main menu, since the
pictures carry their own title. The loading tips and progress stay on top.
While a loading screen stays up, the loading pictures play as a slideshow, fading from one to the
next every 8 seconds (`Slideshow`, `SlideSeconds`, `SlideFadeSeconds`). Each picture carries a game tip.
The game's first screen (the big orange VALHEIM logo while the game starts) shows The Gods Forgotten
title picture instead, and the black "Loading..." screen after you pick a world shows the loading
picture, so there's no plain Valheim screen in between. Loading spinners and "Loading..." text turn blue.

Use your own pictures without rebuilding: make a `StartScreens` or `LoadingScreens` folder next to
`TheGodsForgotten.dll` and put JPG or PNG files in it. They replace the built-in pictures and are shown
in file-name order.

Config sections `[StartScreens]` and `[LoadingScreens]`.

### Menu colours
Valheim's orange-gold on the start screens becomes rune-glow blue, matching the runes in the start
screen art: the selected menu item and its arrows, the line above the menu, the small links and the
on/off switches. Pick any colour with `AccentColor`. Config section `[MenuColors]`.
The Settings window (from the main menu and in game) gets the same treatment: the gold frames around
the tabs, buttons and panel and the orange lines on the controller page turn blue. Config section
`[SettingsColors]`.

### Panel style
One panel look across the mod. The default "Ornate" look uses carved steel frames with knotwork corners over
dark stone, steel plate buttons and tabs, and stone inventory slots, all from the mod's own UI art; the "Modern"
look (`Look = Modern`) uses black see-through panels with rounded corners and a thin accent edge.
The game's wood boards on the start screens and in Settings (popups, world list, character screen bar)
are replaced by it, the main menu's buttons sit on one, and the saga card and character list use it
too. Config section `[PanelStyle]`.

### In-game colours
The same look in the game's own windows (the Esc menu and its popups, inventory and crafting): black panels instead
of wood, the accent colour instead of gold and orange (frames, titles, the selected recipe, item
stats). Item icons keep their colours. The Esc menu gets a panel behind its buttons, and the game's
notifications ("New build piece", messages, status effect timers) turn blue. Config section `[InGameColors]`.

### Main menu cleanup
A cleaner main menu: hides the Merch Store button, the links in the bottom left corner (Changelog,
EULA, Show Player.log) and the "You are playing a modded version" notice. Each can be switched back
on. Config section `[MainMenu]`.

### Character screen
A redesigned character selection screen:
- **Backdrop:** your character stands in front of The Gods Forgotten art (an aurora-lit stone plaza)
  instead of the campfire, lit by two flickering torch lights and a soft aurora glow. Move and size the
  character to line them up with the picture. Use your own picture by putting a JPG or PNG in a
  `CharacterScreen` folder next to the DLL.
- **Saga card:** a panel beside the character with their story so far: when the saga began, time in
  the world, deaths, enemies and Forsaken slain, distance travelled and sailed, pieces built, items
  crafted, and their best skills. Choose which stats to show and in what order.
- **Character list:** every character in a list down the side; click one, or use the Up/Down arrow keys.
- **Style:** hides the Cloud/Local save notice, shows the name in the accent colour, and lets you rename
  the buttons (Start reads "Begin your saga" by default).

Config sections `[CharacterBackdrop]`, `[SagaCard]`, `[CharacterList]` and `[CharacterScreenStyle]`.

### Ancient paths
Old dirt paths between the world's locations, as if people walked them long ago, made when a world is
first loaded. The spawn stones, boss altars, Haldor, Hildir, villages, crypts, towers and other important
places on each island are joined by worn paths that follow the land, wind around steep hills and water,
and meet and share the way where they can. The paths wander a little in width and the dirt is patchy at
the edges (`WornEdges`), the ground is only partly levelled (`Flatten`), and trees and rocks are kept off.
- **Abandoned villages and farms:** paths run right into the middle of the abandoned villages and farms
  (`Settlements`), and some of the lone abandoned houses, cabins and ruins get a short side path to the
  nearest path or village (`SideLocations`, `SideChance`, `SideRange`).
- **Mines:** every mine from the OreMines mod gets its own branch path to the nearest path or village
  (`BranchLocations`, `BranchRange`); add other locations there by name to give them branches too.
- **New and modded locations:** locations added later (a game update, a location mod such as Expand
  World Data, or the `genloc` command) are joined to the nearest path automatically, when the world loads
  or as soon as they appear. Locations the mod doesn't know get a path if they are big enough, and you
  can add any by name with priorities (`ExtraLocations`) or leave some out (`ExcludeLocations`). Big location mods
  such as More World Locations work too: their taverns, ports and traders come first, and only a few new
  places per island are joined at a time (`MaxNewLocationsPerIsland`).
- **How many:** up to 8 important places per island are joined (`MaxLocationsPerIsland`) and about a third
  of the lone houses get a side path (`SideChance`). Every path reshapes the ground it crosses, and the game
  rebuilds that ground whenever the land loads, so more paths can mean more stutter on slower PCs.
- Paths appear in land nobody has visited yet (the game only builds each piece of land once), so they
  show best in a new world or unexplored areas. The plan is saved per world in
  `BepInEx/config/TheGodsForgotten/Paths/`.
- Console (with `devcommands`): `tgf_paths info`, `tgf_paths map` (pins along the paths),
  `tgf_paths link` (link new locations now), `tgf_paths pave 1` (press paths into explored land around you).
- Only the server (or the host in single player) needs the feature on; everyone sees the paths.

Config section `[Paths]`.

### Forgotten gods' runestones
Every runestone glows rune blue instead of red, and every lore stone belongs to a forgotten god: looking at it
shows its god, such as "Stone of Hrafnir, Keeper of Axes", and the gift it gives.
- **Skill gift:** the first time a character reads a stone, it raises one skill by a level (`LevelsPerStone`).
  Each stone pays out once per character. The game's lore text no longer shows (`HideLore`), and once you
  have a stone's gift it can't be read again (`ReadOnce`).
- **Fits the land:** each stone's skill is picked from the skills that suit its biome (Axes and Run in the
  Meadows, Bows and Sneak in the Black Forest, Blocking in the Swamp...), from the world seed, so it is the same
  stone for everyone on a server. Each skill has its own god, named from the world seed. Change the lists in
  `[Runestones.Skills]`.
- **Favour:** every 5 stones read (`MilestoneEvery`), the god of that stone grants a lasting favour: that
  skill learns 5% faster (`MilestoneXpBonus`), up to 25% per skill (`MaxXpBonus`).
- **Choose your gift:** after reading 3 stones of one god (`ChooseAfter`), their next stone lets you pick the
  skill yourself: press Shift + E on the stone to change it, then read it.
- Only the lore stones give gifts. Vegvisirs (the stones that mark a boss) and the start temple's boss stones
  just turn blue.
- Console (with `devcommands`): `tgf_runestones info` (what you have read), `tgf_runestones reset` (forget it
  all, for testing), `tgf_runestones look` (what the nearest stone is made of, if one stays red).
- Only the player needs the feature on, not the server.

Config sections `[Runestones]` and `[Runestones.Skills]`.

### Creature factions
Creatures keep to their own kind instead of following the game's fixed factions.
- **Each kind keeps to its own** (`KindsKeepToOwn`): wolves stay with wolves, greydwarfs with greydwarfs, and
  they leave other kinds alone unless one hits them. Then they fight back for 30 seconds (`FightBackSeconds`).
- **Families** (`Families`): variants count as one kind, so elites, shamans and archers stand with their own
  (Greydwarf_Elite and Greydwarf_Shaman are greydwarfs, GoblinBrute is a goblin). Any creature not in the list
  belongs to its spawn name up to the first `_` (Wolf_cub is a wolf).
- **Stray hits start fights** (`StrayHits`, `GrudgeRange`): a greydwarf swinging at you can hit a boar in the
  way. Then every boar within 30 m goes after the greydwarfs, and the greydwarfs fight back.
- **Hate everyone** (`HateEveryone`): trolls, bears (Bjorn, Unbjorn), bats and deathsquitos attack every other
  creature.
- **Your own factions:** `BepInEx/config/TheGodsForgotten.Factions.txt` (made with switched-off examples the
  first time) lets you make factions, put creatures in them by spawn name, and set who they count as
  friends, enemies or neutral, plus which game faction they act like. Works for creatures from other mods,
  such as Monstrum, too.
- Players, tamed animals, packs, angry Dverger and bosses follow the game's normal rules.
- Console: `tgf_factions` (creatures near you, their spawn names and factions), `tgf_factions reload` (re-read
  the factions file), `tgf_factions list` (the factions in use).
- In multiplayer, every player should have the same settings and factions file.

Config section `[Factions]`.

### No skill drain
Dying no longer lowers your skills (`SkillLossPercent`, 0 = no loss, 100 = the game's normal loss), and the
"No skill drain" timer after a death no longer shows, since there's nothing to protect (`HideNoDrainTimer`).
The world setting that resets all skills on death still works as set.

Config section `[SkillDrain]`.

### Quality tiers
Every weapon, bow, shield and armour piece you craft comes out with a random quality tier. Bad rolls happen:

| Tier | Damage / armour / block / parry | Durability | Stamina per attack | Weight | Chance |
|---|---|---|---|---|---|
| Cursed | -15% | -25% | +15% | +10% | 10% |
| Forsaken | -7% | -10% | +7% | +5% | 15% |
| Common | 0 | 0 | 0 | 0 | 35% |
| Blessed | +5% | +10% | -5% | -3% | 20% |
| Hallowed | +10% | +20% | -10% | -6% | 12% |
| God-touched | +15% | +30% | -15% | -10% | 6% |
| God-forged | +20% | +40% | -20% | -15% | 2% |

On axes and pickaxes, more damage also means faster chopping and mining. The tier shows in colour in front of
the item's name, with a line in the tooltip listing what it changes. Upgrading an item keeps its tier, and the
Upgrade tab shows the tier in the list, the name and the stats (`ShowWhenUpgrading`). Gear you
already own or find as loot has no tier and works as normal (Common). The tier is saved on the item, so it
stays when you store, drop or trade it.

Config section `[QualityTiers]` (`Weapons`, `Bows`, `Shields`, `Armour`, `CraftMessage`, `ShowCommon`), plus one
section per tier, such as `[QualityTiers.Blessed]`, with `Name`, `Chance`, `Power`, `Durability`, `Stamina`,
`Weight` and `Colour`.

### Reforging Station
Not happy with an item's quality tier? Build a Reforging Station with the hammer (Crafting tab, 10 wood, 10 stone and
4 leather scraps, under a roof, near a workbench) and roll the tier again. Use the station, click a weapon, bow, shield
or armour piece in your inventory and press Reforge.

- The new tier is random, with the same chances as crafting. It can be better or worse, and you keep what you get.
- It costs 25% of what the item takes to make (`CostPercent`), each ingredient rounded up, at least 1.
- The item keeps its upgrade level and how worn it is.
- The window shows the item, the cost and what you own and the chance of each tier. The result stays a surprise until
  the reforge is done.
- It takes wood, stone, flint and leather gear. [Station upgrades](#station-upgrades) open the later ages, and
  `HighestAge` sets what it takes without them.

Config section `[ReforgingStation]` (`BuildCost`, `NeedsRoof`, `CostPercent`, `ReforgeTime`, `AlwaysChange`,
`HighestAge`, `WindowScale`, `DetailedModel`). `[ReforgingStation.Ages]` lists which ingredients belong to which age. In multiplayer,
everyone needs the mod to see the station.

### Runic Imbuing Table
Put magic on your gear. Build the table with the hammer (Crafting tab, 20 stone, 10 fine wood and 2 surtling cores, near a
workbench).

- **One enchantment per star.** An item without a star can't be imbued. One star holds one enchantment, two stars two, and
  so on.
- **Reroll until you like it.** Use the table, click an item in your inventory and press Imbue. It gets a random enchantment
  from the list for that kind of item. Press Reroll for another one.
- **Lock it in** (press twice) to keep it for good. Then you can start on the next one if the item has another star.

An enchantment works right away, locked in or not. Quality tier and wear stay the same, and upgrading an item keeps its
enchantments and makes room for one more. No enchantment comes twice on the same item.

| Item | Enchantments |
|---|---|
| Swords and other weapons | Sharpness, Fire Aspect, Knockback, Looting, Smite, Poison, Lightning, Frost, Goliath Killer, Torchlight, Unbreaking |
| Axes | The same, and Efficiency and Fortune |
| Bows and crossbows | Power, Punch, Flame, Looting, Smite, Poison, Lightning, Frost, Goliath Killer, Torchlight, Unbreaking, and Faster Reload on crossbows |
| Helmet, cape, chest, legs | Protection, Fire, Projectile, Poison, Frost and Lightning Protection, Less Stamina Use, More HP, Torchlight, Unbreaking |
| Shields | The same as armour, and Blocking |
| Pickaxes | Efficiency, Fortune, Less Stamina Use, Torchlight, Unbreaking |

| Enchantment | What it does |
|---|---|
| Sharpness, Power | +10% damage (Power counts the arrow too) |
| Fire Aspect, Flame, Frost, Lightning | +10% of the weapon's damage as fire, frost or lightning |
| Poison | +30% as poison (poison doesn't add up in the game, so it needs more) |
| Knockback, Punch | pushes 60% or 100% harder |
| Looting | +25% loot from creatures you kill |
| Smite | +25% damage to skeletons, draugr, ghosts, wraiths and charred |
| Goliath Killer | +20% damage to creatures at least 1.5 times your size |
| Faster Reload | crossbows reload 25% faster |
| Efficiency | +25% damage to trees (axe) or to stone and ore (pickaxe) |
| Fortune | +25% wood (axe) or stone and ore (pickaxe) |
| Blocking | +10% block power |
| Protection | 4% less damage from everything, for each piece |
| Fire, Projectile, Poison, Frost, Lightning Protection | 25% less of that damage for each piece, at most 75% |
| Less Stamina Use | 3% less for each piece you wear. On a pickaxe, 15% less for each swing |
| More HP | +10 health for each piece |
| Unbreaking | +50% durability |
| Torchlight | glows like a torch while you hold or wear it |

**Armour sets:** when helmet, cape, chest and legs all have the same protection against fire, frost, poison, lightning or
projectiles, you are immune to it. A piece can only have one of these five, so a set is immune to one type. A shield
helps with the 25% steps, but isn't part of the set.

**Runic Essence** is what you pay with, and it only comes from trophies. Open the table's Trophies page, pick a trophy, choose
how many and press Extract. There is one kind of essence for everything:

| Land | Essence for a common, uncommon and rare trophy | Imbue or reroll for gear of that land |
|---|---|---|
| Meadows (wood, stone, flint, leather) | 1 | 3 |
| Black Forest (bronze) | 2, 3, 4 | 6 |
| Swamp (iron) | 3, 5, 6 | 9 |
| Ocean | 16 (serpent) | - |
| Mountains (silver) | 5, 8, 10 | 15 |
| Plains (black metal) | 8, 12, 16 | 24 |
| Mistlands | 12, 18, 24 | 36 |
| Ashlands | 16, 24, 32 | 48 |

With the mod Monstrum installed, its trophies work too: Snarler 1, Razorback 3, Black Bear 4, Rotting Elk and Rotmaw 5, Bloodgill
and Grizzly Bear 8, Obsidian Golem 10, Prowler 12, Frozen Soul 36, Snowmauler 48. Monstrum isn't needed for anything.

Boss trophies, quest trophies and any trophy that isn't in the lists can't be used. Only trophies in your own inventory
count. Locking in is free. Essence in nearby chests counts too, with crafting from chests (`[CraftFromChests]`) on. The
table opens later ages the same way as the Reforging Station, with the same [upgrades](#station-upgrades).

Config sections: `[ImbuingTable]` (`BuildCost`, `NeedsRoof`, `DetailedModel`, `ImbueTime`, `AlwaysChange`, `EnchantmentsPerStar`,
`FullSetIsImmune`, `WindowScale`), `[ImbuingTable.EssenceCost]` (price per age), `[ImbuingTable.Trophies]` (which trophies count
and what each gives), `[ImbuingTable.MonstrumTrophies]` (the same for Monstrum),
`[ImbuingTable.Essence]` (`StackSize`, `Weight`) and one per enchantment, for example
`[ImbuingTable.Looting]`, with its `Chance`, `Power` and `Colour`. In multiplayer, everyone needs the mod to see the table
and the glow, and for Looting, Fortune and Projectile Protection to always work.

### Station upgrades
The Reforging Station and the Runic Imbuing Table start with wood, stone, flint and leather gear. Six pieces you build
near them (hammer, Crafting tab, near a workbench) open the later ages. One set serves both tables.

| Piece | Opens | Costs |
|---|---|---|
| Anvil | Bronze | 10 wood, 5 copper, 5 bronze |
| Tool Stand | Iron | 10 fine wood, 5 iron, 5 leather scraps |
| Polishing Stand | Silver | 10 fine wood, 10 stone, 5 silver |
| Quench Basin | Black metal | 10 fine wood, 10 stone, 5 black metal |
| Precision Stand | Mistlands | 10 black marble, 10 Yggdrasil wood, 3 refined eitr |
| Flametal Heat Station | Ashlands | 15 grausten, 10 ashwood, 5 flametal |

- A piece counts for every table within 10 m (`Range`). Two of the same piece count once.
- They open in order, so iron gear needs the anvil and the tool stand. `InOrder` off lets each piece open its own age.
- Point at a piece to see which tables it reaches. A table's window says what it takes and which piece is missing.

Config section `[StationUpgrades]` (`Range`, `InOrder`, `DetailedModels` and a cost for each piece, such as `AnvilCost`).
`DetailedModels` off gives simpler models that take less graphics memory. In multiplayer, everyone needs the mod to see the pieces.

### Marks on item slots
See what an item is without pointing at it, in the inventory, in chests and on the hotbar (`Hotbar`):

- **Tier edge** (`TierEdges`): an edge in the colour of the item's quality tier. Common gear and gear with no tier
  stay plain. `EdgeWidth` and `EdgeOpacity` set the look, and each tier's `Colour` sets the colour.
- **Stars** (`Stars`): stars replace the level number. Level 1 has none, level 2 has one, level 3 has two. Above
  `MaxStars` the number comes back. `StarSize` and `StarColor` set the look.
- **Durability colours** (`DurabilityColors`): the bar is green above 75%, yellow above 50%, orange above 25% and red
  below that. Each colour can be changed. As in the normal game, the bar shows once an item is damaged.

Config section `[SlotMarks]`.

### Leftover crops at abandoned farms
The people who lived at the abandoned farms and villages harvested their fields, but now and then something
survived. Each abandoned farm or village (`FarmPlaces`, whose fields are bare dirt), and any other place with
tilled soil, has a small chance (`ChancePercent`, default 8 %) of 1 to 2 ripe
carrots, turnips or onions still growing on its soil (`MinCrops`, `MaxCrops`, `Crops`, any pickable works).
Each farm rolls once, the first time it loads, also in worlds you already explored. A picked crop is gone.
`OnlyPlaces` limits it to some places by name. Console: `tgf_crops` (the place you stand in, its ground
(tilled, dirt, cleared, paved) and whether it had its roll), `tgf_crops grow` (grow crops there now, needs devcommands).

Config section `[LeftoverCrops]`.

### Hide the "cheated" note
Items made while devcommands or no-cost crafting was on show a grey "made with cheats" line in their tooltip.
This hides that line. The game still remembers the item was cheated for achievements. Config section `[CheatedNote]`.

### Shipwreck treasure
Shipwrecks are rare, so their chests are now worth finding. Every unopened shipwreck chest holds 150 to 300
coins (`CoinsMin`, `CoinsMax`) plus 3 to 5 treasures (`PicksMin`, `PicksMax`), and the treasure list grows as
the world's bosses fall: amber, amber pearls, rubies, a silver necklace and bronze nails from the start; iron
nails, chain and iron after The Elder; silver, serpent scales, chitin and a rare serpent trophy after Moder;
black metal and linen thread after Yagluth. Every list is one config line (`StartItems`, `ElderItems`,
`ModerItems`, `YagluthItems`, written `Prefab:min-max:weight`), so items can be changed without a new build.
Chests you already opened keep their old loot.

Config section `[ShipwreckLoot]`.

### Instant loot
Creatures drop their loot the moment they die, at the spot where they died, instead of a few seconds later when the
body vanishes. Loot no longer ends up wherever the body rolled to, and amounts and chances stay the same. In multiplayer,
every player should have it on.

Config section `[InstantLoot]`.

### Crossbows stay loaded
A loaded crossbow stays loaded until you fire it, even after switching weapons, swimming, putting it in a chest or
logging out. Each crossbow remembers this for itself. Reloading takes as long as in the normal game.

Config section `[CrossbowMemory]`.

### Floating ore breaks
Ore, rocks and other breakable things that are no longer connected to the ground break on their own and drop their
loot. Dig out what holds a big deposit up, and the rest of it comes down at once. This also works on things made of
one piece, such as tin, obsidian and deposits nobody has hit yet, when you dig the ground away under them
(`SingleObjects`). Things the world made floating are left alone, and dungeons and caves work as in the normal game.
If pieces break that look held up, raise `ContactTolerance`. If floating pieces stay, lower it.

Config section `[OreSupport]`.

### Building and repairing
- **Build anywhere** (`[BuildAnywhere]`): build in dungeons, caves and crypts (`AllowInDungeons`), and in the no-build
  zones around villages, traders and dungeon entrances (`AllowInNoBuildZones`).
- **Stations without a roof** (`[NoRoofStations]`): crafting stations, fermenters and smelters work out in the open.
  Stations that need a fire still need one. `IgnoreExtensionSpacing` (off) also lets station upgrades stand close together.
- **Deep digging** (`[DeepDigging]`): dig down to 32 m below the original ground instead of 8 m (`MaxDigDepth`), and
  choose how high ground can be raised (`MaxRaiseHeight`, 8 m as normal). In multiplayer, every player needs the mod to
  see deep holes.
- **Area repair** (`[AreaRepair]`): one hammer repair fixes every damaged piece within 10 m (`Radius`). Wards and the
  needed crafting station still count (`RequireStation`), and the hammer wears once per swing (`DurabilityPerPiece`).
- **Station repair** (`[StationRepair]`): opening a crafting station repairs everything it can repair, worn or in your
  bags (`OnlyEquipped`), with the normal Crafting skill gain.
- **Eternal flames** (`[EternalFlames]`): fires, torches and braziers you build never run out of fuel. Fires that belong
  to the world keep burning down unless you turn `OnlyPlayerBuilt` off.

### Stamina and floating items
- **Free tool stamina** (`[FreeToolStamina]`): building, repairing, hoeing and planting cost no stamina. Each has its
  own switch (`Building`, `Repairing`, `Hoeing`, `Planting`).
- **Free sneaking** (`[FreeSneak]`): sneaking costs no stamina when nothing hostile is within 30 m (`Radius`). Wild
  animals count too, so stalking prey still costs stamina (`AnimalsCount`).
- **Floating items** (`[FloatingItems]`): dropped items float on water, except stone and metal ones and gear made from
  them (`SinkKeywords`, `CheckRecipes`). Changes here need a restart.

### Swimming and diving
- **Swimming** (`[Swimming]`): you swim faster as your Swim skill grows, up to twice as fast at skill 100
  (`MaxSpeedMultiplier`), and use less stamina. Hold the run key to swim 1.6x faster for twice the stamina (`FastSwim`).
  Stop and tread water to get stamina back (`TreadWaterNormalRegen`). The skill levels 1.5x faster (`SkillXpMultiplier`).
- **Diving** (`[Diving]`): hold Left Ctrl (`DiveKey`, or the crouch button on a controller) to go down and Space to go
  up. Let go and you stay at that depth. Being under water uses 3 stamina a second (`StaminaDrainPerSecond`), on the sea
  floor too, and at 0 you start to drown. `MaxDiveDepth` sets a limit.
- **Under water** (`[UnderwaterView]`): the view gets a water-coloured fog. `FogColor`, `FogDensity` and `Brightness`
  change how it looks.

### Trees grow back
Leave the stump of a felled tree in the ground and it turns into a sapling after about 3 in-game days (`StumpDays`),
then into the same tree again about 2 days later (`SaplingDays`). Each stump differs a little (`RandomVariance`), and
time passes while you sleep or are elsewhere. Remove the stump, or the sapling, to keep the ground clear. Growth waits
while something is built on the spot (`BlockRadius`). Trees without a sapling, such as swamp trees, come straight back
from the stump after both times. Stumps cut before you had this feature grow back too (`OldStumps`), and
`ExcludedTrees` lists trees that never do. In multiplayer, everyone should have the mod.

Config section `[RegrowTrees]`.

### Craft several at once
Config section `[CraftSeveral]`.
- Beside the Craft button you choose how many to make: `-`, `+` and `Max`, with the most you can make right now shown
  behind the amount. The material list shows the cost of all of them.
- The items are made one at a time: each run of the bar takes one item's materials and gives one item. Cancel, Esc or
  Tab stops, and you keep what is already made. `SecondsPerItem` (2) sets how long each takes.
- Shift+click changes the amount by 10 (`ShiftStep`), Ctrl+click goes to the most or back to 1. On a controller: D-pad
  left and right, with LT for bigger steps and RT for the most (`ControllerButtons`).
- It replaces the game's own "Craft x 5" on Shift (`ReplaceCraftX5`). Several weapons each get their own quality tier.
- `MaxAmount`, `CapToAffordable` and `ControlsWidth` set the limits and the room for the buttons.

### More hearth sizes
Config section `[HearthSizes]`.
- The hammer has three more hearths, right after the normal one (which is about 4x3): 4x4 for 20 stone, 4x2 for 10 and
  2x2 for 5. They need a stonecutter and give the same comfort and warmth as the normal hearth.
- Flames, smoke, light and the part that burns you fit the size of the hearth (`FitFlames`).
- `Sizes` is the list, written `width x depth : stone`, from 1 to 10 metres. Add `3x3:12`, for example. Taking a size off
  the list only hides it from the hammer: hearths you placed stay.
- In multiplayer, everyone needs the mod to see these hearths. Without the mod they are gone from view.

### Coal Bin
Config sections `[StoragePieces]`, `[StoragePieces.Coal]` and `[StoragePieces.Pickup]`.
- An open bin that links charcoal kilns to smelters. Build it near a workbench: Furniture tab, 25 wood and 4 bronze nails
  (`CoalBinRecipe`). It opens like a chest with 18 slots (`CoalBinWidth`, `CoalBinHeight`) and only takes coal (`CoalOnly`).
- Coal from the 4 closest kilns within 8 m goes straight into it (`CatchKilnCoal`, `MaxKilns`, `LinkRange`). When it's full,
  coal drops from the kiln as usual.
- The 4 closest smelters or blast furnaces within 8 m take their coal from it (`FeedSmelters`, `FeedBlastFurnace`,
  `MaxSmelters`). They hold 10 more coal (`CoalBinExtraFuel`) and work 10% faster (`CoalBinSpeedPercent`). A second bin
  doesn't add to that.
- The coal shows as a heap: empty, 1/3, 2/3 or full (`ShowCoal`, `FillSteps`). Glowing lines show what a bin is linked to.
- Coal that lies within 4 m for 5 seconds is picked up (`PickUpFromGround`, `Range`, `Delay`, `ScanInterval`).
- `CoalBinEnabled` turns it off. Bins you built then stay as plain chests. In multiplayer, everyone needs the mod.

### HUD panel
One carved steel panel in the lower left instead of the game's separate health, stamina, eitr, adrenaline, food and
Forsaken power displays. Config section `[HudPanel]`; changes apply right away.
- **Boss diamond:** a portrait of the boss whose power you have selected. A dark sweep and a timer cover it while the power
  recharges. A power from another mod shows its own icon.
- **Bars:** health and stamina always, eitr and adrenaline only while your food or gear gives you some (`ShowNumbers`,
  `EmptyFlash`).
- **Small diamonds:** the three foods you have eaten with their time left (`ShowFood`), and in a second row above them up
  to three kinds of mead you carry, hotbar first, with how many or the time until you can drink that kind again (`ShowMeads`).
  `SmallDiamondSize` sets their size, and `TwoRows` off puts all six in one long row.
- `Position`, `Scale`, `BarNumberSize`, `SmallNumberSize`, `NumberColor` and `NumberShade` change the look. `MoveChat` keeps the chat window above
  the panel. `HideGameBars` off shows the game's own displays as well.

### Map frame, clock, status rows, compass and pickup notices
The rest of the HUD in the same steel art. Every piece has its own config section with an `Enabled` switch, and changes
apply right away.
- **Map frame** (`[HudMinimap]`): a carved edge around the small map.
- **Clock** (`[HudClock]`): the day and time under the small map. The sun rises at 6:00 and sets at 18:00. `TwelveHour`
  shows 1:25 PM instead of 13:25, and `ShowDay` hides the day number.
- **Status rows** (`[HudStatus]`): Rested, Wet, Cold and other effects under the clock, with their name and time left.
  After `RowsPerColumn` rows, or when it reaches the pickup notices, the list goes on in a second column.
- **Compass** (`[HudCompass]`): turns with the camera, north in blue. `Degrees` sets how much of the horizon it shows.
  It hides while a boss's health bar or a raid's name is at the top (`HideForBars`).
- **Pickup notices** (`[HudPickups]`): what you pick up, in the lower right corner. More of the same item adds to its
  plate. `Seconds` and `MaxPlates` set how long and how many.

## Install
Install with a mod manager (Thunderstore / r2modman), or copy `TheGodsForgotten.dll` into
`BepInEx/plugins/TheGodsForgotten/`.

## Config
All settings are in `BepInEx/config/clw79.TheGodsForgotten.cfg`, one section per feature, each with an
`Enabled` switch. Settings can also be changed in game with ConfigurationManager (F1).
