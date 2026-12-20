# The Gods Forgotten

A large overhaul of Valheim, from the loading screens to the HUD, with a modern, clean look.
Every feature can be switched on or off and tuned in the config.

## Features

### Start and loading screens
The Gods Forgotten pictures behind the main menu, world list and credits, and on the loading screen
when you enter a world, respawn or teleport. You get a different picture each time: in turn (Rotate),
at random, or always the same one (Fixed). The Valheim logo is hidden on the main menu, since the
pictures carry their own title. The loading tips and progress stay on top.

Use your own pictures without rebuilding: make a `StartScreens` or `LoadingScreens` folder next to
`TheGodsForgotten.dll` and put JPG or PNG files in it. They replace the built-in pictures and are shown
in file-name order.

Config sections `[StartScreens]` and `[LoadingScreens]`.

### Menu colours
Valheim's orange-gold on the start screens becomes rune-glow blue, matching the runes in the start
screen art: the selected menu item and its arrows, the line above the menu, the small links and the
on/off switches. Pick any colour with `AccentColor`. Config section `[MenuColors]`.

### Main menu cleanup
A cleaner main menu: hides the Merch Store button, the links in the bottom left corner (Changelog,
EULA, Show Player.log) and the "You are playing a modded version" notice. Each can be switched back
on. Config section `[MainMenu]`.

## Install
Install with a mod manager (Thunderstore / r2modman), or copy `TheGodsForgotten.dll` into
`BepInEx/plugins/TheGodsForgotten/`.

## Config
All settings are in `BepInEx/config/clw79.TheGodsForgotten.cfg`, one section per feature, each with an
`Enabled` switch. Settings can also be changed in game with ConfigurationManager (F1).
