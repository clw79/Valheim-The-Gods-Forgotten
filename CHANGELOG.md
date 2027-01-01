# Changelog

## 0.72.0
- New feature **MissingPieces** (`[MissingPieces]`): 21 more building pieces on the hammer, all from the mod MissingPieces by
  BentoG and OrianaVenture. Upper half and quarter wood walls, two triangle wood floors, a narrow wood stair, a finer ladder,
  flat 2 m thatch and shingle roofs, eight diagonal roof edges, two stone ramps, a 1x1 stone floor, a corner for the stone
  stairs, and a wooden drawer that stacks and has a text on the front. Costs are the same as in that mod and can be changed
  (`[MissingPieces - Costs]`), and `LeaveOut` takes pieces off the hammer. Jotunn isn't needed.

## 0.68.0
- New feature **SwimGear** (`[SwimGear]`): weapons, shields and tools stay in your hands while you swim, can be equipped in
  water and can be used there. `AllowAttacks` off keeps them in hand without letting you attack in deep water.

## 0.67.0
- New feature **PortalHub** (`[PortalHub]`): a list of portals. Walk into any portal and pick where to go from a list of every named
  portal, with distances. Portals no longer need matching names, names can be 32 characters long (`NameLength`), and
  the game's ore rule still counts unless you turn `AllowAllItems` on. In multiplayer the server needs the mod too, or
  far-away portals may be missing from the list. A portal removed while the list is open can't be picked.
- Portals can be built overlapping walls, floors and rock (`PlaceInsideWalls`).

## 0.66.0
- New feature **Timers** (`[Timers]`): look at crops, fermenters, smelters, cooking stations, beehives, sap extractors, eggs,
  animals, fires, picked berry bushes or tree stumps to see how long is left. Each kind has its own switch, and `TimeFormat`,
  `TimeBase`, `ShowPercent` and `TextColor` change how the time looks.

## 0.65.0
- New feature **DeathPins** (`[Map - Death Pins]`): death markers clear themselves. Once your gravestone is gone, its marker
  leaves the map a few seconds later. Old markers with no grave clear when you come within 40 m (`CheckRange`).

## 0.64.0
- New feature **AutoShield** (`[AutoShield]`): taking out a one-handed weapon with an empty off hand also puts on a shield
  from your hotbar: the one you used last (`PreferLastShield`), otherwise the leftmost. It can look through your whole
  bag and the extra slots too (`SearchWholeInventory`, off). A torch in your off hand stays there (`KeepTorch`), and
  broken shields are passed over (`SkipBrokenShields`).

## 0.63.0
- New feature **DualAxeCombo** (`[DualAxeCombo]`): dual axes swing right, left, right instead of repeating the first
  right-hand swing. You can wait up to 0.8 seconds between swings (`ComboWindow`, normally 0.2), and hitting a tree no
  longer starts the combo over (`KeepComboOnHit`). `Animations` picks which weapons count, and `AllMeleeWeapons` (off)
  does the same for every melee weapon with a combo.

## 0.62.0
- New feature **CharcoalHearth** (`[CharcoalHearth]`): the game's charcoal kiln looks like a round hearth of rough stones,
  with an arched doorway you can see the fire through. Only the look changes: cost, speed, contents and saved kilns stay
  as they are. The model was made with ChatGPT.

## 0.61.0
- New feature **SmelterLook** (`[SmelterLook]`): the game's smelter gets a new model with dark weathered stones, iron
  frames around the ore and coal openings and a tray for the bars. Only the look changes: cost, speed, contents and your
  saved world stay as they are. Smelters you already built get it too.

## 0.59.0
- New feature **CreatureStars** (`[CreatureStars]`): creatures can have up to 5 stars instead of 2.
  - The limit starts at 2 and goes up by one for every two bosses beaten (`BossesPerStar`, `MaxStars`). The chance per
    star rises from 10% in the middle of the map to 40% at its edge (`CenterChance`, `EdgeChance`).
  - Each star above 2 adds 40% health, 10% damage and one normal helping of loot, instead of the game's much bigger steps.
    Creatures get 10% bigger per star.
  - Creatures with 3 or more stars have one power, shown in their name: Frost, Fiery, Venom, Storm, Swift, Armoured,
    Regenerating, Vampiric, Splitting or Thorned (`[CreatureStars.Powers]`).
  - Creatures with 4 or more stars can drop gear with a good quality tier (`[CreatureStars.Gear]`).
  - Stars over health bars are rune blue. Bosses never get stars or powers.

## 0.58.0
- New feature **RecipeBook** (`[RecipeBook]`): look up any item or building piece, what it takes to make and upgrade it,
  at which station, and what it is used in. Also covers smelting, cooking and brewing, and items from other mods. Opens
  with J or the Recipes button above the crafting window; J while pointing at an item opens that item's page.
  Everything stands under a heading with what it belongs to: swords, armour sets, ores with their metals, meads, roofs.
  You can craft from an item's page, one or many at once, when the right station is near you.

