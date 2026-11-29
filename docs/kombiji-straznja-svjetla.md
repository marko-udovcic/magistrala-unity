# Rear lamps: diagnosis first, 29 November 2026

## Diagnosis per van (before changes)

No shipping GLB has been changed. The read-only audit of all twelve files is in
`Tools/vehicles/rear_lamps/proof/diagnosis.json`: rear node/mesh/material slot, glTF material JSON, triangles and welded
component bounds/depth. All the rear lamp primitives are inside the `body` mesh, rather than separate named lamp objects.

| Van | Existing LOD0 rear geometry | Material problem / decision |
|---|---|---|
| L4H1 | Horizontal box-body lamps; 8,760 chrome triangles, including two 3,020-triangle bowl assemblies and eight separate 340-triangle cylindrical bulb parts. Each coloured/white cover is 48 triangles, about 5 mm deep. | Covers are opaque, including the white reverse and orange indicator covers; they hide the existing internals. Preserve the well-modelled horizontal hardware and the narrow box posts. No vertical pillar replacement. Existing bumper is white and has no separate red reflectors. |
| Galeb L3H2 | Tall wrapped clusters; 7,696 chrome triangles, rectangular upper bowl, round lower bowl, small bulb parts; 2,662 brake-material triangles include two bumper reflectors and the high stop lamp. The clear window has duplicate near-coincident surfaces in `Lights_Reverse`. | The clear window is opaque white, hiding both bowls. The small amber bulb is already modelled. Bumper reflectors incorrectly share the brake material. LOD2 has **no rear indicator slot**. Preserve the geometry. |
| Sprinter | Wrapped pillar clusters; 9,840 chrome triangles; separate 160-triangle round reverse/indicator bulb parts, plus moulded cover sections. Existing bumper reflectors use `Reflector_Red`. | Opaque white/amber cover sections occlude the optics. There is no separate `Lamp_Lens` rear primitive: that material is on the front lamps. Preserve shape and internal parts. |
| Mali | 7,510 chrome triangles, round amber bulb/optic parts, 2,260 rear `Lamp_Lens` triangles, red sections, and existing bumper reflectors. | Opaque reverse/indicator surfaces plus bright double-sided outer covers in the authored GLB. The current runtime already darkens `Lamp_Lens`; the opaque white cover still masks the optics. LOD2 has **no reverse slot**. Preserve the geometry. |

Shared authored materials (linear glTF factors):

- `Lights_Brake`: opaque, base `[.55,.02,.02,1]`, metallic 0, roughness .15, emission `[.3,.006,.003]`.
- `Lights_Reverse`: opaque white `[.9,.9,.9,1]`, metallic 0, roughness .15, small authored emission .001.
- `Lights_Indicator`: opaque orange `[.9,.42,.02,1]`, metallic 0, roughness .15, small authored emission.
- `Lamp_Reflector`: base .85, roughness .12, metallic **1 by glTF default**, not white plastic.
- `Lamp_Lens`: BLEND, double-sided, bright base approximately `[.85,.87,.9,.18]` (per-file values in the audit).

The static evidence points to opaque optical covers and a plain red surface finish. Visual acceptance in URP is still pending.
The Blender executable crashes in Metal initialization **before Python runs**, so no Blender/URP render comparison has been
claimed as completed. See the proof status below.

## Runtime diagnosis

`VehicleLook.VanMaterial` already maps `Lights_Brake` to `L_brake`, `Lamp_Lens` to `lens_clear`, and `Lamp_Reflector` to
`reflector` for all four vans. `Glass()` already uses a dark tint, .08 lens alpha and .02 roughness. `Recoat()` already
preserves the glass template's premultiplied blend state and keywords. The previous bright-glass veil fix is present;
this change does not reverse it.

The global `reflector` case already tunes the rear bowls as well as the front bowls (metallic 1, roughness .2, queue 2980).
`HeadReflectors()` only separates/emits **front** bowls as `L_headrefl`; it does not address the rear cover materials.
Opaque `L_reverse`/`L_blink` cover panels remain at the opaque queue and write depth in front of those rear bowls. Drawing
the bowls at 2980 cannot make them visible through an opaque white/orange panel.

`TruckLights.Set()` setting emission to black when off is correct. Albedo and reflected light must supply the unlit appearance.
Its `L_brake` floor `.25` when headlights are on is the existing combined tail/brake behaviour (emission 2 vs 8 at full brake).
The current GLBs have no separate `L_tail` material; that behaviour and the exact `L_*` names are retained. `TruckLights.cs`
and `TurnSignals.cs` are unchanged. TurnSignals still divides the actual emitting triangles by physical side and owns the
`L_blink_left` / `L_blink_right` instances.

