// Little-endian binary writer/reader used by every network message.
// Readers are bounds-checked: malformed packets throw NetFormatException instead of corrupting state.
using System;
using System.Text;

namespace TFVR.Shared.Net
{
    public sealed class NetFormatException : Exception
    {
        public NetFormatException(string message) : base(message) { }
    }

    public sealed class NetWriter
    {
        private byte[] buffer;
        public int Length { get; private set; }

        public NetWriter(int capacity = 256) { buffer = new byte[Math.Max(16, capacity)]; }

        public byte[] Buffer => buffer;
        public void Clear() => Length = 0;

        public byte[] ToArray()
        {
            var result = new byte[Length];
            System.Buffer.BlockCopy(buffer, 0, result, 0, Length);
            return result;
        }

        public ArraySegment<byte> Segment => new ArraySegment<byte>(buffer, 0, Length);

        private void Ensure(int extra)
        {
            if (Length + extra <= buffer.Length) return;
            var size = buffer.Length * 2;
            while (size < Length + extra) size *= 2;
            Array.Resize(ref buffer, size);
        }

        public void WriteByte(byte v) { Ensure(1); buffer[Length++] = v; }
        public void WriteBool(bool v) => WriteByte(v ? (byte)1 : (byte)0);
        public void WriteSByte(sbyte v) => WriteByte(unchecked((byte)v));

        public void WriteUShort(ushort v)
        {
            Ensure(2);
            buffer[Length++] = (byte)v;
            buffer[Length++] = (byte)(v >> 8);
        }

        public void WriteShort(short v) => WriteUShort(unchecked((ushort)v));

        public void WriteUInt(uint v)
        {
            Ensure(4);
            buffer[Length++] = (byte)v;
            buffer[Length++] = (byte)(v >> 8);
            buffer[Length++] = (byte)(v >> 16);
            buffer[Length++] = (byte)(v >> 24);
        }

        public void WriteInt(int v) => WriteUInt(unchecked((uint)v));

        /// <summary>Overwrites 4 bytes at an earlier position (used to patch frame lengths).</summary>
        public void PatchUInt(int position, uint v)
        {
            if (position < 0 || position + 4 > Length) throw new ArgumentOutOfRangeException(nameof(position));
            buffer[position] = (byte)v;
            buffer[position + 1] = (byte)(v >> 8);
            buffer[position + 2] = (byte)(v >> 16);
            buffer[position + 3] = (byte)(v >> 24);
        }

        public void WriteULong(ulong v)
        {
            WriteUInt((uint)v);
            WriteUInt((uint)(v >> 32));
        }

        public void WriteLong(long v) => WriteULong(unchecked((ulong)v));
        public void WriteFloat(float v) => WriteInt(BitConverter.SingleToInt32Bits(v));

        public void WriteVec3(Vec3 v) { WriteFloat(v.x); WriteFloat(v.y); WriteFloat(v.z); }

        /// <summary>Position relative to an anchor, millimeter precision, +-32m range.</summary>
        public void WriteVec3Mm(Vec3 v)
        {
            WriteShort(ToMm(v.x));
            WriteShort(ToMm(v.y));
            WriteShort(ToMm(v.z));
        }

        private static short ToMm(float f)
        {
            var mm = Math.Round(f * 1000f);
            if (mm > short.MaxValue) mm = short.MaxValue;
            if (mm < short.MinValue) mm = short.MinValue;
            return (short)mm;
        }

        /// <summary>Velocity in cm/s, +-327 m/s range.</summary>
        public void WriteVec3Cm(Vec3 v)
        {
            WriteShort(ToCm(v.x));
            WriteShort(ToCm(v.y));
            WriteShort(ToCm(v.z));
        }

        private static short ToCm(float f)
        {
            var cm = Math.Round(f * 100f);
            if (cm > short.MaxValue) cm = short.MaxValue;
            if (cm < short.MinValue) cm = short.MinValue;
            return (short)cm;
        }

        /// <summary>"Smallest three" quaternion compression into 32 bits (2-bit index + 3x10-bit components).</summary>
        public void WriteQuat(Quat q)
        {
            q = q.Normalized;
            float ax = Math.Abs(q.x), ay = Math.Abs(q.y), az = Math.Abs(q.z), aw = Math.Abs(q.w);
            uint largest = 0; var max = ax;
            if (ay > max) { largest = 1; max = ay; }
            if (az > max) { largest = 2; max = az; }
            if (aw > max) { largest = 3; }
            float a, b, c, sign;
            switch (largest)
            {
                case 0: sign = q.x < 0 ? -1 : 1; a = q.y; b = q.z; c = q.w; break;
                case 1: sign = q.y < 0 ? -1 : 1; a = q.x; b = q.z; c = q.w; break;
                case 2: sign = q.z < 0 ? -1 : 1; a = q.x; b = q.y; c = q.w; break;
                default: sign = q.w < 0 ? -1 : 1; a = q.x; b = q.y; c = q.z; break;
            }
            const float range = 0.70710678f;
            uint Pack(float f) => (uint)MathUtil.Clamp((int)Math.Round((f * sign / range * 0.5f + 0.5f) * 1023f), 0, 1023);
            WriteUInt((largest << 30) | (Pack(a) << 20) | (Pack(b) << 10) | Pack(c));
        }

