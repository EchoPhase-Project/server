// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace EchoPhase.Notes
{
    /// <summary>A page of notes and the cursor of the next one (null: the last page).</summary>
    public sealed record NotePage(IReadOnlyList<NoteView> Items, string? Next);

    /// <summary>
    /// Where a page of notes ended, in their order: pinned by the user, the
    /// last change, the id. Opaque to clients (base64url).
    /// </summary>
    public sealed record NoteCursor(bool Pinned, DateTime UpdatedAt, Guid Id)
    {
        public static string Encode(NoteCursor cursor)
            => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
                $"{(cursor.Pinned ? 1 : 0)}:{cursor.UpdatedAt.Ticks.ToString(CultureInfo.InvariantCulture)}:{cursor.Id:N}"));

        /// <summary>The cursor, or null for one that cannot be read.</summary>
        public static NoteCursor? Decode(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return null;
            try
            {
                var parts = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(text)).Split(':');
                return parts.Length == 3
                       && parts[0] is "0" or "1"
                       && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                       && ticks is >= 0 and <= 3155378975999999999
                       && Guid.TryParseExact(parts[2], "N", out var id)
                    ? new NoteCursor(parts[0] == "1", new DateTime(ticks, DateTimeKind.Utc), id)
                    : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }
}
