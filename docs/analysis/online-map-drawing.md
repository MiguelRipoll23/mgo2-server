# How the client draws its 2D map

Read from MGO2.ELF and the stage scripts for the website's live view, which draws
the same sheets and markers.

| Function | Address | What it does |
| --- | --- | --- |
| `OnlineMap_Create` | `0xbd8148` | loads the full-screen map's layout and its sheets |
| `OnlineMap_Open` | `0xbdc658` | opens it |
| `OnlineMap_CollectEntries` | `0xbd60a8` | gathers the players and objectives to mark |
| `OnlineMap_DrawMembers` | `0xbd71f0` | places the player arrows |
| `OnlineMap_UpdateSpawnSelection` | `0xbdcb38` | the spawn point picker |
| `OnlineRadar_DrawMembers` | `0xb0b870` | the same arrows on the corner radar |
| `OnlineRadar_DrawObjectives` | `0xb0c350` | bases, targets and goals on the radar |
| `OnlineRadar_DrawSelf` | `0xb0ca98` | the white arrow of the local player |

## Projection

Each stage script gives the map a width, a depth and an origin offset in stage
units. A point lands on the sheet at:

    u = 0.5 + (x + offsetX) / width
    v = 0.5 + (z + offsetZ) / depth

X runs to the right and Z down. A position on the wire counts in steps of ten of
these units, so it is multiplied by 10 first. Heading 0 faces +Z (down the
sheet) and `0x4000` faces +X (right).

## Colours

| Used for | RGB |
| --- | --- |
| Team 0, blue | 69, 104, 255 |
| Team 1, red | 249, 89, 68 |
| Team 2, Snake and the Mk. II | 255, 184, 96 |
| No side | 230, 230, 230 |
| The map's lines | 255, 154, 69 |
