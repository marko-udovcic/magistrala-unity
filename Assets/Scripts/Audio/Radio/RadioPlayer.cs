using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Magistrala.Game;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Networking;

namespace Magistrala.Audio.Radio
{
    [DisallowMultipleComponent]
    public sealed class RadioPlayer : MonoBehaviour
    {
        public static RadioPlayer I { get; private set; }
        public bool Power { get; private set; }
        public bool Muted { get; private set; }
        public float Volume { get; private set; }
        public string StationName { get; private set; } = "Radio";
        public string NowPlaying { get; private set; } = "";
        public string Status { get; private set; } = "Isključeno";
        public bool Buffering { get; private set; }
        public string MusicFolder { get; private set; }
        public string StationsFile { get; private set; }
        public float ShowUntil { get; private set; }
        // Future dispatcher/Mate voice playback calls DuckFor(clip.length) on the main thread.
        float speechUntil;
        public void DuckFor(float seconds) { speechUntil = Mathf.Max(speechUntil, Time.unscaledTime + Mathf.Max(0, seconds)); }

        sealed class Entry
        {
            public string Name, Location;
            public bool Internet, Unavailable;
            public AudioClip GameClip;
        }
        readonly List<Entry> entries = new List<Entry>();
        AudioSource source;
        AudioLowPassFilter lowPass;
        MagistralaAudio audioSystem;
        Task<RadioCatalog> catalogTask;
        AudioClip[] gameTracks;
        RadioSession pending, active;
        Coroutine localRoutine;
        UnityWebRequest localRequest;
        AudioClip ownedClip;
        int selected = -1, activeIndex = -1, pendingIndex = -1, retries, underruns, badLocals;
        bool pausedForBuffer, shuttingDown, initialized;
        float retryAt = float.PositiveInfinity, startedAt, gain, nextView, starvedAt;
        bool cabin;
        double playedSeconds, lastDsp;
        string startStation, savedSelection, lastTitle = "", volumeLabel;

