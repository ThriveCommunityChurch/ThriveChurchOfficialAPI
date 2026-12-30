using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using System;

namespace ThriveChurchOfficialAPI.Core
{
    /// <summary>
    /// Two-factor login for one user. Once it's off, the secret and codes are erased.
    /// Kept out of <see cref="User"/> so older API versions can still read their users
    /// </summary>
    public class UserMfa
    {
        /// <summary>
        /// The user this belongs to
        /// </summary>
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string UserId { get; set; }

        /// <summary>
        /// Whether two-factor login is on
        /// </summary>
        public bool IsActive { get; set; } = true;

        /// <summary>
        /// The authenticator app's secret, encrypted
        /// </summary>
        public string EncryptedSecret { get; set; }

        /// <summary>
        /// Time step of the last accepted app code. Codes from this step or earlier are refused
        /// </summary>
        public long LastStep { get; set; }

        /// <summary>
        /// Hashes of the recovery codes that haven't been used
        /// </summary>
        public string[] RecoveryCodeHashes { get; set; } = Array.Empty<string>();

        /// <summary>
        /// When two-factor login was turned on (UTC)
        /// </summary>
        public DateTime EnabledAt { get; set; }

        /// <summary>
        /// App codes tried since the last accepted code or lock
        /// </summary>
        public int CodeTries { get; set; }

        /// <summary>
        /// Locks in a row. Each one lasts twice as long as the one before
        /// </summary>
        public int CodeLocks { get; set; }

        /// <summary>
        /// App codes are refused until this time (UTC). Recovery codes still work
        /// </summary>
        public DateTime? CodesLockedUntil { get; set; }
    }
}
