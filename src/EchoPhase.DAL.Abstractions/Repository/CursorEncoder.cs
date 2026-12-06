// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Types.Paging;

namespace EchoPhase.DAL.Abstractions.Repository
{
    public record CursorValue(Guid Id, DateTime CreatedAt);

    /// <summary>The cursor of a repository's pages (creation time, then id), in the one cursor form.</summary>
    public static class CursorEncoder
    {
        public static string Encode(Guid id, DateTime createdAt)
            => OpaqueCursor.Encode(OpaqueCursor.Time(createdAt), id.ToString("N"));

        /// <summary>The cursor's values; null for none, or one this list did not give.</summary>
        public static CursorValue? Decode(string? cursor)
            => OpaqueCursor.Decode(cursor, 2) is [var time, var id]
               && OpaqueCursor.Time(time) is { } createdAt && OpaqueCursor.Id(id) is { } value
                ? new CursorValue(value, createdAt)
                : null;
    }
}
