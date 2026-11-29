using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Magistrala.Audio.Radio
{
    [Serializable] public sealed class RadioStation
    {
        public string name, url, website;
        public bool enabled = true;
    }
    [Serializable] public sealed class RadioStationFile
    {
        // Seed version of the shipped list. A user list with an older seed gets the new built-in stations merged in once
        // (29. 11.: lists seeded by the MP3-only radio had Radio Dalmacija disabled as "AAC - nije podržan" and none of the
        // new stations, so -radio stanica=… found nothing and the AAC stations never played).
        public int seed;
        public RadioStation[] stations = Array.Empty<RadioStation>();
    }

    public sealed class RadioCatalog
    {
        public readonly List<RadioStation> Stations = new List<RadioStation>();
        public readonly List<string> Music = new List<string>();
        public string Notice = "";

        // Called on a worker. All Unity paths are captured on the main thread before starting it.
        public static RadioCatalog Load(string builtIn, string userFile, string musicFolder)
        {
            var result = new RadioCatalog();
            string json = "{\"stations\":[]}";
            try { json = ReadSmall(builtIn); } catch (Exception) { result.Notice = "Nema tvorničkog popisa"; }
            try
            {
                if (File.Exists(userFile)) json = Upgrade(json, ReadSmall(userFile), userFile, result);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(userFile));
                    // Never replace a player's edited list, including an intentionally empty list.
                    using (var writer = new StreamWriter(new FileStream(userFile, FileMode.CreateNew))) writer.Write(json);
                }
            }
            catch (Exception) { result.Notice = "Popis stanica nije moguće pročitati/spremiti"; }
            RadioStationFile file = null;
            try { file = JsonUtility.FromJson<RadioStationFile>(json); }
            catch (Exception) { result.Notice = "Neispravan radio-stations.json"; }
            if (file?.stations != null)
                foreach (var s in file.stations)
                {
                    if (result.Stations.Count >= 128) break;
                    if (s == null || !s.enabled || !ValidUrl(s.url) || string.IsNullOrWhiteSpace(s.name)) continue;
                    s.name = IcyAudioStream.Clean(s.name); result.Stations.Add(s);
                }
            try
            {
                Directory.CreateDirectory(musicFolder);
                foreach (string path in Directory.EnumerateFiles(musicFolder))
                {
                    if (result.Music.Count >= 512) break;
                    string ext = Path.GetExtension(path);
                    if (ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase) || ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase) || ext.Equals(".wav", StringComparison.OrdinalIgnoreCase))
                        result.Music.Add(path);
                }
                result.Music.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception) { result.Notice = "Mapu Glazba nije moguće pročitati"; }
            return result;
        }

        /// merge a newer shipped seed into an older user list: built-in stations missing by URL are appended, ones with the same
        /// URL take the shipped name/enabled state (once per seed version); everything else the player added stays. Old file → .bak.
        static string Upgrade(string builtInJson, string userJson, string userFile, RadioCatalog result)
        {
            RadioStationFile seed, user;
            try { seed = JsonUtility.FromJson<RadioStationFile>(builtInJson); user = JsonUtility.FromJson<RadioStationFile>(userJson); }
            catch (Exception) { return userJson; }
            if (seed?.stations == null || user == null || user.seed >= seed.seed) return userJson;
            var list = new List<RadioStation>();
            foreach (var s in user.stations ?? Array.Empty<RadioStation>()) if (s != null) list.Add(s);
            int added = 0, updated = 0;
            foreach (var b in seed.stations)
            {
                if (b == null) continue;
                var same = list.Find(s => string.Equals(s.url, b.url, StringComparison.OrdinalIgnoreCase));
                if (same == null) { list.Add(b); added++; }
                else if (same.name != b.name || same.enabled != b.enabled) { same.name = b.name; same.enabled = b.enabled; updated++; }
            }
            // shipped order first, then the player's own stations
            var order = new List<RadioStation>();
            foreach (var b in seed.stations) { var s = b == null ? null : list.Find(q => string.Equals(q.url, b.url, StringComparison.OrdinalIgnoreCase)); if (s != null && !order.Contains(s)) order.Add(s); }
            foreach (var s in list) if (!order.Contains(s)) order.Add(s);
            var merged = new RadioStationFile { seed = seed.seed, stations = order.ToArray() };
            string json = JsonUtility.ToJson(merged, true);
            try { File.Copy(userFile, userFile + ".bak", true); File.WriteAllText(userFile, json); }
            catch (Exception) { result.Notice = "Popis stanica nije moguće spremiti"; }
            Debug.Log($"[radio] station list upgraded to seed {seed.seed}: {added} added, {updated} updated, {order.Count} total (old list → .bak)");
            return json;
        }

        static string ReadSmall(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length > 256 * 1024) throw new InvalidDataException();
                using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
            }
        }
        public static bool ValidUrl(string value) => value != null && value.Length <= 2048 &&
            Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && string.IsNullOrEmpty(uri.UserInfo);
    }
}
