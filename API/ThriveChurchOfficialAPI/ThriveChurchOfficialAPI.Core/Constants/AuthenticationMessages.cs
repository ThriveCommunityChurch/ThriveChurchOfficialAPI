namespace ThriveChurchOfficialAPI.Core.Constants
{
    /// <summary>
    /// Standardized authentication error messages that are safe to return to users
    /// These messages are intentionally generic and the same for all error cases within each operation
    /// to prevent information disclosure attacks
    /// </summary>
    public static class AuthenticationMessages
    {
        /// <summary>
        /// Generic message for ALL login failures (wrong password, user not found, account locked, etc.)
        /// </summary>
        public const string LoginFailed = "Invalid username or password";

        /// <summary>
        /// Generic message for ALL refresh token failures (invalid token, expired, revoked, etc.)
        /// </summary>
        public const string RefreshTokenFailed = "Invalid or expired refresh token";

        /// <summary>
        /// Generic message for ALL unlock operation failures
        /// </summary>
        public const string UnlockFailed = "Unable to process unlock request";

        /// <summary>
        /// Generic message for ALL validation failures
        /// </summary>
        public const string InvalidRequest = "Invalid request";

        /// <summary>
        /// Two-factor messages. Only someone with the right password sees them, so they can be specific
        /// </summary>
        public const string MfaCodeNeeded = "Enter your two-factor code";
        public const string MfaSetupNeeded = "Set up two-factor login to continue";
        public const string MfaWrongCode = "Wrong code";
        public const string MfaCodeUsed = "That code was already used. Wait for the next one.";
        public const string MfaAppCodesBroken = "App codes can't be checked right now. Use a recovery code.";
        public const string MfaTooManyCodes = "Too many wrong app codes. Use a recovery code, or try again in";
        public const string MfaInvalidSecret = "Not a valid setup secret";
        public const string MfaAlreadyOn = "Two-factor login is already on";
        public const string MfaOff = "Two-factor login is off";
        public const string MfaIsRequired = "Two-factor login is required for every account, so it can't be turned off";
        public const string MfaUnavailable = "Two-factor login isn't available right now. Please try again.";

        /// <summary>
        /// Success messages (these are safe to be specific)
        /// </summary>
        public const string LoginSuccessful = "Login successful";
        public const string TokenRefreshSuccessful = "Token refreshed successfully";
        public const string AccountUnlocked = "Account unlocked successfully";
    }
}
