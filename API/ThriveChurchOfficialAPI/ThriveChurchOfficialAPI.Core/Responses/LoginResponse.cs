using System;

namespace ThriveChurchOfficialAPI.Core
{
    /// <summary>
    /// Response model for a correct password. There are no tokens while a two-factor step is left
    /// </summary>
    public class LoginResponse
    {
        /// <summary>
        /// JWT access token
        /// </summary>
        public string Token { get; set; }

        /// <summary>
        /// When the token expires
        /// </summary>
        public DateTime ExpiresAt { get; set; }

        /// <summary>
        /// Refresh token for getting new access tokens
        /// </summary>
        public string RefreshToken { get; set; }

        /// <summary>
        /// True when the login has to be sent again with a two-factor code
        /// </summary>
        public bool MfaRequired { get; set; }

        /// <summary>
        /// Set when the user must set up two-factor login before they can sign in
        /// </summary>
        public MfaSetupResponse MfaSetup { get; set; }

        /// <summary>
        /// New recovery codes, only when this request turned on two-factor login
        /// </summary>
        public string[] RecoveryCodes { get; set; }
    }
}
