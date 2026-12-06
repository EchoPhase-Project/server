// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

namespace EchoPhase.Cli.Commands.Contract
{
    /// <summary>
    /// The gateway's protocol as an AsyncAPI document. The server implements
    /// it, since the events and the payloads are its own; the command only asks.
    /// </summary>
    public interface IGatewayContract
    {
        /// <summary>The AsyncAPI 3.0 document, as JSON.</summary>
        string AsyncApiJson();
    }

    public class AsyncApiSettings : CommandSettings
    {
    }

    /// <summary>
    /// Writes the gateway's AsyncAPI document to stdout, beside the OpenAPI
    /// one (its payloads refer to the schemas in openapi.json). No store is
    /// asked: it runs in a build.
    /// </summary>
    public class AsyncApiCommand : Command<AsyncApiSettings>
    {
        private readonly IGatewayContract _contract;

        public AsyncApiCommand(IGatewayContract contract)
        {
            _contract = contract;
        }

        public override int Execute(CommandContext context, AsyncApiSettings settings, CancellationToken cancellationToken)
        {
            Console.Out.WriteLine(_contract.AsyncApiJson());
            return CliExit.Success;
        }
    }
}
