using Microsoft.Extensions.Configuration;
using MongoDB.Driver;
using System;
using System.Threading.Tasks;
using ThriveChurchOfficialAPI.Core;

namespace ThriveChurchOfficialAPI.Repositories
{
    /// <summary>
    /// Two-factor login repository for MongoDB operations
    /// </summary>
    public class MfaRepository : RepositoryBase<UserMfa>, IMfaRepository
    {
        private const string USERS_COLLECTION = "UserMfa";
        private const string POLICY_COLLECTION = "MfaPolicy";

        /// <summary>
        /// App codes that can be tried before they are locked
        /// </summary>
        public const int MaxCodeTries = 10;

        private static readonly TimeSpan FirstLock = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan LongestLock = TimeSpan.FromHours(24);

        private readonly IMongoCollection<UserMfa> _users;
        private readonly IMongoCollection<MfaPolicy> _policy;

        /// <summary>
        /// Two-factor login Repository Constructor
        /// </summary>
        /// <param name="configuration">Configuration for database connection</param>
        public MfaRepository(IConfiguration configuration) : base(configuration)
        {
            _users = DB.GetCollection<UserMfa>(USERS_COLLECTION);
            _policy = DB.GetCollection<MfaPolicy>(POLICY_COLLECTION);
        }

        /// <inheritdoc />
        public Task<SystemResponse<UserMfa>> GetAsync(string userId) =>
            RunAsync(async () => await _users.Find(IfOn(userId)).FirstOrDefaultAsync());

        /// <inheritdoc />
        public Task<SystemResponse<bool>> AddAsync(UserMfa mfa) => RunAsync(async () =>
        {
            try
            {
                // Replaces one that is off. While one is on this tries to insert, and the ID is taken
                await _users.ReplaceOneAsync(
                    m => m.UserId == mfa.UserId && !m.IsActive, mfa, new ReplaceOptions { IsUpsert = true });
                return true;
            }
            catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                return false;
            }
        });

        /// <inheritdoc />
        public Task<SystemResponse<bool>> TurnOffAsync(string userId) => RunAsync(async () =>
        {
            var result = await _users.UpdateOneAsync(IfOn(userId),
                Builders<UserMfa>.Update
                    .Set(m => m.IsActive, false)
                    .Set(m => m.EncryptedSecret, null)
                    .Set(m => m.RecoveryCodeHashes, Array.Empty<string>()));

            return result.MatchedCount == 1;
        });

        /// <inheritdoc />
        public Task<SystemResponse<DateTime?>> CountCodeTryAsync(string userId) => RunAsync<DateTime?>(async () =>
        {
            var now = DateTime.UtcNow;
            var filter = Builders<UserMfa>.Filter;

            var counted = await _users.FindOneAndUpdateAsync(
                IfOn(userId) & filter.Lt(m => m.CodeTries, MaxCodeTries)
                    & (filter.Eq(m => m.CodesLockedUntil, null) | filter.Lte(m => m.CodesLockedUntil, now)),
                Builders<UserMfa>.Update.Inc(m => m.CodeTries, 1),
                new FindOneAndUpdateOptions<UserMfa> { ReturnDocument = ReturnDocument.After });

            var mfa = counted ?? await _users.Find(IfOn(userId)).FirstAsync();
            var lockedUntil = mfa.CodesLockedUntil > now ? mfa.CodesLockedUntil.Value : now + LockFor(mfa.CodeLocks);

            // The last try is still checked, and an accepted code lifts this lock again
            if (mfa.CodeTries >= MaxCodeTries)
            {
                await _users.UpdateOneAsync(
                    IfOn(userId) & filter.Gte(m => m.CodeTries, MaxCodeTries),
                    Builders<UserMfa>.Update
                        .Set(m => m.CodeTries, 0)
                        .Set(m => m.CodesLockedUntil, lockedUntil)
                        .Inc(m => m.CodeLocks, 1));
            }

            return counted == null ? lockedUntil : null;
        });

        /// <inheritdoc />
        public Task<SystemResponse<bool>> UseStepAsync(string userId, long step) => RunAsync(async () =>
        {
            var result = await _users.UpdateOneAsync(
                IfOn(userId) & Builders<UserMfa>.Filter.Lt(m => m.LastStep, step),
                ClearLimits().Set(m => m.LastStep, step));

            return result.MatchedCount == 1;
        });

        /// <inheritdoc />
        public Task<SystemResponse<bool>> UseRecoveryCodeAsync(string userId, string hash) => RunAsync(async () =>
        {
            var result = await _users.UpdateOneAsync(
                IfOn(userId) & Builders<UserMfa>.Filter.AnyEq(m => m.RecoveryCodeHashes, hash),
                ClearLimits().Pull(m => m.RecoveryCodeHashes, hash));

            return result.MatchedCount == 1;
        });

        /// <inheritdoc />
        public Task<SystemResponse<bool>> UseRecoveryCodeForNewOnesAsync(string userId, string hash, string[] newHashes) => RunAsync(async () =>
        {
            var result = await _users.UpdateOneAsync(
                IfOn(userId) & Builders<UserMfa>.Filter.AnyEq(m => m.RecoveryCodeHashes, hash),
                ClearLimits().Set(m => m.RecoveryCodeHashes, newHashes));

            return result.MatchedCount == 1;
        });

        /// <inheritdoc />
        public Task<SystemResponse<bool>> ReplaceRecoveryCodesAsync(string userId, string[] hashes) => RunAsync(async () =>
        {
            var result = await _users.UpdateOneAsync(IfOn(userId),
                Builders<UserMfa>.Update.Set(m => m.RecoveryCodeHashes, hashes));

            return result.MatchedCount == 1;
        });

        /// <inheritdoc />
        public Task<SystemResponse<bool>> GetRequiredAsync() => RunAsync(async () =>
        {
            var policy = await _policy.Find(p => p.Id == MfaPolicy.PolicyId).FirstOrDefaultAsync();
            return policy?.Required ?? false;
        });

        /// <inheritdoc />
        public Task<SystemResponse<bool>> SetRequiredAsync(bool required, string userId) => RunAsync(async () =>
        {
            var policy = new MfaPolicy { Required = required, UpdatedAt = DateTime.UtcNow, UpdatedBy = userId };
            await _policy.ReplaceOneAsync(p => p.Id == MfaPolicy.PolicyId, policy, new ReplaceOptions { IsUpsert = true });
            return required;
        });

        private static FilterDefinition<UserMfa> IfOn(string userId) =>
            Builders<UserMfa>.Filter.Eq(m => m.UserId, userId) & Builders<UserMfa>.Filter.Eq(m => m.IsActive, true);

        private static UpdateDefinition<UserMfa> ClearLimits() =>
            Builders<UserMfa>.Update
                .Set(m => m.CodeTries, 0)
                .Set(m => m.CodeLocks, 0)
                .Set(m => m.CodesLockedUntil, null);

        private static TimeSpan LockFor(int earlierLocks)
        {
            var wait = FirstLock * Math.Pow(2, Math.Min(earlierLocks, 7));
            return wait < LongestLock ? wait : LongestLock;
        }

        private static async Task<SystemResponse<T>> RunAsync<T>(Func<Task<T>> query)
        {
            try
            {
                return new SystemResponse<T>(await query(), "Success");
            }
            catch (Exception ex)
            {
                return new SystemResponse<T>(true, "Two-factor storage failed", ex);
            }
        }
    }
}
