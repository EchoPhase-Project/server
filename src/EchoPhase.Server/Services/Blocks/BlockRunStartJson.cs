// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EchoPhase.Runners.Blocks.Handlers;
using EchoPhase.Runners.Blocks.Models;

namespace EchoPhase.Server.Services.Blocks
{
    /// <summary>
    /// What started a run, as JSON (<c>program</c>, <c>startIds</c>, <c>input</c>):
    /// kept with its result for a retry, and with its active marker so a run
    /// still waiting at a restart is queued again. One form for both.
    /// </summary>
    public static class BlockRunStartJson
    {
        internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

        /// <summary>The start as JSON; null when it is larger than <paramref name="maxBytes"/> or cannot be written.</summary>
        public static JsonElement? Of(BlockProgram program, IReadOnlyCollection<int> startIds, object? input, int maxBytes)
        {
            try
            {
                var start = JsonSerializer.SerializeToElement(new
                {
                    program = JsonSerializer.SerializeToElement(program, BlockParamsBinder.Options),
                    startIds,
                    input
                }, Json);
                return Encoding.UTF8.GetByteCount(start.GetRawText()) <= maxBytes ? start : null;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>
        /// The program (still JSON: read it with <see cref="ProgramOf"/> when it is used),
        /// start blocks and input of a start written by <see cref="Of"/>.
        /// </summary>
        /// <exception cref="JsonException">The JSON is not such a start.</exception>
        public static (JsonElement Program, List<int> StartIds, JsonElement? Input) Read(JsonElement start)
        {
            if (start.ValueKind != JsonValueKind.Object
                || !start.TryGetProperty("program", out var program)
                || !start.TryGetProperty("startIds", out var startIds))
                throw new JsonException("Not a run's start.");

            return (
                program,
                startIds.Deserialize<List<int>>() ?? [],
                start.TryGetProperty("input", out var input) && input.ValueKind != JsonValueKind.Null ? input.Clone() : null);
        }

        /// <summary>The program of a start.</summary>
        /// <exception cref="JsonException">It no longer reads, e.g. a block type was removed since.</exception>
        public static BlockProgram ProgramOf(JsonElement program)
            => program.Deserialize<BlockProgram>(BlockParamsBinder.Options) ?? throw new JsonException("The start has no program.");
    }
}
