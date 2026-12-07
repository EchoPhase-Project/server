// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using EchoPhase.Server.Controllers.Api.v1.Workflows;
using EchoPhase.Server.Idempotency;

namespace EchoPhase.Server.Services.Workflows
{
    /// <summary>
    /// The delivery id of a request to /api/v1/hooks/{workflowId}/{blockId}:
    /// the value of the header its trigger names, once its secret is right.
    /// </summary>
    public class WebhookDeliveryKeys : IWebhookDeliveryKeys
    {
        private readonly WorkflowService _workflows;

        public WebhookDeliveryKeys(WorkflowService workflows)
        {
            _workflows = workflows;
        }

        public async Task<string?> DeliveryIdAsync(HttpContext context, CancellationToken ct = default)
        {
            var route = context.Request.RouteValues;
            if (!Guid.TryParse(route["workflowId"]?.ToString(), out var workflowId)
                || !int.TryParse(route["blockId"]?.ToString(), out int blockId))
                return null;
            string secret = context.Request.Headers[WebhooksController.SecretHeader].ToString();
            // No secret: the call is refused anyway, without a read of the workflow here.
            if (string.IsNullOrEmpty(secret))
                return null;
            string? header = await _workflows.WebhookDeliveryHeaderAsync(workflowId, blockId, secret, ct);
            if (header is null)
                return null;
            string value = context.Request.Headers[header].ToString();
            return string.IsNullOrEmpty(value) ? null : value;
        }
    }
}