## 0.57.0
- New feature **Collectors** (`[Collectors]`): four machines you build beside a natural source, which fill up on their own,
  also while you are somewhere else in the world.
  - **Guck Collector** at an infested swamp tree, **Tar Pump** at a tar pit and **Resin Tap** at a fir or pine tree. Their
    sources are not used up.
  - **Large Sap Extractor** at an ancient root. It takes sap from the root's own supply, like the game's sap extractor.
  - Each has its own section with a switch, cost, speed, amount, storage and reach.
  - Each has its own detailed model with glowing runes and a gauge that shows how full it is. `DetailedModels` off switches to
    simpler ones.

## 0.56.0
The window look is finished (`[InGameColors]`).
- **Tooltips** (`Tooltips`): pointing at an item, skill or button shows a steel frame over dark stone, with blue
  instead of orange and yellow text. Quality tier names keep their colours. `TooltipFrameScale` and `TooltipPadding`
  set the size of the frame and the room around the text.
- **Title wings** (`TitleWings`, `TitleWingSize`): red wings on both sides of window titles: your name, Crafting,
  chests, skills, trophies and Settings. They replace the game's thin copper lines.
- **Tab icons** (`TabIcons`, `TabIconColor`): the raven, valknut, shield, trophy and swords are carved steel, with a
  blue glow when you point at them.

## 0.55.0
- New feature: six station upgrades shared by the Reforging Station and the Runic Imbuing Table (`[StationUpgrades]`).
  Build them with the hammer, close to the tables. Each opens the next age of gear at every table in range:
  Anvil (bronze), Tool Stand (iron), Polishing Stand (silver), Quench Basin (black metal), Precision Stand (Mistlands)
  and Flametal Heat Station (Ashlands).
  - A piece counts for a table within 10 m (`Range`). Two of the same count once.
  - They open in order: iron gear needs the anvil and the tool stand (`InOrder`).
  - Point at a piece to see which tables it reaches. The tables' windows say what they take and which piece is missing.
  - `HighestAge` of the Reforging Station still works: it is what both tables take without any pieces.
  - Finished models by ChatGPT for the six pieces, the Reforging Station (the anvil and the rune disc are pieces of their
    own now) and the Runic Imbuing Table. Their pictures take about 36 MB of graphics memory together. `DetailedModels`
    here and `DetailedModel` of each table switch to simpler ones that take less.

## 0.54.0
- New feature: the Runic Imbuing Table (`[ImbuingTable]`). Build it with the hammer, use it, click a piece of gear in your
  inventory and press Imbue: the item gets a random enchantment.
  - An item holds one enchantment per star, so gear without a star can't be imbued.
  - Reroll as often as you like, then lock the enchantment in and start on the next one. Upgrading keeps them.
  - Swords and other weapons, axes, bows and crossbows, armour, shields and pickaxes each have their own list, with 26
    enchantments in all. The README lists them.
  - Helmet, cape, chest and legs with the same protection make you immune to fire, frost, poison, lightning or projectiles.
  - You pay with Runic Essence, a new item that only comes from trophies. The table's Trophies page turns trophies from your
    inventory into essence, and asks before it uses them. Trophies from harder lands give more, and newer gear costs more
    (`[ImbuingTable.Trophies]`, `[ImbuingTable.EssenceCost]`). Boss and quest trophies can't be used.
  - Trophies from the mod Monstrum give essence too, if you have it (`[ImbuingTable.MonstrumTrophies]`).
  - Every enchantment has its own chance and strength.
  - Essence in nearby chests counts too, with crafting from chests (`[CraftFromChests]`) on.
  - It takes the same ages of gear as the Reforging Station (`HighestAge`), so wood, stone, flint and leather for now.

## 0.53.0
- New building: the Brick Kiln (`[CharcoalKiln]`). It works like the game's charcoal kiln and costs the same, with a model
  of its own. Load it through the hatch in its side; the coal comes out at the front.
- New building: the Wood Rack (`[WoodRack]`). It holds 500 wood (`MaxWood`) and feeds it to the closest kiln within 8 m
  (`LinkRange`), the brick one or the game's own (`FeedGameKiln`). Up to 2 racks feed the same kiln
  (`MaxRacksPerKiln`). The wood on it shows how full it is. It takes only plain wood unless you add more to `Accepts`.
- Wood you throw on the ground in front of a Wood Rack goes onto it by itself after 2 seconds (`PickUpThrown`,
  `PickUpDelay`, `PickUpRange`).

## 0.52.0
- New: fifteen more foods to cook (`[MoreFood]`). Twelve use the game's own ingredients, from Honeyberry Mash to
  Cinderroot Chowder in the Ashlands. All are made at the cauldron, never by hand.
