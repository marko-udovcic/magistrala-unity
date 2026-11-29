# Magistrala cab radio

Implementation update: 2026-11-29. Unity 6000.3, C# 9, .NET Standard 2.1; Mac/Windows standalone. No Unity launch, scene/ProjectSettings edits, package manifest changes, or commits were made for this task. Native playback verification remains with the lead.

## Decision

Use direct HTTP(S) **MP3 and ADTS AAC/AAC+** streams on a worker, feeding the bounded PCM ring and Unity streaming AudioClip. MP3 uses the included MIT NLayer source. AAC uses macOS AudioToolbox or the Windows Media Foundation AAC decoder through C# interop; there is no bundled AAC codec, paid dependency, native plugin, or plugin build step. Local MP3/OGG/WAV and imported game tracks remain available. Radio starts off; **T or F6** opts into playback and broadcaster connections. Spotify remains outside scope.

## Stations: testing list and permission

`Assets/StreamingAssets/Radio/stations.json` enables this ordered **testing-only default list until stations give written permission; Marko emails them**. Websites come from `~/Documents/BalkanDriver/docs/radio-stanice.json`. Stream URLs/codecs below are the lead's 2026-11-29 HTTP measurements, not a fresh network verification in this worktree.

| Order | Station | Input |
|---|---|---|
| 1 | Radio Dalmacija | HE-AAC, 72 kbps |
| 2 | HRT Radio Split | AAC, 64 kbps |
| 3 | KLFM | MP3 |
| 4 | Radio Sunce | AAC, 80 kbps |
| 5 | Radio 101 | MP3 |
| 6 | bravo! (ex Narodni) | MP3 |
| 7 | Otvoreni | AAC, 48 kbps |
| 8 | HRT HR1 | MP3 via HTTP redirect |
| 9 | HRT HR2 | MP3 via HTTP redirect |
| 10 | HKR | MP3 |
| 11 | Antena Zagreb | AAC, 96 kbps |

Radio Kaštela's dead radio.co endpoint and Radio Kampus (401) are omitted. Existing user lists replace the seed: back up and edit `Application.persistentDataPath/radio-stations.json`, or remove it to reseed on the next launch; Ctrl+F6 reloads an edited list but does not overwrite it. The shipped list carries a `"seed"` version (now 2): a user list with an older seed is upgraded once on load (missing built-in stations appended by URL, same-URL entries take the shipped name/enabled state, the player's own stations kept, old file saved as `radio-stations.json.bak`). This fixed AAC stations never playing for lists seeded by the MP3-only radio (Radio Dalmacija disabled as "AAC - nije podržan", the other stations missing, `-radio stanica=…` not found). The radio logs one `[radio]` line per list load, station start, codec/format, playback start, failure/retry.

Listeners connect directly to the broadcaster; the game keeps a short volatile PCM buffer. No recording, proxy, bundled songs, advertisement replacement, or authentication bypass is implemented. The enabled testing list does not establish release permission.

## Playback research and scope

| Input | Mac and Windows path used here | Limitations |
|---|---|---|
| Direct MP3 internet body | HttpClient → ICY stripper → NLayer → PCM ring → AudioClip.Create | Constant sample rate/channel layout per connection; no playlist resolution. HTTPS redirects and normal HTTP chunking are handled by HttpClient. |
| Local MP3 | FileStream → same decoder/PCM path | No network; no recording. ID3 tags above 1 MiB are rejected. |
| Local OGG Vorbis/WAV | UnityWebRequestMultimedia with explicit OGGVORBIS/WAV and `streamAudio` | Finite files; waits for the file request to complete before playing. WAV means a Unity-supported WAV encoding, preferably PCM. OGG means Vorbis, not Opus. Lead must verify native loaders on both platforms. |
| Imported game tracks | Unity AudioClip assets in any Resources/Zvuk/Radio folder | Import format/load settings are Unity's responsibility; include only cleared game music. |
| ADTS AAC/AAC+ | ICY stripper → OS decoder → float PCM ring | Mac AudioFileStream + AudioConverter; Windows CMSAACDecMFT (ADTS payload type 1). LC, HE/SBR, HEv2/PS need native listening verification. |
| HLS / m3u / pls | Not implemented | A web player/playlist URL is not an MP3 body. HLS needs a playlist/segment and codec implementation. |
| ICY metadata | `icy-metaint` blocks removed before decoding; StreamTitle displayed | UTF-8, with Latin-1 fallback. Optional, untrusted, capped text; metadata can lead audible audio by the buffer duration. No artwork or metadata history. |

