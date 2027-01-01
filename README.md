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
notifications ("New build piece", messages, status effect timers) turn blue. Tooltips get the steel frame and
blue text (`Tooltips`), window titles get red wings (`TitleWings`), and the icons on the character panel are carved
steel (`TabIcons`, `TabIconColor`). Config section `[InGameColors]`.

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

### More food
Fifteen more foods to cook, from the Meadows to the Ashlands. Each is about as strong as the game's own food from the same
biome. Config section `[MoreFood]`, and one section per food (such as `[MoreFood.FenfireHotpot]`) for its ingredients,
station, amount and numbers.

| Food | Made of | Made at | Health / stamina / eitr |
|---|---|---|---|
| Honeyberry Mash | 4 raspberries, 2 honey | cauldron | 12 / 38 / 0 |
| Hearthkeeper's Hash | 1 boar meat, 2 mushrooms, 1 carrot | cauldron | 28 / 28 / 0 |
| Forest Hunter's Stew | 1 cooked deer meat, 2 mushrooms, 1 thistle | cauldron | 42 / 18 / 0 |
| Forager's Carrot Cakes | 2 carrots, 4 blueberries, 1 honey | cauldron | 16 / 44 / 0 |
| Fenfire Hotpot | 1 boar meat, 2 turnips, 1 thistle | cauldron 2 | 52 / 20 / 0 |
| Frostwatcher's Broth | 1 cooked wolf meat, 1 carrot, 1 turnip | cauldron 3 | 38 / 38 / 0 |
| Summit Trail Bites | 2 onions, 4 blueberries, 1 honey | cauldron 3 | 20 / 62 / 0 |
| Goldenheath Flatbread | 4 barley flour, 1 onion, 1 honey | cauldron 4 | 24 / 72 / 0 |
| Lox and Root Bake | 1 cooked lox meat, 2 turnips, 2 barley flour | cauldron 4 | 72 / 24 / 0 |
| Dvergr Harvest Bowl | 3 jotun puffs, 2 onions, 1 honey | cauldron 5 | 26 / 82 / 0 |
| Mistcap Ragout | 3 magecaps, 1 seeker meat, 1 jotun puff | cauldron 5 | 28 / 14 / 82 |
| Cinderroot Chowder | 2 vineberry clusters, 2 smoke puffs, 1 seeker meat | cauldron 6 | 45 / 45 / 45 |
| Snarler and Root Stew | 1 cooked fox meat, 2 carrots, 1 mushroom | cauldron | 26 / 32 / 0 |
| Blackwood Bear Pot | 1 cooked bear steak, 1 onion, 1 thistle | cauldron 3 | 62 / 22 / 0 |
| Bloodgill Shore Bake | 1 cooked Bloodgill meat, 1 onion, 2 barley flour | cauldron 4 | 25 / 74 / 0 |

- They last 25 minutes, Honeyberry Mash 20.
- They are only made at a food station, never by hand in the plain crafting window.
- The last three need meat from Therzie's Monstrum. Without that mod they can't be made, and nothing else changes
  (`MonstrumFoods`).
- The game's cook-everything and eat-everything achievements don't count these foods.
- In multiplayer, everyone needs the mod to see them.

### Instant loot
Creatures drop their loot the moment they die, at the spot where they died, instead of a few seconds later when the
body vanishes. Loot no longer ends up wherever the body rolled to, and amounts and chances stay the same. In multiplayer,
every player should have it on.

Config section `[InstantLoot]`.

### Creature stars
Creatures can have up to 5 stars instead of 2, and the world grows with you.
- **Limit:** 2 stars at first, then 3, 4 and 5 after two, four and six bosses beaten (`BossesPerStar`, `MaxStars`).
- **Chance:** 10% per star in the middle of the map, rising to 40% at its edge (`CenterChance`, `EdgeChance`). At most one
  5-star creature lives in the same area (`AreaCount`, `AreaRadius`).
- **Strength:** up to 2 stars as in the normal game. Each star above that adds 40% health, 10% damage and one more normal
  helping of loot, so a 5-star creature has 4.2 times the health, 2.3 times the damage and 7 times the loot. Every star
  makes a creature 10% bigger (`SizePerStar`).
- **Powers** (`[CreatureStars.Powers]`): from 3 stars a creature has one power, shown in its name, such as "Frost Troll".
  Frost, Fiery, Venom and Storm add that kind of damage, Swift is faster, Armoured takes less damage, Regenerating heals
  when left alone, Vampiric heals when it hurts you, Splitting breaks into two weaker ones, and Thorned hurts you a little
  when you hit it up close. Each can be switched off.
- **Gear** (`[CreatureStars.Gear]`): from 4 stars a creature can drop a weapon or piece of armour with a good quality tier.
- Bosses never get stars or powers, and tamed creatures have no powers. In multiplayer every player should use the same
  settings. Don't use it together with another mod that changes creature levels.
