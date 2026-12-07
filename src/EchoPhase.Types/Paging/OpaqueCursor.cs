// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace EchoPhase.Types.Paging
{
    /// <summary>
    /// The one form of a list's cursor: where a page ended, as a few values
    /// (the sort keys of its last item), joined and base64url-encoded. Opaque
    /// to clients: they send back the nextCursor they got. A cursor a list did
    /// not give does not decode; the list refuses it (400).
    /// </summary>
    public static class OpaqueCursor
    {
        private const char Separator = '|';

        /// <summary>The message of the 400 for a cursor a list did not give.</summary>
        public const string NotGiven = "The cursor is not one this list gave.";

        public static string Encode(params string[] parts)
            => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(string.Join(Separator, parts)));

        /// <summary>The cursor's values, or null when it is not one with <paramref name="count"/> of them.</summary>
        public static string[]? Decode(string? cursor, int count)
        {
            if (string.IsNullOrEmpty(cursor))
                return null;
            try
            {
                string[] parts = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor)).Split(Separator);
                return parts.Length == count ? parts : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        /// <summary>A time as a cursor value (UTC ticks).</summary>
        public static string Time(DateTime time) => time.Ticks.ToString(CultureInfo.InvariantCulture);

        /// <summary>A cursor value read as a time; null when it is not one.</summary>
        public static DateTime? Time(string value)
            => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long ticks)
               && ticks <= DateTime.MaxValue.Ticks
                ? new DateTime(ticks, DateTimeKind.Utc)
                : null;

        /// <summary>A cursor value read as an id; null when it is not one.</summary>
        public static Guid? Id(string value) => Guid.TryParseExact(value, "N", out var id) ? id : null;

        /// <summary>The cursor of a list ordered by id alone: the last item's id.</summary>
        public static string OfId(Guid id) => Encode(id.ToString("N"));

        /// <summary>The id of an <see cref="OfId"/> cursor; null when it is not one.</summary>
        public static Guid? IdOf(string? cursor) => Decode(cursor, 1) is [var value] ? Id(value) : null;

        /// <summary>
        /// The cursor of a list ordered by a flag (pinned, own), then a time,
        /// then the id: the last item's three values.
        /// </summary>
        public static string OfFlagTimeId(bool flag, DateTime time, Guid id)
            => Encode(flag ? "1" : "0", Time(time), id.ToString("N"));

        /// <summary>The values of an <see cref="OfFlagTimeId"/> cursor; null when it is not one.</summary>
        public static (bool Flag, DateTime Time, Guid Id)? FlagTimeIdOf(string? cursor)
            => Decode(cursor, 3) is [var flag and ("0" or "1"), var time, var id]
               && Time(time) is { } at && Id(id) is { } value
                ? (flag == "1", at, value)
                : null;
    }
}