- Three of them use meat from Therzie's Monstrum and can only be made with that mod installed. It is never required.
- Every food has its own switch, ingredients, station and numbers in the config.

## 0.51.0
- New: under each bow and crossbow on the hotbar (`[AmmoTag]`) you see the arrow or bolt it will shoot and how many you
  carry. The number turns into a red 0 when you run out.

## 0.49.0
- New: old items on the ground are cleared away after 30 minutes (`[GroundCleaner]`), also inside your base. Look at an
  item to see how long it has left.
- Never cleared: boss loot, upgraded gear and gear with a quality tier, items for calling bosses, quest items, and backpacks
  with things in them. The game's own one-hour clean-up now leaves these alone too.
- Plain gear, eggs, fish and food near your animals are left alone as well.

## 0.48.0
- New: a **backpack** (`[Backpack]`). Craft it at the workbench and wear it as a utility item. It starts with 2 rows of 8
  slots and can be upgraded four times, up to 6 rows.
- Its window under the inventory has Sort, Take All and weight tabs. Ctrl+click moves things in and out.
- Crafting, upgrading, reforging and building use the materials in the backpack you wear, after those in your bag.
- What is in it weighs a quarter of normal, and goes with the backpack into your grave, a chest or onto the ground.
- Before you remove the mod or go back to an older version, read "Backpack" in the README.

## 0.47.0
- New: **inventory tabs** (`[InventoryTabs]`). Three tabs beside the inventory. The armour and weight tabs are
  redrawn to match, so all five have the same size, colours and spacing:
  - **Sort** puts your bag in order. Right-click it to change the order. The hotbar stays as it is.
  - **Store** (quick stack) puts your items into nearby chests that already hold the same item.
  - **Trash** destroys the item you are holding, after a Yes or No question. Click it again to get the item back.
- New: **favourites**. Alt+click an item to mark it with a star. Store, Trash and the game's own Place stacks leave it alone.

## 0.46.0
- New: **extra slots** (`[ExtraSlots]`). A panel beside the inventory with 21 more slots: helmet, cape, chest, legs, two
  utility items, three each for meads, food and arrows, three for any item and three for keys.
- Armour you put on moves into its slot, so it no longer takes up room in your bag.
- You can wear two different utility items at once, such as the belt and the wishbone (`SecondUtility`).
- Alt+1 to 3 loads arrows, Alt+4 to 6 eats food and Alt+7 to 9 drinks mead from the slots.
- The small diamonds of the HUD panel show your food and mead slots with how many you have. Food you eat counts down in
  its diamond, which then shows the slot again. Mead that is only in your bag no longer shows (`HudDiamonds`).
- Before you remove the mod or go back to an older version, read "Extra slots" in the README.

## 0.45.0
- New: **hand-drawn map pins** (`[MapPins]`). A panel on the big map has 136 pins in nine groups: buildings, places,
  resources, plants, bosses, creatures and more. Pick one and double-click the map.
- The game's own markers (its five pins, bosses, bed, grave and traders) get the same drawn look.
- Right-click a group's tab to hide or show all its pins on the map.
- Drag the panel to move it. It replaces the game's own legend, key hints included.
- A "Search pins" box shows only the pins that fit what you type. Enter goes to the next one.
- New: **worn map edge** (`[MapEdge]`). The big map has the torn edges of an old paper map.

## 0.44.0
- New: the **Ore Rack** (`[OreRack]`) holds ore and scrap, and feeds the 4 closest smelters and blast furnaces within 8 m.
- New: the **Ingot Rack** (`[IngotRack]`) takes in the bars that the 3 closest smelters and blast furnaces within 8 m make.
- Both have their own models: three open bins for ore, and three shelves for bars. They show what they hold: a half
  full rack looks half full. Look at a rack to see the amounts.

## 0.43.0
- New feature **SmartStorage** (`[SmartStorage]`):
  - Weight, Sort and Take All tabs on the right side of an open chest, all the same size and look. Right-click Sort to
    change the order.
  - Shift+click an item in your bag to send it to a chest that already holds that item. Alt+Shift+click splits a stack.
  - Things you throw on the ground near a chest go into it after 5 seconds.

## 0.42.0
- New feature **CookingAutomation** (`[CookingAutomation]`): finished food comes off wooden and iron cooking stations by
  itself and goes into a nearby chest that already holds the same food.

## 0.41.0
- New feature **Salvage** (`[Salvage]`): a third tab at crafting stations breaks gear down into 50% of its materials,
  upgrades included (`ReturnPercent`).

## 0.40.0
- New feature **CraftFromChests** (`[CraftFromChests]`): crafting, upgrading, reforging and building use the materials
  in chests, carts and ships within 20 m (`Range`) as well as your bag.

