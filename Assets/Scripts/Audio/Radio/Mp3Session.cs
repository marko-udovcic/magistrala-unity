using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Magistrala.Audio.Radio
{
    public sealed class Mp3Session : RadioSession
    {
        public Mp3Session(string location, bool local) : base(location, local) { }
    }

    // Owns all network/decoder work; never calls Unity API. Each selection gets a separate session,
    // so an old worker can finish cancellation without touching the new session's PCM or title.
    public class RadioSession : IDisposable
    {
        readonly CancellationTokenSource cancel = new CancellationTokenSource();
        public volatile PcmBuffer Buffer;
        public volatile string Title = "";
        public volatile bool Finished;
        public volatile bool Failed;
        public volatile bool Unavailable;
        public int SampleRate { get; private set; }
        public int Channels { get; private set; }
        public Task Completion { get; }
        int disposed;
        long decodedSamples;
        public long DecodedSamples => Interlocked.Read(ref decodedSamples);

        readonly string label;
        // One line per connection event (start/format/failure), never per frame. Debug.Log is thread-safe.
        void Log(string message)
        {
#if UNITY_5_3_OR_NEWER
            UnityEngine.Debug.Log("[radio] " + label + ": " + message);
#else
            Console.Error.WriteLine("[radio] " + label + ": " + message);
#endif
        }

        public RadioSession(string location, bool local)
        {
            label = local ? Path.GetFileName(location) : location;
            Completion = Task.Run(() => Run(location, local));
        }

        void Decode(Stream input, int interval, bool timed, string type = "")
        {
            using (var audio = new IcyAudioStream(input, interval, t => Title = t, cancel.Token, timed))
            {
                var prefix = new byte[2];
                int got = 0, n;
                while (got < 2 && (n = audio.Read(prefix, got, 2 - got)) > 0) got += n;
                using (var body = new PrefixStream(prefix, got, audio))
                {
                    bool aac = type.IndexOf("aac", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (got == 2 && prefix[0] == 255 && (prefix[1] & 246) == 240);
                    Log("codec " + (aac ? "AAC" : "MP3") + " (content-type '" + type + "')");
                    if (aac)
                    {
                        using (var decoder = AacDecoder.Create())
                        {
                            decoder.Decode(body, (block, rate, channels) => { audio.ByteLimit = long.MaxValue; Publish(block, block.Length, rate, channels); }, cancel.Token);
                        }
                    }
                    else using (var decoder = new NLayer.MpegFile(body))
                    {
                        var block = new float[1152 * decoder.Channels];
                        while (true)
                        {
                            cancel.Token.ThrowIfCancellationRequested();
                            n = decoder.ReadSamples(block, 0, block.Length);
                            if (n == 0) break;
                            Publish(block, n, decoder.SampleRate, decoder.Channels);
                            audio.ByteLimit = long.MaxValue;
                        }
                    }
                }
            }
        }

        void Publish(float[] block, int count, int rate, int channels)
        {
            if (Buffer == null)
            {
                if (rate < 8000 || rate > 96000 || channels < 1 || channels > 2)
                    throw new InvalidDataException("Unsupported audio format");
                SampleRate = rate; Channels = channels;
                Buffer = new PcmBuffer(rate * channels * 8);
                Log("PCM " + rate + " Hz, " + channels + " ch");
            }
            if (rate != SampleRate || channels != Channels) throw new InvalidDataException("Audio format changed");
            Buffer.Write(block, count, cancel.Token);
            Interlocked.Add(ref decodedSamples, count);
        }

        void Run(string location, bool local)
        {
            try
            {
                if (local)
                {
                    using (var file = File.OpenRead(location)) Decode(file, 0, false);
                }
                else
                {
                    using (var handler = new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5 })
                    using (var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) })
                    using (var request = new HttpRequestMessage(HttpMethod.Get, location))
                    {
                        request.Headers.TryAddWithoutValidation("User-Agent", "MagistralaRadio/1.0");
                        request.Headers.TryAddWithoutValidation("Icy-MetaData", "1");
                        using (var response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel.Token).GetAwaiter().GetResult())
                        {
                            response.EnsureSuccessStatusCode();
                            string type = response.Content.Headers.ContentType?.MediaType ?? "";
                            if (type.IndexOf("mpegurl", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                type.IndexOf("html", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                type.IndexOf("ogg", StringComparison.OrdinalIgnoreCase) >= 0)
                                throw new InvalidDataException("Use a direct MP3 or ADTS AAC stream");
                            int interval = 0;
                            if (response.Headers.TryGetValues("icy-metaint", out var values))
                                foreach (var value in values) { if (!int.TryParse(value, out interval)) interval = -1; break; }
                            Decode(response.Content.ReadAsStreamAsync().GetAwaiter().GetResult(), interval, true, type);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is PlatformNotSupportedException || ex is DllNotFoundException || ex is EntryPointNotFoundException)
            { Unavailable = true; Failed = !cancel.IsCancellationRequested; if (Failed) Log("unavailable: " + ex.GetType().Name + ": " + ex.Message); }
            catch (Exception ex)
            {
                Failed = !cancel.IsCancellationRequested; // offline/404/bad data: one line per failed connection
                if (Failed) Log("failed: " + ex.GetType().Name + ": " + ex.Message);
            }
            finally { Finished = true; }
        }

        // Cancellation only: no Task.Wait/Join/stream disposal on Unity's main thread.
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            cancel.Cancel();
            _ = Completion.ContinueWith(_ => cancel.Dispose(), TaskScheduler.Default);
        }
    }
}
