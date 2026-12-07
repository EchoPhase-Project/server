// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.Types.Paging
{
    /// <summary>
    /// A page of a list and where the next one starts (an
    /// <see cref="OpaqueCursor"/>; null: this is the last). The services'
    /// one page form; the API answers it as CursorPageResponse.
    /// </summary>
    public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor);
}
