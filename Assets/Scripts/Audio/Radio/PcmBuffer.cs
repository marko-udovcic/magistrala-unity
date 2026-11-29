using System;
using System.Threading;

namespace Magistrala.Audio.Radio
{
    // One producer (decoder) and one consumer (Unity's audio thread). No locks or waits in Read.
    public sealed class PcmBuffer
    {
        readonly float[] samples;
        long written, read;
        int underruns;
        public PcmBuffer(int capacity) { samples = new float[capacity]; }
        public int Count => (int)(Volatile.Read(ref written) - Volatile.Read(ref read));
        public int Underruns => Volatile.Read(ref underruns);

        public void Write(float[] source, int count, CancellationToken token)
        {
            int offset = 0;
            while (offset < count)
            {
                token.ThrowIfCancellationRequested();
                long w = written;
                int n = Math.Min(count - offset, samples.Length - (int)(w - Volatile.Read(ref read)));
                if (n == 0) { token.WaitHandle.WaitOne(10); continue; }
                int at = (int)(w % samples.Length), first = Math.Min(n, samples.Length - at);
                Array.Copy(source, offset, samples, at, first);
                if (first < n) Array.Copy(source, offset + first, samples, 0, n - first);
                Volatile.Write(ref written, w + n);
                offset += n;
            }
        }

        public void Read(float[] destination)
        {
            long r = read;
            int n = Math.Min(destination.Length, (int)(Volatile.Read(ref written) - r));
            int at = (int)(r % samples.Length), first = Math.Min(n, samples.Length - at);
            Array.Copy(samples, at, destination, 0, first);
            if (first < n) Array.Copy(samples, 0, destination, first, n - first);
            Volatile.Write(ref read, r + n);
            if (n < destination.Length)
            {
                Array.Clear(destination, n, destination.Length - n);
                Interlocked.Increment(ref underruns);
            }
        }
    }
}