## 0.39.0
- New feature **EasyPlanting** (`[EasyPlanting]`): plant a grid of crops in one click, sized with the arrow keys and lined
  up with your existing rows. `Shift+E` harvests everything ripe within 10 m.
- New feature **PlantEverything** (`[PlantEverything]`): the cultivator plants berry bushes, mushrooms, flowers, four more
  trees, and spots for loose branches, stones and flint. Seeds drop when you pick wild plants, and planted ones can be
  dug up again.

## 0.38.0
- New feature **FlatLevel** (`[FlatLevel]`): modes for the hoe's Level ground. F7 steps through them.
  - **Flat**: completely flat ground. It keeps the height of your first swing wherever you walk.
  - **Slope**: an even ramp. Swing where it starts, swing where it ends, then swing over the ground between.
  - **Smooth**: follows the lie of the land and takes the bumps and dips out.
  - **Normal**: the game's own levelling.
  - PageUp and PageDown move the height. Size, edge, a square shape and the smoothing strength are settings.

## 0.37.0
- New feature **OreSupport** (`[OreSupport]`): ore, rocks and other breakable things that are no longer connected to the
  ground break and drop their loot. Works for big deposits after mining or digging, and for single rocks and deposits
  nobody has hit yet when the ground under them is dug away.

## 0.36.0
- New feature **CrossbowMemory** (`[CrossbowMemory]`): a loaded crossbow stays loaded until you fire it, even after
  switching weapons, swimming, putting it away or logging out. Each crossbow remembers this for itself.

## 0.35.0
- New feature **InstantLoot** (`[InstantLoot]`): creatures drop their loot the moment they die, at the spot where they
  died, instead of a few seconds later when the body vanishes. Amounts and chances stay the same.

## 0.34.0
- Quality tiers: a crafting station's Upgrade tab now shows each item's tier (`ShowWhenUpgrading`). The list has it
  in colour under the item's name, and the selected item has it in front of its name. The stats there now include
  the tier too, so they match what you get.

## 0.33.0
- New feature: the HUD panel (`[HudPanel]`), a carved steel panel in the lower left with new art. It replaces the game's
  health, stamina, eitr, adrenaline, food and Forsaken power displays (`HideGameBars`).
  - The big diamond shows the boss whose power you have, with a sweep and timer while it recharges.
  - Health and stamina always show. The eitr and adrenaline bars only show while your food or gear gives you some.
  - Six small diamonds: the three foods you have eaten with their time left, and up to three kinds of mead you carry.
    `SmallDiamondSize` sets their size, and `TwoRows` off puts them in one long row.
  - Position, size, text and each part can be changed in the config while playing. If anything goes wrong with the panel,
    the game's own bars come back.
- More of the HUD in the same steel art. Each piece has its own config section with an `Enabled` switch, and off gives
  the game's own version back.
  - **HudMinimap**: a carved frame around the small map.
  - **HudClock**: the day and time on a plate under the small map (`TwelveHour`, `ShowDay`).
  - **HudStatus**: Rested, Wet, Cold and other effects as rows with a name and time under the clock.
  - **HudCompass**: a compass strip at the top of the screen. It hides while a boss bar or a raid's name shows there.
  - **HudPickups**: picked up items on plates in the lower right corner. More of the same item adds to its plate.

## 0.32.0
- New feature: the Coal Bin (`[StoragePieces]`, `[StoragePieces.Coal]`, `[StoragePieces.Pickup]`), from Realms Reforged.
  Build it from the Furniture tab for 25 wood and 4 bronze nails. It catches the coal of up to 4 kilns within 8 m and feeds
  up to 4 smelters or blast furnaces, which also hold 10 more coal and work 10% faster. It only takes coal, picks up coal
  from the ground, and shows how full it is. Unlike in Realms Reforged, dragging another item onto coal in the bin can't
  destroy that item, and bins you built stay when the feature is off or the bin is made smaller in the config.

## 0.31.0
- New feature: more hearth sizes (`[HearthSizes]`). Build hearths of 4x4, 4x2 and 2x2 with the hammer, for 20, 10 and 5
  stone, or list your own sizes and costs in `Sizes`. Flames, smoke and light fit the size (`FitFlames`). Placed hearths
  stay when a size is taken off the list. Idea and default sizes from Hearth Sizes by Pechyvo (MIT licence).

## 0.30.0
- New feature: craft several at once (`[CraftSeveral]`). Choose the amount beside the Craft button with -, + and Max, and
  see how many you can make. Shift+click changes it by 10, Ctrl+click goes to the most or back to 1. The items are made
  one at a time, so Cancel keeps what is already made. It replaces the game's own "Craft x 5" (`ReplaceCraftX5`).
- Fixed: crafting several weapons or armour pieces at once gave only the last one a quality tier. Each now gets its own.