## Changes

`VehicleLook.Apply()` calls `RearLampOptics.Apply()` after head bowls/detail and before TruckLights collects materials.
The new component operates once per van, including inactive LOD renderers. It reuses VehicleLook's owned mesh copies when
available, leaves authored positions/normals/pivots intact, partitions existing triangle indices into material roles, and
cleans up its own additional mesh/material objects on despawn.

- Clear reverse and indicator **covers** use the existing glass shader template: dark base, alpha .065, roughness .025,
  backface culling, queue 3000. Existing outer `Lamp_Lens` covers use alpha .04. The template supplies the premultiplied
  blend state; opaque source blend keywords are not copied into it.
- Small existing bulb parts stay opaque at queue 2980. If a source bulb shares the chrome material, existing central chrome
  triangles are assigned the corresponding `L_reverse` / `L_blink` material. A clear cover with a separate bulb is named
  `Rear_Cover_L_*`, so TruckLights/TurnSignals illuminate the bulb, not a glowing white/orange veil. When a sparse LOD has no
  suitable separate emitter, a source cover retains its `L_*` name as a visible lighting fallback.
- Red optical sections stay **opaque**: deep red albedo `[.28,.0045,.007]`, roughness .115, dielectric finish, generated
  fluted normal map and matching emission mask. This avoids extra red transparency layers and sorting/overdraw while retaining
  existing moulding, glossy highlights and patterned lit appearance. Their lighting name remains `L_brake` / `L_tail`.
- Rear chrome uses metallic 1, roughness .16, base `[.72,.75,.78]`, queue 2980.
- Galeb bumper inserts become non-emissive `Reflector_Red`. Its missing distant indicator reuses surviving chrome triangles at the measured optical location; a nearest-face fallback
  handles sparse decimation. Mali LOD2's red cover hides its lower reverse optics, as the targeted CPU review showed. Two small
  opaque optical discs in front of that cover restore visible reverse lamps (+24 runtime triangles, registered with LOD2).
- L4H1's existing rear bumper triangles get a dark grey material. Two small bevelled red inserts add **16 runtime triangles**
  per LOD; each insert pair is registered in the same LOD as its body renderer. They are non-emissive and carry white vertex
  colours, as lamp/reflector geometry is excluded from AO. Other vans retain their existing bumper reflectors.
- `VanMaterial()` now leaves already-canonical `L_*` names in the lamp classification path.

The original exterior/livery UVs remain untouched. Only unlocked rear red-optics vertices receive local projected UVs/tangents
for the normal/emission maps. Textures are 256 x 256, analytic original work, dedicated CC0, generated by `make_optics.py`.
No reference-photo pixels, logos or downloaded content were used.

No GLB export occurred. Every shipping GLB is byte-identical to `HEAD`, including `COLOR_0`, cab kit, doors and livery.
Consequently none of pipeline steps a–e needed rerunning: the existing AO bake remains the last shipping GLB operation.
`bake_vertex_ao.py` is unchanged. Any future GLB edit must still rerun it last, per `kombiji-realizam.md`.

## Counts

Shipping GLB triangles/materials **before = after**:

| Van | LOD0 tris / mats | LOD1 tris / mats | LOD2 tris / mats |
|---|---:|---:|---:|
| L4H1 | 259,179 / 29 | 46,957 / 27 | 10,356 / 24 |
| Galeb | 252,288 / 28 | 44,743 / 26 | 9,828 / 21 |
| Sprinter | 254,976 / 27 | 44,505 / 26 | 9,727 / 24 |
| Mali | 275,055 / 27 | 43,662 / 26 | 9,591 / 22 |

L4H1 runtime totals become 259,195 / 46,973 / 10,372 triangles; Mali LOD2 becomes 9,615 triangles; the other levels retain their counts.
`proof/counts.csv` also records used material counts in the **offline preview approximation**, not measured URP draw calls.
Those counts rise by 3–6 per van/LOD. Separate cover/bulb materials cost additional draws; the lead should measure that cost.
Unity logs `[vozrear] <body>: <tri> original tri retained, material slots <before> -> <after>` per body/LOD for actual runtime slots.
HeadReflectors and TurnSignals also add their own existing material slots.

## Re-run tools and proof status

From the worktree root (no network or Unity required):

