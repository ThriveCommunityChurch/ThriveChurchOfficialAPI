using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ThriveChurchOfficialAPI.Core;
using ThriveChurchOfficialAPI.Repositories;

namespace ThriveChurchOfficialAPI.Tests.Services
{
    /// <summary>
    /// Two-factor storage without a database
    /// </summary>
    public class InMemoryMfaRepository : IMfaRepository
    {
        public Dictionary<string, UserMfa> Users { get; } = new();
        public bool Required { get; set; }
        public bool Down { get; set; }

        public Task<SystemResponse<UserMfa>> GetAsync(string userId) => Run(() => Users.GetValueOrDefault(userId));

        public Task<SystemResponse<bool>> AddAsync(UserMfa mfa) => Run(() => Users.TryAdd(mfa.UserId, mfa));

        public Task<SystemResponse<bool>> TurnOffAsync(string userId) => Run(() => Users.Remove(userId));

        public Task<SystemResponse<DateTime?>> CountCodeTryAsync(string userId) => Run(() =>
        {
            var user = Users[userId];
            if (user.CodesLockedUntil > DateTime.UtcNow)
            {
                return user.CodesLockedUntil;
            }

            if (++user.CodeTries >= MfaRepository.MaxCodeTries)
            {
                user.CodeTries = 0;
                user.CodesLockedUntil = DateTime.UtcNow.AddMinutes(15);
            }

            return (DateTime?)null;
        });

        public Task<SystemResponse<bool>> UseStepAsync(string userId, long step) => Run(() =>
        {
            var user = Users[userId];
            if (step <= user.LastStep)
            {
                return false;
            }

            user.LastStep = step;
            user.CodesLockedUntil = null;
            return true;
        });

        public Task<SystemResponse<bool>> UseRecoveryCodeAsync(string userId, string hash) => Run(() =>
        {
            var user = Users[userId];
            var found = user.RecoveryCodeHashes.Contains(hash);
            user.RecoveryCodeHashes = user.RecoveryCodeHashes.Where(h => h != hash).ToArray();
            user.CodesLockedUntil = found ? null : user.CodesLockedUntil;
            return found;
        });

        public bool ReplaceFails { get; set; }

        public Task<SystemResponse<bool>> UseRecoveryCodeForNewOnesAsync(string userId, string hash, string[] newHashes)
        {
            if (ReplaceFails)
            {
                return Task.FromResult(new SystemResponse<bool>(true, "down", new TimeoutException()));
            }

            return Run(() =>
            {
                var found = Users[userId].RecoveryCodeHashes.Contains(hash);
                Users[userId].RecoveryCodeHashes = found ? newHashes : Users[userId].RecoveryCodeHashes;
                return found;
            });
        }

        public Task<SystemResponse<bool>> ReplaceRecoveryCodesAsync(string userId, string[] hashes) => Run(() =>
        {
            Users[userId].RecoveryCodeHashes = hashes;
            return true;
        });

        public Task<SystemResponse<bool>> GetRequiredAsync() => Run(() => Required);

        public Task<SystemResponse<bool>> SetRequiredAsync(bool required, string userId) => Run(() => Required = required);

        private Task<SystemResponse<T>> Run<T>(Func<T> query) => Task.FromResult(Down
            ? new SystemResponse<T>(true, "down", new TimeoutException())
            : new SystemResponse<T>(query(), "ok"));
    }
}
