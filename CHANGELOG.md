# Change log

## Unreleased

- First version: the Air Vent block (Production > Gases): half-height model with fan, protective grid, indicator
  lights and a small conveyor port on the back; icon; recipe of 20 steel plates, 20 construction components, 10 motors
  and 5 electronic parts; 100 W.
- Airtight check of the room in front of the fan on 25 cm cells: fully welded blocks, closed doors and rock are walls.
- Pressurize takes oxygen from the tanks on the vent's conveyors (3 s for 5 x 5 x 5 large blocks, by room size);
  Depressurize puts it back. Rooms on planets with air can be emptied.
- Indicator light: red, yellow, green, blue, blinking while air moves. Fan turns and wind streaks show while air moves.
- Leak finder: a line from the fan to each leak and a pulsing box on the hole, seen through walls.
- Suit oxygen follows the room's air in sealed rooms.
- Mode, leak lines on/off and status on the terminal's Control page. `tuning.json` for the numbers.
- Fixed: the block was left out of the game because the indicator light's render state was wrongly required to be a world definition.
- Changed the block's shape: a slab as wide and high as a large block and half as deep, with the fan on one large face
  and the conveyor port on the opposite one. Blocks placed with the old shape keep their place but look and sit differently.
- The conveyor port is now a large one (1.5 m), as on the top and bottom of an oxygen tank.
- Control page: Pressurize and Depressurize are two tiles; the chosen one is lit up and marked "(selected)".
- The log now says what the search for oxygen tanks found (conveyor groups reached, tanks in the world).
- The fan keeps turning while the vent holds a room under pressure.
- A control panel under the fan, on the same face; the terminal opens there instead of anywhere on the block.
- Leaks and re-sealing are noticed much sooner: rooms are looked at twice a second (was every 2 s), a room counts as
  leaking as soon as the first leak is found, and the search for further leaks is cut short (`MaxLeakCells`).
- Air loss: a room with air that springs a leak loses it over `LeakSeconds` (4 s), with streaks of air rushing to each
  hole and out of it. The log notes how long each look at a room took.
- Rooms are now looked at when something happens instead of by the clock: a door at the room opens or closes, a block
  at it is welded up, ground down or removed, or blocks are added to or removed from the ship (the game's own signal).
  A slow look every `RecheckSeconds` (now 5 s) stays for rock that is dug away.
- The search for leaks takes the cells nearest the outside first, so a leak is known as soon as the search is through
  the hole instead of after filling all of the outside (was about 2 million cells and 5 s in the test world).
- The control panel's screen is blue, and only the panel lights up when aimed at (the whole block did before).