## 0.29.0
- New feature: faster swimming (`[Swimming]`). Swim speed grows with the Swim skill, up to twice as fast at skill 100.
  Hold the run key to swim faster for more stamina. Treading water gives stamina back, and the skill levels 1.5x faster.
- New: diving (`[Diving]`). Hold Left Ctrl to go down and Space to go up. Being under water uses stamina, and at 0 you
  start to drown.
- New: the view under water is tinted and foggy (`[UnderwaterView]`).

## 0.20.0
- New feature: the Reforging Station (`[ReforgingStation]`). Build it with the hammer, use it, click a piece of gear in
  your inventory and press Reforge: the item gets a new random quality tier, better or worse.
  - A reforge costs 25% of what the item takes to make, each ingredient rounded up (`CostPercent`).
  - The item keeps its upgrade level and how worn it is.
  - For now it takes wood, stone, flint and leather gear. Station upgrades for later ages come in a later version.
    `HighestAge` opens later gear already.
  - It has its own detailed model with glowing runes and a lit lantern. `DetailedModel` switches to a simpler one.

## 0.19.0
- New feature: trees grow back (`[RegrowTrees]`). Leave the stump in the ground and after about 3 in-game days
  (`StumpDays`) it turns into a sapling, which is the same tree again about 2 days later (`SaplingDays`). Remove the
  stump to keep the ground clear. Nothing grows where you have built (`BlockRadius`). Stumps cut before this version
  grow back too (`OldStumps`), and `ExcludedTrees` lists trees that never do.

## 0.18.0
Nine features brought over from Realms Reforged. Each has its own config section with an `Enabled` switch.
- **BuildAnywhere**: build in dungeons, caves and crypts, and in no-build zones around locations.
- **NoRoofStations**: crafting stations, fermenters and smelters work without a roof. Fires are still needed.
- **DeepDigging**: dig down to 32 m instead of 8 m. In multiplayer, everyone needs the mod to see deep holes.
- **AreaRepair**: one hammer repair fixes every damaged piece within 10 m.
- **StationRepair**: opening a crafting station repairs everything it can repair.
- **FreeToolStamina**: building, repairing, hoeing and planting cost no stamina.
- **FreeSneak**: sneaking costs no stamina when nothing hostile is within 30 m.
- **FloatingItems**: dropped items float, except stone and metal ones. Unlike in Realms Reforged, names are matched
  by whole words, so chitin, surtling cores and leather scraps float too, and fish are left alone.
- **EternalFlames**: fires and torches you build never run out of fuel.

## 0.17.2
- Fixed: switching `[QualityTiers]` off while playing now also turns off what the tiers do to damage, armour,
  durability, stamina and weight. Items keep their tier for when it's switched back on.
- Fixed: on the hotbar, an item with more stars than `MaxStars` showed no level at all. It now shows its number.
- Fixed: a leftover crop could still end up just under the edge of a roof or floor.

## 0.17.1
- Leftover crops now grow at the abandoned farms. Their fields are bare dirt, not tilled soil, so the farm check
  found nothing there. In farm places (`FarmPlaces`, default WoodFarm and WoodVillage) dirt now counts as field
  soil, and crops never grow under a roof or floor. `tgf_crops` shows what the ground is made of.

## 0.17.0
- New feature: marks on item slots (`[SlotMarks]`), in the inventory, in chests and on the hotbar.
  - Items with a quality tier get an edge in the tier's colour (`TierEdges`). Common stays plain.
  - Stars replace the level number (`Stars`): level 1 has none, level 2 has one star, and so on.
  - The durability bar turns from green to yellow, orange and red as an item wears out (`DurabilityColors`).
- Fixed: the knotwork bar in the crafting window covered the "Crafting" title and stuck out of the panel.

## 0.16.0
- New feature: shipwreck treasure (`[ShipwreckLoot]`). Every unopened shipwreck chest holds 150-300 coins plus
  3-5 treasures (`CoinsMin`, `CoinsMax`, `PicksMin`, `PicksMax`). The treasure list grows as bosses are beaten:
  from the start amber, amber pearls, rubies, a silver necklace and bronze nails (`StartItems`); after The Elder
  iron nails, chain and iron (`ElderItems`); after Moder silver, serpent scales, chitin and a rare serpent trophy
  (`ModerItems`); after Yagluth black metal and linen thread (`YagluthItems`). Lists are written
  `Prefab:min-max:weight`. The chest grows if the loot needs more room. Opened chests keep their old loot.

## 0.15.0
- New feature: quality tiers (`[QualityTiers]`). Crafted weapons, bows, shields and armour roll a random tier:
  Cursed, Forsaken, Common, Blessed, Hallowed, God-touched or God-forged. The tier changes damage (and chopping
  and mining speed), armour, block, parry, durability, stamina per attack and weight. It shows in colour in front
  of the item's name and in the tooltip. Upgrading keeps the tier. Every tier's name, chance, stats and colour
  can be changed in the config.
