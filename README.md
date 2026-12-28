# Cargo Manager Plus

![The new cargo panel beside a view into the hold of a C-75 loaded with a tank and smaller vehicles](images/main.jpg)

A Nuclear Option mod that replaces the game's cargo menu with a searchable, sortable panel, lets you remove single items from the hold, and lets you choose the drop order by dragging them.

The game's own menu, for comparison:

![The original cargo menu: an outline of the hold with Add and Clear buttons and a dropdown](images/before.jpg)

## Features

- **Search** by unit name, code or category. Every word you type must match. While you type, the keyboard does nothing else, so T does not open the chat.
- **Filter** by type: Supplies, Trucks, Light, Armored (including tanks), Artillery, Air def, Radar. Each button shows how many units match. A unit is listed under every type it fits (see [Categories](#categories)). "Airdrop only" hides units that cannot be airdropped. "Fits now" hides units that cannot be added right now.
- **Sort** by clicking the Unit, Mass or Stock/Price column header. Click again to reverse.
- **Add** a unit by clicking its row. The list shows every unit the hold could take when empty, using the game's own rules. Units that cannot be added right now, for lack of weight, floor space, stock or a vehicle depot at the base, are greyed out and cannot be clicked. The reason is in orange: a mass too heavy for the weight left, "0 left" or "no depot". If nothing is orange, there is no floor space for it.
- **Remove** a single unit by clicking its box in the hold layout, or with the − button in the Loaded list. The + button there adds another of the same unit. "Clear all" still empties the hold.
- **See the hold** from above, to scale, with the nose to the right and every loaded unit in its place. The number on each box is its place in the drop order.
- **Choose the drop order** by dragging boxes in the hold layout. Units nearest the tail drop first. See [Drop order](#drop-order).
- **See a unit's stats** by resting the pointer on it for a second, in the list, in Loaded or in the hold: top speed, armor, capture strength, radar range, weapons with their range, how the game rates it against each kind of target, and its encyclopedia description. With Cargo Purchase installed it shows the price too. This works for dimmed units as well.
  - Top speeds are lower than in the game's encyclopedia, which shows vehicles 3.6 times too fast.
- **Look into the hold** while managing cargo. The [MC-260 Chimera](https://github.com/Aryx3D/Aryx-MC260-Chimera) mod and the UH-90's front and rear bays have this view already. This adds it to the C-75, the VL-49 and the UH-90's full bay. Turn it off with `HoldCamera`.
- The panel takes the place of the game's cargo menu. Drag it by its title bar, and it remembers where you put it. It stays above the loadout row, so the Manage Cargo button is always in reach. In multiplayer it opens behind the chat and kill feed: click it to bring it in front. Opening the chat puts it behind again.

The last column shows how many of each vehicle the base has left, or "no limit" for supplies and in missions with unlimited cargo. With the Cargo Purchase mod installed it shows each unit's price instead. At a base without a vehicle depot it says "no depot" for every vehicle. In the mission editor it shows the unit's value.

Hover a box in the hold layout to see when it drops. A click removes it:

![The Type-12 MBT highlighted in red in the hold layout, with the hint "drop 5 of 9"](images/remove.jpg)

Rest the pointer on a unit for its stats. This is the VL-49's hold:

![The info card for the LCV25 AA, showing speed, armor, weapons and description](images/info-card.jpg)

Search narrows the list as you type:

![Typing "Spear" leaves only the Spearhead MBT](images/search.jpg)

In the column headers, an up arrow means smallest (or A) first and a down arrow means largest (or Z) first.

## Drop order

Drag a box toward the tail to drop that unit sooner, or toward the nose to drop it later. The yellow spot shows where it will land, and the other boxes and their numbers move to show what letting go would do. Pull a box past the tail to drop it as soon as possible.

![Dragging the Type-12 MBT in the hold layout: a yellow spot shows where it lands, and every box shows its new drop number](images/drag.jpg)

The game packs the hold itself, in load order, and always drops the unit whose centre is nearest the tail. The mod only picks the load order, so a box can only go where some load order puts it. If a unit can only have certain places in the drop order, the hint says which. With large mixed loads there are too many load orders to try them all, so the mod tries a selection of them and leaves that hint out.

The order is set before takeoff and cannot be changed in flight.

## Categories

A unit is listed under every category it fits, and All counts it once.

| Category | Units |
|---|---|
| Supplies | Everything that is not a vehicle, plus munitions trucks and fuel tankers |
| Trucks | The game's truck type, plus anything on a truck: the MSV, HLT and LCV25 families and the LCV45 |
| Light | The game's UGV and LCV types, AFVs under 12 t, and the LCV25 AA |
| Armored | The game's AFV and MBT types from 12 t, plus any vehicle with armor tier 3 or more |
| Artillery | The game's artillery type |
| Air def | The game's AAA, IR SAM and radar SAM types, fire control trucks, and light or armored vehicles the game rates mainly for anti-air |
| Radar | The game's radar type, plus any vehicle that carries a radar |

Categories only change what this panel lists. They do not change the units.

## Client side only

The mod adds and removes cargo through the same calls as the game's own Add and Clear buttons, before the aircraft spawns. Changing the drop order loads the same units again in another order. Nothing new is sent over the network, so it works in multiplayer whether or not the host has it.

Removing one unit empties the hold and loads the others again. The game packs cargo in load order, so the boxes may move around. In the rare case that the rest no longer fits, nothing is removed and the BepInEx log says so.

## Install

Needs BepInEx 5. Copy `CargoManagerPlus.dll` into `Nuclear Option\BepInEx\plugins\CargoManagerPlus\`.

## Settings

`BepInEx\config\ragessler.cargomanagerplus.cfg`, created on first run:

| Setting | Default | Meaning |
|---|---|---|
| `HoldCamera` | true | Look into the hold while managing cargo. When off, only aircraft that come with this view have it. Takes effect the next time you open the cargo menu |
| `PanelHeight` | 560 | Height of the panel, not counting the hold layout (320 to 1000) |
| `OffsetX`, `OffsetY` | 0 | Where you dragged the panel. Set both to 0 to put it back |

## Build

```powershell
.\build.ps1
```

No SDK needed. The script checks that the game members the mod uses still exist, then builds `dist\CargoManagerPlus.dll`.

## Test checklist

1. Open the cargo menu on a cargo aircraft. The panel appears, fully on screen and above the loadout row, and nothing of the old menu is visible.
2. Type in the search box: the list narrows and the type counts update. The x button clears it.
3. Click a type button, then All. Toggle "Airdrop only".
4. Click each column header twice: the arrow flips in place, right after the text, and the order reverses.
5. Click a row: the unit appears in the hold and in Loaded, and the weight in the title bar goes up.
6. Fill most of the floor. Units too big for the gap left are dimmed and do nothing when clicked. Load up to the weight limit: the list keeps its units, dimmed and with their mass in orange. Turn on "Fits now": they disappear and the type counts drop. Remove a unit: they come back.
7. Load different units: their boxes appear in the hold layout, to scale and inside its outline. Hover each box: it turns red and the hint names it. Click it: only that unit is removed.
8. Use − and + in Loaded. + is greyed out when another would not fit or is out of stock.
9. Without Cargo Purchase installed, the last column says Stock and counts down as you add vehicles.
10. Loadout price updates after each change, and the cargo you set up is what you take off with.
11. Drag the panel, close and reopen the menu: it stays where you left it.
12. Click Air def: the Hexhound SAM is listed. It is under Light too. The LCV25 AT and AA are both under Light and Trucks, the Linebreaker SAM is under Armored and Air def, and All counts each unit once.
13. Rest the pointer on a unit in the list, in Loaded and in the hold: an info card opens beside the panel, fully on screen, and closes when you move away. The LCV25 AT is listed under Light with a top speed of 100km/h.
14. Click Manage Cargo on the C-75, the VL-49 (each bay) and the UH-90 (each bay): the camera looks into the hold through the ramp. Click it again: the camera goes back outside. Turn `HoldCamera` off and reopen the menu: the C-75 and VL-49 stay in the outside view.
15. In multiplayer as a client, load and remove cargo, then take off: the host accepts it.
16. Load several different units and drag a box toward the tail: the others move, the numbers change, and it lands on the yellow spot. Take off and drop the cargo: it drops in the numbered order.
17. Click boxes quickly: each click removes a unit and none starts a drag.
18. Open the cargo menu at a base without a vehicle depot: vehicles are listed but dimmed, say "no depot" in orange and do nothing when clicked, and supplies can still be added. At a base with a depot, vehicles with none in stock are dimmed and say "0 left" in orange. "Fits now" hides both.
19. In multiplayer with messages over the panel, click the panel: it comes in front and works as normal. Open the chat: the panel goes behind it.

## AI assistance

Written with substantial AI assistance (Claude). Not affiliated with Shockfront Studios.