- To try it: with `devcommands` on, `tgf_star Greydwarf 5 Frost` makes one in front of you, and `tgf_star` alone shows the
  star limit and chance where you stand.

Config section `[CreatureStars]`.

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
- **Hoe modes** (`[FlatLevel]`): with Level ground selected on the hoe, `F7` steps through four modes (`StartMode` sets the
  first one). **Flat** makes completely flat ground: your first swing sets the height and every later swing uses it. **Slope**
  makes an even ramp: swing where it starts, swing where it ends (at least 3 m away), then swing over the ground between.
  **Smooth** follows the lie of the land and takes the bumps out (`SmoothStrength`). **Normal** is the game's own levelling.
  `PageUp` / `PageDown` move the height, or the end of the slope you set last, by 0.25 m (`AdjustStep`). Hold the
  Alternative placement key (Left Shift) to take the height you point at, or to start a new slope. A new height or slope also
  starts 40 m away (`ForgetDistance`). `SizeMultiplier`, `EdgeWidth` (0 = sharp edge), `SquareShape` and `HeightSnap` change
  the result. The limits on how far ground can be raised or dug still count.
- **Area repair** (`[AreaRepair]`): one hammer repair fixes every damaged piece within 10 m (`Radius`). Wards and the
  needed crafting station still count (`RequireStation`), and the hammer wears once per swing (`DurabilityPerPiece`).
- **Station repair** (`[StationRepair]`): opening a crafting station repairs everything it can repair, worn or in your
  bags (`OnlyEquipped`), with the normal Crafting skill gain.
- **Eternal flames** (`[EternalFlames]`): fires, torches and braziers you build never run out of fuel. Fires that belong
  to the world keep burning down unless you turn `OnlyPlayerBuilt` off.

### Arrows and bolts on the hotbar
Under each bow and crossbow on the hotbar you see the arrow or bolt it will shoot, lying flat against the slot, and
how many you carry.
- It is the ammo you have equipped if it fits the weapon, otherwise the first one in your inventory, the same as the game shoots.
- All stacks of that ammo are counted together. When you have none left you see a red 0 (`ShowWhenEmpty`).
- Size, distance from the slot and the colours can be changed (`Scale`, `Gap`, `NumberColor`, `EmptyColor`).

Config section `[AmmoTag]`.

### Smart storage
- **Sort**: an open chest has a Sort tab on its right side. It joins piles of the same item and puts everything in order.
  Right-click the tab to sort by type, name, weight or value (`SortBy`). Take All is a tab below it (`TakeAllTab`),
  and the chest's weight is a tab of the same size above it.
- **Shift+click** an item in your bag and it goes to a chest that already holds that item: the open chest first, then the
  closest one within 15 m (`ShiftClickRange`). If no chest holds it, the click splits the stack as usual. Alt+Shift+click
  always splits.
- **Throw things at a chest**: what you throw on the ground within 4 m of a chest (`PickUpRange`) goes into it after 5
  seconds (`PickUpDelay`). A chest that already holds the item goes first, then the closest one with room; turn on
  `OnlyMatching` to allow only the first kind. Loot and other things lying around are left alone, unless you turn
  `OnlyThrown` off.
- Personal chests of others and chests behind a ward you're not on are left alone. An open chest takes nothing from the
  ground until you close it, and nothing is ever sent to the Obliterator.

Config section `[SmartStorage]`.

### Cooking stations empty themselves
Finished food comes off the wooden and iron cooking stations by itself and goes into the nearest chest within 15 m
(`Range`) that already holds the same food. So put one cooked piece in a chest to choose where that food goes.
- With no such chest, or no room, the food lands on the ground. Turn on `AnyChest` to use any chest with room instead.
- Food on these stations no longer burns, also when you walk away and come back later.
- While the right chest is open, the food waits on the station until you close it.
- You still get the Cooking skill, and the chance of extra food, for what you put on (`KeepSkill`).
- The stone oven can join in (`StoneOven`, off to begin with).

Config section `[CookingAutomation]`.

### Salvaging gear
Crafting stations have a third tab, **Salvage**. It lists the gear in your bag that the station makes and shows what you
get back; pick one and press Salvage. You get 50% of what the item cost, upgrades included (`ReturnPercent`), rounded
down for each material.
- Worn gear isn't listed, so you can't break down what you have on. Upgraded gear, and gear with a quality tier better
  than Common, asks first (`AskFirst`).
- It takes two seconds (`Seconds`), and Cancel stops it before anything is lost. Materials that don't fit in your bag
  land in front of you.
- Gear is salvaged at the station that makes it (`RequireRightStation`). Gear made by hand, like a club, is salvaged
  where it is upgraded.
