using System.ComponentModel.DataAnnotations;

namespace ThriveChurchOfficialAPI.Core
{
    /// <summary>
    /// Request model for user login
    /// </summary>
    public class LoginRequest
    {
        /// <summary>
        /// Username or email for authentication
        /// </summary>
        [Required]
        public string Username { get; set; }

        /// <summary>
        /// User password
        /// </summary>
        [Required]
        public string Password { get; set; }

        /// <summary>
        /// Code from the authenticator app or a recovery code. Sent once the password step asked for it
        /// </summary>
        public string Code { get; set; }

        /// <summary>
        /// The secret being set up, when two-factor login is required and this user doesn't have it yet
        /// </summary>
        public string MfaSetupSecret { get; set; }
    }
}
