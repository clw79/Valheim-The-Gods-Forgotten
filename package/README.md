# The Gods Forgotten

A large overhaul of Valheim, from the loading screens to the HUD, with a modern, clean look.
Every feature can be switched on or off and tuned in the config.

## Features

### Start and loading screens
The Gods Forgotten pictures behind the main menu, world list and credits, and on the loading screen
when you enter a world, respawn or teleport. You get a different picture each time: in turn (Rotate),
at random, or always the same one (Fixed). The Valheim logo is hidden on the main menu, since the
pictures carry their own title. The loading tips and progress stay on top.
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

### Roads
Roads between the world's locations, made when a world is first loaded. The spawn stones, boss altars,
Haldor, Hildir, villages, crypts, towers and other important places on each island are joined by roads
that follow the land, avoid steep hills and water, and join up and share the way where they can. The
ground is flattened and paved (or a dirt track) and trees and rocks are kept off.
- **New and modded locations:** locations added later (a game update, a location mod such as Expand
  World Data, or the `genloc` command) are joined to the nearest road automatically, when the world loads
  or as soon as they appear. Locations the mod doesn't know get a road if they are big enough, and you
  can add any by name with priorities (`ExtraLocations`) or leave some out (`ExcludeLocations`).
- Roads appear in land nobody has visited yet (the game only builds each piece of land once), so they
  show best in a new world or unexplored areas. The road plan is saved per world in
  `BepInEx/config/TheGodsForgotten/Roads/`.
- Console (with `devcommands`): `tgf_roads info`, `tgf_roads map` (pins along the roads),
  `tgf_roads link` (link new locations now), `tgf_roads pave 1` (press roads into explored land around you).
- Only the server (or the host in single player) needs the feature on; everyone sees the roads.

Config section `[Roads]`.

## Install
Install with a mod manager (Thunderstore / r2modman), or copy `TheGodsForgotten.dll` into
`BepInEx/plugins/TheGodsForgotten/`.

## Config
All settings are in `BepInEx/config/clw79.TheGodsForgotten.cfg`, one section per feature, each with an
`Enabled` switch. Settings can also be changed in game with ConfigurationManager (F1).
