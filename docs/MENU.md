# The start menu

The game opens on `scenes/menu.tscn` (`scripts/menu/StartMenu.cs`), a traditional game's front
menu, before the game scene (`scenes/main.tscn`). Chosen 11 Dec 2026 from the mock-ups in the
project files (`godot-menu/`).

- **Pages** (`scripts/menu/MenuUi.cs`): title (Continue, New game, Play together, Settings,
  Credits, Quit), choose your country, play together, settings (Picture, Sound, Controls,
  Comfort, Player, Testing), credits. Built in code for a screen 900 points high; colours, fonts
  and small pieces in `MenuLook.cs` (Inter, OFL, subset to Latin in `data/menu/fonts/`).
- **The maps** are `data/maps.json`, in the web game's start-menu order. A map with `place`
  set (its exported folder) can be started; the rest show "not ported yet". A map port sets
  `place` (and may swap `thumb` for a Godot picture, 480 x 270, `--menupage=none` gives one).
- **Saved games** (`scripts/GameSave.cs`, 15 Dec 2026): one per map, `user://saves/<map>.json`: where
  you were (on foot, or in her seat) and her whole `TruckState`, written every `saveEvery` s, on
  Start menu / Quit, and when the headset puts the game away. Continue (and a map's CARRY ON) takes it
  back, her engine stopped; NEW GAME / START begins in the barn and the next save replaces the old.
  Not kept yet: loose kit, parts off her, tools, ruts, the barn crane. Tests: `--place=<id> --save`
  keeps one, `--resume` takes it back.
- **Behind it** (`Backdrop.cs`): the last map's ground, trees and a merged Ranger, built from
  the same pieces as the game. Desktop: a camera drifting round her, blurred behind the option
  pages. Headset: you stand still a few metres off her.
- **In the headset** (`MenuBoard.cs`): the same pages drawn into a 1600 x 900 picture on a
  1.6 x 0.9 m board, 1.4 m in front of your head. Each hand's beam is the mouse, the trigger its
  button; B or Y goes back, a stick moves like the arrow keys, a grip changes the settings' tab.
  The board is cut out, not blended (alpha scissor): one draw call and one 1600 x 900 target.
- **Settings** are kept on the machine (`user://menu.json`, `MenuPrefs.cs`) as overrides of
  `data/stage1.json`'s keys (`Settings.Load` lays them over), plus `volume`, `snapTurn`,
  `readout`. Only settings that do something now are offered; the rest say "Comes later".
- **Play together** is laid out and switched off: the host's code (6 of
  `ABCDEFGHJKLMNPQRSTUVWXYZ23456789`, no O/0 or I/1) and the join keys work, Open and Join wait
  for the multiplayer stage.
- **The in-game menu**: a tap of Esc, or the left controller's menu button, opens Resume / Start menu /
  Quit (`MenuReturn.cs`; in the headset a small board pointed at with the beams, which then has the
  hands to itself). `--ingamemenu` opens it at the start, for a picture.
- **Loading**: a whole place shows a "Loading <map>…" card while it is built (`Main.LoadingCard`);
  the card is taken out of the tree before the player's camera is made, so that camera is the current one.
- **Choosing a map**: pointing at a card only lights its edge faintly; the chosen map (orange edge)
  changes only when a card is clicked or pressed.
- **Map files** are `*.gzdata`, never `*.gz`: Android's packaging unpacks and renames `.gz` assets.

Checks without a screen (after `--`): `--menushot=a.png [--menupage=maps|together|settings|credits|none] [--menutab=n] [--menuboard]`;
`--menucheck` (mouse, pad and keys; with `--menuboard` the hand's beam) prints `MENU CHECK PASS`;
`--menugo` starts the last map and comes back. The game's own switches (`--bench`, `--shot=`,
`--view=`... and `--play`) skip the menu, so `scripts/capture.sh` and the bench work as before.