        public void WriteString(string s, int maxBytes = 4096)
        {
            if (string.IsNullOrEmpty(s)) { WriteUShort(0); return; }
            var bytes = Encoding.UTF8.GetBytes(s);
            var len = Math.Min(bytes.Length, Math.Min(maxBytes, ushort.MaxValue));
            WriteUShort((ushort)len);
            WriteBytes(bytes, 0, len);
        }

        public void WriteBytes(byte[] data, int offset, int count)
        {
            Ensure(count);
            System.Buffer.BlockCopy(data, offset, buffer, Length, count);
            Length += count;
        }

        public void WriteBlob(byte[] data)
        {
            WriteInt(data?.Length ?? 0);
            if (data != null) WriteBytes(data, 0, data.Length);
        }

        /// <summary>Null-terminated string (Source query protocol).</summary>
        public void WriteCString(string s)
        {
            if (!string.IsNullOrEmpty(s))
            {
                var bytes = Encoding.UTF8.GetBytes(s.Replace("\0", ""));
                WriteBytes(bytes, 0, bytes.Length);
            }
            WriteByte(0);
        }
    }

    public sealed class NetReader
    {
        private readonly byte[] data;
        private readonly int end;
        public int Position { get; private set; }

        public NetReader(byte[] data) : this(data, 0, data?.Length ?? 0) { }

        public NetReader(byte[] data, int offset, int count)
        {
            this.data = data ?? Array.Empty<byte>();
            Position = offset;
            end = offset + count;
            if (end > this.data.Length) throw new NetFormatException("Reader range exceeds buffer");
        }

        public int Remaining => end - Position;
        public bool AtEnd => Position >= end;

        /// <summary>A second reader over the unread bytes; reading it does not advance this one (peeking).</summary>
        public NetReader Fork() => new NetReader(data, Position, end - Position);

        private void Need(int n)
        {
            if (Position + n > end) throw new NetFormatException($"Packet truncated (need {n}, have {Remaining})");
        }

        public byte ReadByte() { Need(1); return data[Position++]; }
        public bool ReadBool() => ReadByte() != 0;
        public sbyte ReadSByte() => unchecked((sbyte)ReadByte());

        public ushort ReadUShort()
        {
            Need(2);
            var v = (ushort)(data[Position] | (data[Position + 1] << 8));
            Position += 2;
            return v;
        }

        public short ReadShort() => unchecked((short)ReadUShort());

        public uint ReadUInt()
        {
            Need(4);
            var v = (uint)(data[Position] | (data[Position + 1] << 8) | (data[Position + 2] << 16) | (data[Position + 3] << 24));
            Position += 4;
            return v;
        }

        public int ReadInt() => unchecked((int)ReadUInt());
        public ulong ReadULong() { var lo = ReadUInt(); var hi = ReadUInt(); return lo | ((ulong)hi << 32); }
        public long ReadLong() => unchecked((long)ReadULong());

        public float ReadFloat()
        {
            var f = BitConverter.Int32BitsToSingle(ReadInt());
            if (float.IsNaN(f) || float.IsInfinity(f)) throw new NetFormatException("Non-finite float");
            return f;
        }

        public Vec3 ReadVec3() => new Vec3(ReadFloat(), ReadFloat(), ReadFloat());
        public Vec3 ReadVec3Mm() => new Vec3(ReadShort() / 1000f, ReadShort() / 1000f, ReadShort() / 1000f);
        public Vec3 ReadVec3Cm() => new Vec3(ReadShort() / 100f, ReadShort() / 100f, ReadShort() / 100f);

        public Quat ReadQuat()
        {
            var packed = ReadUInt();
            const float range = 0.70710678f;
            float Unpack(uint v) => ((v & 1023) / 1023f - 0.5f) * 2f * range;
            var largest = packed >> 30;
            var a = Unpack(packed >> 20);
            var b = Unpack(packed >> 10);
            var c = Unpack(packed);
            var d = (float)Math.Sqrt(Math.Max(0f, 1f - a * a - b * b - c * c));
            switch (largest)
            {
                case 0: return new Quat(d, a, b, c);
                case 1: return new Quat(a, d, b, c);
                case 2: return new Quat(a, b, d, c);
                default: return new Quat(a, b, c, d);
            }
        }

        public string ReadString(int maxBytes = 65535)
        {
            var len = ReadUShort();
            if (len == 0) return string.Empty;
            if (len > maxBytes) throw new NetFormatException("String too long");
            Need(len);
            var s = Encoding.UTF8.GetString(data, Position, len);
            Position += len;
            return s;
        }

        public byte[] ReadBytes(int count)
        {
            if (count < 0) throw new NetFormatException("Negative length");
            Need(count);
            var result = new byte[count];
            System.Buffer.BlockCopy(data, Position, result, 0, count);
            Position += count;
            return result;
        }

        public byte[] ReadBlob(int maxBytes)
        {
            var len = ReadInt();
            if (len < 0 || len > maxBytes) throw new NetFormatException("Blob length invalid");
            return ReadBytes(len);
        }

        public string ReadCString()
        {
            var start = Position;
            while (Position < end && data[Position] != 0) Position++;
            if (Position >= end) throw new NetFormatException("Unterminated C string");
            var s = Encoding.UTF8.GetString(data, start, Position - start);
            Position++; // skip null
            return s;
        }
    }
}
