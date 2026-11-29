using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Magistrala.Audio.Radio
{
    // Owns all network/decoder work; never calls Unity API. Each selection gets a separate session,
    // so an old worker can finish cancellation without touching the new session's PCM or title.
    public sealed class Mp3Session : IDisposable
    {
        readonly CancellationTokenSource cancel = new CancellationTokenSource();
        public volatile PcmBuffer Buffer;
        public volatile string Title = "";
        public volatile bool Finished;
        public volatile bool Failed;
        public int SampleRate { get; private set; }
        public int Channels { get; private set; }
        public Task Completion { get; }
        int disposed;
        long decodedSamples;
        public long DecodedSamples => Interlocked.Read(ref decodedSamples);

        public Mp3Session(string location, bool local)
        {
            Completion = Task.Run(() => Run(location, local));
        }

        void Decode(Stream input, int interval, bool timed)
        {
            using (var audio = new IcyAudioStream(input, interval, t => Title = t, cancel.Token, timed))
            using (var decoder = new NLayer.MpegFile(audio))
            {
                SampleRate = decoder.SampleRate; Channels = decoder.Channels;
                if (SampleRate < 8000 || SampleRate > 48000 || Channels < 1 || Channels > 2)
                    throw new InvalidDataException("Unsupported MPEG format");
                audio.ByteLimit = long.MaxValue;
                var pcm = new PcmBuffer(SampleRate * Channels * 8);
                Buffer = pcm; // volatile publication: format is visible before the consumer sees the buffer
                var block = new float[1152 * Channels];
                while (true)
                {
                    cancel.Token.ThrowIfCancellationRequested();
                    int n = decoder.ReadSamples(block, 0, block.Length);
                    if (n == 0) break;
                    pcm.Write(block, n, cancel.Token);
                    Interlocked.Add(ref decodedSamples, n);
                }
            }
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
                            if (type.IndexOf("aac", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                type.IndexOf("mpegurl", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                type.IndexOf("html", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                type.IndexOf("ogg", StringComparison.OrdinalIgnoreCase) >= 0)
                                throw new InvalidDataException("Use a direct MP3 stream");
                            int interval = 0;
                            if (response.Headers.TryGetValues("icy-metaint", out var values))
                                foreach (var value in values) { if (!int.TryParse(value, out interval)) interval = -1; break; }
                            Decode(response.Content.ReadAsStreamAsync().GetAwaiter().GetResult(), interval, true);
                        }
                    }
                }
            }
            catch (Exception) { Failed = !cancel.IsCancellationRequested; } // offline/404/bad data are UI states, never logs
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
