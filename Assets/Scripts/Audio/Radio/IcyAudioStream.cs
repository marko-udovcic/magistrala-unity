using System;
using System.IO;
using System.Text;
using System.Threading;

namespace Magistrala.Audio.Radio
{
    // HTTP framing/redirects/TLS are HttpClient's job. This strips ICY metadata before MPEG decoding.
    // A zero interval is an ordinary HTTP audio body. Legacy "ICY 200 OK" status lines aren't HTTP.
    public sealed class IcyAudioStream : Stream
    {
        readonly Stream input;
        readonly int interval;
        readonly CancellationToken token;
        readonly byte[] metadata = new byte[4080], one = new byte[1];
        readonly Action<string> title;
        readonly bool timed;
        int remaining;
        long position;
        // Bounds scanning of an invalid/incompatible stream before MPEG sync is established.
        public long ByteLimit { get; set; } = 1024 * 1024;
        public IcyAudioStream(Stream input, int interval, Action<string> title, CancellationToken token, bool timed = true)
        {
            if (interval < 0 || interval > 16 * 1024 * 1024) throw new InvalidDataException("Invalid ICY interval");
            this.input = input; this.interval = remaining = interval; this.title = title;
            this.token = token; this.timed = timed;
        }

        int Receive(byte[] buffer, int offset, int count)
        {
            token.ThrowIfCancellationRequested();
            if (!timed) return input.Read(buffer, offset, count);
            // HttpClient.Timeout stops applying after headers in ResponseHeadersRead mode.
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                return input.ReadAsync(buffer, offset, count, deadline.Token).GetAwaiter().GetResult();
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            if (offset < 0 || count < 0 || offset > buffer.Length - count) throw new ArgumentOutOfRangeException();
            if (count == 0) return 0;
            if (position >= ByteLimit) throw new InvalidDataException("No MPEG sync within input budget");
            count = (int)Math.Min(count, ByteLimit - position);
            if (interval == 0)
            {
                int n = Receive(buffer, offset, count); position += n; return n;
            }
            if (remaining == 0)
            {
                if (Receive(one, 0, 1) == 0) return 0;
                int length = one[0] * 16, got = 0;
                while (got < length)
                {
                    int n = Receive(metadata, got, length - got);
                    if (n == 0) throw new EndOfStreamException("Truncated ICY metadata");
                    got += n;
                }
                if (length > 0)
                {
                    string text;
                    try { text = new UTF8Encoding(false, true).GetString(metadata, 0, length); }
                    catch (DecoderFallbackException) { text = Encoding.GetEncoding(28591).GetString(metadata, 0, length); }
                    const string key = "StreamTitle='";
                    int start = text.IndexOf(key, StringComparison.OrdinalIgnoreCase);
                    if (start >= 0)
                    {
                        start += key.Length;
                        int end = text.IndexOf("';", start, StringComparison.Ordinal);
                        if (end >= start) title?.Invoke(Clean(text.Substring(start, end - start)));
                    }
                }
                remaining = interval;
            }
            int read = Receive(buffer, offset, Math.Min(count, remaining));
            remaining -= read;
            position += read;
            return read;
        }

        public static string Clean(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            value = value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim('\0', ' ');
            return value.Length > 160 ? value.Substring(0, 160) : value;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) input.Dispose(); base.Dispose(disposing); }
    }
}
