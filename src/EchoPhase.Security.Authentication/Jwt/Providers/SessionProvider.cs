// Copyright (c) 2025-2026 EchoPhase. Licensed under the BSD-3-Clause License.
// See the LICENCE file in the repository root for full licence text.

using System.Security.Cryptography;
using EchoPhase.Configuration.Authentication;
using EchoPhase.Configuration.Authentication.Refresh;
using EchoPhase.DAL.Abstractions.Repository;
using EchoPhase.DAL.Postgres;
using EchoPhase.DAL.Postgres.Models;
using EchoPhase.DAL.Postgres.Repositories;
using EchoPhase.Security.Authentication.Jwt.Claims;
using EchoPhase.Security.Authentication.Secrets;
using EchoPhase.Types.Changes;
using EchoPhase.Types.Result;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EchoPhase.Security.Authentication.Jwt.Providers
{
    public class SessionProvider : ISessionProvider
    {
        private const int TokenBytes = 32;

        private readonly SessionRepository _repository;
        private readonly PostgresContext _db;
        private readonly IJwtTokenProvider _jwtService;
        private readonly RefreshOptions _settings;
        private readonly UserRepository _userRepository;
        private readonly SessionTokenHasher _hasher;
        private readonly ISessionEvents _events;
        private readonly TimeProvider _time;
        private readonly IDataChangeEvents _changes;

        public SessionProvider(
            SessionRepository repository,
            PostgresContext db,
            IJwtTokenProvider jwtService,
            IOptions<AuthenticationOptions> settings,
            UserRepository userRepository,
            SessionTokenHasher hasher,
            ISessionEvents events,
            TimeProvider time,
            IDataChangeEvents? changes = null)
        {
            _repository = repository;
            _db = db;
            _jwtService = jwtService;
            _settings = settings.Value.Refresh;
            _userRepository = userRepository;
            _hasher = hasher;
            _events = events;
            _time = time;
            _changes = changes ?? NullDataChangeEvents.Instance;
        }

        private static string GenerateToken()
            => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(TokenBytes));

        public async Task<TokenInitial> CreateAsync(User user, string deviceId, CancellationToken ct = default)
        {
            string refreshToken = GenerateToken();

            var session = new Session
            {
                UserId = user.Id,
                DeviceId = deviceId,
                RefreshTokenHash = _hasher.Hash(refreshToken)
            };

            _db.Sessions.Add(session);
            await _db.SaveChangesAsync(ct);
            // The sessions page in the user's other tabs and devices.
            await _changes.ChangedAsync(DataKind.Session, session.Id, null, [user.Id], ct);

            string jwt = await GenerateJwtAsync(user, session.Id);
            return new TokenInitial
            {
                SessionId = session.Id,
                Tokens = new TokenPair
                {
                    AccessToken = jwt,
                    RefreshToken = refreshToken
                }
            };
        }

        public async Task<IServiceResult<TokenPair>> RefreshAsync(string refreshToken, CancellationToken ct = default)
        {
            string hash = _hasher.Hash(refreshToken);

            var session = await _repository.Query()
                .WithRefreshTokenHashes(hash)
                .FirstOrDefaultAsync(ct);

            if (session is not null)
            {
                try
                {
                    return ServiceResult<TokenPair>.Success(await RotateAsync(session, hash, ct));
                }
                catch (DbUpdateException)
                {
                    // A parallel request rotated the same token first (stale
                    // concurrency stamp or duplicate audit hash). Its audit row
                    // now exists, so fall through to the grace-period check.
                    _db.ChangeTracker.Clear();
                }
            }

            return await HandleRotatedTokenAsync(hash, ct);
        }

        private async Task<TokenPair> RotateAsync(Session session, string presentedHash, CancellationToken ct)
        {
            var user = await LoadUserAsync(session.UserId, ct);
            string next = GenerateToken();

            _db.SessionAudits.Add(new SessionAudit
            {
                SessionId = session.Id,
                TokenHash = presentedHash
            });

            session.RefreshTokenHash = _hasher.Hash(next);
            await _db.SaveChangesAsync(ct);

            return new TokenPair
            {
                AccessToken = await GenerateJwtAsync(user, session.Id),
                RefreshToken = next
            };
        }

        private async Task<IServiceResult<TokenPair>> HandleRotatedTokenAsync(string hash, CancellationToken ct)
        {
            var audit = await _db.SessionAudits
                .AsNoTracking()
                .Where(a => a.TokenHash == hash)
                .Select(a => new { a.SessionId, a.CreatedAt })
                .FirstOrDefaultAsync(ct);
            if (audit is null)
                return InvalidToken();

            var latestRotation = await _db.SessionAudits
                .Where(a => a.SessionId == audit.SessionId)
                .MaxAsync(a => a.CreatedAt, ct);

            // The token that was replaced most recently, moments ago: a parallel
            // request won the race. Issue an access token without rotating; the
            // caller keeps the refresh token handed out by the winning request.
            if (audit.CreatedAt == latestRotation
                && audit.CreatedAt >= _time.GetUtcNow().UtcDateTime - _settings.ReuseGracePeriod)
            {
                var session = await _repository.Query()
                    .WithIds(audit.SessionId)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(ct);
                if (session is null)
                    return InvalidToken();

                return ServiceResult<TokenPair>.Success(new TokenPair
                {
                    AccessToken = await GenerateJwtAsync(await LoadUserAsync(session.UserId, ct), session.Id),
                    RefreshToken = null
                });
            }

            // An older token replayed: assume it was stolen and kill the session.
            var compromised = await _repository.Query()
                .WithIds(audit.SessionId)
                .FirstOrDefaultAsync(ct);
            if (compromised is null)
                return InvalidToken();

            var userId = compromised.UserId;
            _repository.Remove(compromised);
            await _repository.SaveAsync(ct);
            await _events.EndedAsync(userId, [compromised.Id], ct);
            return ServiceResult<TokenPair>.Failure(new RefreshTokenReusedError(userId));
        }

        private static IServiceResult<TokenPair> InvalidToken()
            => ServiceResult<TokenPair>.Failure(e => e.Set(AuthErrors.InvalidRefreshToken, "Invalid refresh token."));

        public async Task RevokeAsync(Guid userId, Guid sessionId, CancellationToken ct = default)
        {
            var existing = await _repository.Query()
                .WithIds(sessionId)
                .WithUserIds(userId)
                .FirstOrDefaultAsync(ct);

            if (existing is not null)
            {
                _repository.Remove(existing);
                await _repository.SaveAsync(ct);
                await _events.EndedAsync(userId, [existing.Id], ct);
            }
        }

        public async Task RevokeByTokenAsync(Guid userId, string refreshToken, CancellationToken ct = default)
        {
            var existing = await _repository.Query()
                .WithRefreshTokenHashes(_hasher.Hash(refreshToken))
                .WithUserIds(userId)
                .FirstOrDefaultAsync(ct);

            if (existing is not null)
            {
                _repository.Remove(existing);
                await _repository.SaveAsync(ct);
                await _events.EndedAsync(userId, [existing.Id], ct);
            }
        }

        public async Task RevokeAllAsync(Guid userId, CancellationToken ct = default)
        {
            var sessions = await _repository.Query()
                .WithUserIds(userId)
                .ToListAsync(ct);

            _db.Sessions.RemoveRange(sessions);
            await _db.SaveChangesAsync(ct);
            await EndedAsync(userId, sessions, ct);
        }

        public async Task RevokeOthersAsync(Guid userId, string? keepRefreshToken, CancellationToken ct = default)
        {
            Guid? keep = null;
            if (!string.IsNullOrEmpty(keepRefreshToken))
                keep = (await _repository.Query()
                    .WithRefreshTokenHashes(_hasher.Hash(keepRefreshToken))
                    .WithUserIds(userId)
                    .FirstOrDefaultAsync(ct))?.Id;

            var others = await _repository.Query()
                .WithUserIds(userId)
                .ToListAsync(ct);
            var ended = others.Where(s => s.Id != keep).ToList();
            _db.Sessions.RemoveRange(ended);
            await _db.SaveChangesAsync(ct);
            await EndedAsync(userId, ended, ct);
        }

        public Task<CursorPage<Session>> GetSessionsAsync(
            Guid userId, CursorOptions? cursor = null, CancellationToken ct = default)
        {
            var query = _repository.Query()
                .WithUserIds(userId);

            if (cursor is not null)
                query.WithCursor(cursor);

            return query.ToPageAsync(ct);
        }

        private async Task<User> LoadUserAsync(Guid userId, CancellationToken ct)
            => await _userRepository.Query()
                .WithIds(userId)
                .FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("Invalid UserId.");

        private Task EndedAsync(Guid userId, IReadOnlyCollection<Session> sessions, CancellationToken ct)
            => sessions.Count == 0 ? Task.CompletedTask : _events.EndedAsync(userId, sessions.Select(s => s.Id).ToList(), ct);

        // Interactive sessions get the full ceiling of the user's current roles.
        // The session id lets the token (and its realtime connections) end with the session.
        private Task<string> GenerateJwtAsync(User user, Guid sessionId)
            => _jwtService.GenerateTokenAsync(user, _settings.Lifetime,
                new ClaimsEnrichmentContext { User = user, SessionId = sessionId });
    }
}