- New feature: hide the grey "made with cheats" line on item tooltips (`[CheatedNote]`).

## 0.14.0
- New feature: leftover crops at abandoned farms (`[LeftoverCrops]`). Each place with tilled soil has a small
  chance (`ChancePercent`, 8 %) of 1-2 ripe carrots, turnips or onions still growing there (`MinCrops`,
  `MaxCrops`, `Crops`). One roll per farm, also for farms in worlds already explored. Console command `tgf_crops`.

## 0.13.0
- Runestones: lore stones no longer show the game's lore text. Reading one just gives its god's gift
  (`HideLore`), and once the gift is yours the stone can't be read again (`ReadOnce`).
- Runestones: the Vegvisir's rune picture (and any glow right beside a stone) now turns blue too.
- New feature: no skill drain on death (`[SkillDrain]`). Dying keeps your skills (`SkillLossPercent`, default 0)
  and the "No skill drain" timer is hidden (`HideNoDrainTimer`).
- Two new loading pictures: game tips about creatures that hate everything and about abandoned farms.

## 0.12.0
- New feature: creature factions (`[Factions]`). Every kind of creature keeps to its own and leaves other
  kinds alone unless hit (variants count as one family: Greydwarf_Elite and Greydwarf_Shaman are greydwarfs,
  `Families`); a stray blow aimed at you that hits another creature turns that creature's kin
  nearby on the attacker's kind (`StrayHits`, `GrudgeRange`); trolls, bears, bats and deathsquitos hate everyone. Make your own factions in
  `BepInEx/config/TheGodsForgotten.Factions.txt`. Console command `tgf_factions`.

## 0.11.1
- Paths: about half as many paths in a new world, to cut stutter. Each path changes the ground of every
  64 m piece of land it crosses, and the game has to rebuild that ground each time the land loads.
  New defaults: `MaxLocationsPerIsland` 16 → 8, `MaxNewLocationsPerIsland` 8 → 4, `SideChance` 75 → 35.
  Existing config files keep their old values, and worlds already planned keep their paths.

## 0.11.0
- Loading screen slideshow: while a loading screen stays up, the loading pictures fade from one to the next
  every 8 seconds, so you can read every tip (`[LoadingScreens]` `Slideshow`, `SlideSeconds`,
  `SlideFadeSeconds`).
- New loading picture: a game tip about shipwrecks.

