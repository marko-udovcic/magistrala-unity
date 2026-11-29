using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Magistrala.Audio.Radio
{
    // AudioFileStream parses ADTS and discovers SBR/PS. AudioConverter receives its raw packets.
    // All native calls and callbacks are synchronous on the session worker; callbacks never throw.
    internal sealed class AppleAacDecoder : AacDecoder
    {
        const string Lib = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";
        const uint DataFormat = 0x64666d74, FormatList = 0x666c7374, Cookie = 0x6d676963;
        const int NoInput = -12345;
        [StructLayout(LayoutKind.Sequential)] struct Format
        {
            public double Rate;
            public uint Id, Flags, BytesPerPacket, FramesPerPacket, BytesPerFrame, Channels, Bits, Reserved;
        }
        [StructLayout(LayoutKind.Sequential)] struct Packet { public long Offset; public uint Frames, Size; }
        // One interleaved AudioBuffer in an AudioBufferList. Pointer is naturally aligned on x64/arm64.
        [StructLayout(LayoutKind.Sequential)] struct Buffers { public uint Count, Padding, Channels, Size; public IntPtr Data; }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void PropertyProc(IntPtr user, IntPtr parser, uint property, ref uint flags);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void PacketsProc(IntPtr user, uint bytes, uint count, IntPtr data, IntPtr descriptions);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int InputProc(IntPtr converter, ref uint count, ref Buffers buffers, IntPtr descriptions, IntPtr user);
        static readonly PropertyProc propertyProc = Property;
        static readonly PacketsProc packetsProc = Packets;
        static readonly InputProc inputProc = Input;
        readonly Queue<byte[]> packets = new Queue<byte[]>();
        IntPtr parser, converter, inputData, description;
        GCHandle self;
        Exception callbackError;
        Format source, destination;
        bool eof;
        [DllImport(Lib)] static extern int AudioFileStreamOpen(IntPtr user, PropertyProc property, PacketsProc packets, uint hint, out IntPtr parser);
        [DllImport(Lib)] static extern int AudioFileStreamParseBytes(IntPtr parser, uint size, byte[] bytes, uint flags);
        [DllImport(Lib)] static extern int AudioFileStreamGetPropertyInfo(IntPtr parser, uint id, out uint size, out uint writable);
        [DllImport(Lib)] static extern int AudioFileStreamGetProperty(IntPtr parser, uint id, ref uint size, IntPtr data);
        [DllImport(Lib)] static extern int AudioFileStreamClose(IntPtr parser);
        [DllImport(Lib)] static extern int AudioConverterNew(ref Format input, ref Format output, out IntPtr converter);
        [DllImport(Lib)] static extern int AudioConverterSetProperty(IntPtr converter, uint id, uint size, IntPtr data);
        [DllImport(Lib)] static extern int AudioConverterFillComplexBuffer(IntPtr converter, InputProc input, IntPtr user, ref uint count, ref Buffers output, IntPtr descriptions);
        [DllImport(Lib)] static extern int AudioConverterDispose(IntPtr converter);

        static AppleAacDecoder Owner(IntPtr user) => (AppleAacDecoder)GCHandle.FromIntPtr(user).Target;
#if UNITY_5_3_OR_NEWER
        [AOT.MonoPInvokeCallback(typeof(PropertyProc))]
#endif
        static void Property(IntPtr user, IntPtr parser, uint id, ref uint flags) { }
#if UNITY_5_3_OR_NEWER
        [AOT.MonoPInvokeCallback(typeof(PacketsProc))]
#endif
        static void Packets(IntPtr user, uint bytes, uint count, IntPtr data, IntPtr descriptions)
        {
            var owner = Owner(user);
            try
            {
                if (descriptions == IntPtr.Zero || count > 8192) throw new InvalidDataException("AAC packet descriptions");
                for (int i = 0; i < count; i++)
                {
                    var p = Marshal.PtrToStructure<Packet>(IntPtr.Add(descriptions, i * 16));
                    if (p.Offset < 0 || p.Size > bytes || p.Offset > bytes - p.Size) throw new InvalidDataException("AAC packet bounds");
                    var packet = new byte[p.Size]; Marshal.Copy(IntPtr.Add(data, checked((int)p.Offset)), packet, 0, packet.Length);
                    owner.packets.Enqueue(packet);
                }
            }
            catch (Exception ex) { owner.callbackError = ex; }
        }
#if UNITY_5_3_OR_NEWER
        [AOT.MonoPInvokeCallback(typeof(InputProc))]
#endif
        static int Input(IntPtr converter, ref uint count, ref Buffers buffers, IntPtr descriptions, IntPtr user)
        {
            var owner = Owner(user);
            try
            {
                if (owner.packets.Count == 0) { count = 0; return owner.eof ? 0 : NoInput; }
                var packet = owner.packets.Dequeue();
                if (owner.inputData != IntPtr.Zero) Marshal.FreeHGlobal(owner.inputData);
                owner.inputData = Marshal.AllocHGlobal(packet.Length); Marshal.Copy(packet, 0, owner.inputData, packet.Length);
                buffers = new Buffers { Count = 1, Channels = owner.source.Channels, Size = (uint)packet.Length, Data = owner.inputData };
                count = 1;
                Marshal.StructureToPtr(new Packet { Size = (uint)packet.Length }, owner.description, false);
                if (descriptions != IntPtr.Zero) Marshal.WriteIntPtr(descriptions, owner.description);
                return 0;
            }
            catch (Exception ex) { owner.callbackError = ex; count = 0; return NoInput; }
        }
        byte[] GetProperty(uint id)
        {
            Check(AudioFileStreamGetPropertyInfo(parser, id, out uint size, out _));
            if (size > 1024 * 1024) throw new InvalidDataException("AAC property size");
            IntPtr memory = Marshal.AllocHGlobal((int)size);
            try { Check(AudioFileStreamGetProperty(parser, id, ref size, memory)); var b = new byte[size]; Marshal.Copy(memory, b, 0, b.Length); return b; }
            finally { Marshal.FreeHGlobal(memory); }
        }
        void Initialize()
        {
            byte[] data = GetProperty(DataFormat);
            var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { source = Marshal.PtrToStructure<Format>(pin.AddrOfPinnedObject()); } finally { pin.Free(); }
            // FormatList includes the expanded HE-AAC / HE-AAC v2 destination descriptions.
            // Prefer highest rate, then stereo, instead of trusting the LC core in the ADTS header.
            data = GetProperty(FormatList);
            pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                for (int at = 0; at + 48 <= data.Length; at += 48)
                {
                    var f = Marshal.PtrToStructure<Format>(IntPtr.Add(pin.AddrOfPinnedObject(), at));
                    if (f.Rate > source.Rate || (f.Rate == source.Rate && f.Channels > source.Channels)) source = f;
                }
            }
            finally { pin.Free(); }
            destination = new Format { Rate = source.Rate, Id = 0x6c70636d, Flags = 1 | 8, BytesPerPacket = source.Channels * 4,
                FramesPerPacket = 1, BytesPerFrame = source.Channels * 4, Channels = source.Channels, Bits = 32 };
            CheckAvailable(AudioConverterNew(ref source, ref destination, out converter), "AudioConverterNew");
            // Some ADTS parsers have no magic cookie. Apply it when present.
            if (AudioFileStreamGetPropertyInfo(parser, Cookie, out uint size, out _) == 0 && size > 0)
            {
                data = GetProperty(Cookie); pin = GCHandle.Alloc(data, GCHandleType.Pinned);
                try { Check(AudioConverterSetProperty(converter, 0x646d6763, (uint)data.Length, pin.AddrOfPinnedObject())); } finally { pin.Free(); }
            }
        }
        public override void Decode(Stream input, Action<float[], int, int> output, CancellationToken token)
        {
            self = GCHandle.Alloc(this); description = Marshal.AllocHGlobal(16);
            CheckAvailable(AudioFileStreamOpen(GCHandle.ToIntPtr(self), propertyProc, packetsProc, 0x61647473, out parser), "AudioFileStreamOpen");
            var reader = new AdtsReader(input);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                byte[] frame = reader.Next(token); eof = frame == null;
                if (!eof)
                {
                    int status = AudioFileStreamParseBytes(parser, (uint)frame.Length, frame, 0);
                    // Audio component discovery can be unavailable (e.g. a restricted process).
                    if (status == -9405) CheckAvailable(status, "AudioFileStreamParseBytes");
                    Check(status);
                }
                if (callbackError != null) throw callbackError;
                if (converter == IntPtr.Zero && packets.Count > 0) Initialize();
                if (converter != IntPtr.Zero) Drain(output, token);
                if (eof) break;
            }
        }
        void Drain(Action<float[], int, int> output, CancellationToken token)
        {
            int capacity = checked(4096 * (int)destination.Channels);
            var block = new float[capacity]; var pin = GCHandle.Alloc(block, GCHandleType.Pinned);
            try
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    uint frames = 4096;
                    var buffers = new Buffers { Count = 1, Channels = destination.Channels, Size = (uint)capacity * 4, Data = pin.AddrOfPinnedObject() };
                    int status = AudioConverterFillComplexBuffer(converter, inputProc, GCHandle.ToIntPtr(self), ref frames, ref buffers, IntPtr.Zero);
                    if (callbackError != null) throw callbackError;
                    if (status != NoInput) Check(status);
                    if (frames > 4096) throw new InvalidDataException("AAC output length");
                    if (frames > 0)
                    {
                        var pcm = new float[frames * destination.Channels]; Array.Copy(block, pcm, pcm.Length);
                        output(pcm, checked((int)destination.Rate), (int)destination.Channels);
                    }
                    if (status == NoInput || frames == 0) break;
                }
            }
            finally { pin.Free(); }
        }
        public override void Dispose()
        {
            if (converter != IntPtr.Zero) { AudioConverterDispose(converter); converter = IntPtr.Zero; }
            if (parser != IntPtr.Zero) { AudioFileStreamClose(parser); parser = IntPtr.Zero; }
            if (inputData != IntPtr.Zero) { Marshal.FreeHGlobal(inputData); inputData = IntPtr.Zero; }
            if (description != IntPtr.Zero) { Marshal.FreeHGlobal(description); description = IntPtr.Zero; }
            if (self.IsAllocated) self.Free();
        }
    }
}
