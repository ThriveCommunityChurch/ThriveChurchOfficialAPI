using System.Threading.Tasks;
using ThriveChurchOfficialAPI.Core;

namespace ThriveChurchOfficialAPI.Services
{
    /// <summary>
    /// Two-factor login: codes from an authenticator app, and recovery codes
    /// </summary>
    public interface IMfaService
    {
        /// <summary>
        /// Two-factor login for one user, and whether every account must use it
        /// </summary>
        Task<SystemResponse<MfaStatusResponse>> GetStatusAsync(string userId);

        /// <summary>
        /// Make a new secret to scan. Nothing is stored until <see cref="EnableAsync"/>
        /// </summary>
        SystemResponse<MfaSetupResponse> CreateSetup(string username);

        /// <summary>
        /// Turn it on, once a code proves the app has the secret. Returns the recovery codes
        /// </summary>
        Task<SystemResponse<string[]>> EnableAsync(string userId, string secret, string code);

        /// <summary>
        /// Check and spend an app code or a recovery code
        /// </summary>
        Task<SystemResponse<string>> CheckCodeAsync(string userId, string code);

        /// <summary>
        /// Turn it off, unless it's required
        /// </summary>
        Task<SystemResponse<string>> DisableAsync(string userId, string code);

        /// <summary>
        /// Replace the recovery codes. The old ones stop working
        /// </summary>
        Task<SystemResponse<string[]>> ReplaceRecoveryCodesAsync(string userId, string code);

        /// <summary>
        /// Set whether every account must use two-factor login. The admin needs it on themselves
        /// </summary>
        Task<SystemResponse<string>> SetRequiredAsync(string userId, string code, bool required);
    }
}
