# Changelog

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