- Off to begin with: arrows and other things that stack (`IncludeStackables`), food (`IncludeFood`), and getting less
  back for damaged gear (`ScaleByDurability`).

Config section `[Salvage]`.

### Planting and harvesting
- **Easy planting** (`[EasyPlanting]`): plant a whole grid in one click. With a plant selected on the cultivator, the
  arrow keys set the size: `Up` / `Down` for rows, `Right` / `Left` for columns, up to 10 x 10 (`MaxGridSize`). Plants
  are placed just far enough apart to grow (`ExtraSpacing` adds more), and line up with crops already planted nearby
  (`SnapToCrops`, hold Left Shift to place freely). Spots where a plant wouldn't grow are red and skipped. Each plant
  costs its seed, gives its Farming skill and wears the cultivator (`UseDurability`).
- **Harvest the area** (also `[EasyPlanting]`): `Shift+E` harvests everything ripe within 10 m (`HarvestRadius`): crops,
  berries, mushrooms, stones, flint, branches and honey (`HarvestBeehives`). It works with empty hands or with the
  cultivator out. `SameKindOnly` takes only what you look at, `SkipItems` leaves things alone (dragon eggs by default),
  and `ReplantOnHarvest` (off) plants crops again from the seeds you carry.
- **Plant everything** (`[PlantEverything]`): the cultivator also plants raspberry, blueberry and cloudberry bushes, red,
  yellow and blue mushrooms, thistle, dandelions, fiddleheads and smoke puffs. Their seeds drop half the time when you
  pick them (`SeedDropChance`). Ancient, autumn birch, Yggdrasil and Ashwood saplings, and spots for loose branches,
  stones and flint, cost materials. Each plant has its own switch in `[PlantEverything.Plants]`. Plants keep to their home
  biome (`BiomeRules`). Dig a grown one up again with the cultivator and the middle mouse button (`DigUp`). Other wild
  food that grows back is added by itself (`FindOthers`), and `MorePlants` adds anything else you can pick.
  In multiplayer, everyone needs the mod to see these plants.

### Craft from nearby chests
Materials in storage near you count as if you carried them, for crafting, cooking at a cauldron, upgrading, reforging,
building and planting.
- `Range` (20 m) sets how far away storage is used, measured from the crafting station, or from you when you build or
  craft by hand. `ForCrafting` and `ForBuilding` switch the two apart.
- Your bag is used first, then the closest chest. Everything a player built that opens like a chest counts, and so do
  carts and ships (`CartsAndShips`).
- Personal chests of others and storage behind a ward you're not on are left alone, and so is a chest someone has open.
  When you play with others, a chest that another player's game is looking after at that moment doesn't count either.
- Gear in chests is never used up by a recipe (`KeepGear`): carry the weapon you want to use.
- It turns itself off when AzuCraftyBoxes or CraftFromContainers is installed.

Config section `[CraftFromChests]`.

### Stamina and floating items
- **Free tool stamina** (`[FreeToolStamina]`): building, repairing, hoeing and planting cost no stamina. Each has its
  own switch (`Building`, `Repairing`, `Hoeing`, `Planting`).
- **Free sneaking** (`[FreeSneak]`): sneaking costs no stamina when nothing hostile is within 30 m (`Radius`). Wild
  animals count too, so stalking prey still costs stamina (`AnimalsCount`).
- **Floating items** (`[FloatingItems]`): dropped items float on water, except stone and metal ones and gear made from
  them (`SinkKeywords`, `CheckRecipes`). Changes here need a restart.

### Inventory tabs and favourites
Config section `[InventoryTabs]`. Three tabs beside the inventory, in one column with the armour and weight tabs.
All five have the same size, colours and spacing, and stay between the top and bottom of the window.
- **Sort** joins piles of the same item and puts your bag in order. Right-click the tab to sort by type, name, weight or
  value (`SortBy`). The hotbar stays as it is (`SortHotbar`).
- **Store** (quick stack) puts your items into chests that already hold the same item: the open chest first, then the
  closest ones within 15 m (`StoreRange`). Worn items, favourites and the hotbar (`StoreHotbar`) stay with you, and nothing is
  ever sent to the Obliterator.
- **Trash:** pick up an item, click the tab and answer Yes (`AskBeforeTrash`), and it is destroyed. Click the tab again with
  empty hands to get the last one back, until you close the inventory (`TrashUndo`). Worn and favourite items are refused.
- **Favourites:** hold Alt and click an item to mark it with a star, and again to unmark it (`FavouriteKey`). It counts for
  every item of that kind, also ones you pick up later, and is saved with your character. The game's own "Place stacks"
  leaves favourites with you too (`ProtectFromPlaceStacks`).
- `SortKey` and `StoreKey` can be set to use Sort and Store from the keyboard. `TabOffset`, `BadgeSize` and `BadgeOffset`
  change the look, and each tab has its own switch.