## 0.10.0
- New feature: the forgotten gods' runestones (`[Runestones]`). Every runestone, Vegvisirs and boss stones
  included, glows rune blue instead of red. Lore stones carry the name of a forgotten god ("Stone of Hrafnir,
  Keeper of Axes"), shown when you look at it. Only lore stones give gifts.
- Reading a stone for the first time raises one skill by a level (`LevelsPerStone`), once per stone per
  character. The skill is picked from the skills that suit the stone's biome (`[Runestones.Skills]`), from the
  world seed, so a stone is the same for everyone on a server.
- Every 5 stones read, that stone's god grants a lasting favour: the skill learns 5% faster, up to 25%
  (`MilestoneEvery`, `MilestoneXpBonus`, `MaxXpBonus`). After 3 stones of one god, their next stone lets you
  choose the skill (Shift + E on the stone) (`ChooseAfter`).
- Console command `tgf_runestones` (`info`, `reset`, `look`).
- Paths: new land with paths is built many times faster, which removes the stutter while exploring (most
  noticeable with big location mods).
- Loading screen: the five old loading pictures are replaced by one new picture, a game tip about the
  runestones.

## 0.9.0
- Paths reach the mines from the OreMines mod (blacks7ar): every mine gets its own full-width branch path to
  the nearest path or abandoned village/farm within 800 m, and mines too far away can join a branch made for
  a nearer mine. Mines don't take places in the main network, so bosses, traders and dungeons keep theirs.
  Config `[Paths]` `BranchLocations` (default `BOM_*`, the OreMines mines; add any other locations by name, `*`
  allowed) and `BranchRange`. Works for new worlds and for mines added to an existing world later.

## 0.8.0
- New feature: ancient dirt paths between the world's locations (`[Paths]`). When a world first loads, the
  server plans paths between the spawn stones and the most important locations on each island (bosses,
  traders, villages, crypts, towers...), following the land around hills and water and sharing the way where
  paths meet. Each piece of land gets its path when it is first built: worn dirt that wanders in width and is
  patchy at the edges (`WornEdges`), ground only partly levelled (`Flatten`) and never raised into a bank: paths only sink slightly into the land
  (`MaxRaise`, `MaxCut`), trees and rocks kept off.
  `Surface = Paved` gives stone paths instead. The plan is saved per world in
  `BepInEx/config/TheGodsForgotten/Paths/`. Idea from the ProceduralRoads mod by warpalicious; written from
  scratch, no Jotunn needed.
- Paths run into the middle of the abandoned villages and farms without reshaping their ground
  (`Settlements`), and most of the lone abandoned houses, cabins and ruins get a short side path to the
  nearest path or village (`SideLocations`, `SideChance`, `SideRange`).
- New and modded locations are joined to the nearest path automatically (on world load or as soon as they
  appear). Unknown locations get paths when big enough (`LinkUnknownLocations`, `UnknownLocationMinRadius`),
  and `ExtraLocations` / `ExcludeLocations` / `LocationPriorities` pick which ones by name (`*` allowed).
- Works with big location mods such as More World Locations: their taverns, ports, blacksmiths, trainers,
  temples and villages get high priority, and at most 8 new locations per island are joined each time new
  ones show up (`MaxNewLocationsPerIsland`).
- Console command `tgf_paths` (`info`, `map`, `link`, `pave [zones]`).

## 0.7.0
- The game's first screen (the big orange VALHEIM logo while the game starts up) now shows The Gods
  Forgotten title picture instead (steel and rune-blue VALHEIM with red slashes). The game's logo and its
  orange glow are hidden from the start, so they never flash. `[StartScreens]` `BootScreen` switches
  it off, `BootPicture` = `StartPicture` shows the main menu's next picture there instead, and a
  `BootScreen.jpg` or `.png` next to the DLL replaces the title picture without rebuilding.
  The Coffee Stain and Iron Gate logos before it are unchanged.
- The black "Loading..." screen right after you pick a world now shows the loading picture, and the
  loading screen that follows keeps the same picture (`[LoadingScreens]` `LoadingTextScreen`).
- The loading spinners, the spinning hammers and the "Loading..." texts (first screen, after picking a
  world, and the in-game loading screen) use the accent colour instead of orange, including when the
  orange comes from the font itself (`[StartScreens]` `BlueLoadingSpinner`).
- Notifications in the accent colour instead of orange-yellow: the "New build piece" / "New item"
  boxes, the messages top left and in the middle of the screen, the biome name when you find one, and the
  timers under status effects (`[InGameColors]` `Notifications`).
- The in-game menu (Esc: Continue, Save, Settings, Log out, Quit) gets the shared panel behind its
  buttons, like the main menu (`[InGameColors]` `GameMenuPanel`, `GameMenuPadding`).
- Character list: in the Ornate look each name is a steel plate like the buttons along the bottom, blue
  when pointed at and for the shown character.
- The log lists what these two screens are made of ("first screen parts", "\"Loading...\" screen parts").

## 0.6.0
- New panel look "Ornate" (now the default, `[PanelStyle]` `Look`; `Modern` keeps the plain black
  panels): carved steel frames with knotwork corners over dark stone, cut from the mod's UI art, on
  every screen that uses the shared panel style. Buttons and tabs become steel plates (blue when
  pointed at, red for the open tab), inventory slots and ingredient boxes use the stone grid cell,
  the selected recipe is a blue plate, the Craft button is the blue knotwork button, crafting sections
  are framed stone panels with a steel divider under the title, and red drips hang under the inventory
  (`OrnateFrameScale`, `OrnateInnerOpacity`, `OrnateButtons`, `BloodDrips`).
- New feature: in-game colours: the in-game menu (Esc) with its quit and log out popups, the game's
  message popups, and the inventory and crafting window. Wood boards become
  the shared black panels, gold frames, titles and the orange selected-recipe bar become the accent
  colour, and item stats written in orange turn blue. Item icons keep their own colours. Config
  section `[InGameColors]` (`Inventory`, `GameMenu`).
- Inventory layout: slot boxes in the game's stone button look, like the Expand and Back buttons,
  slightly see-through (`StoneBoxOpacity`, frame thickness `StoneBoxBorderScale`), that light up in the accent colour as the
  mouse passes over them (`SlotHoverGlow`), the armour and weight tabs lined up flush
  against the inventory's right edge (`AlignSideTabs`), light outlines around the crafting panel's parts
  (`CraftingSectionOutlines`; strength in `[PanelStyle]` `SectionFill`/`SectionEdge`, corner marks
  `SectionCorners`), and a divider with a small diamond under the crafting title.
- Contrast, using the mod's palette of black, rune blue and stone: ingredient boxes use the same stone
  button look, a faint accent line between recipes, stronger section outlines. The game's focus
  highlights (board-shaped glows) become a plain accent edge.
- Fix: the loading screen when entering a world now shows your pictures. 0.2.0 followed a picture
  the game no longer shows, so its own art appeared instead. The picture now covers the whole loading
  screen with the tip text and the loading indicator drawn on top, and the log lists what the loading
  screen is made of ("LoadingScreens: loading screen parts").

## 0.5.0
- New feature: settings colours. The Settings window (from the main menu and from the in-game menu)
  loses its gold and orange: the frames around the tabs, buttons, arrows and the panel, and the lines
  on the controller page, become the accent colour; dark gold shading becomes plain dark grey
  (`DarkGoldToGrey`). Config section `[SettingsColors]`. Pictures with some gold in them are listed in
  the log as "SettingsColors picture" so anything still orange can be tracked down.
- New feature: panel style. One panel look for the whole mod: black see-through panels with rounded
  corners and a thin accent edge. The game's painted wood boards on the start screens (Settings window,
  character screen bar, popups, world list) are replaced by it, and the saga card and character list
  use it too (their own `BackgroundOpacity` settings are gone). Config section `[PanelStyle]`
  (colour, opacity of main and inner panels, edge on/off and width, corner radius, which pictures count
  as boards, `CharacterScreenBar`). The main menu's buttons get a panel behind them too
  (`MainMenuPanel`, `MainMenuPadding`).
