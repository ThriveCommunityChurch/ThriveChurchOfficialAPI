using System.ComponentModel.DataAnnotations;

namespace ThriveChurchOfficialAPI.Core
{
    /// <summary>
    /// A two-factor code that confirms a change
    /// </summary>
    public class MfaCodeRequest
    {
        /// <summary>
        /// Code from the authenticator app, or a recovery code
        /// </summary>
        [Required]
        public string Code { get; set; }
    }

    /// <summary>
    /// Turns on two-factor login
    /// </summary>
    public class EnableMfaRequest
    {
        /// <summary>
        /// The secret from the setup step
        /// </summary>
        [Required]
        public string Secret { get; set; }

        /// <summary>
        /// A code from the app, which proves it has the secret
        /// </summary>
        [Required]
        public string Code { get; set; }
    }

    /// <summary>
    /// Sets whether every account must use two-factor login
    /// </summary>
    public class MfaRequirementRequest
    {
        /// <summary>
        /// True to require it
        /// </summary>
        [Required]
        public bool? Required { get; set; }

        /// <summary>
        /// Code from the authenticator app, or a recovery code
        /// </summary>
        [Required]
        public string Code { get; set; }
    }
}
