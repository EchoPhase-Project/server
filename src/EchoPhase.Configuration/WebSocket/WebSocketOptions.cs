// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.Configuration.WebSocket
{
    public class WebSocketOptions : IValidatable
    {
        private const int MinHeartbeatSeconds = 10;
        private const int MaxHeartbeatSeconds = 300;
        private const int MinCloseTimeoutSeconds = 1;
        private const int MaxCloseTimeoutSeconds = 60;
        private const int MinRevalidationSeconds = 5;
        private const int MaxRevalidationSeconds = 600;

        public const string SectionName = "WebSocket";

        /// <summary>
        /// Heartbeat interval. Format: "hh:mm:ss" or seconds. Default: 45 seconds.
        /// </summary>
        public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(45);

        /// <summary>
        /// WebSocket close timeout. Format: "hh:mm:ss" or seconds. Default: 5 seconds.
        /// </summary>
        public TimeSpan CloseTimeout { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>
        /// How often open realtime connections (gateway and event hub) are
        /// re-checked; a revoked or expired token is disconnected within this
        /// window. Default: 30 seconds.
        /// </summary>
        public TimeSpan RevalidationInterval { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>
        /// Largest message a client may send (all frames together); a bigger
        /// one closes the connection with MessageTooBig. Default: 64 KiB.
        /// </summary>
        public int MaxMessageBytes { get; set; } = 64 * 1024;

        /// <summary>
        /// Browser origins allowed to open the gateway besides the server's own
        /// host, e.g. "http://localhost:5173" for the Vite dev server. Clients
        /// that send no Origin (bots, CLIs) are not affected.
        /// </summary>
        public string[] AllowedOrigins { get; set; } = [];

        /// <summary>
        /// How long each user's events stay in the event log, for a client
        /// that reconnects to get what it missed. Older: the client resyncs.
        /// Default: 24 hours.
        /// </summary>
        public TimeSpan EventLogTtl { get; set; } = TimeSpan.FromHours(24);

        /// <summary>
        /// Most events replayed on a reconnect; more since the client's last
        /// event and it resyncs instead (a refresh is cheaper). Default: 500.
        /// </summary>
        public int ReplayMaxEvents { get; set; } = 500;

        /// <summary>Events per replay message. Default: 100.</summary>
        public int ReplayBatchSize { get; set; } = 100;

        /// <summary>
        /// How far before the client's last event the replay starts: rows need
        /// not become visible in id order, and replica clocks differ. The
        /// client drops what it has seen. Default: 5 seconds.
        /// </summary>
        public TimeSpan ReplayOverlap { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>
        /// Event types not logged: frequent previews that a later event
        /// corrects. Default: block_run.progress.
        /// </summary>
        public string[] UnloggedEvents { get; set; } = ["block_run.progress"];

        public IValidationResult Validate()
        {
            if (HeartbeatInterval.TotalSeconds < MinHeartbeatSeconds)
                return ValidationResult.Failure(error =>
                    error.Set(nameof(HeartbeatInterval),
                        $"HeartbeatInterval must be at least {MinHeartbeatSeconds} seconds."));

            if (HeartbeatInterval.TotalSeconds > MaxHeartbeatSeconds)
                return ValidationResult.Failure(error =>
                    error.Set(nameof(HeartbeatInterval),
                        $"HeartbeatInterval must be at most {MaxHeartbeatSeconds} seconds."));

            if (CloseTimeout.TotalSeconds < MinCloseTimeoutSeconds)
                return ValidationResult.Failure(error =>
                    error.Set(nameof(CloseTimeout),
                        $"CloseTimeout must be at least {MinCloseTimeoutSeconds} second."));

            if (CloseTimeout.TotalSeconds > MaxCloseTimeoutSeconds)
                return ValidationResult.Failure(error =>
                    error.Set(nameof(CloseTimeout),
                        $"CloseTimeout must be at most {MaxCloseTimeoutSeconds} seconds."));

            if (RevalidationInterval.TotalSeconds < MinRevalidationSeconds
                || RevalidationInterval.TotalSeconds > MaxRevalidationSeconds)
                return ValidationResult.Failure(error =>
                    error.Set(nameof(RevalidationInterval),
                        $"RevalidationInterval must be between {MinRevalidationSeconds} and {MaxRevalidationSeconds} seconds."));

            if (EventLogTtl < TimeSpan.FromMinutes(1) || EventLogTtl > TimeSpan.FromDays(7))
                return ValidationResult.Failure(error =>
                    error.Set(nameof(EventLogTtl), "EventLogTtl must be between 1 minute and 7 days."));

            if (ReplayMaxEvents is < 1 or > 10_000)
                return ValidationResult.Failure(error =>
                    error.Set(nameof(ReplayMaxEvents), "ReplayMaxEvents must be between 1 and 10000."));

            if (ReplayBatchSize is < 1 or > 1000)
                return ValidationResult.Failure(error =>
                    error.Set(nameof(ReplayBatchSize), "ReplayBatchSize must be between 1 and 1000."));

            if (ReplayOverlap < TimeSpan.Zero || ReplayOverlap > TimeSpan.FromMinutes(1))
                return ValidationResult.Failure(error =>
                    error.Set(nameof(ReplayOverlap), "ReplayOverlap must be between 0 and 1 minute."));

            if (MaxMessageBytes is < 1024 or > 16 * 1024 * 1024)
                return ValidationResult.Failure(error =>
                    error.Set(nameof(MaxMessageBytes), "MaxMessageBytes must be between 1 KiB and 16 MiB."));

            return ValidationResult.Success();
        }
    }
}
