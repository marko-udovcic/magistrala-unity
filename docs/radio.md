# Magistrala cab radio

Research and implementation snapshot: 2026-11-28. Unity 6000.3, C# 9, .NET Standard 2.1; Mac/Windows standalone. No Unity launch, scene/ProjectSettings edits, package manifest changes, or commits were made for this task.

## Decision

Use direct HTTP(S) **MP3** streams, decoded by the included MIT-licensed NLayer source on a worker, feeding a bounded PCM buffer and a Unity streaming AudioClip. Support the player's MP3/OGG/WAV files and imported game tracks. **Skip Spotify integration** under its current rules. Radio is initially off; F6 opts into playback and connections to the selected broadcaster.

## Stations: directory versus curated list

[Radio Browser's FAQ](https://www.radio-browser.info/faq) explicitly permits free API use. It is a community directory, not a music licence or a broadcaster reliability guarantee. Its server software's licence is separate from consuming the hosted API. A curated list is smaller and easier to test, but its URLs still need upkeep.

For a future search UI, follow the [official API documentation](https://docs.radio-browser.info/): discover available servers rather than permanently relying on one mirror, send a descriptive User-Agent, query `/json/stations/search?countrycode=HR&codec=MP3&hidebroken=true&limit=30`, and use the resolved URL. Restrict to direct MP3, non-HLS results; validate URLs before connecting. Use a short timeout, bounded results, cache successful results, and retain the last cache on failures. Directory codec labels can be wrong. No directory search, automatic directory fetch, or directory cache is implemented in this patch; the editable curated list works independently of that service.

The shipped seed is `Assets/StreamingAssets/Radio/stations.json`. **These are candidate endpoints for the lead's listening test, not a claim of broadcaster permission or a live connectivity test.** Outbound DNS/audio downloads are restricted in this workspace. Official player pages were inspected; their JavaScript did not expose all direct URLs in the research tool.

| Station | Official page | Direct public URL found | Treatment |
|---|---|---|---|
| Radio 101 | [Official live player](https://radio101.hr/live-radio101/) | `https://live.radio101.hr:9531/stream.mp3` | Enabled MP3 candidate on broadcaster's domain; direct URL corroborated by a [directory listing](https://radio-hrvatska.github.io/stations/radio-101/), not extracted from the official page. Verify both desktop players. |
| Hrvatski katolički radio | [Official station](https://hkr.hkm.hr/) | `https://stream.hkr.hr/hkr.mp3` | Enabled MP3 candidate on broadcaster's domain; direct URL corroborated by a [directory listing](https://radio-hrvatska.github.io/hr/stations/hkr/). Verify playback and desired game tone. |
| Radio Dalmacija | [Official station](https://radiodalmacija.hr/), which links its live player | `https://shoutcast.pondi.hr:9000/;stream/1` | Disabled seed. The [published directory URL](https://tingfm.com/radio/63594) is reported as AAC+ by a [second listing](https://worldradioplayer.com/stations/croatia/radio-dalmacija/). Not supported by the selected decoder. Request a public MP3 alternative from the station. |
| HRT Radio Split | [Official live listening page](https://radio.hrt.hr/radio-split) | Not independently established from the official player | Desired regional candidate; deliberately no guessed stream URL in the seed. Ask HRT for its current public MP3 endpoint and terms. |
| KLFM, Split | [Station's description of its internet service](https://klfm.org/klfm-postoji/) | Not independently established | Good regional/community candidate; confirm current MP3 address with the station before inclusion. |

A public directory listing is evidence of discoverability, not permission to embed a station in a paid game. Product approach: connect each listener directly to the station; show its name; keep only a short volatile playback buffer; do not record, proxy, redistribute, bundle songs, replace advertisements, or bypass authentication/geographic restrictions. Users can add, disable, reorder, or remove stations. Marko should settle station terms and any applicable rights before release. This is not a conclusion that public URLs are automatically cleared for commercial use. [HDS ZAMP's internet agreement](https://www.zamp.hr/uploads/documents/korisnici/internet/UGOVOR_INTERNET_2013.pdf) illustrates that internet communication of music has its own permissions; it does not decide the legal classification of this particular direct-listening implementation.

ETS2 provides a useful product pattern: a user-editable `live_streams.sii`, independent of local music. This is documented in actual user workflows on [SCS's forum](https://forum.scssoft.com/viewtopic.php?t=269975). Copy the editable-list idea, not a promise that every browser player URL is a playable audio stream. Authentication, expired URLs, and incompatible encoders still cause failures.

## Playback research and scope

| Input | Mac and Windows path used here | Limitations |
|---|---|---|
| Direct MP3 internet body | HttpClient → ICY stripper → NLayer → PCM ring → AudioClip.Create | Constant sample rate/channel layout per connection; no playlist resolution. HTTPS redirects and normal HTTP chunking are handled by HttpClient. |
| Local MP3 | FileStream → same decoder/PCM path | No network; no recording. ID3 tags above 1 MiB are rejected. |
| Local OGG Vorbis/WAV | UnityWebRequestMultimedia with explicit OGGVORBIS/WAV and `streamAudio` | Finite files; waits for the file request to complete before playing. WAV means a Unity-supported WAV encoding, preferably PCM. OGG means Vorbis, not Opus. Lead must verify native loaders on both platforms. |
| Imported game tracks | Unity AudioClip assets in any Resources/Zvuk/Radio folder | Import format/load settings are Unity's responsibility; include only cleared game music. |
| AAC/AAC+ | Not implemented | NLayer decodes MPEG layers, not AAC. Explicit AAC content types are rejected. |
| HLS / m3u / pls | Not implemented | A web player/playlist URL is not an MP3 body. HLS needs a playlist/segment and codec implementation. |
| ICY metadata | `icy-metaint` blocks removed before decoding; StreamTitle displayed | UTF-8, with Latin-1 fallback. Optional, untrusted, capped text; metadata can lead audible audio by the buffer duration. No artwork or metadata history. |

Unity's [AudioType reference](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/AudioType.html) exposes MPEG, OGGVORBIS, WAV, and platform-specific AUDIOQUEUE; it does not provide a portable native AAC contract. Do not confuse editor-imported clips with runtime network decoding. MP3 is not categorically unsupported on desktop Unity. The problem is **reliable endless radio playback**, independent of file lengths, native backend differences, and ICY data.

Unity's [`streamAudio` documentation](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/Networking.DownloadHandlerAudioClip-streamAudio.html) describes progressively downloading a finite file and ensuring its remainder arrives before playback ends. It does not promise endless Icecast/Shoutcast operation, strip ICY metadata, or implement HLS. Engineering inference: use it for finite local OGG/WAV files here, not as the endless-radio transport. Old Shoutcast servers returning a literal `ICY 200 OK` status line instead of HTTP may be rejected by HttpClient; require a modern HTTP endpoint rather than adding a second raw TLS/HTTP stack.

Free decoder options:

- **[NLayer](https://github.com/naudio/NLayer)**: managed C#, MIT; no native binaries, NAudio, paid licence, or OS codec dependency. Selected for the MP3-only baseline. See `ThirdParty/NLayer/NOTICE.md` and the preserved licence/Fluendo notices. A source snapshot is included, so there is no restore/download step at build or runtime.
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
- Imported game clips are discovered in `Resources/Zvuk/Radio` once at startup. Unity has no asynchronous Resources-directory enumeration; `Resources.LoadAll<AudioClip>` is the one synchronous startup asset-enumeration step. Disk/catalog enumeration, HTTP, MP3 decoding, and file reads are off the main thread or use Unity's asynchronous loader. There are no polling directory scans.
- Existing game progress saves remain in `magistrala-save.json`; sound settings already use `PlayerPrefs` (`zvuk.*`). Radio follows that convention with `radio.power`, `radio.volume`, `radio.mute`, and `radio.selection`; it does not modify progress saves. No secrets or tokens are stored.

| Key | Action |
|---|---|
| F6 | Radio power; fresh installs start off |
| F5 | Mute/unmute without discarding connection |
| PageUp / PageDown | Previous/next item: stations, then local tracks, then game tracks; also turns radio on |
| Minus / Equals | Volume −/+ 5% |
| Ctrl+F6 | Reload the user station file and music folder |

Keys are suppressed in the phone, map, drone, F7 building tool, console, or a focused IMGUI input. Checked existing bindings: R resets the truck and tilts the drone, comma/period are indicators, M/map uses minus/equals for zoom, PageUp/PageDown change building floors in F7 mode, and Tab opens the phone. F5/F6 were unused in the scripts. No R/comma/period rebinding was added.

Testing switches: `-radio 0`, or `-radio stanica=Radio_101`. Underscores become spaces, useful with the editor's existing space-split `Magistrala.args` SessionState. A quoted single argument such as `"stanica=Radio 101"` also works in a standalone shell. Station names match case-insensitively. Unknown names leave playback off and display a status; these switches do not overwrite the remembered power preference. Example editor SessionState value: `-radio stanica=Radio_101`.

## Mixing and failure behavior

The source uses the existing mixer infrastructure and voice budget. It prefers an existing exact `Radio` group if the lead adds one; the current mixer has only Motor/Okolina/Promet/UI, so this patch routes to **UI**. The UI/Mobitel slider therefore also affects radio until a separate group is provided. Independent radio volume/mute are always available; master mute remains effective. No mixer YAML was edited. A dedicated Radio group/exposed mixer slider is an optional Editor follow-up, not a hidden dependency.

Cab perspective is simulated on the source: clear at 20 kHz in cab view; chase view eases toward 2.4 kHz and 55% gain. It is a listener-relative 2D cab source, not a world speaker with distance attenuation. No window/engine-noise modulation was added.

Incoming phone calls and call/outgoing screens reduce gain to 18%, with fast attack and slower recovery. Opening the phone already pauses AudioListener in existing code; radio respects that pause. The inspected dispatcher/Mate conversations are text-based; no actual speech AudioSource exists there to hook. `RadioPlayer.I?.DuckFor(clip.length)` is the explicit main-thread hook for future dispatcher/Mate voice playback. It extends an overlapping duck interval rather than changing any dialogue volume.

Each MP3 session has its own worker and buffer; cancelled sessions cannot publish into replacements. PCM is bounded to eight seconds (up to about 3.1 MB at 48 kHz stereo); starts/resumes after about one second. The Unity audio callback only copies/zero-fills PCM and never performs network/decoder work or waits for a lock. Steady-state Update/HUD/audio callbacks do not intentionally allocate; the worker/decoder do allocate while reading/decoding. Native/Unity internal allocations still need profiling.

Connections have an eight-second headers timeout, ten-second individual body-read timeout, five redirects, a startup scan budget of 1 MiB, and a twenty-second pending/buffering watchdog. Failures produce HUD states, not exception logs. Reconnect delays are 2/4/8/16/32/60 seconds, resetting after thirty seconds of stable stream playback. The selected station is retained while local/game music plays as fallback; a successful retry takes over. No local assets means silence and a status, rather than an invented fallback track. Bad local files are skipped with a bounded pass. Power-off, disable, quit, and destruction cancel sessions and dispose their network/decoder resources on workers; the main thread never joins a worker.

## Verification and handoff

Completed here:

- C# 9 reference compilation using Unity 6000.3.28f1's bundled Roslyn and project references, including standalone Mac and Windows preprocessor paths. This checks compilation, not a player build or native audio backend.
- Console tests against .NET Standard 2.1 references: fragmented ICY, UTF-8 title, truncated metadata, bounded invalid input, concurrent PCM wraparound/order, underrun silence, cancellation of a full buffer, actual MP3 decoding from fragmented forward-only plain and ICY streams, local worker decoding, and rapid disposal. The MP3 fixture was synthesized with ffmpeg; no station content was downloaded or recorded.
- Live station listening, Unity Play Mode, native OGG/WAV loaders, mixer balance, GC profiling, and Mac/Windows player behavior remain for the lead. The sandbox denied even a loopback HTTP server, so the supplied HTTP fixture tests were not run here.

Reproduce compilation without launching Unity on this Mac:

```sh
python3 Tools/radio/check_compile.py /Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents --player mac
python3 Tools/radio/check_compile.py /Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents --player windows
```

Console tests with an installed .NET 8 SDK:

```sh
ffmpeg -f lavfi -i sine=frequency=440:sample_rate=44100 -t 1.5 -ac 2 -codec:a libmp3lame -b:a 128k /tmp/radio-sine.mp3
dotnet run --project Tools/radio/RadioTests.csproj -- /tmp/radio-sine.mp3
```

Optional local HTTP/ICY verification: run `python3 Tools/radio/fixture_server.py /tmp/radio-sine.mp3` in a separate terminal, then add `http://127.0.0.1:18763` as the second console-test argument. It exercises redirect, metadata, cancellation, 404, unsupported AAC, and body timeout. The fixture also provides `/stream`, `/redirect`, `/drop`, `/404`, `/aac`, and `/stall` URLs for the player. Add an HTTP fixture station to the user JSON; do not ship it.

Lead's Unity/player check sequence:

1. Start with `-radio 0`: no RadioPlayer, worker, source, or radio file creation. Compare with enabled audio, and verify `-mute` / `-zvuk 0` remain effective.
2. Start normally; F6 shows the strip. Try both seed MP3 candidates on Mac and Windows. Use `-radio stanica=Radio_101` for repeatable startup. Check TLS/redirects, audible audio, ICY title, power/volume/mute persistence, rapid repeated station changes, and quit during buffering.
3. Put a self-owned MP3, PCM WAV, and Vorbis OGG in Glazba; Ctrl+F6. Cycle with PageUp/PageDown. Add a cleared imported game clip under Resources/Zvuk/Radio and restart. Confirm automatic track advance.
4. Test offline before launch and disconnect during playback; verify local/game fallback and later reconnect. Use the local fixture for deterministic 404, body stall, abrupt EOF, and metadata tests. Edit an invalid URL, malformed JSON, an empty list, and a corrupt local file; ensure recovery has no exception spam or endless local-skip loop.
5. Compare C cab/chase sound. Trigger/answer/decline a phone call. Verify radio ducking, normal gain recovery, and existing listener pause. For actual future voice playback, call DuckFor and verify overlapping lines.
6. Check phone/map/F7/drone/console key suppression, no-HUD/map strip suppression, resizing, and six-second display behavior. Profile warmed Update/OnGUI/PCM callbacks and long-run memory for at least twenty minutes, including paused phone playback and repeated reconnects.

## Questions for Marko

1. Which stations fit the game: Dalmacija, HRT Split, KLFM, Sunce, or others? Obtain official public MP3 endpoints and terms for the regional shortlist. Are Radio 101/HKR suitable seeds or should the release list start empty?
2. Is MP3-only internet radio acceptable, or is AAC/HLS support essential enough to justify a native decoder integration and its distribution work?
3. Keep the current UI mixer routing or add a dedicated Radio group/phone-settings slider in the Editor? Which cleared game tracks should populate Resources/Zvuk/Radio?
4. Keep Spotify out under current policy? Registering an app alone would not make a commercial-game integration compliant.
