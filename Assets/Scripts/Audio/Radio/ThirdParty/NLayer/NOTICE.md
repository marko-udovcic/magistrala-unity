# NLayer source snapshot

Upstream: [naudio/NLayer](https://github.com/naudio/NLayer). Retrieved 2026-11-28 from the upstream `master`/`main` source views, not a numbered NuGet release. `snapshot-sha256.json` identifies the exact C# files included here. No runtime downloads, native plugins, NAudio, or package-manager changes are required.

Licence: MIT, copyright (c) 2018 Mark Heath, Andrew Ward & Contributors. Preserve and distribute the licence with the game. `Decoder/LayerDecoderBase.cs` and `Decoder/LayerIIIDecoder.cs` also retain the upstream Fluendo copyright and MIT permission notices; the MIT alternative of their dual licence is used. `Assets/StreamingAssets/Radio/ThirdPartyNotices.txt` includes these notices in the standalone distribution; also credit NLayer in the release's third-party credits.

Source locations:

- Root API files: `https://github.com/naudio/NLayer/tree/main/NLayer`
- Decoder files: `https://github.com/naudio/NLayer/tree/main/NLayer/Decoder`
- Original licence: `https://github.com/naudio/NLayer/blob/main/LICENSE`

Local differences:

- Whitespace was normalized in source files retrieved from GitHub's rendered source view. The numeric synthesis/Huffman tables are retained.
- RIFF-wrapped MPEG detection was removed from `MpegStreamReader.cs`; `RiffHeaderFrame.cs` is not included. The radio accepts ordinary MPEG/ID3 input; native WAV playback is handled separately by Unity.
- `ID3Frame.Validate` rejects a tag above 1 MiB before its saved-buffer allocation. This bounds untrusted radio/local tag input.
- Forward-only streams report an unknown sample count even if they start with a Xing/Info frame count. A finite encoder tag must not truncate an endless radio connection. Such streams finish at actual EOF; local MP3s use this path too, so final encoder padding may remain.

The included snapshot compiles with C# 9 and Unity's .NET Standard 2.1 references. Console tests decode an ffmpeg-generated stereo sine MP3 through fragmented forward-only streams, both plain and with interleaved ICY metadata. See `docs/radio.md` and `Tools/radio` for the broader feature/verification scope.
