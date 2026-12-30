using MongoDB.Bson.Serialization.Attributes;
using System;

namespace ThriveChurchOfficialAPI.Core
{
    /// <summary>
    /// Whether every account must use two-factor login. There is one of these
    /// </summary>
    public class MfaPolicy
    {
        /// <summary>
        /// The only Id in the collection
        /// </summary>
        public const string PolicyId = "mfa";

        /// <summary>
        /// Always <see cref="PolicyId"/>
        /// </summary>
        [BsonId]
        public string Id { get; set; } = PolicyId;

        /// <summary>
        /// True when every account must use two-factor login
        /// </summary>
        public bool Required { get; set; }

        /// <summary>
        /// When this was last changed (UTC)
        /// </summary>
        public DateTime UpdatedAt { get; set; }

        /// <summary>
        /// User ID of the admin who last changed it
        /// </summary>
        public string UpdatedBy { get; set; }
    }
}