### Extra slots
Config section `[ExtraSlots]`. A panel beside the inventory with 21 more slots.
- **Worn gear:** helmet, cape, chest, legs and two utility items (`WornSlots`). Putting something on moves it into its slot,
  taking it off moves it back to your bag, and dropping it on the slot puts it on.
- **Two utility items** at once, such as the belt and the wishbone (`SecondUtility`). You can't wear two of the same, and only
  one of them shows on your character.
- **Meads, food and arrows** have three slots each, plus three for **keys** and three for **any item** (`MeadSlots`,
  `FoodSlots`, `ArrowSlots`, `KeySlots`, `ItemSlots`). Bows and crossbows take from the arrow slots first.
- **Picking things up:** arrows and keys go to their slots first (`ArrowsToSlots`, `KeysToSlots`). Other things go to your
  bag, and into a slot they fit when it is full (`UseWhenFull`). "Place stacks" leaves the slots alone.
- **Hotkeys** (`Hotkeys`): Alt+1 to 3 loads arrows, Alt+4 to 6 eats food, Alt+7 to 9 drinks mead.
- **HUD panel:** its small diamonds show the food and mead slots with how many you have. When you eat, the diamond counts
  down, then shows the slot again. Mead shows only once it is in a mead slot (`HudDiamonds`).
- **Look:** `ShowNames`, `ShowPictures`, `DimWrongSlots`, `PanelOffset`, `PanelScale`.
- Items in the slots weigh the same and are saved with your character. When you die they go into your grave, and back into
  their slots when you empty it.
- **Before you remove the mod or go back to a version before 0.46.0:** move your things from the slots into your bag or a
  chest. Otherwise the game drops them at your feet the next time you enter a world, worn armour included. If you only
  switch this feature off, they move to free places in your bag first, and only what doesn't fit is dropped.
- It stays off when Realms Reforged, ExtraSlots, AzuExtendedPlayerInventory or EquipmentAndQuickSlots is installed.

### Ore Rack and Ingot Rack
Config sections `[OreRack]` and `[IngotRack]`. Both are on the hammer's Furniture tab, need a workbench nearby and open
like a chest with 24 slots (`Width`, `Height`). They cost 20 wood and 6 or 8 bronze nails (`Recipe`).
- **Ore Rack:** takes only ore and scrap (`OreOnly`). The 4 closest smelters and blast furnaces within 8 m take their ore
  from it, the top left slot first (`FeedSmelters`, `MaxSmelters`, `LinkRange`). They still need coal.
- **Ingot Rack:** takes only metal bars (`BarsOnly`). Bars from the 3 closest smelters and blast furnaces within 8 m go
  straight onto it (`CollectBars`, `MaxSmelters`, `LinkRange`). When it's full, they drop as usual.
- The ore and bars you see grow with what is stored (`ShowContents`), and looking at a rack lists the amounts
  (`ShowAmounts`). Glowing lines show which smelters a rack works with.
- Ore and metals from game updates and other mods work by themselves. Add other items with `AlsoAccepts`.
- `Enabled` turns a rack off. Racks you built then stay as plain chests. In multiplayer, everyone needs the mod.

### Swimming and diving
- **Swimming** (`[Swimming]`): you swim faster as your Swim skill grows, up to twice as fast at skill 100
  (`MaxSpeedMultiplier`), and use less stamina. Hold the run key to swim 1.6x faster for twice the stamina (`FastSwim`).
  Stop and tread water to get stamina back (`TreadWaterNormalRegen`). The skill levels 1.5x faster (`SkillXpMultiplier`).
- **Diving** (`[Diving]`): hold Left Ctrl (`DiveKey`, or the crouch button on a controller) to go down and Space to go
  up. Let go and you stay at that depth. Being under water uses 3 stamina a second (`StaminaDrainPerSecond`), on the sea
  floor too, and at 0 you start to drown. `MaxDiveDepth` sets a limit.
- **Under water** (`[UnderwaterView]`): the view gets a water-coloured fog. `FogColor`, `FogDensity` and `Brightness`
  change how it looks.

### Weapons and tools in water
Weapons, shields and tools stay in your hands while you swim, and you can equip them, fight, chop and build there.
Works with gear from other mods too. The normal game puts everything away as soon as you swim.
- **Attacking in water** (`AllowAttacks`): turn it off to keep your gear in hand without being able to attack in deep
  water, also on the sea floor. Building works either way.
- Attacks use stamina as always. With `[Swimming]` on you get it back while you tread water, but not in the middle of an
  attack, while you swim along or under water. At 0 stamina you start to drown.

Config section `[SwimGear]`.

