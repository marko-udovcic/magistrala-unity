"""Generate original tones with afconvert, compile without Unity, test the OS AAC decoder.
Mac: python3 Tools/radio/test_aac.py /Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents
Windows: copy generated .aac fixtures, then use --samples fixture-directory and an installed
Unity Editor/Data path. Uses Unity's bundled dotnet/Roslyn; no Editor launch or NuGet.
"""
import argparse
import json
import math
from pathlib import Path
import struct
import subprocess
import tempfile
import wave

p = argparse.ArgumentParser()
p.add_argument('unity_contents', type=Path)
p.add_argument('--mp3', type=Path, help='Run existing MP3/ICY/ring regression suite against this fixture instead')
p.add_argument('--lc-only', action='store_true', help='Generate LC using local ffmpeg when afconvert encoders are sandbox-blocked')
p.add_argument('--samples', type=Path, help='Use existing generated fixtures; required on Windows')
p.add_argument('--keep-samples', type=Path, help='Keep generated fixtures for Windows verification')
p.add_argument('--live', metavar='URL', help='Decode five seconds of a live ICY AAC stream in memory; save no audio')
a = p.parse_args()
if a.live and (a.samples or a.keep_samples or a.mp3 or a.lc_only):
    p.error('--live runs independently of fixture generation/testing')
root = Path(__file__).resolve().parents[2]
scripting = a.unity_contents / 'Resources/Scripting'
if not scripting.exists():
    scripting = a.unity_contents
runtime = scripting / 'NetCoreRuntime'
dotnet = runtime / ('dotnet.exe' if (runtime / 'dotnet.exe').exists() else 'dotnet')
version_dir = sorted((runtime / 'shared/Microsoft.NETCore.App').iterdir())[-1]
with tempfile.TemporaryDirectory(prefix='radio-aac-') as tmp:
    tmp = Path(tmp)
    samples = a.samples or a.keep_samples or tmp
    if not a.samples and not a.mp3 and not a.live:
        samples.mkdir(parents=True, exist_ok=True)
        wav = tmp / 'tone.wav'
        with wave.open(str(wav), 'wb') as w:
            w.setparams((2, 2, 44100, 0, 'NONE', 'not compressed'))
            # Generated mathematically; no recordings, no third-party music.
            w.writeframes(b''.join(struct.pack('<hh', int(9000 * math.sin(2 * math.pi * 440 * i / 44100)),
                                              int(9000 * math.sin(2 * math.pi * 440 * i / 44100))) for i in range(3 * 44100)))
        for codec, bitrate in ([('aac', '128000')] if a.lc_only else [('aac', '128000'), ('aach', '64000'), ('aacp', '32000')]):
            if a.lc_only:
                subprocess.run(['ffmpeg', '-v', 'error', '-y', '-i', str(wav), '-c:a', 'aac', '-b:a', bitrate, '-f', 'adts', str(samples / (codec + '.aac'))], check=True)
                continue
            subprocess.run(['afconvert', '-f', 'adts', '-d', codec.ljust(4), '-b', bitrate, str(wav), str(samples / (codec + '.aac'))], check=True)
    sources = list((root / 'Assets/Scripts/Audio/Radio').glob('*.cs'))
    sources = [s for s in sources if s.name not in ('RadioPlayer.cs', 'RadioCatalog.cs')]
    sources += list((root / 'Assets/Scripts/Audio/Radio/ThirdParty').rglob('*.cs'))
    sources += [root / ('Tools/radio/RadioTests.cs' if a.mp3 else 'Tools/radio/AacTests.cs')]
    # Compile against .NET Standard 2.1 rather than relying on newer framework APIs.
    refs = list((scripting / 'NetStandard/ref/2.1.0').glob('*.dll'))
    if not refs:
        refs = list(version_dir.glob('*.dll'))
    exe = tmp / 'AacTests.dll'
    options = ['-nologo', '-langversion:9', '-target:exe', '-nostdlib+', '-out:' + str(exe)]
    options += ['-r:' + str(r) for r in refs] + [str(s) for s in sources]
    rsp = tmp / 'compile.rsp'
    rsp.write_text('\n'.join('"' + s + '"' for s in options))
    subprocess.run([str(dotnet), str(scripting / 'DotNetSdkRoslyn/csc.dll'), '@' + str(rsp)], check=True)
    exe.with_suffix('.runtimeconfig.json').write_text(json.dumps({'runtimeOptions': {'tfm': 'net6.0', 'framework': {'name': 'Microsoft.NETCore.App', 'version': version_dir.name}}}))
    test_args = (['--live', a.live] if a.live else [str(a.mp3)] if a.mp3
                 else [str(f) for f in sorted(samples.glob('*.aac'))])
    subprocess.run([str(dotnet), str(exe)] + test_args, check=True)
