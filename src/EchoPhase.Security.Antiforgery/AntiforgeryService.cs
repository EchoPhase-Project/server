// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using AesGcm = EchoPhase.Security.Cryptography.AesGcm;

namespace EchoPhase.Security.Antiforgery
{
    public class AntiforgeryService : IAntiforgeryService
    {
        private readonly AesGcm _aes;
        private readonly IHttpContextAccessor _httpContext;

        public const string CookieName = "XSRF-TOKEN";
        public const string HeaderName = "X-CSRF-TOKEN";

        public AntiforgeryService(AesGcm aes, IHttpContextAccessor httpContext)
        {
            _aes = aes;
            _httpContext = httpContext;
        }

        public void Set()
        {
            var context = GetContext();
            string userId = context.User.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? "anonymous";

            string binding = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

            var cookiePayload = new CsrfPayload(UserId: userId, Random: binding + ":cookie");
            var headerPayload = new CsrfPayload(UserId: userId, Random: binding + ":header");

            string cookieToken = ToUrlSafeBase64(_aes.EncryptToBase64(JsonSerializer.Serialize(cookiePayload)));
            string headerToken = ToUrlSafeBase64(_aes.EncryptToBase64(JsonSerializer.Serialize(headerPayload)));

            context.Response.Cookies.Append(CookieName, cookieToken, BuildCookieOptions(context));
            context.Response.Headers[HeaderName] = headerToken;
        }

        /// <summary>
        /// A header token for this tab, paired with the cookie the browser
        /// already has: other tabs keep theirs (the cookie does not change).
        /// A fresh pair when there is no cookie, or one not of this user.
        /// </summary>
        public void Reissue()
        {
            var context = GetContext();
            string userId = context.User.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? "anonymous";

            if (context.Request.Cookies.TryGetValue(CookieName, out string? cookie) && !string.IsNullOrEmpty(cookie))
            {
                CsrfPayload? payload = null;
                try
                {
                    payload = Decrypt(cookie);
                }
                catch (Exception e) when (e is FormatException or CryptographicException or JsonException
                    or InvalidOperationException)
                {
                    // Not one of ours (any more): a fresh pair below.
                }

                const string CookieSuffix = ":cookie";
                if (payload is not null && payload.UserId == userId
                    && payload.Random.EndsWith(CookieSuffix, StringComparison.Ordinal))
                {
                    string binding = payload.Random[..^CookieSuffix.Length];
                    context.Response.Headers[HeaderName] = Encrypt(new CsrfPayload(userId, binding + ":header"));
                    return;
                }
            }

            Set();
        }

        public void Remove()
        {
            var context = GetContext();
            context.Response.Cookies.Delete(CookieName, BuildCookieOptions(context));
        }

        public Task ValidateAsync()
        {
            var context = GetContext();

            if (!context.Request.Cookies.TryGetValue(CookieName, out string? cookie) ||
                string.IsNullOrEmpty(cookie))
                throw new InvalidOperationException("CSRF cookie missing.");

            string? header = context.Request.Headers[HeaderName].FirstOrDefault();
            if (string.IsNullOrEmpty(header))
                throw new InvalidOperationException("CSRF header missing.");

            if (string.Equals(cookie, header, StringComparison.Ordinal))
                throw new InvalidOperationException("CSRF tokens must differ.");

            CsrfPayload cookiePayload;
            CsrfPayload headerPayload;
            try
            {
                cookiePayload = Decrypt(cookie);
                headerPayload = Decrypt(header);
            }
            catch
            {
                throw new InvalidOperationException("CSRF token tampered or invalid.");
            }

            string cookieBinding = cookiePayload.Random.Replace(":cookie", "");
            string headerBinding = headerPayload.Random.Replace(":header", "");

            if (cookieBinding != headerBinding)
                throw new InvalidOperationException("CSRF token binding mismatch.");

            if (cookiePayload.Random == headerPayload.Random)
                throw new InvalidOperationException("CSRF tokens must differ.");

            if (cookiePayload.UserId != headerPayload.UserId)
                throw new InvalidOperationException("CSRF token user mismatch.");

            string currentUserId = context.User.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? "anonymous";
            if (cookiePayload.UserId != currentUserId)
                throw new InvalidOperationException("CSRF token user mismatch.");

            return Task.CompletedTask;
        }

        private string Encrypt(CsrfPayload payload) =>
            ToUrlSafeBase64(_aes.EncryptToBase64(JsonSerializer.Serialize(payload)));

        private CsrfPayload Decrypt(string token)
        {
            string normalized = FromUrlSafeBase64(token);
            string json = Encoding.UTF8.GetString(_aes.Decrypt(normalized));
            return JsonSerializer.Deserialize<CsrfPayload>(json)
                   ?? throw new InvalidOperationException("Invalid CSRF token.");
        }

        private static string ToUrlSafeBase64(string base64) =>
            base64.TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static string FromUrlSafeBase64(string urlSafe) =>
            urlSafe.Replace('-', '+').Replace('_', '/')
            + new string('=', (4 - urlSafe.Length % 4) % 4);

        private HttpContext GetContext() =>
            _httpContext.HttpContext
            ?? throw new InvalidOperationException("HttpContext is not available.");

        private static CookieOptions BuildCookieOptions(HttpContext context) => new()
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true
        };

        private record CsrfPayload(string UserId, string Random);
    }
}
