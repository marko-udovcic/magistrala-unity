using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using Magistrala.Audio.Radio;

static class AacTests
{
    static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); }
    // Three-byte reads exercise fragmented transport independently of the ADTS frame boundaries.
    sealed class Fragmented : Stream
    {
        readonly Stream input;
        public Fragmented(Stream input) { this.input = input; }
        public override int Read(byte[] b, int o, int n) => input.Read(b, o, Math.Min(n, 3));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long n, SeekOrigin o) => throw new NotSupportedException();
        public override void SetLength(long n) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int n) => throw new NotSupportedException();
    }
    static byte[] Icy(byte[] data)
    {
        using (var result = new MemoryStream())
        {
            for (int at = 0; at < data.Length;)
            {
                int n = Math.Min(997, data.Length - at); result.Write(data, at, n); at += n;
                if (n == 997)
                {
                    byte[] meta = System.Text.Encoding.UTF8.GetBytes("StreamTitle='Generated tone';");
                    result.WriteByte(2); result.Write(meta, 0, meta.Length);
                    for (int i = meta.Length; i < 32; i++) result.WriteByte(0);
                }
            }
            return result.ToArray();
        }
    }
    static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    static void Run(string[] args)
    {
        if (args.Length == 2 && args[0] == "--live") { Live(args[1]); return; }
        foreach (string path in args)
        {
            string title = "";
            long samples = 0, crossings = 0; double energy = 0, rightEnergy = 0; bool low = false;
            using (var token = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
            using (var decoder = AacDecoder.Create())
            using (var audio = new IcyAudioStream(new Fragmented(new MemoryStream(Icy(File.ReadAllBytes(path)))), 997, t => title = t, token.Token, false))
                decoder.Decode(audio, (pcm, rate, channels) =>
                {
                    Check(rate == 44100 && channels == 2, "Expected full-rate 44100 Hz stereo, got " + rate + "/" + channels);
                    Check(pcm.Length % channels == 0, "Interleaved PCM");
                    for (int i = 0; i < pcm.Length; i += channels)
                    {
                        float value = pcm[i]; Check(!float.IsNaN(value) && !float.IsInfinity(value) && Math.Abs(value) <= 1.1f, "Finite bounded PCM");
                        // Hysteresis: SBR/PS leave a tiny float noise floor around zero in the priming/tail.
                        if (value < -.02f) low = true; else if (low && value > .02f) { crossings++; low = false; }
                        energy += value * value; rightEnergy += pcm[i + 1] * pcm[i + 1];
                    }
                    samples += pcm.Length;
                }, token.Token);
            Check(title == "Generated tone", "ICY title / AAC byte separation");
            double seconds = samples / 88200.0, rms = Math.Sqrt(energy / (samples / 2.0));
            Check(seconds > 2.8 && seconds < 3.4, "Decoded duration: " + seconds);
            Check(Math.Sqrt(rightEnergy / (samples / 2.0)) > .05, "Right channel PCM");
            Check(rms > .05 && rms < .5, "Tone RMS: " + rms);
            Check(crossings / seconds > 400 && crossings / seconds < 470, "440 Hz tone pitch: " + (crossings / seconds).ToString("F1") + "/s");
            // Exercise the same worker session and publication path used by RadioPlayer.
            using (var session = new AacSession(path, true))
            {
                Check(session.Completion.Wait(15000) && !session.Failed, "AAC worker completion");
                Check(session.SampleRate == 44100 && session.Channels == 2 && session.Buffer.Count > 240000, "AAC worker PCM publication");
            }
            Console.WriteLine("PASS " + Path.GetFileName(path) + ": " + seconds.ToString("F3") + "s, stereo 44100 Hz, RMS " + rms.ToString("F3"));
        }
        Check(args.Length > 0, "Supply a generated 3s 44100 Hz stereo 440Hz ADTS fixture");
    }

    sealed class SmokeComplete : Exception { }
    static void Live(string url)
    {
        long frames = 0;
        double energy = 0;
        int sampleRate = 0, channelCount = 0;
        using (var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
        using (var handler = new HttpClientHandler { UseCookies = false })
        using (var client = new HttpClient(handler))
        using (var request = new HttpRequestMessage(HttpMethod.Get, url))
        {
            request.Headers.TryAddWithoutValidation("Icy-MetaData", "1");
            request.Headers.TryAddWithoutValidation("User-Agent", "MagistralaRadio-AacSmoke/1.0");
            using (var response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel.Token).GetAwaiter().GetResult())
            {
                response.EnsureSuccessStatusCode();
                int interval = 0;
                if (response.Headers.TryGetValues("icy-metaint", out var values))
                    foreach (string value in values) { Check(int.TryParse(value, out interval) && interval > 0, "Invalid icy-metaint"); break; }
                Console.WriteLine("LIVE content-type=" + response.Content.Headers.ContentType + ", icy-metaint=" + interval);
                using (var body = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                using (var audio = new IcyAudioStream(body, interval, _ => { }, cancel.Token, true))
                using (var decoder = AacDecoder.Create())
                {
                    try
                    {
                        decoder.Decode(audio, (pcm, rate, channels) =>
                        {
                            Check(rate >= 22050 && rate <= 48000 && channels == 2, "Expected full-rate stereo live PCM, got " + rate + "/" + channels);
                            Check(sampleRate == 0 || (sampleRate == rate && channelCount == channels), "Live format changed");
                            sampleRate = rate; channelCount = channels;
                            foreach (float value in pcm)
                            {
                                Check(!float.IsNaN(value) && !float.IsInfinity(value), "Finite live PCM");
                                energy += value * (double)value;
                            }
                            frames += pcm.Length / channels;
                            audio.ByteLimit = long.MaxValue;
                            if (frames >= rate * 5L) throw new SmokeComplete();
                        }, cancel.Token);
                    }
                    catch (SmokeComplete) { }
                }
            }
        }
        Check(sampleRate > 0 && frames >= sampleRate * 5L, "Live stream ended before five seconds of PCM");
        double rms = Math.Sqrt(energy / (frames * channelCount));
        Check(rms > 0, "Silent live PCM");
        Console.WriteLine("PASS LIVE frames=" + frames + " sample-rate=" + sampleRate + " channels=" + channelCount + " RMS=" + rms.ToString("F6") + " (memory only)");
    }
}
