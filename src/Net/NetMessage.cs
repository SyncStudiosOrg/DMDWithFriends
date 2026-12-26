using System;

namespace DMDWithFriends.Net
{
    public enum NetMessageType : byte
    {
        Unknown = 0x00,

        Ping = 0x01,
        Pong = 0x02,

        SessionInfo = 0x11,

        RosterRequest = 0x1F,

        PlayerState = 0x22,

        PlayerAction = 0x24,

        PlayerHealth = 0x25,

        PlayerXp = 0x26,

        BoonGained = 0x27,
        PlayerLoadout = 0x30,
        PickupSpawn = 0x31,
        PickupClaim = 0x32,
        PickupAward = 0x33,
        PickupRemove = 0x34,
        PickupReceipt = 0x35,
        ItemDropRequest = 0x36,
        PickupEffect = 0x37,
        LoadoutRequest = 0x38,

        PlayerStatus = 0x28,

        PlayerRevived = 0x29,

        RunStart = 0x12,

        MonsterSpawn = 0x13,
        MonsterDespawn = 0x14,

        MonsterDeath = 0x1B,

        MonsterTeam = 0x1C,

        RunTime = 0x1D,

        BossGather = 0x1E,

        MonsterPositions = 0x23,

        RunReady = 0x15,

        RunGo = 0x16,

        MonsterDamage = 0x17,

        PlayerDamage = 0x18,

        PlayerDeath = 0x19,

        RunEnd = 0x1A,
    }

    public sealed class NetWriter
    {
        private byte[] _buffer;
        private int _length;

        public NetWriter(NetMessageType type, int capacity = 64)
        {
            _buffer = new byte[Math.Max(capacity, 1)];
            _length = 0;
            WriteByte((byte)type);
        }

        public int Length => _length;

        public byte[] RawBuffer => _buffer;

        public void Reset(NetMessageType type)
        {
            _length = 0;
            WriteByte((byte)type);
        }

        private void Ensure(int extra)
        {
            if (_length + extra <= _buffer.Length) return;
            int size = _buffer.Length;
            while (size < _length + extra) size *= 2;
            Array.Resize(ref _buffer, size);
        }

        public void WriteByte(byte v)
        {
            Ensure(1);
            _buffer[_length++] = v;
        }

        public void WriteUShort(ushort v)
        {
            Ensure(2);
            _buffer[_length++] = (byte)(v & 0xFF);
            _buffer[_length++] = (byte)(v >> 8);
        }

        public void WriteShort(short v) => WriteUShort(unchecked((ushort)v));

        public void WriteUInt(uint v)
        {
            Ensure(4);
            _buffer[_length++] = (byte)(v & 0xFF);
            _buffer[_length++] = (byte)((v >> 8) & 0xFF);
            _buffer[_length++] = (byte)((v >> 16) & 0xFF);
            _buffer[_length++] = (byte)((v >> 24) & 0xFF);
        }

        public void WriteInt(int v) => WriteUInt(unchecked((uint)v));

        public void WriteLong(long v)
        {
            WriteUInt(unchecked((uint)(v & 0xFFFFFFFF)));
            WriteUInt(unchecked((uint)((v >> 32) & 0xFFFFFFFF)));
        }

        public void WriteFloat(float v) => WriteUInt(BitConverter.ToUInt32(BitConverter.GetBytes(v), 0));

        public void WriteString(string v)
        {
            if (string.IsNullOrEmpty(v))
            {
                WriteByte(0);
                return;
            }

            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(v);
            if (utf8.Length > 255) throw new ArgumentException("String too long for WriteString", nameof(v));

            WriteByte((byte)utf8.Length);
            WriteBytes(utf8);
        }

        public void WriteBytes(byte[] data)
        {
            if (data == null || data.Length == 0) return;
            Ensure(data.Length);
            Buffer.BlockCopy(data, 0, _buffer, _length, data.Length);
            _length += data.Length;
        }

        public byte[] ToArray()
        {
            var result = new byte[_length];
            Buffer.BlockCopy(_buffer, 0, result, 0, _length);
            return result;
        }
    }

    public sealed class NetReader
    {
        private readonly byte[] _buffer;
        private int _pos;

        public NetReader(byte[] buffer)
        {
            _buffer = buffer ?? Array.Empty<byte>();
            _pos = 0;
            Ok = _buffer.Length > 0;
            Type = Ok ? (NetMessageType)ReadByte() : NetMessageType.Unknown;
        }

        public NetMessageType Type { get; }
        public bool Ok { get; private set; }
        public int Remaining => _buffer.Length - _pos;

        private bool Need(int n)
        {
            if (_pos + n > _buffer.Length)
            {
                Ok = false;
                return false;
            }
            return true;
        }

        public byte ReadByte() => Need(1) ? _buffer[_pos++] : (byte)0;

        public ushort ReadUShort()
        {
            if (!Need(2)) return 0;
            ushort v = (ushort)(_buffer[_pos] | (_buffer[_pos + 1] << 8));
            _pos += 2;
            return v;
        }

        public short ReadShort() => unchecked((short)ReadUShort());

        public uint ReadUInt()
        {
            if (!Need(4)) return 0;
            uint v = (uint)(_buffer[_pos]
                            | (_buffer[_pos + 1] << 8)
                            | (_buffer[_pos + 2] << 16)
                            | (_buffer[_pos + 3] << 24));
            _pos += 4;
            return v;
        }

        public int ReadInt() => unchecked((int)ReadUInt());

        public long ReadLong()
        {
            uint lo = ReadUInt();
            uint hi = ReadUInt();
            return unchecked((long)(((ulong)hi << 32) | lo));
        }

        public float ReadFloat() => BitConverter.ToSingle(BitConverter.GetBytes(ReadUInt()), 0);

        public string ReadString()
        {
            int len = ReadByte();
            if (len == 0 || !Need(len)) return string.Empty;

            string v = System.Text.Encoding.UTF8.GetString(_buffer, _pos, len);
            _pos += len;
            return v;
        }

        public byte[] ReadRemaining()
        {
            int n = Remaining;
            if (n <= 0) return Array.Empty<byte>();
            var result = new byte[n];
            Buffer.BlockCopy(_buffer, _pos, result, 0, n);
            _pos += n;
            return result;
        }
    }
}
