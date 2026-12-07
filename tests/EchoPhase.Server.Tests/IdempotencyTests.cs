// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text;
using EchoPhase.DAL.Redis.Idempotency;
using EchoPhase.Runners.Blocks.Params;
using EchoPhase.Server.Controllers.Api.v1.Common;
using EchoPhase.Server.Idempotency;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.IdentityModel.JsonWebTokens;

namespace EchoPhase.Server.Tests
{
    /// <summary>
    /// [Idempotent]: one run per key; a repeat gets the kept response; another
    /// body 422; a repeat while the first runs 409; a failure lets the key go;
    /// keys of other users, paths and webhooks are apart.
    /// </summary>
    public class IdempotencyTests
    {
        private readonly MemoryStore _store = new();
        private readonly FakeDeliveryKeys _webhooks = new();
        private readonly Guid _ann = Guid.NewGuid();
        private int _runs;

        private IdempotencyFilter Filter(IdempotencySource source = IdempotencySource.User) => new(source, _store, _webhooks);

        private static DefaultHttpContext Request(Guid user, string body, string? key, string path = "/api/v1/notes")
        {
            var http = new DefaultHttpContext();
            http.Request.Method = "POST";
            http.Request.Path = path;
            http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
            if (key is not null)
                http.Request.Headers[IdempotencyFilter.KeyHeader] = key;
            http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, user.ToString())], "test"));
            http.Response.Body = new MemoryStream();
            return http;
        }

        // Runs the request through the filter; the action answers 201 with run N, or `status`.
        // `dropped`: the client goes away after the action ran, before its answer arrives.
        private async Task<(int Status, string Body, IActionResult? Result, HttpContext Http)> SendAsync(
            HttpContext http, IdempotencySource source = IdempotencySource.User, int status = 201, bool dropped = false)
        {
            using var aborted = new CancellationTokenSource();
            http.RequestAborted = aborted.Token;
            var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
            var context = new ResourceExecutingContext(action, [], new List<IValueProviderFactory>());
            try
            {
                await Filter(source).OnResourceExecutionAsync(context, async () =>
                {
                    _runs++;
                    http.Response.StatusCode = status;
                    http.Response.ContentType = "application/json";
                    await http.Response.WriteAsync($"{{\"run\":{_runs}}}");
                    if (dropped)
                        await aborted.CancelAsync();
                    return new ResourceExecutedContext(action, []);
                });
            }
            catch (OperationCanceledException) when (dropped)
            {
                // The client is gone: nobody reads this answer.
            }
            if (context.Result is { } result and not ObjectResult)
                await result.ExecuteResultAsync(action);
            string body = Encoding.UTF8.GetString(((MemoryStream)http.Response.Body).ToArray());
            return (context.Result is ObjectResult o ? o.StatusCode ?? 200 : http.Response.StatusCode, body, context.Result, http);
        }

        private static string? Code(IActionResult? result) => result is ObjectResult { Value: ErrorBody e } ? e.Code : null;

        [Fact]
        public async Task WithoutAKey_EveryRequestRuns()
        {
            await SendAsync(Request(_ann, "{}", null));
            await SendAsync(Request(_ann, "{}", null));

            Assert.Equal(2, _runs);
        }

        [Fact]
        public async Task ARepeat_GetsTheKeptResponse_AndRunsNothing()
        {
            var first = await SendAsync(Request(_ann, "{\"t\":1}", "k1"));
            var again = await SendAsync(Request(_ann, "{\"t\":1}", "k1"));

            Assert.Equal(1, _runs);
            Assert.Equal((201, "{\"run\":1}"), (again.Status, again.Body));
            Assert.Equal(first.Body, again.Body);
            Assert.Equal("true", again.Http.Response.Headers[IdempotencyFilter.ReplayedHeader]);
            Assert.Equal("application/json", again.Http.Response.ContentType);
        }

        [Fact]
        public async Task AnAnswerTheClientDidNotGet_IsStillKept()
        {
            await SendAsync(Request(_ann, "{\"t\":1}", "k1"), dropped: true);
            var again = await SendAsync(Request(_ann, "{\"t\":1}", "k1"));

            Assert.Equal(1, _runs);
            Assert.Equal((201, "{\"run\":1}"), (again.Status, again.Body));
            Assert.Equal("true", again.Http.Response.Headers[IdempotencyFilter.ReplayedHeader]);
        }

        [Fact]
        public async Task ThePathsCase_DoesNotMakeAnotherKey()
        {
            await SendAsync(Request(_ann, "{}", "k1", "/api/v1/notes"));
            await SendAsync(Request(_ann, "{}", "k1", "/api/v1/Notes"));

            Assert.Equal(1, _runs);
        }

        [Theory]
        [InlineData(401)]
        [InlineData(403)]
        public async Task ARefusedRequest_IsNotKept_SoItsRetryRuns(int status)
        {
            await SendAsync(Request(_ann, "{}", "k1"), status: status);
            await SendAsync(Request(_ann, "{}", "k1"));

            Assert.Equal(2, _runs);
        }

        [Fact]
        public async Task TheSameKeyWithAnotherBody_Is422()
        {
            await SendAsync(Request(_ann, "{\"t\":1}", "k1"));
            var other = await SendAsync(Request(_ann, "{\"t\":2}", "k1"));

            Assert.Equal(422, other.Status);
            Assert.Equal(IdempotencyErrors.KeyReused, Code(other.Result));
            Assert.Equal(1, _runs);
        }

        [Fact]
        public async Task ARepeatWhileTheFirstRuns_Is409()
        {
            var http = Request(_ann, "{}", "k1");
            var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
            var context = new ResourceExecutingContext(action, [], new List<IValueProviderFactory>());
            var inside = new TaskCompletionSource();
            var release = new TaskCompletionSource();
            var first = Filter().OnResourceExecutionAsync(context, async () =>
            {
                inside.SetResult();
                await release.Task;
                return new ResourceExecutedContext(action, []);
            });
            await inside.Task;

            var repeat = await SendAsync(Request(_ann, "{}", "k1"));
            release.SetResult();
            await first;

            Assert.Equal(409, repeat.Status);
            Assert.Equal(IdempotencyErrors.InProgress, Code(repeat.Result));
            Assert.Equal(0, _runs);
        }

        [Fact]
        public async Task AFailure_LetsTheKeyGo_SoARetryRuns()
        {
            await SendAsync(Request(_ann, "{}", "k1"), status: 503);
            var retry = await SendAsync(Request(_ann, "{}", "k1"));

            Assert.Equal(2, _runs);
            Assert.Equal(201, retry.Status);
        }

        [Fact]
        public async Task KeysOfAnotherUserOrPath_AreApart()
        {
            await SendAsync(Request(_ann, "{}", "k1"));
            await SendAsync(Request(Guid.NewGuid(), "{}", "k1"));
            await SendAsync(Request(_ann, "{}", "k1", "/api/v1/workflows/w2/runs"));

            Assert.Equal(3, _runs);
        }

        [Fact]
        public async Task AKeyTooLong_Is400()
        {
            var result = await SendAsync(Request(_ann, "{}", new string('k', IdempotencyFilter.MaxKeyLength + 1)));

            Assert.Equal(400, result.Status);
            Assert.Equal(0, _runs);
        }

        [Fact]
        public async Task AWebhook_RunsOncePerDeliveryId_AndNotAtAllForAWrongSecret()
        {
            _webhooks.Id = "delivery-1";
            await SendAsync(Request(_ann, "{}", null, "/api/v1/hooks/w1/1"), IdempotencySource.Webhook);
            var repeat = await SendAsync(Request(_ann, "{}", null, "/api/v1/hooks/w1/1"), IdempotencySource.Webhook);
            // A wrong secret: no delivery id, so it runs (and the action answers 401).
            _webhooks.Id = null;
            await SendAsync(Request(_ann, "{}", null, "/api/v1/hooks/w1/1"), IdempotencySource.Webhook);

            Assert.Equal("true", repeat.Http.Response.Headers[IdempotencyFilter.ReplayedHeader]);
            Assert.Equal(2, _runs);
        }

        [Theory]
        [InlineData("X-GitHub-Delivery", true)]
        [InlineData("webhook-id", true)]
        [InlineData("", false)]
        [InlineData("Bad Header", false)]
        public void TheDeliveryIdHeader_IsAHeaderName(string header, bool valid)
        {
            var trigger = new WebhookTriggerParams { Secret = new string('s', 16), DeliveryIdHeader = header };

            Assert.Equal(valid, trigger.Validate().Successful);
        }

        /// <summary>The store's rules, as RedisIdempotencyStore keeps them.</summary>
        private sealed class MemoryStore : IIdempotencyStore
        {
            private readonly ConcurrentDictionary<string, (string Hash, IdempotentResponse? Response)> _keys = new();

            public Task<IdempotencyState> BeginAsync(string key, string bodyHash, TimeSpan pending, CancellationToken ct = default)
            {
                if (_keys.TryAdd(key, (bodyHash, null)))
                    return Task.FromResult(new IdempotencyState(IdempotencyBegin.Started));
                var held = _keys[key];
                return Task.FromResult(held.Hash != bodyHash
                    ? new IdempotencyState(IdempotencyBegin.Mismatch)
                    : held.Response is null
                        ? new IdempotencyState(IdempotencyBegin.InProgress)
                        : new IdempotencyState(IdempotencyBegin.Completed, held.Response));
            }

            public Task CompleteAsync(string key, string bodyHash, IdempotentResponse response, TimeSpan ttl, CancellationToken ct = default)
            {
                _keys[key] = (bodyHash, response);
                return Task.CompletedTask;
            }

            public Task AbandonAsync(string key, CancellationToken ct = default)
            {
                _keys.TryRemove(key, out _);
                return Task.CompletedTask;
            }
        }

        private sealed class FakeDeliveryKeys : IWebhookDeliveryKeys
        {
            public string? Id { get; set; }

            public Task<string?> DeliveryIdAsync(HttpContext context, CancellationToken ct = default) => Task.FromResult(Id);
        }
    }
}
