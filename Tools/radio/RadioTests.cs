using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Magistrala.Audio.Radio;

static class RadioTests
{
    static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    sealed class Fragmented : Stream
    {
        readonly MemoryStream stream;
        public Fragmented(byte[] bytes) { stream = new MemoryStream(bytes); }
        public override int Read(byte[] b, int o, int c) => stream.Read(b, o, Math.Min(c, 3));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => stream.Position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long n) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }

    static byte[] WithMetadata(byte[] audio, int interval, string title)
    {
        using (var output = new MemoryStream())
        {
            byte[] metadata = Encoding.UTF8.GetBytes("StreamTitle='" + title + "';");
            for (int at = 0; at < audio.Length;)
            {
                int n = Math.Min(interval, audio.Length - at);
                output.Write(audio, at, n); at += n;
                if (n < interval) break;
                int blocks = (metadata.Length + 15) / 16;
                output.WriteByte((byte)blocks); output.Write(metadata, 0, metadata.Length);
                for (int i = metadata.Length; i < blocks * 16; i++) output.WriteByte(0);
            }
            return output.ToArray();
        }
    }

    static void Metadata()
    {
        byte[] expected = new byte[10000];
        for (int i = 0; i < expected.Length; i++) expected[i] = (byte)(i % 251);
        string title = "";
        using (var icy = new IcyAudioStream(new Fragmented(WithMetadata(expected, 73, "Oliver – More")), 73, t => title = t, CancellationToken.None, false))
        using (var output = new MemoryStream())
        {
            icy.CopyTo(output); var actual = output.ToArray();
            Check(actual.Length == expected.Length && icy.Position == expected.Length, "ICY audio length/position");
            for (int i = 0; i < expected.Length; i++) Check(expected[i] == actual[i], "ICY metadata leaked into MPEG bytes");
            Check(title == "Oliver – More", "UTF-8 ICY title");
        }
        using (var icy = new IcyAudioStream(new Fragmented(new byte[] { 1, 2, 2, 0 }), 2, null, CancellationToken.None, false))
        {
            var buffer = new byte[20]; icy.Read(buffer, 0, buffer.Length);
            bool failed = false; try { icy.Read(buffer, 0, buffer.Length); } catch (EndOfStreamException) { failed = true; }
            Check(failed, "Truncated metadata must fail");
        }
        using (var icy = new IcyAudioStream(new MemoryStream(new byte[30]), 0, null, CancellationToken.None, false) { ByteLimit = 10 })
        {
            var b = new byte[30]; Check(icy.Read(b, 0, 30) == 10, "Startup input budget");
            bool failed = false; try { icy.Read(b, 0, 1); } catch (InvalidDataException) { failed = true; }
            Check(failed, "Invalid stream must not scan forever");
        }
        Console.WriteLine("PASS fragmented ICY, UTF-8, truncated metadata, scan budget");
    }

    static void Ring()
    {
        var ring = new PcmBuffer(256); const int total = 200000;
        var writer = Task.Run(() =>
        {
            var block = new float[71];
            for (int at = 0; at < total;)
            {
                int n = Math.Min(block.Length, total - at);
                for (int i = 0; i < n; i++) block[i] = at + i + 1;
                ring.Write(block, n, CancellationToken.None); at += n;
            }
        });
        var read = new float[43]; int received = 0;
        while (received < total)
        {
            ring.Read(read);
            foreach (float sample in read)
            {
                if (sample == 0) continue; // silence on underflow
                Check(sample == ++received, "PCM ordering across wraparound");
            }
        }
        Check(writer.Wait(1000), "Producer completion");
        ring.Read(read); foreach (float sample in read) Check(sample == 0, "Underflow silence");
        using (var cancel = new CancellationTokenSource())
        {
            var full = new PcmBuffer(2); full.Write(new float[2], 2, cancel.Token);
            var blocked = Task.Run(() => { try { full.Write(new float[2], 2, cancel.Token); } catch (OperationCanceledException) { return true; } return false; });
            cancel.Cancel(); Check(blocked.Wait(1000) && blocked.Result, "Full producer must cancel without a consumer");
        }
        Console.WriteLine("PASS PCM wraparound, concurrent ordering, silence, cancellation");
    }

    static long Decode(byte[] bytes, int interval)
    {
        using (var audio = new IcyAudioStream(new Fragmented(interval > 0 ? WithMetadata(bytes, interval, "Test") : bytes), interval, null, CancellationToken.None, false))
        using (var decoder = new NLayer.MpegFile(audio))
        {
            int rate = decoder.SampleRate, channels = decoder.Channels;
            Check(rate == 44100 && channels == 2, "Fixture format");
            audio.ByteLimit = long.MaxValue;
            var buffer = new float[2304]; long count = 0; double energy = 0;
            int n;
            while ((n = decoder.ReadSamples(buffer, 0, buffer.Length)) > 0)
            {
                count += n;
                for (int i = 0; i < n; i++) { Check(!float.IsNaN(buffer[i]) && !float.IsInfinity(buffer[i]), "Finite PCM"); energy += buffer[i] * buffer[i]; }
            }
            Check(count > rate * channels, "At least a second decoded");
            Check(Math.Sqrt(energy / count) > .01 && Math.Sqrt(energy / count) < .2, "Decoded sine amplitude");
            return count;
        }
    }

    static void Adts()
    {
        // Minimal synthetic ADTS envelope; native decode is covered separately by AacTests.
        byte[] frame = { 255, 241, 80, 128, 1, 31, 252, 0 };
        var reader = new AdtsReader(new Fragmented(frame));
        Check(reader.Next(CancellationToken.None).Length == 8 && reader.Rate == 44100 && reader.Channels == 2, "ADTS header/fragmentation");
        Check(reader.Next(CancellationToken.None) == null, "ADTS clean EOF");
        frame[6] |= 1;
        bool bad = false;
        try { new AdtsReader(new Fragmented(frame)).Next(CancellationToken.None); } catch (InvalidDataException) { bad = true; }
        Check(bad, "ADTS multiple blocks rejected");
        bad = false;
        try { new AdtsReader(new Fragmented(new byte[] {255, 241})).Next(CancellationToken.None); } catch (EndOfStreamException) { bad = true; }
        Check(bad, "Truncated ADTS rejected");
        using (var cancel = new CancellationTokenSource())
        {
            cancel.Cancel(); bad = false;
            try { reader.Next(cancel.Token); } catch (OperationCanceledException) { bad = true; }
            Check(bad, "ADTS cancellation");
        }
        Console.WriteLine("PASS ADTS fragmented framing, malformed/truncated input, cancellation");
    }

    static int Main(string[] args)
    {
        try
        {
            Metadata(); Ring(); Adts();
            if (args.Length > 0)
            {
                byte[] fixture = File.ReadAllBytes(args[0]); Decode(fixture, 0); Decode(fixture, 997);
                var repeated = new byte[fixture.Length * 3];
                for (int i = 0; i < 3; i++) Array.Copy(fixture, 0, repeated, i * fixture.Length, fixture.Length);
                Check(Decode(repeated, 997) > 44100 * 2 * 4, "Xing file header must not truncate a continuing radio stream");
                Console.WriteLine("PASS MPEG decoding from forward-only fragmented file and ICY streams");
                using (var session = new Mp3Session(args[0], true))
                {
                    Check(SpinWait.SpinUntil(() => session.Finished, 5000), "Session completion");
                    Check(!session.Failed && session.Buffer.Count > 0 && session.DecodedSamples > 88200, "Local worker decode and duration");
                }
                using (var session = new Mp3Session(args[0], true))
                { session.Dispose(); Check(session.Completion.Wait(3000), "Rapid stop must finish"); }
                string longFile = Path.GetTempFileName();
                try
                {
                    using (var file = File.Create(longFile))
                        for (int i = 0; i < 30; i++) file.Write(fixture, 0, fixture.Length);
                    using (var session = new Mp3Session(longFile, true))
                    {
                        Check(SpinWait.SpinUntil(() => session.Failed || (session.Buffer != null && session.Buffer.Count >= 44100 * 2 * 7), 5000), "Bounded session buffer fills");
                        Check(!session.Failed && !session.Finished, "Producer waits instead of growing the ring");
                        session.Dispose(); Check(session.Completion.Wait(3000), "Full session cancellation");
                    }
                }
                finally { File.Delete(longFile); }
                Console.WriteLine("PASS session decode, rapid cancellation, disposal");
            }
            else Console.WriteLine("SKIP decoder fixture (pass a 44.1 kHz stereo sine MP3 >1 second)");
            if (args.Length > 1)
            {
                string server = args[1].TrimEnd('/');
                using (var session = new Mp3Session(server + "/redirect", false))
                {
                    Check(SpinWait.SpinUntil(() => session.Failed || (session.Buffer != null && session.Buffer.Count > 88200 && session.Title.Length > 0), 10000), "HTTP buffering deadline");
                    Check(!session.Failed && session.Title == "Magistrala test – ICY", "HTTP redirect and ICY title");
                    session.Dispose(); Check(session.Completion.Wait(3000), "HTTP cancellation deadline");
                }
                foreach (string endpoint in new[] { "/404", "/aac", "/stall" })
                    using (var session = new Mp3Session(server + endpoint, false))
                    {
                        Check(session.Completion.Wait(14000) && session.Failed, "HTTP failure/timeout: " + endpoint);
                    }
                Console.WriteLine("PASS HTTP redirect, ICY, cancellation, 404, mislabeled non-ADTS AAC, stalled body timeout");
            }
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
