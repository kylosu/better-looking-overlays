# Changelog

<!-- Agent read route: read only the newest relevant release; locate older versions by searching `^## ` headings. -->

## 0.1.7 (unreleased)

### Changed

- Changed area and overlay fills to draw as merged rectangles instead of one square per cell, so a large home area sends the graphics card far fewer vertices for the same picture.
- Changed the selected zone to redraw from its saved outline until its cells change, instead of reading every cell each frame.

## 0.1.6 (2026-12-05)

### Added

- Added an On hover choice for zone names, which names only the zone under the mouse, at any zoom level. If the zone's top-left corner is off screen, the name appears next to the cursor instead.

### Changed

- Changed the zone names checkbox to a dropdown with Off, Always and On hover. A saved "on" setting carries over as Always.

## 0.1.5 (2026-12-05)

### Fixed

- Fixed range rings of one size sometimes losing part of their outline after a ring of that size was shown in the map's bottom-left corner. Thanks to Spagles.
- Fixed the settings preview not updating when the option to brighten the selected zone's pattern was turned on or off. Thanks to Spagles.

## 0.1.4 (2026-12-01)

### Fixed

- Fixed an allowed area not showing, or flickering, while the mouse is over it in the schedule tab, a pawn's area selector or the expand and clear area menus.

## 0.1.3 (2026-12-01)

### Added

- Added Simplified Chinese and Russian translations for the mod's in-game text.

## 0.1.2 (2026-12-01)

### Added

- Added support for Auto Mod Config (Continued), with an example preset in `Extras/Better-Looking-Overlays-AutoConfig`.

## 0.1.1 (2026-12-01)

### Fixed

- Fixed Build Coverage Preview showing no coverage colours while this mod was loaded.

## 0.1.0 (2026-11-30)

First release.

### Added

- Gave each zone one merged border in its own colour, with a glow that fades inward and a faint fill. The selected zone gets a lighter border with a bright glow.
- Drew radius rings, placement previews, animal pens and room highlights with the same outline. Debug overlays keep the vanilla look.
- Added borders to home, allowed, roof and clearing areas, with their own fill strength.
- Added solid, dashed, long dash and dotted line styles, and rounded corners.
- Added 11 fill patterns, chosen per zone and area type, with an option to brighten the selected zone's pattern.
- Added zone names written on the floor, fading out as you zoom out.
- Added a vanilla option for each zone type.
- Added a settings window with a live preview and a reset button.
- Supported RimWorld 1.6 and 1.7.
