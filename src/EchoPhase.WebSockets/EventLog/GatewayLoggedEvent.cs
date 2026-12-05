// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.WebSockets.EventLog
{
    /// <summary>An event as it was sent: its id (UUIDv7), type, the JSON sent, and the intents a connection needs for it.</summary>
    /// <param name="Id">UUIDv7: the order of the bytes is the order of sending.</param>
    /// <param name="Type">The event's type, such as block_run.completed.</param>
    /// <param name="Json">The event exactly as it was sent, id included.</param>
    /// <param name="Intents">The intents a connection must have to get it.</param>
    public sealed record GatewayLoggedEvent(Guid Id, string Type, string Json, string[] Intents);
}