### Trees grow back
Leave the stump of a felled tree in the ground and it turns into a sapling after about 3 in-game days (`StumpDays`),
then into the same tree again about 2 days later (`SaplingDays`). Each stump differs a little (`RandomVariance`), and
time passes while you sleep or are elsewhere. Remove the stump, or the sapling, to keep the ground clear. Growth waits
while something is built on the spot (`BlockRadius`). Trees without a sapling, such as swamp trees, come straight back
from the stump after both times. Stumps cut before you had this feature grow back too (`OldStumps`), and
`ExcludedTrees` lists trees that never do. In multiplayer, everyone should have the mod.

Config section `[RegrowTrees]`.

### Recipe Book
Look up any item or building piece in the game: what it takes to make it, where, what each upgrade costs, and what it is
used in. Press **J** (`OpenKey`), or click **Recipes** beside your character panel, above the crafting window. You can craft
from it too.
- **Everything from the start**, also what you haven't found or unlocked, and also what other mods add. Search by name or
  pick a group.
- **Things that go together stand together**, under a heading: swords, armour sets, ores with their metals, meads, roofs.
  `IconSize` sets how big the pictures are.
- **Craft from the page**, one or many at once. The game's rules stay: you have unlocked it, you have the materials, and
  the right station is near you (`StationRange`, 20 m) at the right level. When you can't, it says why. `NeedStation` off
  lets you craft anywhere, and `Crafting` off removes the button.
- **Click a material** to see how that is made, and **Back** (or Backspace) to return. Click a station to see how to build it.
- **Smelting, cooking and brewing** are in it too, with the fuel and the time.
- **Point at an item** in your bag, a chest or the crafting list and press J to open its page.
- **You have** counts your bag and the chests within 20 m (`CountChests`, `ChestRange`).

Esc closes it. `IncludeBuilding` off leaves out building pieces. The book needs a mouse; a controller can only close it.
Config section `[RecipeBook]`.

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

### Missing building pieces
21 pieces the game's hammer lacks, from the mod MissingPieces by BentoG and OrianaVenture. Each sits next to the game's piece
it belongs with. Costs are the same as in that mod, and you get everything back when you take a piece down.

| Pieces | Cost each |
|---|---|
| Upper half and upper quarter wood wall | 1 wood |
| Triangular wood floor, two kinds | 1 wood |
| Narrow (1 m) wood stair | 1 wood |
| Finer wood ladder | 3 wood |
| Flat 2 m roof, thatch | 2 wood |
| Flat 2 m roof, shingle | 2 wood, 1 tar |
| Left and right roof edges at 26° and 45°, thatch | 1 wood |
| Left and right roof edges at 26° and 45°, shingle | 1 wood, 1 tar |
| Stone ramp 1x1 and 2x1, stone floor 1x1 | 2 stone |
| Stone stair corner | 6 stone |
| Wooden drawer | 10 fine wood, 2 iron, 1 coal |

- **Wooden drawer:** a chest with 24 slots (`DrawerRows`) that you can stack. Use opens it, Shift + Use changes the text on the
  front.
- **Settings:** section `[MissingPieces]`. `LeaveOut` takes pieces off the hammer, and `[MissingPieces - Costs]` changes what
  they cost.
- Jotunn isn't needed. With the original MissingPieces mod installed, this feature stays out of its way. The pieces have the
  same names, so what you built with that mod should stay when you remove it. Back up your world first.
- Pieces you built stay when you switch the feature off. A version before 0.72.0 removes them from the world, with what is in
  the drawers. In multiplayer, everyone needs the mod.

### More hearth sizes
Config section `[HearthSizes]`.
- The hammer has three more hearths, right after the normal one (which is about 4x3): 4x4 for 20 stone, 4x2 for 10 and
  2x2 for 5. They need a stonecutter and give the same comfort and warmth as the normal hearth.
- Flames, smoke, light and the part that burns you fit the size of the hearth (`FitFlames`).
- `Sizes` is the list, written `width x depth : stone`, from 1 to 10 metres. Add `3x3:12`, for example. Taking a size off
  the list only hides it from the hammer: hearths you placed stay.
- In multiplayer, everyone needs the mod to see these hearths. Without the mod they are gone from view.

### Collectors
Config sections `[Collectors]`, `[GuckCollector]`, `[SapExtractor]`, `[TarPump]` and `[ResinTap]`.
- Four machines that collect on their own. Build one near a workbench (Crafting tab), right beside its source: the piece
  stays red until it is close enough, and a channel shows what it connects to. `DetailedModels` off switches to simpler models.