Unity's [AudioType reference](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/AudioType.html) exposes MPEG, OGGVORBIS, WAV, and platform-specific AUDIOQUEUE; it does not provide a portable native AAC contract. Do not confuse editor-imported clips with runtime network decoding. MP3 is not categorically unsupported on desktop Unity. The problem is **reliable endless radio playback**, independent of file lengths, native backend differences, and ICY data.

Unity's [`streamAudio` documentation](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/Networking.DownloadHandlerAudioClip-streamAudio.html) describes progressively downloading a finite file and ensuring its remainder arrives before playback ends. It does not promise endless Icecast/Shoutcast operation, strip ICY metadata, or implement HLS. Engineering inference: use it for finite local OGG/WAV files here, not as the endless-radio transport. Old Shoutcast servers returning a literal `ICY 200 OK` status line instead of HTTP may be rejected by HttpClient; require a modern HTTP endpoint rather than adding a second raw TLS/HTTP stack.

Free decoder options:

- **[NLayer](https://github.com/naudio/NLayer)**: managed C#, MIT; no native binaries, NAudio, paid licence, or OS codec dependency. Used for MP3. See `ThirdParty/NLayer/NOTICE.md` and the preserved licence/Fluendo notices. A source snapshot is included, so there is no restore/download step at build or runtime.
- **[minimp3](https://github.com/lieff/minimp3)**: CC0 MP3 decoder; a viable small native alternative, but requires native Mac/Windows binaries and interop/build maintenance. Not included.
- **[NVorbis](https://github.com/NVorbis/NVorbis)**: MIT managed Vorbis decoder; suitable for a future endless OGG path, but does not solve AAC and is unnecessary for finite local OGG through Unity. Not included.
- Native FFmpeg or libVLC could add AAC/HLS, but introduce larger platform distributions and licence/build-configuration obligations; they are not drop-in substitutes for a MIT-only managed decoder.
- **[BASS licensing](https://www.un4seen.com/bass.html)** is not free for a paid Steam game. Published prices checked during research: shareware €125/platform subject to product/price restrictions; single commercial €950/platform; unlimited commercial €3450/platform. Additional-platform discounts and eligibility must be checked with the vendor. Not selected.

## Spotify: technically possible remote control, unsuitable here

Technically, the [Player Web API](https://developer.spotify.com/documentation/web-api/reference/start-a-users-playback) controls an existing Spotify Connect device, such as the user's Spotify desktop app. It does not return decoded music to Unity's AudioSource. Playback commands require the user's Premium account and the appropriate user playback scopes. Now-playing requires additional read scopes. An active/available device is needed; the game's mixer cannot spatialize or duck that external app's output.

A hypothetical approved desktop integration would need Marko to register and own the developer app, configure its redirect URI, and use [Authorization Code with PKCE](https://developer.spotify.com/documentation/web-api/tutorials/code-pkce-flow), a system browser, state validation, and secure token storage. Do not embed a client secret in a desktop player. The [Web Playback SDK](https://developer.spotify.com/documentation/web-playback-sdk) creates a player inside a browser environment; it is not a native Unity Mac/Windows SDK.

The policy prevents the tempting workaround of just controlling the user's app: [Spotify's Developer Policy](https://developer.spotify.com/policy), III.2, prohibits games; III also restricts synchronization and overlapping content; IV restricts commercial streaming integrations. [Spotify's compliance guidance](https://developer.spotify.com/compliance-tips) explicitly classifies playback-control APIs, including next/previous, as streaming integrations. A paid game's play/pause/next display is therefore not a policy bypass merely because Spotify itself outputs the sound.

[Quota modes](https://developer.spotify.com/documentation/web-api/concepts/quota-modes) and the [February 2026 migration guide](https://developer.spotify.com/documentation/web-api/tutorials/february-2026-migration-guide) add launch constraints: new development apps have five authenticated-user slots, one client ID per developer, and a Premium requirement for the app owner. Existing apps may retain grandfathered limits. Public rollout needs the relevant approved access; extended access is reviewed and not guaranteed. Recheck eligibility before investing in an integration.

Recommendation: **skip Spotify in Magistrala** unless Marko obtains terms expressly covering this commercial game. Players can independently run their music app in the OS. No OAuth, credentials, developer app registration, Spotify code, SDK, or unofficial audio extraction was added.

## Files, persistence, and controls

- `Assets/Scripts/Audio/Radio/`: catalog, player, worker session, ICY reader, SPSC PCM buffer, and the source decoder with notices.
- `MagistralaAudio.cs`: one attachment line after the existing audio bootstrap. `-radio 0` skips creation entirely; `-zvuk 0` already disables the whole audio system. Existing `-mute` stays effective.
- `TruckHud.cs`: one call in the existing repaint-only HUD, with phone/map/no-HUD visibility respected. Uses cached HudStyle styles, static labels, and text changed only on events. Strip stays visible while buffering; otherwise appears for six seconds after a change or while F1 help is open.
- `Assets/StreamingAssets/Radio/stations.json`: shipped seed, copied only when the user list does not exist. An existing user list **replaces** it, so deleting a built-in station is persistent. Invalid JSON leaves local/game music available and reports a status instead of overwriting the user's file. `ThirdPartyNotices.txt` in the same folder ships the decoder's licence notices with the player.
- `Application.persistentDataPath/radio-stations.json`: editable user station list; 256 KiB input limit, at most 128 valid enabled stations. Only HTTP(S) URLs without embedded credentials are accepted. Keep an explicit `"enabled": true` or `false` on each entry. Restart or Ctrl+F6 to reload.
- `Documents/Magistrala/Glazba`: top-level `.mp3`, `.ogg`, `.wav` files, alphabetically ordered, at most 512 entries. This uses .NET's MyDocuments location, including a redirected Documents folder on Windows. If it is unavailable, the base is persistentDataPath. Restart or Ctrl+F6 after adding files. No DRM, playlist import, recursive scan, or local ID3 title UI; filenames are displayed.
- Imported game clips are discovered in `Resources/Zvuk/Radio` once at startup. Unity has no asynchronous Resources-directory enumeration; `Resources.LoadAll<AudioClip>` is the one synchronous startup asset-enumeration step. Disk/catalog enumeration, HTTP, MP3/AAC decoding, and file reads are off the main thread or use Unity's asynchronous loader. There are no polling directory scans.
- Existing game progress saves remain in `magistrala-save.json`; sound settings already use `PlayerPrefs` (`zvuk.*`). Radio follows that convention with `radio.power`, `radio.volume`, `radio.mute`, and `radio.selection`; it does not modify progress saves. No secrets or tokens are stored.

| Key | Action |
|---|---|
| T / F6 | Radio power; fresh installs start off |
| F5 | Mute/unmute without discarding connection |
| PageUp / PageDown | Previous/next item: stations, then local tracks, then game tracks; also turns radio on |
| Minus / Equals | Volume −/+ 5% |
| Ctrl+F6 | Reload the user station file and music folder |

Keys are suppressed in the phone, map, drone, F7 building tool, console, or a focused IMGUI input. Checked existing bindings: R resets the truck and tilts the drone, comma/period are indicators, M/map uses minus/equals for zoom, PageUp/PageDown change building floors in F7 mode, and Tab opens the phone. F5/F6 were unused in the scripts. R remains assigned to truck reset/drone tilt. T is the function-key-free radio toggle; its existing drone-tilt binding is safe because radio keys are suppressed while the drone is active. Comma/period remain indicators.

Testing switches: `-radio 0`, or `-radio stanica=Radio_101`. Underscores become spaces, useful with the editor's existing space-split `Magistrala.args` SessionState. A quoted single argument such as `"stanica=Radio 101"` also works in a standalone shell. Station names match case-insensitively. Unknown names leave playback off and display a status; these switches do not overwrite the remembered power preference. Example editor SessionState value: `-radio stanica=Radio_101`.

## Mixing and failure behavior

The source uses the existing mixer infrastructure and voice budget. It prefers an existing exact `Radio` group if the lead adds one; the current mixer has only Motor/Okolina/Promet/UI, so this patch routes to **UI**. The UI/Mobitel slider therefore also affects radio until a separate group is provided. Independent radio volume/mute are always available; master mute remains effective. No mixer YAML was edited. A dedicated Radio group/exposed mixer slider is an optional Editor follow-up, not a hidden dependency.

Cab perspective is simulated on the source: clear at 20 kHz in cab view; chase view eases toward 2.4 kHz and 55% gain. It is a listener-relative 2D cab source, not a world speaker with distance attenuation. No window/engine-noise modulation was added.

Incoming phone calls and call/outgoing screens reduce gain to 18%, with fast attack and slower recovery. Opening the phone already pauses AudioListener in existing code; radio respects that pause. The inspected dispatcher/Mate conversations are text-based; no actual speech AudioSource exists there to hook. `RadioPlayer.I?.DuckFor(clip.length)` is the explicit main-thread hook for future dispatcher/Mate voice playback. It extends an overlapping duck interval rather than changing any dialogue volume.

Each streaming session has its own worker and buffer; cancelled sessions cannot publish into replacements. PCM is bounded to eight seconds (up to about 3.1 MB at 48 kHz stereo); starts/resumes after about one second. The Unity audio callback only copies/zero-fills PCM and never performs network/decoder work or waits for a lock. Steady-state Update/HUD/audio callbacks do not intentionally allocate; the worker/decoder do allocate while reading/decoding. Native/Unity internal allocations still need profiling.

Connections have an eight-second headers timeout, ten-second individual body-read timeout, five redirects, a startup scan budget of 1 MiB, and a twenty-second pending/buffering watchdog. Failures produce HUD states, not exception logs. Reconnect delays are 2/4/8/16/32/60 seconds, resetting after thirty seconds of stable stream playback. The selected station is retained while local/game music plays as fallback; a successful retry takes over. No local assets means silence and a status, rather than an invented fallback track. Bad local files are skipped with a bounded pass. Power-off, disable, quit, and destruction cancel sessions and dispose their network/decoder resources on workers; the main thread never joins a worker.

## AAC implementation and native contracts

`RadioSession` owns transport, codec selection, cancellation, format publication, decoded-sample counting, and failure state. `Mp3Session` and `AacSession` expose the same constructor/properties/Completion/Dispose contract. `RadioPlayer` uses automatic selection: AAC content types or an initial ADTS sync select AAC; other direct bodies go to NLayer. The two sniffed bytes are replayed without seeking. ICY metadata is removed before sniffing or framing. HttpClient follows up to five redirects, including HR1/HR2's redirect service.

`AdtsReader` accepts mono/stereo single-block ADTS frames (including CRC-bearing headers), bounds frame lengths to ADTS's 13-bit size, rejects truncation and format changes, and checks cancellation. ADIF, LATM/LOAS, HLS, AAC inside MP4, ID3-prefixed ADTS, and multichannel/PCE streams are outside this path.

On Mac, AudioFileStream parses ADTS into raw AAC packet descriptions. The converter chooses the highest-rate/stereo description in the parser's FormatList, applies its magic cookie when available, and requests interleaved float PCM. This avoids choosing the half-rate/mono LC core for SBR/PS. Native callbacks are static, rooted for the session and annotated for Unity AOT; exceptions are captured inside callbacks and rethrown on the worker. See Apple's [Audio File Stream properties](https://developer.apple.com/documentation/audiotoolbox/1391506-audio-file-stream-properties).

On Windows, the worker initializes COM MTA and Media Foundation, activates CLSID_CMSAACDecMFT, and supplies complete ADTS frames with MFAudioFormat_AAC and payload type 1. Input rate/channels describe the LC core; output negotiation prefers the expanded float format and handles MFT stream-change notifications before publishing PCM. Samples/buffers/events are released on the worker, including cancellation/failure paths; EOF drains the transform. See Microsoft's [AAC decoder contract](https://learn.microsoft.com/en-us/windows/win32/medfound/aac-decoder) and [payload types](https://learn.microsoft.com/en-us/windows/win32/medfound/mf-mt-aac-payload-type).

Unavailable OS libraries/components set an Unavailable session state. The player quietly skips that entry for the loaded catalog, with a bounded pass, and tries the next station/music. Reloading the catalog permits another attempt. Ordinary network/corrupt-stream failures keep the existing backoff/fallback policy. No exception logs are emitted by workers. If an established PCM format changes, reconnect rather than feed mismatched samples into an existing AudioClip.

## Verification and handoff

Completed in this worktree:

- C# 9 reference compilation against .NET Standard 2.1; worktree source reference compile for Mac and Windows standalone paths using the lead checkout's existing reference files, without launching Unity. Existing unrelated warnings remain.
- Existing console regressions pass: fragmented ICY/UTF-8/truncation, bounded scanning, concurrent PCM wraparound/order, underrun silence, full-buffer cancellation, actual generated MP3 decoding, worker publication and rapid disposal. Added ADTS framing/fragmentation/truncation/multiblock rejection/cancellation checks also pass.
- Generated a three-second 440 Hz stereo AAC-LC ADTS fixture locally using ffmpeg's encoder. It is included at `Tools/radio/Fixtures/generated-lc.aac`, with a CC0 provenance note. Independent ffmpeg decoding confirms 3.042 seconds and RMS 0.193. No radio was recorded.
- **Native AAC PCM test did not pass here:** afconvert lists no AAC encoders in this environment, and AudioFileStreamParseBytes returns OSStatus `-9405` for the generated LC fixture. This is consistent with unavailable audio components in the restricted process, but does not establish the cause. Native LC/HE/HEv2 playback is unverified; Windows execution and Unity/IL2CPP builds are untested. Do not treat reference compilation as playback validation.
- Follow-up isolation: a direct `AudioConverterNew` call with AAC-LC 44100 Hz stereo input and interleaved float PCM output also returns `1718449215` (`fmt?`), without AudioFileStream or any packet/property handling. The current session has `CODEX_SANDBOX=seatbelt`, `CODEX_SANDBOX_NETWORK_DISABLED=1`, and no permission escalation. This prevents completing native codec validation here; it does not prove the decoder works outside the sandbox. Mac and Windows player reference compilations pass. The live test reaches a DNS failure before receiving station bytes; no live PCM result is available.

The console test asserts decoded duration, finite/bounded floats, stereo at full 44100 Hz, both channels non-silent, RMS, approximately 440 Hz pitch, fragmented ICY title stripping, and the AacSession worker's PCM publication. It deliberately fails when native decoding is unavailable, rather than reporting a skipped decode as a pass.

Run the included fixture on Mac (no Editor launch or SDK install):

```sh
python3 Tools/radio/test_aac.py /Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents --samples Tools/radio/Fixtures
```

Generate LC, HE and HEv2 fixtures on an unrestricted Mac; keep the output for Windows:

```sh
python3 Tools/radio/test_aac.py /Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents --keep-samples /tmp/radio-aac-fixtures
```

This synthesizes a 3s stereo 440 Hz WAV, then uses `afconvert -f adts -d 'aac '`, `-d aach`, and `-d aacp` at 128/64/32 kbps. `--lc-only` uses a locally installed ffmpeg solely to generate LC if afconvert is unavailable. Neither generator ships in the game. On Windows copy the fixtures, then run `python Tools/radio/test_aac.py "C:/Program Files/Unity/Hub/Editor/6000.3.28f1/Editor/Data" --samples PATH_TO_FIXTURES`. The runner uses the installed Editor's Roslyn/runtime; no NuGet or plugin compilation is needed.

The live smoke test reads and decodes in memory only, stops after five seconds of decoded PCM, and prints frames, sample rate, channels and RMS. It requires full-rate 44100/48000 Hz stereo, finite samples and nonzero RMS. It saves no station audio:

```sh
python3 Tools/radio/test_aac.py /Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents --live 'https://shoutcast.pondi.hr:9000/;stream/1'
```

Reproduce the MP3/ring/ICY/ADTS framing regressions:

```sh
ffmpeg -f lavfi -i sine=frequency=440:sample_rate=44100 -t 1.5 -ac 2 -codec:a libmp3lame -b:a 128k /tmp/radio-sine.mp3
python3 Tools/radio/test_aac.py /Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents --mp3 /tmp/radio-sine.mp3
```

Reference compilation (requires the generated csproj/references from an imported checkout):

```sh
python3 Tools/radio/check_compile.py /Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents --references /Users/macair/Documents/MagistralaUnity/Assembly-CSharp.csproj --player mac
python3 Tools/radio/check_compile.py /Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents --references /Users/macair/Documents/MagistralaUnity/Assembly-CSharp.csproj --player windows
```

Lead acceptance checks on **Apple Silicon Mac and Windows x64**, including the release scripting backend:

1. Pass all three generated AAC fixtures first. HE must be 44100 Hz, HEv2 must also be stereo, at normal duration/pitch. Inspect native format handling if any assertion fails.
2. Back up/reseed the user JSON, confirm the eleven-station order, and listen to each. In particular check Dalmacija's HE/SBR stereo, Sunce, Split, Otvoreni and Antena; verify HR1/HR2 redirects actually play MP3. These tests require live network access and station availability.
3. Toggle with T/F6, mute F5, change stations, adjust volume, reload Ctrl+F6. Confirm R still resets the truck and T/R still tilt the drone. Check phone/map/drone/F7/console/focused-input suppression.
4. Rapidly switch stations, power off while buffering, disconnect/reconnect, and quit. Check no exception logs, no leftover native resources, cancellation of full buffers, and existing local music fallback/ducking/mixer behavior.
5. Verify a Windows N installation without Media Feature Pack skips AAC quietly and reaches an MP3 station. Test Mono and IL2CPP if both are shipped; the raw COM delegate marshaling and native callbacks require runtime validation.
6. Profile long sessions for stable memory/GC, and listen for artifacts across reconnects. No scene/mixer changes were made; radio still uses the UI group unless an existing Radio group is supplied.

Remaining risks: native ABI/format negotiation cannot be validated by a reference compile; HE streams need full-rate/stereo listening checks on both OSes; OS codec availability varies; the numerical HRT Split CDN hostname can change; station permission is outstanding. The lead compiles/tests and commits.
