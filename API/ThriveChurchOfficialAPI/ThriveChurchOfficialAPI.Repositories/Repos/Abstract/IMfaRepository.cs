using System;
using System.Threading.Tasks;
using ThriveChurchOfficialAPI.Core;

namespace ThriveChurchOfficialAPI.Repositories
{
    /// <summary>
    /// Storage for two-factor login
    /// </summary>
    public interface IMfaRepository
    {
        /// <summary>
        /// Get a user's two-factor login. The result is null when it's off
        /// </summary>
        Task<SystemResponse<UserMfa>> GetAsync(string userId);

        /// <summary>
        /// Turn it on for a user. The result is false when it was already on
        /// </summary>
        Task<SystemResponse<bool>> AddAsync(UserMfa mfa);

        /// <summary>
        /// Turn it off for a user, and erase the secret and codes
        /// </summary>
        Task<SystemResponse<bool>> TurnOffAsync(string userId);

        /// <summary>
        /// Count an app code before it's checked, so parallel guesses can't slip past the limit.
        /// The result is null when the code may be checked, or else the time the lock ends
        /// </summary>
        Task<SystemResponse<DateTime?>> CountCodeTryAsync(string userId);

        /// <summary>
        /// Accept an app code. The result is false when this step or a later one was already used
        /// </summary>
        Task<SystemResponse<bool>> UseStepAsync(string userId, long step);

        /// <summary>
        /// Spend a recovery code. The result is false when it isn't one of the user's unused codes
        /// </summary>
        Task<SystemResponse<bool>> UseRecoveryCodeAsync(string userId, string hash);

        /// <summary>
        /// Spend a recovery code and replace them all in one step, so a failure can't cost the user their last code.
        /// The result is false when it isn't one of the user's unused codes
        /// </summary>
        Task<SystemResponse<bool>> UseRecoveryCodeForNewOnesAsync(string userId, string hash, string[] newHashes);

        /// <summary>
        /// Replace all recovery codes. The result is false when two-factor login is off
        /// </summary>
        Task<SystemResponse<bool>> ReplaceRecoveryCodesAsync(string userId, string[] hashes);

        /// <summary>
        /// Whether every account must use two-factor login
        /// </summary>
        Task<SystemResponse<bool>> GetRequiredAsync();

        /// <summary>
        /// Set whether every account must use two-factor login
        /// </summary>
        Task<SystemResponse<bool>> SetRequiredAsync(bool required, string userId);
    }
}
