// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Security.Cryptography;
using EchoPhase.DAL.Redis.Idempotency;
using EchoPhase.Security.Authentication.Extensions;
using EchoPhase.Server.Controllers.Api.v1.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Net.Http.Headers;

namespace EchoPhase.Server.Idempotency
{
    /// <summary>
    /// Runs an [Idempotent] action once for a key. A resource filter: it is
    /// around the model binding, the action and the writing of the response,
    /// so the response is kept as the client got it (status, headers, body).
    /// A response of 5xx, a failure, or one too big to keep lets the key go:
    /// a retry runs again.
    /// </summary>
    public sealed class IdempotencyFilter : IAsyncResourceFilter
    {
        public const string KeyHeader = "Idempotency-Key";
        public const string ReplayedHeader = "Idempotent-Replayed";
        public const int MaxKeyLength = 255;
        public const int MaxKeptBody = 256 * 1024;

        /// <summary>How long a claimed key stays without its response: longer than any request, short enough that a crash does not block a retry for long.</summary>
        public static readonly TimeSpan Pending = TimeSpan.FromMinutes(10);

        /// <summary>How long a response is kept for its key.</summary>
        public static readonly TimeSpan Kept = TimeSpan.FromHours(24);

        // Not sent again: they belong to the first response only.
        private static readonly HashSet<string> NotKept = new(StringComparer.OrdinalIgnoreCase)
        {
            HeaderNames.SetCookie, HeaderNames.Date, HeaderNames.ContentLength, HeaderNames.TransferEncoding,
            HeaderNames.Connection,
        };

        private readonly IdempotencySource _source;
        private readonly IIdempotencyStore _store;
        private readonly IWebhookDeliveryKeys _webhooks;

        public IdempotencyFilter(IdempotencySource source, IIdempotencyStore store, IWebhookDeliveryKeys webhooks)
        {
            _source = source;
            _store = store;
            _webhooks = webhooks;
        }

        public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
        {
            var http = context.HttpContext;
            var ct = http.RequestAborted;
            var (owner, value) = await KeyOfAsync(http, ct);
            if (value is null)
            {
                await next();
                return;
            }
            if (value.Length is 0 or > MaxKeyLength)
            {
                context.Result = Error(StatusCodes.Status400BadRequest, IdempotencyErrors.InvalidKey,
                    $"An idempotency key is 1 to {MaxKeyLength} characters.");
                return;
            }

            // The path as routing reads it: case does not make another action.
            string? path = http.Request.Path.Value?.ToLowerInvariant();
            string key = $"idempotency:{owner}:{http.Request.Method}:{path}:{Hash(value)}";
            string bodyHash = await HashBodyAsync(http.Request, ct);
            var state = await _store.BeginAsync(key, bodyHash, Pending, ct);
            switch (state.Begin)
            {
                case IdempotencyBegin.Mismatch:
                    context.Result = Error(StatusCodes.Status422UnprocessableEntity, IdempotencyErrors.KeyReused,
                        "This idempotency key came with another request before. Use a new key for a new request.");
                    return;
                case IdempotencyBegin.InProgress:
                    context.Result = Error(StatusCodes.Status409Conflict, IdempotencyErrors.InProgress,
                        "A request with this idempotency key is still running. Try again when it is done.");
                    return;
                case IdempotencyBegin.Completed when state.Response is { } kept:
                    context.Result = new ReplayResult(kept);
                    return;
            }

            await RunAndKeepAsync(http, key, bodyHash, next, ct);
        }

        private async Task RunAndKeepAsync(HttpContext http, string key, string bodyHash, ResourceExecutionDelegate next,
            CancellationToken ct)
        {
            var original = http.Response.Body;
            using var buffer = new MemoryStream();
            http.Response.Body = buffer;
            bool kept = false;
            try
            {
                var executed = await next();
                http.Response.Body = original;

                // Kept before the answer goes out, and not with the request's
                // token: an answer the client did not get must still be kept,
                // so its retry gets it instead of running the action again.
                bool failed = executed.Exception is not null && !executed.ExceptionHandled;
                if (!failed && Keeps(http.Response.StatusCode) && buffer.Length <= MaxKeptBody)
                {
                    var headers = http.Response.Headers
                        .Where(h => !NotKept.Contains(h.Key))
                        .ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
                    await _store.CompleteAsync(key, bodyHash,
                        new IdempotentResponse(http.Response.StatusCode, headers, buffer.ToArray()), Kept, CancellationToken.None);
                    kept = true;
                }

                buffer.Position = 0;
                await buffer.CopyToAsync(original, ct);
            }
            finally
            {
                http.Response.Body = original;
                if (!kept)
                    await _store.AbandonAsync(key, CancellationToken.None);
            }
        }

        // An answer the action decided: not a server error (5xx), and not a
        // refusal of the request itself (401, 403: a stale CSRF token or a
        // session), which a retry with the same key may get past.
        private static bool Keeps(int status)
            => status < 500 && status != StatusCodes.Status401Unauthorized && status != StatusCodes.Status403Forbidden;

        // Whom the key belongs to, and the key itself (null: none sent).
        private async Task<(string Owner, string? Value)> KeyOfAsync(HttpContext http, CancellationToken ct)
        {
            if (_source == IdempotencySource.Webhook)
                return ("webhook", await _webhooks.DeliveryIdAsync(http, ct));
            string value = http.Request.Headers[KeyHeader].ToString();
            return string.IsNullOrEmpty(value) ? ("", null) : ($"user:{http.User.GetUserId()}", value);
        }

        // The body and the query: the same key with other ones is another request.
        private static async Task<string> HashBodyAsync(HttpRequest request, CancellationToken ct)
        {
            request.EnableBuffering();
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes((request.QueryString.Value ?? string.Empty) + "\n"));
            byte[] chunk = new byte[81920];
            int read;
            while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
                sha.AppendData(chunk, 0, read);
            request.Body.Position = 0;
            return Convert.ToHexString(sha.GetHashAndReset());
        }

        private static string Hash(string value)
            => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));

        private static ObjectResult Error(int status, string code, string message)
            => new(new ErrorBody(code, message)) { StatusCode = status };

        // The kept response, sent again as it was, with a header that says so.
        private sealed class ReplayResult : IActionResult
        {
            private readonly IdempotentResponse _response;

            public ReplayResult(IdempotentResponse response)
            {
                _response = response;
            }

            public async Task ExecuteResultAsync(ActionContext context)
            {
                var response = context.HttpContext.Response;
                response.StatusCode = _response.Status;
                foreach (var (name, value) in _response.Headers)
                    response.Headers[name] = value;
                response.Headers[ReplayedHeader] = "true";
                await response.Body.WriteAsync(_response.Body, context.HttpContext.RequestAborted);
            }
        }
    }
}