| Machine | Stands beside | Collects | Holds | Cost |
|---|---|---|---|---|
| Guck Collector | an infested swamp tree | 1 guck every 2 minutes | 100 | 20 ancient bark, 5 iron |
| Large Sap Extractor | an ancient root | 1 sap every minute | 150 | 20 Yggdrasil wood, 10 black metal, 1 Dvergr extractor |
| Tar Pump | a tar pit | 2 tar every 2 minutes | 250 | 20 fine wood, 5 iron, 5 black metal |
| Resin Tap | a fir or pine tree | 1 resin every minute | 200 | 10 fine wood, 3 bronze |

- Change these with `Seconds`, `Amount`, `Storage`, `Recipe` and `Range` in each machine's section. `Trees` in `[ResinTap]`
  picks the trees.
- They keep filling while you are elsewhere in the world, until they are full. Time while the world is closed doesn't count.
- Press Use to take what is inside. What doesn't fit in your bag stays in the machine. Taking a machine down drops its contents.
- Guck, tar and resin are renewable: the tree or tar pit is not used up. A machine stops when its tree is felled or its pit is
  drained. One machine works per tree or tar pit (`MaxPerSource`).
- Sap comes out of the root's own supply, so more extractors on one root share it.
- In multiplayer, everyone needs the mod to see the machines. Going back to a version without them removes them from your world.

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

### Smelter look
Config section `[SmelterLook]`. Changes show after you leave the world and come back.
- The game's smelter gets a new model: the same tapering oven, with dark weathered stones, iron frames around the ore and
  coal openings and a tray where the bars come out. Smelters you already built get it too.
- Only the look changes. Cost, speed, contents and where you use it stay the game's own, and your saved world isn't
  touched. With `Enabled` off, or without the mod, every smelter looks as before.
- `NewIcon` also changes its picture in the hammer's menu. `FireLight` sets how bright its fire is and `StoneShine` how shiny
  its stones are. `StoneBumps` sets how deep their small bumps and cracks look.
- It looks the same when damaged, and it has no layer of snow on top.
- In multiplayer, players without the mod see the game's smelter.

### Charcoal Hearth
Config section `[CharcoalHearth]`.
- The game's charcoal kiln gets a new look: a round dome of rough stones with an arched doorway you can see the fire
  through. Kilns you built earlier get it too.
- Only the look changes. Cost, speed, contents and what is saved stay the game's, so you can switch it off at any time
  (`Enabled`, after leaving the world and coming back).
- `Footing` lets the stones go on below the ground, so you can't look under it on a slope. `FireLight` sets how bright its
  fire lights things up, `StoneShine` how shiny the stones are.
- Everyone sees the look their own game is set to. The server doesn't need it.

### HUD panel
One carved steel panel in the lower left instead of the game's separate health, stamina, eitr, adrenaline, food and
Forsaken power displays. Config section `[HudPanel]`; changes apply right away.
- **Boss diamond:** a portrait of the boss whose power you have selected. A dark sweep and a timer cover it while the power
  recharges. A power from another mod shows its own icon.
- **Bars:** health and stamina always, eitr and adrenaline only while your food or gear gives you some (`ShowNumbers`,
  `EmptyFlash`).
- **Small diamonds:** the three foods you have eaten with their time left (`ShowFood`), and in a second row above them up
  to three kinds of mead you carry, hotbar first, with how many or the time until you can drink that kind again (`ShowMeads`).
  With `[ExtraSlots]` on, they show your food and mead slots instead (see Extra slots).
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

### Map pins
Config section `[MapPins]`. A panel on the big map with 136 hand-drawn pins in nine groups.
- **Place one:** click a tab, click a pin, then double-click the map. Type a name or leave it empty. Clicking a pin on
  the map still crosses it off, and right-clicking still removes it.
- **Hide a group:** right-click its tab to hide or show those pins on the map. Graves always stay visible.
- **The game's own markers** get the same look (`RedrawGamePins`): its five pins, bosses, your bed and grave, and traders.
- **Move the panel:** drag it anywhere on the map. It stays where you leave it. Click its title to fold it. To put it
  back, set `PanelOffset` to 0, 0. `PanelPosition` picks the corner it starts from, `Columns` and `ButtonSize` its size.
- **Search:** type in the "Search pins" box to show only pins whose name, picture or group has that text. Enter moves the
  map to the next one, nearest first. Closing the map clears the search. `SearchBox` turns the box off.
- The panel replaces the game's whole legend: pin buttons, switches and key hints (`HideGameLegend`). "Visible to other
  players" and "Other players' maps" (once you have shared map data) are lines in the panel. Middle-click still pings.
- `HiddenIcons` leaves pins out of the panel.
- `DarkOutline` puts a thin dark edge around the pins, so they stand out on snow and mist.
- Pins are saved with your map and shared through cartography tables. Players without the mod see them as plain dots.

### Worn map edge
Config section `[MapEdge]`. The big map gets the torn, yellowed edges of an old paper map. `Size` sets how wide the edge
is and `Opacity` how solid. Pins, names and the panel stay on top of it.

