"""Compile only RearLampOptics against installed Unity references; does not start Unity."""
from pathlib import Path
import subprocess,tempfile,sys
root=Path(__file__).resolve().parents[3]
scripting=Path(sys.argv[1]) if len(sys.argv)>1 else Path('/Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents/Resources/Scripting')
with tempfile.TemporaryDirectory(prefix='rear-optics-compile-') as t:
 opts=['-nologo','-target:library','-langversion:9','-nostdlib+','-out:'+t+'/RearLampOptics.dll']
 opts+=['-r:'+str(x) for x in (scripting/'NetStandard/ref/2.1.0').glob('*.dll')]
 opts+=['-r:'+str(scripting/'Managed/UnityEngine/UnityEngine.CoreModule.dll')]
 opts+=[str(root/'Assets/Scripts/Truck/RearLampOptics.cs')]
 rsp=Path(t)/'check.rsp';rsp.write_text('\n'.join('"'+x+'"' for x in opts))
 subprocess.run([str(scripting/'NetCoreRuntime/dotnet'),str(scripting/'DotNetSdkRoslyn/csc.dll'),'@'+str(rsp)],check=True,cwd=root)
 print('PASS: RearLampOptics C# 9 / Unity 6000.3 references (Unity not launched).')
