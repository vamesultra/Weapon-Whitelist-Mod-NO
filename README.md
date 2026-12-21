# Weapon Whitelist

A BepInEx mod for Nuclear Option that lets you add specific weapons to specific pylons on specific aircraft. You could put the laser on one of the Cricket's slots, or give one Compass pylon an extra Scythe, without unlocking every weapon everywhere.

**Single player only.** Your added weapons appear when a single-player game starts. They're removed as soon as you go back to the menu or into multiplayer.

Version 1.0.3

---

## Installation

1. Install [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) for Nuclear Option, or use NOMM, which installs it for you.
2. Copy the `BepInEx` folder from the zip into your Nuclear Option folder. The mod should end up here:

   ```
   Nuclear Option\BepInEx\plugins\WeaponWhitelist\WeaponWhitelist.dll
   ```

3. Start the game. To check that it loaded, look for `Weapon Whitelist starting...` in `BepInEx\LogOutput.log`.

## How to use it

1. Open the window with **F11**, or click the **Weapon Whitelist** button in the top-right corner of the main menu.
2. **Pick an aircraft.** The search box at the top filters the list. Aircraft you've added weapons to show a `+N` count.
3. **Pick a pylon.** Pylons with added weapons also show `+N`.
4. **Search for a weapon** and click **Add**.
   - Each weapon is tagged **(internal)** or **(external)**.
   - **Already allowed** means the pylon can carry that weapon without the mod.
   - **Added** means you've already added it to that pylon.
5. To take a weapon off a pylon, click **Remove** next to it under "Added by you".

Every change saves straight away. You can edit rules from the main menu at any time. They only take effect in single player.

### Matching pylons

Left/right pairs, like wing pylons, have a tick box: **Also apply to the matching pylon**. It's on by default, so a weapon goes on both sides. This keeps the game's linked left/right selection working. Untick it to change one side only.

### Edits during a mission

If you edit rules in the middle of a single-player mission, the change shows in the hangar the next time you select that aircraft.

## Good to know

- **AI aircraft aren't affected.** They keep using their normal preset loadouts.
- **Cargo pods aren't listed.** The game allows only one cargo option per pylon, and adding a second could break loadouts.
- **Your game keys still work while you type.** Key bindings can fire while you're typing in a search box. It's easiest to set up rules from the main menu.
- **Saved hangar loadouts in multiplayer.** If a saved default loadout uses an added weapon and you then join a multiplayer game, the server rejects that pylon and leaves it empty. This is normal game behavior.
- **Internal or external is a best guess.** A weapon is tagged internal if the game marks it as a weapons-bay mount, or if its name contains "internal" or "bay", which covers built-in guns. If one is tagged wrong, it's just a label and doesn't change anything.

## Settings

The settings live in `BepInEx\config\weaponwhitelist.cfg`. You can also change them in game with Configuration Manager (F1).

| Setting | Default | What it does |
|---|---|---|
| Open window | `F11` | The key that opens and closes the window |
| Show main menu button | `true` | Shows the button in the top-right corner of the main menu |

If you change the default key in a new version, an existing `.cfg` file keeps your old key. Edit the line or delete the file to get the new default.

## Rules file

Your rules are saved to `BepInEx\config\WeaponWhitelist.rules.json`. You can edit it by hand, back it up or share it.

```json
{
  "version": 1,
  "rules": [
    {
      "aircraft": "<aircraft id>",
      "aircraftName": "<display name, for your reference only>",
      "hardpoint": 2,
      "hardpointName": "<pylon name>",
      "weapons": [ "<weapon id>", "<weapon id>" ]
    }
  ]
}
```

- `aircraft` and `weapons` use the game's internal IDs. The window fills these in for you.
- `hardpoint` is the pylon number, counting from 0. If a game update reorders the pylons, the mod finds the pylon again by `hardpointName`.
- If an aircraft or weapon isn't installed, its rule is skipped with a warning in the log. The rule stays in the file.
- If the file can't be read, for example because of a typo after a hand edit, the mod starts with no rules and won't overwrite the file. Fix or delete the file, then restart the game.

## Compatibility

- Works with modded aircraft and weapons, including Blueprinter-based ones.
- Can be installed alongside **Unrestricted Weapons**, but you'll usually want only one of them turned on at a time.
- Doesn't change any game files. Remove the DLL and everything goes back to normal.

## Troubleshooting

- **The window doesn't open.** Check that no other mod uses the same key, then change "Open window" in the config if needed. Also check that `Weapon Whitelist starting...` appears in `LogOutput.log`.
- **An added weapon doesn't show in the hangar.** Make sure you're in a single-player game, then reselect the aircraft.
- **The game freezes on launch.** Check the last lines of `LogOutput.log`. If the last line is `Weapon Whitelist starting...`, report it, with the log attached.

## Building from source

The source is in `source/Plugin.cs`. To build it, compile a .NET Framework 4.x class library that references these files:

- From `NuclearOption_Data\Managed`: `Assembly-CSharp.dll`, `UnityEngine.dll`, `UnityEngine.CoreModule.dll`, `UnityEngine.IMGUIModule.dll` and `Newtonsoft.Json.dll`
- From `BepInEx\core`: `BepInEx.dll` and `0Harmony.dll`

## Credits

The idea builds on **Unrestricted Weapons** by nikkorap, now maintained by JUSTJ7780. Weapon Whitelist is a separate mod, written from scratch, that gives you per-pylon control instead of unlocking every weapon everywhere.
