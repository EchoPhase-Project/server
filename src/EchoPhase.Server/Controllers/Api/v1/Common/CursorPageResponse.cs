// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.Server.Controllers.Api.v1.Common
{
    /// <summary>
    /// One page of a list, the same for every list of the API: send
    /// <c>nextCursor</c> back as the <c>cursor</c> parameter for the next page.
    /// The cursor is opaque; one the list did not give is refused (400).
    /// </summary>
    /// <param name="Data">The page's items, in the list's order.</param>
    /// <param name="NextCursor">The cursor of the next page; null on the last page.</param>
    public sealed record CursorPageResponse<T>(IReadOnlyList<T> Data, string? NextCursor)
    {
        /// <summary>Whether a next page exists (nextCursor is not null).</summary>
        public bool HasMore => NextCursor is not null;
    }
}