- Hover colours: buttons that swap pictures or animate on hover no longer turn orange (picture swaps
  are recoloured and a guard checks animated buttons after each frame). The character screen's
  buttons lose their gold frames too, and so do the world and server screens, the create-world screen,
  Manage saves and the popups, including gold titles like "Select World".
- Manage saves: the cloud storage bar is easier to read (visible track with an accent edge, marks at
  25/50/75%, the filled part turns red as storage gets full: `StorageBar`, `StorageWarnAt`), and the pale
  gold title turns blue.
- Manage saves now shows the start screen picture behind it instead of the game's blurred campfire scene.
- Fix: pressing Back on the character screen no longer flashes the game's campfire scene before the
  start screen picture. The picture now appears at once when you leave the character screen.
- Menu colours keep working while Settings is open from the main menu (the main menu is switched off
  then, which made the colour pass lose track of the menu).

## 0.4.0
- New feature: character screen. Your character stands in front of a picture (the aurora plaza)
  instead of the campfire scenery, with flickering torch lights and an aurora glow on them. The camera
  jumps straight to the character. Character position, size, picture and lights are all in config
  section `[CharacterBackdrop]`. Own pictures: a `CharacterScreen` folder next to the DLL.
- Saga card beside the character: when the saga began, time in the world, deaths, kills, Forsaken
  slain, distance, building, crafting and best skills. Config section `[SagaCard]`.
- Character list down the side (click or Up/Down arrow keys) instead of the left/right arrows. Config
  section `[CharacterList]`.
- Character screen style: hides the save notice, accent-coloured name, renamable buttons. Config
  section `[CharacterScreenStyle]`.
- The start screen picture stays off the character screen while the backdrop is on.
- Test fixes: the character list no longer breaks (white box in the middle), the campfire and stones
  are hidden behind the picture, the campfire's orange light is dimmed on the character by default,
  the character starts nearer the centre and the saga card background is darker.
- Second test round: brighter character (stronger torches and aurora, new front light), character
  stands lower on the plaza, darker saga card and list backgrounds. The picture appears at once
  when the screen opens, so the campfire scene no longer flashes up first. The picture is sharp: the
  menu camera's depth-of-field blur is switched off while it shows (`SharpPicture`).

## 0.3.0
- New feature: menu colours. Valheim's orange-gold on the start screens (selected menu item and its
  arrows, the line above the menu, the links bottom left, Merch Store, on/off switches) becomes
  rune-glow blue. Any colour can be set in config section `[MenuColors]` (AccentColor).
- Button labels are kept blue every frame, so the hover colour on the main menu changes too. Writes a
  short "MenuColors check" to the log listing what the main menu buttons are made of.
- New feature: main menu cleanup. Hides the Merch Store button, the bottom-left links (Changelog, EULA,
  Show Player.log) and the "modded version" notice, and clears keyboard jumps to them. Config section
  `[MainMenu]`.

## 0.2.0
- New feature: start screens and loading screens. The Gods Forgotten pictures behind the main menu,
  world list and credits, and on the loading screen when entering a world, respawning or teleporting.
  A different picture each time (Rotate, Random or Fixed). Hides the Valheim logo on the main menu.
  Config sections `[StartScreens]` and `[LoadingScreens]`.
- Pictures can be swapped without rebuilding: put JPG/PNG files in a `StartScreens` or `LoadingScreens`
  folder next to the DLL.
- Removed the HelloWorld example feature.
- Build: the picture folders in src/Assets are packed into the DLL (JPGs only); the test profile path in
  the csproj now points at "The Gods Forgotten".

## 0.1.0
- First version: project set up from the starter kit (example HelloWorld feature).
