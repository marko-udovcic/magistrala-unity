using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Magistrala.Audio.Radio
{
    // Direct IUnknown vtables keep Media Foundation independent of an RCW/NAudio package.
    // Slots are from IMFAttributes, IMFSample, IMFMediaBuffer and IMFTransform (Windows SDK).
    // Every acquired COM reference is released on this same MTA worker.
    internal sealed class WindowsAacDecoder : AacDecoder
    {
        static readonly Guid Decoder = new Guid("32d186a7-218f-4c75-8876-dd77273a8999"), Transform = new Guid("bf94c121-5b05-4e6f-8000-ba598961414d");
        static readonly Guid Major = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        static readonly Guid Audio = new Guid("73647561-0000-0010-8000-00aa00389b71"), Aac = new Guid("00001610-0000-0010-8000-00aa00389b71"), Float = new Guid("00000003-0000-0010-8000-00aa00389b71");
        static readonly Guid Rate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), Channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), Payload = new Guid("bfbabe79-7434-4d1c-94f0-72a3b9e17188");
        const int NeedInput = unchecked((int)0xc00d6d72), StreamChange = unchecked((int)0xc00d6d61), NotAccepting = unchecked((int)0xc00d36b0), NoMoreTypes = unchecked((int)0xc00d36b9);
        IntPtr transform;
        bool com, mf;
        int rate, channels;
        long time;
        [StructLayout(LayoutKind.Sequential)] struct OutputInfo { public uint Flags, Size, Alignment; }
        [StructLayout(LayoutKind.Sequential)] struct OutputBuffer { public uint Stream; public IntPtr Sample; public uint Status; public IntPtr Events; }
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int NoArgs(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetGuid(IntPtr self, ref Guid key, ref Guid value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetGuid(IntPtr self, ref Guid key, out Guid value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetUInt(IntPtr self, ref Guid key, uint value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetUInt(IntPtr self, ref Guid key, out uint value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetType(IntPtr self, uint stream, IntPtr type, uint flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int AvailableType(IntPtr self, uint stream, uint index, out IntPtr type);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Message(IntPtr self, uint message, IntPtr parameter);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ProcessInput(IntPtr self, uint stream, IntPtr sample, uint flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ProcessOutput(IntPtr self, uint flags, uint count, ref OutputBuffer output, out uint status);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetInfo(IntPtr self, uint stream, out OutputInfo info);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PointerArg(IntPtr self, IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PointerOut(IntPtr self, out IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int LongArg(IntPtr self, long value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int UIntArg(IntPtr self, uint value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int UIntOut(IntPtr self, out uint value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int LockBuffer(IntPtr self, out IntPtr data, out uint max, out uint current);
        [DllImport("ole32.dll")] static extern int CoInitializeEx(IntPtr reserved, uint flags);
        [DllImport("ole32.dll")] static extern void CoUninitialize();
        [DllImport("ole32.dll")] static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context, ref Guid iid, out IntPtr instance);
        [DllImport("mfplat.dll")] static extern int MFStartup(uint version, uint flags);
        [DllImport("mfplat.dll")] static extern int MFShutdown();
        [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IntPtr type);
        [DllImport("mfplat.dll")] static extern int MFCreateSample(out IntPtr sample);
        [DllImport("mfplat.dll")] static extern int MFCreateMemoryBuffer(uint size, out IntPtr buffer);
        static T Method<T>(IntPtr obj, int slot) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size));
        static void Release(ref IntPtr obj) { if (obj != IntPtr.Zero) { Marshal.Release(obj); obj = IntPtr.Zero; } }
        static void Set(IntPtr obj, Guid key, Guid value) => Check(Method<SetGuid>(obj, 24)(obj, ref key, ref value));
        static void Set(IntPtr obj, Guid key, uint value) => Check(Method<SetUInt>(obj, 21)(obj, ref key, value));
        static uint Get(IntPtr obj, Guid key) { Check(Method<GetUInt>(obj, 7)(obj, ref key, out uint value)); return value; }
        void Initialize(AdtsReader reader)
        {
            int hr = CoInitializeEx(IntPtr.Zero, 0); if (hr < 0) Marshal.ThrowExceptionForHR(hr); com = true;
            CheckAvailable(MFStartup(0x20070, 0)); mf = true;
            Guid clsid = Decoder, iid = Transform;
            CheckAvailable(CoCreateInstance(ref clsid, IntPtr.Zero, 1, ref iid, out transform));
            IntPtr type = IntPtr.Zero;
            try
            {
                Check(MFCreateMediaType(out type)); Set(type, Major, Audio); Set(type, Subtype, Aac);
                Set(type, Rate, (uint)reader.Rate); Set(type, Channels, (uint)reader.Channels); Set(type, Payload, 1);
                Check(Method<SetType>(transform, 15)(transform, 0, type, 0));
            }
            finally { Release(ref type); }
            Negotiate();
            Check(Method<Message>(transform, 23)(transform, 0x10000000, IntPtr.Zero)); // BEGIN_STREAMING
            Check(Method<Message>(transform, 23)(transform, 0x10000003, IntPtr.Zero)); // START_OF_STREAM
        }
        void Negotiate()
        {
            IntPtr best = IntPtr.Zero;
            int bestScore = -1;
            try
            {
                for (uint i = 0; i < 128; i++)
                {
                    int hr = Method<AvailableType>(transform, 14)(transform, 0, i, out IntPtr type);
                    if (hr == NoMoreTypes) break;
                    Check(hr);
                    try
                    {
                        Guid key = Subtype; Check(Method<GetGuid>(type, 10)(type, ref key, out Guid subtype));
                        if (subtype != Float) continue;
                        int r = checked((int)Get(type, Rate)), c = checked((int)Get(type, Channels));
                        if (r < 8000 || r > 96000 || c < 1 || c > 2) continue;
                        // Expanded SBR rate and PS stereo win over the AAC-LC core format.
                        int score = r * 4 + c;
                        if (score > bestScore) { Release(ref best); best = type; type = IntPtr.Zero; bestScore = score; }
                    }
                    finally { Release(ref type); }
                }
                if (best == IntPtr.Zero) throw new InvalidDataException("No float AAC output");
                Check(Method<SetType>(transform, 16)(transform, 0, best, 0));
                rate = checked((int)Get(best, Rate)); channels = checked((int)Get(best, Channels));
            }
            finally { Release(ref best); }
        }
        static IntPtr Sample(byte[] bytes, uint capacity)
        {
            IntPtr sample = IntPtr.Zero, buffer = IntPtr.Zero;
            try
            {
                Check(MFCreateSample(out sample)); Check(MFCreateMemoryBuffer(capacity, out buffer));
                if (bytes != null)
                {
                    Check(Method<LockBuffer>(buffer, 3)(buffer, out IntPtr data, out _, out _));
                    try { Marshal.Copy(bytes, 0, data, bytes.Length); }
                    finally { Check(Method<NoArgs>(buffer, 4)(buffer)); }
                    Check(Method<UIntArg>(buffer, 6)(buffer, (uint)bytes.Length));
                }
                Check(Method<PointerArg>(sample, 42)(sample, buffer));
                var result = sample; sample = IntPtr.Zero; return result;
            }
            finally { Release(ref buffer); Release(ref sample); }
        }
        public override void Decode(Stream input, Action<float[], int, int> output, CancellationToken token)
        {
            var reader = new AdtsReader(input);
            byte[] frame = reader.Next(token); if (frame == null) return;
            Initialize(reader);
            do
            {
                token.ThrowIfCancellationRequested();
                IntPtr sample = Sample(frame, (uint)frame.Length);
                try
                {
                    long duration = 1024L * 10000000 / reader.Rate;
                    Check(Method<LongArg>(sample, 36)(sample, time)); Check(Method<LongArg>(sample, 38)(sample, duration));
                    int hr = Method<ProcessInput>(transform, 24)(transform, 0, sample, 0);
                    if (hr == NotAccepting) { Drain(output, token); hr = Method<ProcessInput>(transform, 24)(transform, 0, sample, 0); }
                    Check(hr); time += duration;
                }
                finally { Release(ref sample); }
                Drain(output, token);
            } while ((frame = reader.Next(token)) != null);
            Check(Method<Message>(transform, 23)(transform, 0x10000002, IntPtr.Zero)); // END_OF_STREAM
            Check(Method<Message>(transform, 23)(transform, 1, IntPtr.Zero)); // COMMAND_DRAIN
            Drain(output, token);
        }
        void Drain(Action<float[], int, int> output, CancellationToken token)
        {
            int changes = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                Check(Method<GetInfo>(transform, 7)(transform, 0, out OutputInfo info));
                if (info.Size > 1024 * 1024) throw new InvalidDataException("AAC output capacity");
                // Decoder normally takes a caller-provided sample. Also handle PROVIDES_SAMPLES.
                IntPtr allocated = (info.Flags & 0x100) != 0 ? IntPtr.Zero : Sample(null, Math.Max(info.Size, 65536u));
                var result = new OutputBuffer { Sample = allocated };
                try
                {
                    int hr = Method<ProcessOutput>(transform, 25)(transform, 0, 1, ref result, out _);
                    if (hr == NeedInput) return;
                    if (hr == StreamChange) { if (++changes > 4) throw new InvalidDataException("Repeated AAC format change"); Negotiate(); continue; }
                    Check(hr);
                    if (result.Sample == IntPtr.Zero) throw new InvalidDataException("Missing AAC output sample");
                    IntPtr buffer = IntPtr.Zero;
                    try
                    {
                        Check(Method<PointerOut>(result.Sample, 41)(result.Sample, out buffer));
                        Check(Method<LockBuffer>(buffer, 3)(buffer, out IntPtr data, out _, out uint length));
                        try
                        {
                            if (length > 1024 * 1024 || length % (channels * 4) != 0) throw new InvalidDataException("AAC PCM size");
                            if (length == 0) return;
                            if (length > 0) { var pcm = new float[length / 4]; Marshal.Copy(data, pcm, 0, pcm.Length); output(pcm, rate, channels); }
                        }
                        finally { Check(Method<NoArgs>(buffer, 4)(buffer)); }
                    }
                    finally { Release(ref buffer); }
                }
                finally
                {
                    Release(ref result.Events);
                    if (result.Sample != allocated) Release(ref result.Sample);
                    Release(ref allocated);
                }
            }
        }
        public override void Dispose()
        {
            Release(ref transform);
            if (mf) { MFShutdown(); mf = false; }
            if (com) { CoUninitialize(); com = false; }
        }
    }
}
