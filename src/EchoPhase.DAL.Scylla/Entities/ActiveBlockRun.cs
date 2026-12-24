// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.DAL.Scylla.Entities
{
    /// <summary>
    /// A queued or running run. Rows are deleted when the run finishes, so the
    /// table stays small and can be scanned on startup: a run still queued is
    /// queued again, a run that was running is marked interrupted.
    /// </summary>
    public class ActiveBlockRun
    {
        public Guid RunId { get; set; }
        public Guid UserId { get; set; }

        /// <summary>
        /// What to run (the start JSON: program, start blocks, input), so a run
        /// that a restart caught in the queue is queued again. Null for a run
        /// that cannot be repeated (a webhook caller waits for its answer, or
        /// the start is too large) and for markers from before this column:
        /// those are marked interrupted.
        /// </summary>
        public string? Start { get; set; }
    }
}