### Death markers
Config section `[Map - Death Pins]`. The game marks where you died on your map and never takes the marker away. Now it goes
once your gravestone is gone.
- **Loot your grave** and its marker clears a few seconds later, with a short message (`ShowMessage`).
- **Old markers** with no gravestone left, or that never had one, clear when you come within 40 m (`CheckRange`). That
  includes graves a friend emptied for you.
- A gravestone of yours within 10 m of the marker (`MatchRadius`) keeps it on the map. `CheckInterval` sets how often
  the mod looks. Only your own map changes, so other players don't need it.

### Backpack
Config section `[Backpack]`. A backpack you wear, with its own storage.
- **Make it** at the workbench, and put it on like a belt. While you wear it, its window shows under your inventory, or
  under the chest when one is open. The window has a Sort tab (right-click changes the order),
  a Take All tab that moves everything to your bag (what doesn't fit stays), and a weight tab.
- **Upgrade it** four times on the workbench's Upgrade tab. What is in it stays in it.

  | Level | Storage | Cost | Workbench |
  |---|---|---|---|
  | 1 | 2 x 8 | 10 leather scraps, 6 deer hide | 1 |
  | 2 | 3 x 8 | 8 troll hide, 2 bronze, 6 bone fragments | 2 |
  | 3 | 4 x 8 | 10 ancient bark, 4 iron, 4 troll hide | 3 |
  | 4 | 5 x 8 | 6 wolf pelts, 4 silver, 10 leather scraps | 4 |
  | 5 | 6 x 8 | 4 lox pelts, 10 linen thread, 5 black metal | 5 |

  `Level1Rows` to `Level5Rows`, `Level1Cost` to `Level5Cost` and `Station` change this.
- **Its slot:** with the extra slots, the second Utility slot is the Backpack slot, so you can wear a belt too.
  Switch `OwnSlot` off to wear two other utility items instead, such as the belt and the wishbone.
  Without them it takes the game's one utility place.
- **Moving things:** drag them, or Ctrl+click: from your bag into the backpack (`CtrlClick`), and from the backpack into
  the open chest or your bag. A backpack can't go inside a backpack. A gamepad can't reach the backpack's window yet.
- **Crafting:** crafting, upgrading, reforging and building also use the materials in the backpack you wear
  (`CraftFromBackpack`). Your bag goes first, then the backpack, then chests nearby if `[CraftFromChests]` is on. Gear in it is never used up.
- **Weight:** things in it weigh a quarter of normal (`WeightCut`), whether you wear it or carry it.
- **Portals:** ore and metal in it stop you, as they do in your bag (`PortalRules`).
- **What is in it goes where the backpack goes:** into your grave, a chest, onto the ground or to another player. A backpack
  with things in it can't be salvaged or trashed.
- **Before you remove the mod or go back to a version before 0.48.0:** empty your backpacks. Without the mod the game doesn't
  know the item and removes it. A backpack you carry comes back with everything in it when you return to 0.48.0 or later,
  but one in a chest, in a grave or on the ground may be gone for good.
- The pictures and the model are stand-ins. It doesn't show on your back yet.

### Clearing old items off the ground
Config section `[GroundCleaner]`. Items left on the ground are cleared away after 30 minutes, to cut lag.
- **How long:** `Minutes`, in world time, so sleeping through a night counts as the whole night. Things that already lay
  there when you installed this get the full time too. Look at an item to see how long it has left (`ShowTimeLeft`).
- **When you come back to a place**, everything there stays at least 5 minutes more (`ReturnMinutes`). An item also stays
  while a player is within 10 m of it (`PlayerDistance`).
- **In your base too** (`InBase`). The game never clears anything there. Outside a base it does after an hour.
- **Never cleared, not even by the game:**
  - what a boss dropped, and items that only bosses drop (`KeepBossDrops`);
  - upgraded gear and gear with a quality tier (`KeepUpgraded`);
  - quest items, and the items used to call bosses, such as dragon eggs (`KeepItems`, add your own);
  - anything with something saved on it, such as a backpack with things in it.
- **Left to the game's own one-hour rule:** plain gear (`KeepGear`), eggs, fish, items stuck in tar, and food near an animal
  that eats it (`AnimalFoodRange`). Arrows and bolts count as ordinary items.
- Graves, chests and food you placed on a table are not items on the ground, so they are never touched.
- **A cleared item is gone for good.** In multiplayer each player's game clears the items it looks after, so everyone
  should use the same settings.

### Brick Kiln and Wood Rack
Two separate buildings on the hammer, with their own models. Config sections `[CharcoalKiln]` and `[WoodRack]`.
- **Brick Kiln** (Crafting tab, 20 stone and 5 surtling cores): turns wood into coal like the game's charcoal kiln, which
  stays on the hammer too. Add wood at the hatch in its side. The coal comes out at the front.
- **Wood Rack** (Furniture tab, 20 wood): holds 500 wood (`MaxWood`) and feeds it to one kiln, the closest within 8 m
  (`LinkRange`). Up to 2 racks can feed the same kiln (`MaxRacksPerKiln`); a third looks for another kiln in range. Racks
  also feed the game's own kiln (`FeedGameKiln`).
- Throw wood on the ground in front of a rack, up to 4 m away (`PickUpRange`), and the rack takes it after 2 seconds
  (`PickUpDelay`). It leaves wood that fell from trees, unless you turn off `OnlyThrown`. `PickUpThrown` turns this off.
- `FireLight` and `StoneShine` set how bright the kiln's fire shines and how shiny its stones are. Both need a restart.
- The wood on the rack is the game's own wood and shows how full it is (`ShowLogs`), and a glowing line shows which kiln it feeds.
- A rack takes and feeds only plain wood, so fine wood and core wood aren't burned by accident. Add them to `Accepts` if
  you want that.
- Change the costs with `Recipe`. `Enabled` takes a building off the hammer. Kilns you built keep working then, and racks
  stay as plain chests. In multiplayer, everyone needs the mod. A rack under a ward only works while the game that looks
  after it belongs to a player who may open it.

### Dual axe combo
Dual axes swing right, left, right instead of repeating the first right-hand swing. Normally the combo starts over if
you wait more than 0.2 seconds after a swing, or if a swing hits a tree. Now you can wait up to 0.8 seconds
(`ComboWindow`), and hitting a tree doesn't break the combo (`KeepComboOnHit`). It covers the Berserkir axes and modded
dual axes that use the same swing (`Animations`), and can be switched on for every melee weapon with a combo
(`AllMeleeWeapons`, off). It only affects your own character, so other players don't need it.

Config section `[DualAxeCombo]`.

### Auto shield
When you take out a one-handed weapon and your off hand is empty, a shield from your hotbar goes on your arm too. It
picks the shield you used last (`PreferLastShield`), otherwise the leftmost one. It can also look through your whole bag
and the extra slots (`SearchWholeInventory`, off). A torch in your off hand stays there (`KeepTorch`), and broken shields
are passed over (`SkipBrokenShields`). Drawing sheathed weapons gives you back exactly what you were holding. It only
affects your own character, so other players don't need it.

Config section `[AutoShield]`.

### Time left on hover
Config section `[Timers]`. Look at anything with a countdown and the time left shows under its name, such as "Grows in 12m 30s".
- **Crafting:** fermenters, cooking stations and ovens (ready, then burns), and smelters, kilns (the Brick Kiln too), blast
  furnaces, windmills, spinning wheels and eitr refineries: the current item, the whole queue, and when the fuel runs out
  first. A station that has stopped says why, such as "Waiting for wind". The Coal Bin's faster smelting is counted in.
- **Farm:** crops and saplings, beehives, sap extractors, warm eggs, picked berry bushes that regrow, and tree
  stumps that grow back. The Collectors show their own time (`ShowTimer` in `[Collectors]`).
- **Animals:** roughly how long until one is tame, how long a tame stays fed, when a baby is due and when it grows up.
- **Fires:** how long the fuel lasts. Hidden while `[EternalFlames]` is on.
- Each kind has its own switch. Choose "12m 30s" or "12:30" (`TimeFormat`), real or in-game time (`TimeBase`), a
  percentage (`ShowPercent`) and the colour (`TextColor`). Only your own screen changes, so other players don't need it.

### Portal list
Walk into any portal and pick where to go from a list of every other portal that has a name, instead of pairing two
portals with the same name.
- **Name a portal** with E, up to 32 characters (`NameLength`). A portal without a name still works as a way in, but
  isn't in the list.
- **Pick** with a click, Up/Down and Enter, Page Up/Page Down, 1-9 for the first nine, or a controller. Esc cancels.
- The list is sorted by name or distance (`SortBy`) and shows how far away each portal is (`ShowDistance`).
- The game's rules still count: no ore or metal unless `AllowAllItems` is on, and the world settings that block portals.
- **Build into walls** (`PlaceInsideWalls`): portals can overlap walls, floors and rock. Works with the list off too.
- In multiplayer the server needs the mod for the full list. Without it, far-away portals may be missing
  (`ServerTimeout` is how long to wait for the server).

Config section `[PortalHub]`.

## Install
Install with a mod manager (Thunderstore / r2modman), or copy `TheGodsForgotten.dll` into
`BepInEx/plugins/TheGodsForgotten/`.

## Config
All settings are in `BepInEx/config/clw79.TheGodsForgotten.cfg`, one section per feature, each with an
`Enabled` switch. Settings can also be changed in game with ConfigurationManager (F1).
