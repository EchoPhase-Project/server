// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.WebSockets.EventLog
{
    /// <summary>
    /// Event ids are UUIDv7: 48 bits of Unix milliseconds first, so the bytes
    /// sort in time order (as ScyllaDB's uuid type compares two version 7 ids).
    /// Within this process, ids of one millisecond also rise in the order they
    /// are made, so two events of one millisecond replay in the order they
    /// were sent.
    /// </summary>
    public static class EventIds
    {
        private static readonly Lock Gate = new();
        private static byte[] _last = new byte[16];

        public static Guid New(DateTimeOffset now)
        {
            byte[] id = Guid.CreateVersion7(now).ToByteArray(bigEndian: true);
            lock (Gate)
            {
                // The same millisecond and not after the last one: the last one
                // plus one, in its random bits. A clock that went back is
                // taken as it is: its ids keep their own time.
                if (id.AsSpan(0, 6).SequenceEqual(_last.AsSpan(0, 6)) && id.AsSpan().SequenceCompareTo(_last) <= 0)
                    id = Increment(_last);
                _last = id;
            }
            return new Guid(id, bigEndian: true);
        }

        // The low 62 bits (rand_b) plus one; the version and variant stay.
        private static byte[] Increment(byte[] last)
        {
            byte[] next = (byte[])last.Clone();
            for (int i = 15; i >= 9; i--)
                if (++next[i] != 0)
                    return next;
            next[8] = (byte)(0x80 | ((next[8] + 1) & 0x3F));
            return next;
        }

        private static readonly long MaxMs = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

        /// <summary>When the id was made; null if it is not a UUIDv7.</summary>
        public static DateTimeOffset? TimeOf(Guid id)
        {
            byte[] b = id.ToByteArray(bigEndian: true);
            if (b[6] >> 4 != 7)
                return null;
            long ms = 0;
            for (int i = 0; i < 6; i++)
                ms = (ms << 8) | b[i];
            // 48 bits reach past year 9999: such an id is made up, not ours.
            return ms > MaxMs ? null : DateTimeOffset.FromUnixTimeMilliseconds(ms);
        }

        /// <summary>The smallest UUIDv7 of <paramref name="time"/>'s millisecond: every id made from then on is after it.</summary>
        public static Guid Floor(DateTimeOffset time)
        {
            byte[] b = new byte[16];
            long ms = Math.Max(0, time.ToUnixTimeMilliseconds());
            for (int i = 5; i >= 0; i--, ms >>= 8)
                b[i] = (byte)ms;
            b[6] = 0x70;
            b[8] = 0x80;
            return new Guid(b, bigEndian: true);
        }
    }
}
