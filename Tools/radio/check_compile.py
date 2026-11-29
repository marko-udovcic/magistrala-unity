"""Compile against an installed Unity's references without launching the Editor.

python3 Tools/radio/check_compile.py /Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents
Optional --player mac or --player windows excludes UNITY_EDITOR paths.
Uses the generated Assembly-CSharp.csproj's current references; writes only to a temp folder.
"""
import argparse
from pathlib import Path
import subprocess
import tempfile
import xml.etree.ElementTree as ET


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("unity_contents", type=Path, help="macOS Unity.app/Contents or Windows Editor/Data")
    parser.add_argument("--player", choices=("mac", "windows"))
    args = parser.parse_args()
    project = Path(__file__).resolve().parents[2]
    scripting = args.unity_contents / "Resources" / "Scripting"
    dotnet = scripting / "NetCoreRuntime" / ("dotnet.exe" if (scripting / "NetCoreRuntime/dotnet.exe").exists() else "dotnet")
    compiler = scripting / "DotNetSdkRoslyn/csc.dll"
    root = ET.parse(project / "Assembly-CSharp.csproj").getroot()
    with tempfile.TemporaryDirectory(prefix="magistrala-radio-compile-") as temp:
        temp = Path(temp)
        options = ["-nologo", "-target:library", "-langversion:9", "-nostdlib+", "-out:" + str(temp / "Check.dll")]
        defines = root.find(".//DefineConstants").text.split(";")
        if args.player:
            defines = [d for d in defines if not d.startswith(("UNITY_EDITOR", "UNITY_STANDALONE_", "PLATFORM_STANDALONE_"))]
            suffix = "OSX" if args.player == "mac" else "WIN"
            defines += ["UNITY_STANDALONE_" + suffix, "PLATFORM_STANDALONE_" + suffix]
        options += ["-define:" + ";".join(defines)]
        for node in root.iter("Reference"):
            path = node.find("HintPath")
            if path is not None:
                options += ["-r:" + path.text]
        sources = {n.attrib["Include"].replace("\\", "/") for n in root.iter("Compile")}
        sources.update(str(p.relative_to(project)) for p in (project / "Assets/Scripts").rglob("*.cs"))
        options += sorted(sources)
        response = temp / "compile.rsp"
        response.write_text("\n".join('"' + option + '"' for option in options))
        subprocess.run([str(dotnet), str(compiler), "@" + str(response)], cwd=project, check=True)
        print("PASS C# 9 reference compile:", args.player or "editor", "(no Unity launch)")


if __name__ == "__main__":
    main()