```sh
PY="$HOME/Applications/Blender.app/Contents/Resources/5.2/python/bin/python3.13"
"$PY" Tools/vehicles/rear_lamps/diagnose.py Tools/vehicles/rear_lamps/proof
"$PY" Tools/vehicles/rear_lamps/make_optics.py
"$PY" Tools/vehicles/rear_lamps/validate.py
python3 Tools/vehicles/rear_lamps/check_compile.py
"$PY" Tools/vehicles/rear_lamps/render_cpu_reviews.py
```

`check_compile.py` compiles the new C# component against the installed Unity 6000.3.28f1 reference assemblies with Roslyn;
it does not launch Unity. `validate.py` checks all twelve source hashes against HEAD, preservation of existing accessors and
nodes, triangle conservation through the offline material partition, and the presence of rear brake/reverse/indicator roles
in every LOD. This is structural evidence, not an execution test of the component inside Unity.

The 36 LOD0 PNGs plus four targeted LOD2 checks in `Tools/vehicles/rear_lamps/proof/cpu_geometry_only/` show authored, old-runtime approximation and corrected
approximation, with the same rear camera per van and unlit/tail+brake/reverse/indicator states. **They are CPU geometry reviews,
not Blender proof**: transparent covers are omitted, colour/normal textures and URP effects are not sampled. They demonstrate
that the optics already exist and become exposed by removing the opaque covering. Indicator renders show hazards (both sides).

The requested Blender proof is **not completed**. `proof/blender_attempt.log` records Blender 5.2.3 exiting with a Metal startup
crash before executing Python. The alternate-backend attempt reported that this build only supports Metal. The crash stack
enters `gpu::supports_barycentric_whitelist` / `MTLBackend::metal_is_supported`. No Unity process was launched.

The requested Desktop directory is outside this session's writable roots. Proof was staged in the worktree instead. On the
lead's machine/session, generate the actual 36 matched-camera Eevee renders directly into the requested directory:

```sh
"$HOME/Applications/Blender.app/Contents/MacOS/Blender" -b --factory-startup \
  -P Tools/vehicles/rear_lamps/render_blender.py -- \
  --out "$HOME/Desktop/Magistrala-slike/2911-svjetla/"
```

`--quick` renders just authored/default and old/new unlit; `--van l4h1|galebl3h2|sprinter|mali` selects a van. `--engine cycles`
provides an optional CPU render fallback if Blender can initialize. The proof script imports only temporary review GLBs and
writes PNGs plus a camera manifest. Blender materials approximate the runtime settings; they cannot prove URP sorting, SSAO,
blend keywords or actual emission/reflection-probe appearance. `material_preview.py` is exclusively a review helper, **not**
a shipping GLB pipeline step. `glb.py`, `preview_cpu.py` and `raster.cpp` are its local support tools.

## Lead verification / remaining questions

1. Spawn each van in Unity and compare the same rear view with default settings and `-vozrear 0` (old rear-material path).
   `-vozlook 0` disables the entire VehicleLook pass and is not an isolated rear comparison. Inspect daytime and dusk.
2. With lights off and no brake/reverse, confirm zero emission, deep red lenses, visible chrome/bulb depth and no white veil.
   Toggle L, apply brake, select reverse, use comma/period and backslash. Check that only the requested side blinks and that
   reverse illuminates the round optical part rather than the whole central clear window. Test brakes with lights off too.
3. Move through all three LODs or force them in the Inspector. Specifically check Galeb LOD2 indicator and Mali LOD2 reverse,
   including the low-triangle fallback and new reverse discs' position/visibility. Check bumper reflectors never emit with tail, brake or indicators.
4. On L4H1 check both new bumper inserts at every LOD, including from oblique rear angles, and that they do not draw three
   times. Check for z-fighting, alpha sorting/SSAO blackening, highlights and actual material slots in `[vozrear]` logs.
5. Exercise rear doors and FirmUnload; check livery from both sides. Source pivots/accessors are unchanged, but runtime acceptance
   still includes these checks. Compare frame time/draw calls on the M2 Air; startup partitioning runs once, never in Update.

Open: the owner may still want L4H1's horizontal box-body lamps converted to vertical pillar hardware as a separate design
change. That is not a low-detail geometry repair: the source has detailed bowls/bulbs and very narrow fixed box posts. This
pass follows the diagnosis-first instruction and preserves its proportions/layout. Final visual quality, render sorting,
LOD2 fallback visibility and performance remain for the lead to verify. No commits were made.
