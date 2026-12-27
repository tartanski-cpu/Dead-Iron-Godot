# Grown trees and the clear sky (from Flowduro)

David, 27 Dec 2026: the trees and the general look more like his other game, Flowduro, within the
Quest's budget. First patch: **Saddell**, whose whole trail runs through forest. Every other map is unchanged.

- **Trees**: `scripts/TreeField.cs`, `shaders/tree_*.gdshaderinc`, `data/trees.json` (which places, which
  kinds), distances per detail level in `data/detail.json` (`tree*`). Files in `data/places/_trees/`, made
  from Flowduro's by `tools/trees/pack.gd` (scans CC0, Poly Haven and ambientCG).
  The same trees stand in the same spots at the same sizes, so what the trucks and winch meet is unchanged.
- **Sky, sun, haze**: `data/look.json`, `Main.ClearSky`; the sky is one picture (`tools/trees/sky.gd`).
- **Off**: menu, Settings, Picture, "Grown trees"; or `--oldtrees`. Both the trees and the light go back.

| | near (whole tree) | mid | cards (2 triangles) | variants a kind | light |
|---|---|---|---|---|---|
| quest | 14 m | 45 m | 900 m | 2 | per corner, own sums, no relief |
| pc | 38 m | 115 m | 2,500 m | 3 | per pixel, relief, shadows |
| ultra | 60 m | 180 m | 3,600 m | 3 | as pc |

Desktop counts at the Quest's level (Mobile renderer), old trees then new:

| Saddell view | draw calls | triangles |
|---|---|---|
| `--along=370` | 214 -> 196 | 826k -> 614k |
| `--along=125 --truck=scout` | 229 -> 199 | 746k -> 549k |
| in the wood, `--view=-44,1.7,36,150,6` | 75 -> 72 | 448k -> 364k |

Triangles are not the risk: leaves with holes are drawn over one another, which costs the headset's graphics
chip in pixels. **Headset frame time not measured yet.** If it is too dear: `treeNear`, then `treeMid`, then
`treeCards` down.

Another map: add its kinds to `data/trees.json`, pack those kinds, add it to `data/look.json` "places".
Kinds Flowduro lacks: aspen, cloudtree, palm. The headset's trees are lit by the sun and sky only: lamps,
when they come, need adding to `lit()`. Pictures must use the Mobile renderer: the OpenGL one draws near trees black.
