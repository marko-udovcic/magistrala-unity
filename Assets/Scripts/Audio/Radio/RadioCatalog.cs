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
                if (File.Exists(userFile)) json = ReadSmall(userFile);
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
