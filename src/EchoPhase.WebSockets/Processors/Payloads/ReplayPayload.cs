// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Text.Json;
using EchoPhase.Types.Validation;
using EchoPhase.WebSockets.Attributes;
using EchoPhase.WebSockets.Constants;

namespace EchoPhase.WebSockets.Processors.Payloads
{
    /// <summary>
    /// Events a reconnecting client missed, oldest first, each exactly as it
    /// was sent (with its id). Sent after the handshake ack, before live
    /// events; some may be ones the client has (the replay starts a little
    /// early), and it drops those by id.
    /// </summary>
    [OpCodePayload(OpCodes.Replay)]
    public class ReplayPayload : IPayload
    {
        public JsonElement[] Events { get; set; } = [];

        public ReplayPayload()
        {
        }

        public IValidationResult Validate() => ValidationResult.Success();
    }
}
