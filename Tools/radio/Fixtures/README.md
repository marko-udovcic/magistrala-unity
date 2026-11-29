`generated-lc.aac`: original mathematical 440 Hz tone, three seconds, 44100 Hz,
stereo, AAC-LC 128 kbps ADTS. Generated locally by `test_aac.py --lc-only` using
ffmpeg's AAC encoder because afconvert exposes no AAC encoders in this environment.
No radio or other recording was used. The generated tone/fixture is dedicated to
the public domain under CC0-1.0. No ffmpeg binaries or codec source ship in the game.

Run `test_aac.py UNITY_CONTENTS --samples Tools/radio/Fixtures` to test it.
For HE-AAC and HE-AAC v2, generate all three fixtures on an unrestricted Mac with
`test_aac.py UNITY_CONTENTS --keep-samples /tmp/radio-aac-fixtures`, then copy that
directory to Windows and pass it with `--samples`. Do not substitute station audio.
