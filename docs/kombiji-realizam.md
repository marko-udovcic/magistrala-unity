# Player vans: realism pass (kombi3, 29. 11. 2026)

The four player vans (Furgon L4H1, Galeb L3H2, Dugi kombi firme / Sprinter-like, Mali kombi) share the L4H1 node contract.
Their look comes from three layers; this file is the order to rebuild them after a new export.

## 1. GLB pipeline (offline, per van, in this order)

| step | van | command | what |
|---|---|---|---|
| a | all | Blender export scripts in `BalkanDriver/assets-src/<van>/scripts` (see each `izvjestaj.md`) | LOD0/1/2 GLBs |
| b | L4H1 | `python3 Tools/kombi-l4h1/finish_glb.py <lod0> <lod1> <lod2>` | eye / steering / rear threshold / door skins / box liner |
| c | Galeb L3H2 | `Tools/vehicles/galeb/fix_lettering_r.py <glb ...>` | the R of GALEB TRANSPORT (idempotent) |
| **e** | **all** | `Blender -b --factory-startup -P Tools/vehicles/look/bake_vertex_ao.py -- <id> <lod0> <lod1> <lod2>` | **vertex AO + cavity dirt into COLOR_0 (last!)** |

`<id>`: `galebl3h2` (GalebL3H2/galeb*.glb), `sprinter` (SprinterFirma/sprinter*.glb), `mali` (MaliKombi/mali-kombi*.glb),
`l4h1` (KombiL4H1/kombi-l4h1*.glb). ~1-1.5 min per van on the M2 Air. Step e must run after every other GLB pass: a primitive
appended later has no COLOR_0. Re-running e is safe: its accessors are named `vao` and are overwritten in place.

Then in Unity: the GLBs reimport by themselves (Resources/Vehicles/*); no menu to run.

### Why vertex AO and not a texture bake
The source UVs are unusable (a third of the paint / plastic triangles have zero UV area, others span hundreds of units). A real
unwrap + 2K AO atlas per van and LOD would need a new material contract (an occlusion texture on every glTF material, a second
UV set the Detail pass would have to keep). The meshes are dense (LOD0 60-140k vertices), glTFast's shaders already multiply the
base colour by COLOR_0, so the bake costs no texture, no sampler, no shader change, +4 bytes per vertex (~1.5 MB per LOD0 GLB).
Limits: on big flat panels the AO is only as sharp as the vertex spacing (soft); there are no painted-on panel-gap lines where
the model has no gap geometry.

What is baked: ambient occlusion from 40 cosine-weighted rays per vertex against the whole van (body, doors, steering, cab),
.35 m reach outside / .6 m inside the cab; wheels only against their own wheel (they spin). Glass, lamps (bowls, bulbs, lenses),
mirrors, gauges, needles, plates and decals (livery, lettering, Galeb wear overlays) are neither occluders nor darkened. The
Galeb gets a warm dirt tint in the cavities (old van), the firm vans a faint neutral one.

## 2. Detail normal maps (generated, CC0 own work)

`Blender's python3.13 -I Tools/vehicles/look/make_detail_normals.py` (numpy; Pillow optional) writes
`Assets/Resources/Vehicles/Look/{paint_detail,plastic_grain,tyre_grain,fabric,leather}_n.png` (normal-map import settings in the
.meta files). kombi3: the paint map's long-wave panel waviness and dings are much weaker (they mirrored the pine crowns as dark
blotches on the slanted bonnets); new fabric (seat cloth twill) and leather (steering wheel rim) maps.

## 3. Runtime (Assets/Scripts/Truck/VehicleLook.cs, VanProbe.cs) – at the van's spawn, no menu

- material profile per van (paint roughness / clearcoat / white tint, glass, chrome, plastic, tyres);
- `Detail()`: box-projected UVs + tangents for the untextured paint / plastic / tyre / cab submeshes, the detail normal maps,
  road grime at the sills and arches multiplied into the baked AO (not on upward faces);
- `Interior()`: seats cloth, steering wheel leather, dashboard / trim grained plastic, rubber seals;
- `VanProbe` (**off by default**, `-vozprobe 2` turns it on): one realtime reflection probe that follows the driven van
  (64 px, one face per frame, every N s while moving); the vans' renderers on layer 9 so it does not see the van from inside.
  Looks right (the van reflects the street / car park, headlamp bowls read better) but the paint reads greyer, and the cost
  on the M2 Air was not small enough to prove (see fps below).

A/B switches: `-vozlook 0` (whole look pass off), `-vozdetalj 0` (detail maps / grime / cab materials off),
`-vozprobe 2` (van probe on, refresh period in s).

## fps (M2 Air, player build, Furgon on autopilot along the D8, 1920×1080 "srednje", 60 s cooling between runs)
10 s windows while driving (first ~80 s, before the autopilot stops at traffic): probe on 23.4 fps avg (A1) vs probe off
28.5 fps (B1); the repeat pair (A2/B2) was thermally throttled and another Unity editor was running – both ~15 fps, no
usable difference. Vertex AO, detail normals and cab materials add no draw calls / textures beyond one normal-map sample per
material (the normal maps existed already for paint / plastic / tyres; fabric + leather are 2 × 512² new).
