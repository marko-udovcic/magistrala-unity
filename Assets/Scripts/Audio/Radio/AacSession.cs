using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Magistrala.Audio.Radio
{
    public sealed class AacSession : RadioSession
    {
        public AacSession(string location, bool local) : base(location, local) { }
    }

    // Streaming codecs share the session's cancellation, publication and failure policy.
    internal abstract class AacDecoder : IDisposable
    {
        public static AacDecoder Create()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return new AppleAacDecoder();
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return new WindowsAacDecoder();
            throw new PlatformNotSupportedException(); // caught by RadioSession, never logged
        }
        public abstract void Decode(Stream input, Action<float[], int, int> output, CancellationToken token);
        public abstract void Dispose();
        internal static void CheckAvailable(int status, string operation = "AAC component initialization")
        {
            if (status != 0) throw new PlatformNotSupportedException(operation + ": OS AAC component unavailable, status " + status);
        }
        internal static void Check(int status) { if (status != 0) throw new InvalidDataException("Native AAC status: " + status); }
    }

    // Restore the bytes consumed by codec detection without seeking an ICY/network stream.
    internal sealed class PrefixStream : Stream
    {
        readonly byte[] prefix;
        readonly int length;
        readonly Stream input;
        int at;
        long position;
        public PrefixStream(byte[] prefix, int length, Stream input) { this.prefix = prefix; this.length = length; this.input = input; }
        public override int Read(byte[] b, int offset, int count)
        {
            int n;
            if (at >= length) n = input.Read(b, offset, count);
            else { n = Math.Min(count, length - at); Array.Copy(prefix, at, b, offset, n); at += n; }
            position += n; return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long n, SeekOrigin o) => throw new NotSupportedException();
        public override void SetLength(long n) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int n) => throw new NotSupportedException();
    }

    internal sealed class AdtsReader
    {
        readonly Stream input;
        internal int Rate, Channels;
        internal AdtsReader(Stream input) { this.input = input; }
        static readonly int[] Rates = { 96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350 };
        static bool ValidHeader(byte[] h)
        {
            int size = ((h[3] & 3) << 11) | (h[4] << 3) | (h[5] >> 5);
            return h[0] == 255 && (h[1] & 246) == 240 && ((h[2] >> 2) & 15) < Rates.Length && (h[6] & 3) == 0
                && ((((h[2] & 1) << 2) | (h[3] >> 6)) is int c && c >= 1 && c <= 2) && size >= ((h[1] & 1) == 0 ? 9 : 7);
        }
        internal byte[] Next(CancellationToken token)
        {
            var header = new byte[7];
            int n = 0;
            while (n < 7)
            {
                token.ThrowIfCancellationRequested();
                int got = input.Read(header, n, 7 - n);
                if (got == 0) { if (n == 0) return null; throw new EndOfStreamException("ADTS header"); }
                n += got;
            }
            // Streams may start mid-frame (e.g. Otvoreni): slide byte by byte to the next valid header.
            int skipped = 0;
            while (!ValidHeader(header))
            {
                token.ThrowIfCancellationRequested();
                if (++skipped > 65536) throw new InvalidDataException("Expected single-block ADTS AAC");
                Array.Copy(header, 1, header, 0, 6);
                int b = input.ReadByte();
                if (b < 0) { if (Rate == 0) throw new InvalidDataException("No ADTS sync (multi-block or not AAC)"); return null; }
                header[6] = (byte)b;
            }
            int index = (header[2] >> 2) & 15;
            int channels = ((header[2] & 1) << 2) | (header[3] >> 6);
            int rate = Rates[index];
            if (channels < 1 || channels > 2 || (Rate != 0 && (Rate != rate || Channels != channels)))
                throw new InvalidDataException("Unsupported/changed ADTS format");
            Rate = rate; Channels = channels;
            int size = ((header[3] & 3) << 11) | (header[4] << 3) | (header[5] >> 5);
            if (size < ((header[1] & 1) == 0 ? 9 : 7)) throw new InvalidDataException("ADTS length");
            var frame = new byte[size]; Array.Copy(header, frame, 7);
            while (n < size)
            {
                token.ThrowIfCancellationRequested();
                int got = input.Read(frame, n, size - n);
                if (got == 0) throw new EndOfStreamException("ADTS frame");
                n += got;
            }
            return frame;
        }
    }
}