        // Attached by MagistralaAudio after it has established the voice budget and mixer.
        void Awake() { I = this; useGUILayout = false; }
        void Start()
        {
            audioSystem = MagistralaAudio.I;
            if (!audioSystem) { enabled = false; return; }
            source = audioSystem.NewSource("cab_radio", transform, Bus.UI, false, false, 192);
            if (audioSystem.Mixer)
            {
                var radioGroups = audioSystem.Mixer.FindMatchingGroups("Radio");
                for (int i = 0; i < radioGroups.Length; i++)
                    if (radioGroups[i].name == "Radio") { source.outputAudioMixerGroup = radioGroups[i]; break; }
            }
            lowPass = source.gameObject.AddComponent<AudioLowPassFilter>();
            lowPass.lowpassResonanceQ = 1;
            Volume = Mathf.Clamp01(PlayerPrefs.GetFloat("radio.volume", .45f));
            Muted = PlayerPrefs.GetInt("radio.mute", 0) != 0;
            Power = PlayerPrefs.GetInt("radio.power", 0) != 0; // opt-in network use on a fresh install
            savedSelection = PlayerPrefs.GetString("radio.selection", "");
            string arg = CliArgs.Arg("-radio");
            if (arg != null && arg.StartsWith("stanica=", StringComparison.OrdinalIgnoreCase))
            { startStation = arg.Substring(8).Replace('_', ' '); Power = true; }
            StationsFile = Path.Combine(Application.persistentDataPath, "radio-stations.json");
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            // Mono can map Personal/MyDocuments to the home directory on macOS.
            if ((Application.platform == RuntimePlatform.OSXPlayer || Application.platform == RuntimePlatform.OSXEditor) &&
                !string.IsNullOrEmpty(profile) && (string.IsNullOrEmpty(documents) || documents == profile))
                documents = Path.Combine(profile, "Documents");
            MusicFolder = Path.Combine(string.IsNullOrEmpty(documents) ? Application.persistentDataPath : documents, "Magistrala", "Glazba");
            // Unity has no asynchronous resource-directory enumeration. One startup enumeration, never in Update.
            gameTracks = Resources.LoadAll<AudioClip>("Zvuk/Radio");
            Array.Sort(gameTracks, (a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            RefreshVolumeLabel(); ReloadCatalog();
        }

        public void ReloadCatalog()
        {
            if (catalogTask != null) return;
            string builtIn = Path.Combine(Application.streamingAssetsPath, "Radio", "stations.json");
            string user = StationsFile, music = MusicFolder;
            catalogTask = Task.Run(() => RadioCatalog.Load(builtIn, user, music));
            Say("Učitavanje popisa…");
        }

        void ApplyCatalog(RadioCatalog catalog)
        {
            StopAllPlayback(); entries.Clear();
            foreach (var station in catalog.Stations)
                entries.Add(new Entry { Name = station.name, Location = station.url, Internet = true });
            foreach (string path in catalog.Music)
                entries.Add(new Entry { Name = IcyAudioStream.Clean(Path.GetFileNameWithoutExtension(path)), Location = path });
            foreach (var clip in gameTracks)
                entries.Add(new Entry { Name = IcyAudioStream.Clean(clip.name), Location = "game:" + clip.name, GameClip = clip });
            selected = entries.Count > 0 ? 0 : -1;
            for (int i = 0; i < entries.Count; i++)
                if (entries[i].Location == savedSelection) { selected = i; break; }
            if (!string.IsNullOrEmpty(startStation))
            {
                bool found = false;
                for (int i = 0; i < entries.Count; i++)
                    if (entries[i].Name.Equals(startStation, StringComparison.OrdinalIgnoreCase)) { selected = i; found = true; break; }
                if (!found) { Power = false; Say("Stanica nije pronađena (-radio stanica=…)"); Debug.LogWarning("[radio] -radio stanica=" + startStation + ": not in the list (" + StationsFile + ")"); }
                startStation = null;
            }
            initialized = true;
            Debug.Log($"[radio] list: {catalog.Stations.Count} stations, {catalog.Music.Count} local files, {gameTracks.Length} game tracks; power {(Power ? "on" : "off")}" + (catalog.Notice.Length > 0 ? " · " + catalog.Notice : ""));
            if (Power) Select(selected);
            else if (catalog.Notice.Length > 0) Say(catalog.Notice);
        }

        void Update()
        {
            if (!source || shuttingDown) return;
            if (catalogTask != null && catalogTask.IsCompleted)
            {
                var task = catalogTask; catalogTask = null;
                if (task.Status == TaskStatus.RanToCompletion) ApplyCatalog(task.Result);
                else { _ = task.Exception; Say("Popis nije dostupan"); }
            }
            ReadKeys();
            float now = Time.unscaledTime, dt = Time.unscaledDeltaTime;
            if (now >= nextView)
            {
                nextView = now + .25f;
                var cam = Camera.main;
                var chase = cam ? cam.GetComponent<TruckChaseCamera>() : null;
                cabin = chase && chase.CabinView;
            }
            var phone = MagistralaGame.I ? MagistralaGame.I.Phone : null;
            bool speech = now < speechUntil || (phone && (phone.Ringing != null || (phone.Open &&
                (phone.Current == Game.Phone.MatePhone.Screen.InCall || phone.Current == Game.Phone.MatePhone.Screen.Outgoing))));
            float targetGain = Power && !Muted ? Volume * (speech ? .18f : 1f) * (cabin ? 1f : .55f) : 0;
            gain = Mathf.MoveTowards(gain, targetGain, dt * (speech ? 4f : .8f));
            source.volume = gain * audioSystem.Gain(Bus.UI);
            lowPass.cutoffFrequency = Mathf.MoveTowards(lowPass.cutoffFrequency, cabin ? 20000 : 2400, dt * 18000);
            if (!Power || !initialized) return;
            PollPending(now);
            PollActive(now);
            if (pending == null && localRoutine == null && selected >= 0 && entries[selected].Internet && now >= retryAt)
            {
                retryAt = float.PositiveInfinity;
                Begin(selected, true);
            }
        }

        void ReadKeys()
        {
            var kb = Keyboard.current;
            var phone = MagistralaGame.I ? MagistralaGame.I.Phone : null;
            var console = IngameDebugConsole.DebugLogManager.Instance;
            if (kb == null || WorldMap.IsOpen || DroneCamera.Active || KatoviTool.Active || (phone && phone.Open) ||
                (console && console.IsLogWindowVisible) || GUIUtility.keyboardControl != 0) return;
            if (kb.f6Key.wasPressedThisFrame)
            {
                if (kb.ctrlKey.isPressed) ReloadCatalog();
                else SetPower(!Power);
            }
            if (kb.tKey.wasPressedThisFrame) SetPower(!Power);
            if (kb.f5Key.wasPressedThisFrame) SetMute(!Muted);
            if (kb.pageDownKey.wasPressedThisFrame) Step(1);
            if (kb.pageUpKey.wasPressedThisFrame) Step(-1);
            if (kb.minusKey.wasPressedThisFrame) SetVolume(Volume - .05f);
            if (kb.equalsKey.wasPressedThisFrame) SetVolume(Volume + .05f);
        }

        public void SetPower(bool on)
        {
            Power = on; PlayerPrefs.SetInt("radio.power", on ? 1 : 0);
            if (!on) { StopAllPlayback(); Say("Isključeno"); }
            else if (initialized) Select(selected);
        }
        public void SetMute(bool mute)
        { Muted = mute; PlayerPrefs.SetInt("radio.mute", mute ? 1 : 0); RefreshVolumeLabel(); ShowUntil = Time.unscaledTime + 6; }
        public void SetVolume(float value)
        {
            Volume = Mathf.Clamp01(Mathf.Round(value * 20) / 20);
            PlayerPrefs.SetFloat("radio.volume", Volume); RefreshVolumeLabel(); ShowUntil = Time.unscaledTime + 6;
        }
        void RefreshVolumeLabel() => volumeLabel = Muted ? "TIHO" : Mathf.RoundToInt(Volume * 100) + " %";

        public void Step(int direction)
        {
            if (entries.Count == 0) { Say("Dodaj glazbu u Documents/Magistrala/Glazba"); return; }
            Power = true; PlayerPrefs.SetInt("radio.power", 1);
            for (int step = 1; step <= entries.Count; step++)
            {
                int index = (selected + direction * step + entries.Count * 2) % entries.Count;
                if (!entries[index].Unavailable) { Select(index); return; }
            }
            StopAllPlayback(); selected = -1; Say("Nema dostupnih stanica / glazbe");
        }
        void Select(int index)
        {
            StopAllPlayback(); badLocals = 0; retries = 0;
            selected = index;
            if (index < 0 || index >= entries.Count) { Say("Dodaj glazbu u Documents/Magistrala/Glazba"); return; }
            savedSelection = entries[index].Location;
            PlayerPrefs.SetString("radio.selection", savedSelection);
            Begin(index, false);
        }

        void Begin(int index, bool preservePlayback)
        {
            CancelPending();
            if (!preservePlayback) StopPlayback();
            var entry = entries[index];
            StationName = entry.Name; NowPlaying = ""; lastTitle = "";
            startedAt = Time.unscaledTime;
            if (entry.GameClip)
            {
                StopPlayback(); activeIndex = index;
                source.clip = entry.GameClip; source.loop = false; source.Play(); Say("Glazba iz igre"); return;
            }
            if (entry.Internet || Path.GetExtension(entry.Location).Equals(".mp3", StringComparison.OrdinalIgnoreCase))
            {
                pendingIndex = index; pending = new RadioSession(entry.Location, !entry.Internet);
                Debug.Log("[radio] start " + entry.Name + (preservePlayback ? " (reconnect)" : ""));
                Buffering = true; Say(preservePlayback && activeIndex >= 0 ? "Lokalna glazba · ponovno spajanje…" : "Spajanje / međuspremnik…");
            }
            else localRoutine = StartCoroutine(LoadLocal(index));
        }

        IEnumerator LoadLocal(int index)
        {
            var entry = entries[index];
            Buffering = true; Say("Učitavanje glazbe…");
            var type = Path.GetExtension(entry.Location).Equals(".ogg", StringComparison.OrdinalIgnoreCase) ? AudioType.OGGVORBIS : AudioType.WAV;
            localRequest = UnityWebRequestMultimedia.GetAudioClip(new Uri(entry.Location).AbsoluteUri, type);
            localRequest.timeout = 8;
            ((DownloadHandlerAudioClip)localRequest.downloadHandler).streamAudio = true;
            yield return localRequest.SendWebRequest();
            AudioClip clip = localRequest.result == UnityWebRequest.Result.Success ? DownloadHandlerAudioClip.GetContent(localRequest) : null;
            localRequest.Dispose(); localRequest = null; localRoutine = null; Buffering = false;
            if (clip)
            {
                StopPlayback(); ownedClip = clip; activeIndex = index;
                source.clip = clip; source.loop = false; source.Play(); Say("Moja glazba");
            }
            else LocalFailed(index);
        }

        void PollPending(float now)
        {
            if (pending == null) return;
            if (pending.Unavailable)
            {
                entries[pendingIndex].Unavailable = true; Debug.LogWarning("[radio] " + entries[pendingIndex].Name + ": decoder unavailable, next station");
                CancelPending(); Step(1); return;
            }
            if (pending.Failed || now - startedAt > 20f)
            {
                int index = pendingIndex; CancelPending();
                if (entries[index].Internet) InternetFailed(now);
                else LocalFailed(index);
                return;
            }
            var buffer = pending.Buffer;
            if (buffer == null || (buffer.Count < pending.SampleRate * pending.Channels && !pending.Finished)) return;
            if (buffer.Count == 0) { int index = pendingIndex; CancelPending(); if (entries[index].Internet) InternetFailed(now); else LocalFailed(index); return; }
            StopPlayback(); active = pending; activeIndex = pendingIndex; pending = null; pendingIndex = -1;
            ownedClip = AudioClip.Create("Radio PCM", active.SampleRate * 2, active.Channels, active.SampleRate, true, buffer.Read);
            source.clip = ownedClip; source.loop = true; source.Play(); underruns = buffer.Underruns;
            Debug.Log($"[radio] playing {entries[activeIndex].Name}: {active.SampleRate} Hz, {active.Channels} ch");
            playedSeconds = 0; lastDsp = AudioSettings.dspTime;
            badLocals = 0; Buffering = false;
            // Reset backoff after a stable 30 seconds, not immediately on a flapping connection.
            startedAt = now; Say(entries[activeIndex].Internet ? "Uživo" : "Moja glazba");
        }

        void PollActive(float now)
        {
            if (active != null)
            {
                double dsp = AudioSettings.dspTime;
                if (!pausedForBuffer && !AudioListener.pause) playedSeconds += Math.Max(0, dsp - lastDsp);
                lastDsp = dsp;
                var buffer = active.Buffer;
                string title = active.Title;
                if (lastTitle != title) { lastTitle = title; NowPlaying = title; ShowUntil = now + 6; }
                // The PCM callback prefetches. An empty producer ring does not mean its audio has
                // reached the speakers, especially for a short local file. Let queued PCM finish.
                double duration = active.DecodedSamples / (double)(active.SampleRate * active.Channels);
                if (active.Finished && buffer.Count == 0 && playedSeconds >= duration + .25)
                {
                    int index = activeIndex; bool internet = entries[index].Internet;
                    StopPlayback();
                    if (internet) InternetFailed(now); else if (pending == null) NextLocal(index);
                    return;
                }
                if (!active.Finished && buffer.Underruns != underruns && !pausedForBuffer)
                {
                    underruns = buffer.Underruns; pausedForBuffer = true; starvedAt = now; source.Pause(); Buffering = true; Say("Međuspremnik…");
                }
                if (pausedForBuffer && now - starvedAt > 20f && buffer.Count < active.SampleRate * active.Channels)
                {
                    int index = activeIndex; StopPlayback();
                    if (entries[index].Internet) InternetFailed(now); else LocalFailed(index);
                    return;
                }
                if (pausedForBuffer && (buffer.Count >= active.SampleRate * active.Channels || active.Finished))
                { pausedForBuffer = false; source.UnPause(); Buffering = false; Say(entries[activeIndex].Internet ? "Uživo" : "Moja glazba"); }
                if (entries[activeIndex].Internet && now - startedAt > 30f) retries = 0;
            }
            else if (activeIndex >= 0 && !source.isPlaying && !AudioListener.pause && Time.timeScale > 0)
            {
                int index = activeIndex;
                if (pending != null) StopPlayback(); else NextLocal(index);
            }
        }

        void InternetFailed(float now)
        {
            retries = Math.Min(retries + 1, 6);
            retryAt = now + Mathf.Min(60, Mathf.Pow(2, retries));
            Debug.Log($"[radio] {StationName}: no signal, retry {retries} in {retryAt - now:F0} s");
            Buffering = false; Say("Nema signala · pokušavam ponovno");
            if (activeIndex < 0 && pending == null && localRoutine == null) NextLocal(-1);
        }
        void LocalFailed(int index)
        {
            badLocals++;
            if (badLocals >= entries.Count) { Buffering = false; Say("Nema čitljive lokalne glazbe"); return; }
            NextLocal(index);
        }
        void NextLocal(int after)
        {
            StopPlayback();
            for (int step = 1; step <= entries.Count; step++)
            {
                int i = (Math.Max(-1, after) + step) % entries.Count;
                if (entries[i].Internet) continue;
                // Preserve the desired internet station for retries; local-only selection advances normally.
                if (selected < 0 || !entries[selected].Internet) selected = i;
                Begin(i, false); return;
            }
            Say("Nema signala · dodaj svoju glazbu");
        }

        void Say(string state) { Status = state; ShowUntil = Time.unscaledTime + 6; }
        void CancelPending()
        {
            pending?.Dispose(); pending = null; pendingIndex = -1;
            if (localRoutine != null) { StopCoroutine(localRoutine); localRoutine = null; }
            if (localRequest != null) { localRequest.Abort(); localRequest.Dispose(); localRequest = null; }
        }
        void StopPlayback()
        {
            if (source) { source.Stop(); source.clip = null; }
            active?.Dispose(); active = null; activeIndex = -1; pausedForBuffer = false;
            if (ownedClip) { Destroy(ownedClip); ownedClip = null; }
        }
        void StopAllPlayback()
        {
            CancelPending(); StopPlayback(); retryAt = float.PositiveInfinity; Buffering = false; NowPlaying = "";
        }
        void OnApplicationQuit() { shuttingDown = true; StopAllPlayback(); }
        void OnDisable() { StopAllPlayback(); }
        void OnDestroy() { StopAllPlayback(); if (I == this) I = null; }

        public void DrawHud()
        {
            if (!initialized || (Time.unscaledTime > ShowUntil && !Buffering && !DebugOverlays.GraphOn)) return;
            float k = HudStyle.K, w = Mathf.Min(540 * k, Screen.width - 2 * HudStyle.Margin);
            var rect = new Rect((Screen.width - w) * .5f, HudStyle.Margin + 40 * k, w, 76 * k);
            HudStyle.PanelBg(rect, 12);
            HudStyle.Label(new Rect(rect.x + 12 * k, rect.y + 4 * k, w - 100 * k, 25 * k), Power ? StationName : "Radio · isključeno", HudStyle.St(16, true, HudStyle.Highlight));
            HudStyle.Label(new Rect(rect.xMax - 84 * k, rect.y + 4 * k, 72 * k, 25 * k), volumeLabel, HudStyle.St(14, false, HudStyle.Muted, TextAnchor.MiddleRight));
            HudStyle.Label(new Rect(rect.x + 12 * k, rect.y + 29 * k, w - 24 * k, 21 * k), Buffering || NowPlaying.Length == 0 ? Status : NowPlaying, HudStyle.St(14, false, Color.white));
            HudStyle.Label(new Rect(rect.x + 12 * k, rect.y + 50 * k, w - 24 * k, 21 * k), "T/F6 radio · F5 tiho · PgUp/PgDn stanica · −/+ glasnoća", HudStyle.St(12, false, HudStyle.Muted));
        }
    }
}
