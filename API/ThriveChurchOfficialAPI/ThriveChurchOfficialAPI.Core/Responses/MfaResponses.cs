using System;

namespace ThriveChurchOfficialAPI.Core
{
    /// <summary>
    /// Two-factor login as the signed-in user sees it
    /// </summary>
    public class MfaStatusResponse
    {
        /// <summary>
        /// Whether this user has it on
        /// </summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// When this user turned it on (UTC)
        /// </summary>
        public DateTime? EnabledAt { get; set; }

        /// <summary>
        /// Unused recovery codes
        /// </summary>
        public int RecoveryCodesLeft { get; set; }

        /// <summary>
        /// Whether every account must use it
        /// </summary>
        public bool Required { get; set; }

        /// <summary>
        /// Whether this user may change <see cref="Required"/>
        /// </summary>
        public bool CanSetRequired { get; set; }
    }

    /// <summary>
    /// What an authenticator app needs. Nothing is stored until a code confirms it
    /// </summary>
    public class MfaSetupResponse
    {
        /// <summary>
        /// The secret, for typing in by hand
        /// </summary>
        public string Secret { get; set; }

        /// <summary>
        /// QR code of the secret, as a PNG data URL
        /// </summary>
        public string QrCode { get; set; }
    }

    /// <summary>
    /// New recovery codes. This is the only time they can be read
    /// </summary>
    public class MfaRecoveryCodesResponse
    {
        /// <summary>
        /// The codes
        /// </summary>
        public string[] RecoveryCodes { get; set; }
    }
}
