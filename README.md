# SE2AirVent

Space Engineers 2 prototype plugin: an Air Vent block that fills airtight rooms with air from your oxygen tanks, empties them again, and shows you where a room leaks.

## Before you run it

This is a prototype plugin, not part of the game. A plugin is code that runs inside Space
Engineers 2 with the same access to your PC as any program you start, and it is not signed or
checked by anyone. Only run it if you trust the person who gave you this zip, and back up any
save you care about first.

## Try it

1. Unzip anywhere.
2. Double-click `launch.cmd`. It finds Space Engineers 2 through Steam and starts it with the plugin.
   If it can't find Steam, run `.\find-game.ps1 -SteamDir "<folder containing steam.exe>"` once in PowerShell.
3. Load a world. Build a closed room out of fully welded blocks, and put an **Air Vent** (build menu: Production > Gases)
   in a wall with its fan facing into the room. Give it power, and connect an oxygen tank to the large port on the side opposite the fan (directly or through conveyors).
4. Watch the light beside the fan. Open the vent in the terminal (Control page) to choose Pressurize or Depressurize; the chosen one is lit up.

Prefer starting from Steam? Add this to the game's Launch Options instead:
`-plugins:"C:\full\path\to\SE2AirVent.dll"`

## What it does

- **Air Vent** block: as wide and high as a large block and half as deep (the space in front of the fan is free to build
  in). The fan and its protective grid fill one large face; one large conveyor port is in the middle of the opposite one. Costs 20 steel plates, 20 construction components, 10 motors and
  5 electronic parts. Needs 100 W.
- **Airtight check**: the vent looks at the room in front of its fan whenever something changes: a door at the room opens or closes, a block at it is welded up, ground down or removed, or a block is added to or taken off the ship. (Every 5 seconds it looks anyway, for rock that was dug away.) Fully welded blocks, closed doors
  and rock or ground are walls. Blocks that aren't welded up, and open doors, let air through.
- **Pressurize**: takes oxygen from the tanks on its conveyors and fills the room. A room of 5 x 5 x 5 large blocks
  takes 3 seconds; larger rooms take longer, smaller ones less. Without oxygen it waits.
- **Depressurize**: takes the air out and puts it back into the tanks (it is let go if there is no tank or no space).
  Works on planets with air too: a sealed room there can be emptied.
- **Wind**: streaks in front of the fan while air moves, away from it when filling and towards it when emptying. The
  fan turns while air moves and keeps turning for as long as it holds the room under pressure.
- **Losing air**: when a room with air in it springs a leak (a door opens, a block goes), its air escapes within a few
  seconds: streaks rush along the way to each leak, draw together at the hole and shoot out of it.
- **Control panel**: the small panel with the blue screen under the fan is where you open the vent's terminal; only the panel lights up when you aim at it.
- **Finding leaks**: if the room isn't airtight, a yellow line runs from the fan to each leak (up to 8) and a red box
  pulses on the hole. The lines show through walls. Switch them off per vent on the Control page.
- **Indicator light**
  - Red: switched off, no power, or not welded up.
  - Yellow: the room is not airtight (blinks while it is first looked at).
  - Green: pressurized. Blinks while filling.
  - Blue: depressurized, or waiting for oxygen. Blinks while emptying.
- **Breathing**: in a sealed room with air in it your suit's oxygen is topped up as on a planet with air; in a sealed
  room without air it isn't, even on such a planet.
- Several vents in one room share its air. A vent remembers its setting and the room's air in the save.

## Tuning

Create `tuning.json` next to `SE2AirVent.dll`; it is read again whenever it changes. All values are optional:

```json
{
  "FillSecondsFor5x5x5": 3,
  "LitresPerCubicMetre": 1,
  "RecheckSeconds": 5,
  "MaxRoomCells": 2000000,
  "MaxLeaks": 8,
  "RockReach": 4,
  "CheckVoxels": true,
  "ScanMilliseconds": 4,
  "MaxLeakCells": 60000,
  "LeakSeconds": 4,
  "FanTurnsPerSecond": 3,
  "WindStreaks": 18,
  "BreathableFrom": 0.2
}
```

A room of 5 x 5 x 5 large blocks (1,953 m3) takes 1,953 L at 1 L per m3; a stock oxygen tank holds 8,000 L.

## Keys

None. Everything is on the vent's Control page in the terminal.

## Known limits

- Prototype: single player only.
- Only the vent's own ship (or station) and rock count as walls. Another ship docked over a hole doesn't seal it, and
  neither do blocks on a rotor or piston.
- Any fully welded block is airtight wherever it fills its cells, whatever it looks like (grated catwalks too). The
  check works on 25 cm cells, so gaps thinner than that aren't seen.
- A room larger than 2,000,000 cells (31,250 m3) counts as not airtight.
- The wind is drawn with lines, not particles. Air has no effect on anything but the suit's oxygen.
- In creative mode the tanks are left alone.
- Remove the plugin and the vents disappear from your saves' ships; back up saves you care about.
- Built against Space Engineers 2 4.1.1.97 (Steam). A game update can break it.

## Logs

- Plugin: `%APPDATA%\SpaceEngineers2\AirVent\`
- Game: `%APPDATA%\SpaceEngineers2\Temp\Logs\` (search for "Plugin NOT loaded" if nothing happens)

## Third-party

Uses [Harmony](https://github.com/pardeike/Harmony) (`0Harmony.dll`), MIT licence - see
`0Harmony-LICENSE.txt`.

## Build from source

`run-game.ps1` builds, deploys a copy to `bin\Deploy` and launches the game.
`package.ps1` makes the shareable zip in `dist\`.
