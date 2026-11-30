# Zdravko's parked sedan

`MagistralaGame.Start` calls `SetupZdravko` after fleet placement. Normal gameplay
loads `Resources/Vehicles/ZdravkoSedan/zdravko-lod{0,1,2}` via glTFast's normal
Unity import, like the player vans. The GLBs are unchanged copies of
`BalkanDriver/assets-src/zdravko-mecka/`; Unity generates their metadata on import.
No KandidatImporter conversion is needed: that path makes traffic shader assets,
whereas this car keeps the authored paint/glass/lamp slots for VehicleLook.

The root parks at **Unity x/z -2500.20 / 216.00, heading 180 degrees** (+Z forward,
nose south), using the warehouse stop's height and the vans' ground raycast.
This is the east side of the warehouse yard: door -2509.48 / 211.31, loading bay
-2509.52 / 217.01, south building facade around z=211.3. The 5.25 m car's nose
stops around z=213.38, leaving about 2 m to the facade. It is about 13.5 m east
of the door, clear of the central door/loading approach and the van row (4.5 m
spacing west of the sedan). The driveway enters farther north, around z=226.8.
These are data-based clearances; the lead must verify the imported scene visually.

There is one static body BoxCollider and no Rigidbody, WheelCollider, vehicle
interaction or light controller. Head, DRL, tail and position lamps remain off
at all times. The sedan stays all day; the optional work-hours disappearance
was omitted. VehicleLook's `zdravko` profile retains the embedded black paint
texture and applies the shared coat, glass, trim, tyre and contact-shadow finish.
LOD screen heights match the vans: .22 / .07 / .012. The original plate artwork
uses the Magistrala game crest, with no official shield or marque added.

Lead verification in a newly imported/built player:

- Start with `-jobfresh -vozilo furgon -clock 12:00 -camorbit 90,-18` to start at
  the warehouse without a saved position. No `-nojob` (it disables game setup).
- Look east from the loading bay, or drive out and inspect the sedan. Check
  wheel contact, door access, van spawns/swapping and the driveway/loading path.
- Check `[zdravko] parked at x=-2500.20 y=... z=216.00, heading=180` in the log.
  `[vozlook] zdravko: ...` reports material treatment unless `-vozlook 0` is used.
- Repeat the same flags with `-zdravko 0` for A/B: no sedan or parked log.
- Walk/drive the viewing distance to inspect all three LODs; use `-clock 22:00`
  to confirm no lamp glow. Inspect black paint, glass and ST ZDRAVI plates.

No Unity execution or commit was performed for this integration. Reference
compilation uses `Tools/radio/check_compile.py` with Unity 6000.3.28f1's bundled
Roslyn and the lead checkout's `Assembly-CSharp.csproj`, once with `--player mac`
and once with `--player windows`. This checks C# with platform defines, not asset
import, rendering or native player builds. Remaining review: visual parking and
LOD/material correctness in the lead's generated scene; no product decisions
are outstanding.
