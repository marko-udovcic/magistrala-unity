Renderpeople varijante (ljudi2, 29. 11. 2026). Izvor: BalkanDriver/assets-src/renderpeople-free/ (Markov besplatni paket, 8K teksture).
Python s pillow numpy scipy (python -I), Blender 5.2 headless (--disable-autoexec).
 1. Blender -b --disable-autoexec --python dump.py -- <rp_*.fbx> work/<lik>.npz     (UV, poza mirovanja, kosti po vrhu)
 2. prep.py <lik>        teksture 8K -> 2K (normal renormaliziran), karte regija tijela i položaja u UV prostoru
 3. classify.py <lik> [z_pojasa]   maske: koža / kosa / gornji dio / gornji2 / donji / obuća (boja + regija kostiju)
 4. recolor.py [lik|id]  varijante iz varijante.json (Lab prebojanje, koža tan/blijeda, kosa, brada; logotipi s obuće/hlača maknuti)
 5. Blender ... blender_dodaci_render.py -- <lik> <fbx> <out>   dodaci po glavi lika (FBX) + Eevee pregled svih varijanti
Unity: kopirati u Assets/Models/Ljudi/Renderpeople/<lik>/ (rp_<lik>.fbx, rp_<lik>_<x>_color.jpg, _normal.jpg (iz norm_2k),
_ms.png (A = gm.R glatkoća), rp_<lik>_dodaci.fbx, varijante.json), zatim Magistrala/Ljudi: izgradi.
