// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Reflection;
using EchoPhase.Server.Idempotency;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace EchoPhase.Server.OpenApi
{
    /// <summary>
    /// The optional Idempotency-Key header on the [Idempotent] actions of a
    /// signed-in user, so that clients see it in the contract. A webhook's key
    /// is a header its trigger names: not described here.
    /// </summary>
    public sealed class IdempotencyKeyOperationFilter : IOperationFilter
    {
        public void Apply(OpenApiOperation operation, OperationFilterContext context)
        {
            if (context.MethodInfo.GetCustomAttribute<IdempotentAttribute>() is not { Source: IdempotencySource.User })
                return;
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = IdempotencyFilter.KeyHeader,
                In = ParameterLocation.Header,
                Required = false,
                Description = "Runs the request once for this key: a repeat with the same body gets the first response "
                    + "(kept a day, with the header Idempotent-Replayed); another body gets 422; a repeat while the "
                    + "first runs gets 409.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.String, MaxLength = IdempotencyFilter.MaxKeyLength },
            });
        }
    }
}
