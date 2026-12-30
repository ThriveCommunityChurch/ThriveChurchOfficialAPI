using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ThriveChurchOfficialAPI.Core.Utilities
{
    /// <summary>
    /// Single-use codes for signing in without the authenticator app
    /// </summary>
    public static class RecoveryCodes
    {
        /// <summary>
        /// How many codes a user gets at a time
        /// </summary>
        public const int Count = 10;

        private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

        /// <summary>
        /// Make a new set of codes. Only the hashes may be stored
        /// </summary>
        public static (string[] Codes, string[] Hashes) Create()
        {
            var codes = Enumerable.Range(0, Count).Select(_ => CreateOne()).ToArray();
            return (codes, codes.Select(Hash).ToArray());
        }

        /// <summary>
        /// Hash a code as typed: case, spaces and dashes don't matter
        /// </summary>
        public static string Hash(string code)
        {
            var bare = string.Concat((code ?? string.Empty).Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();
            return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(bare)));
        }

        // 80 random bits as XXXX-XXXX-XXXX-XXXX, so a plain hash is enough to store it
        private static string CreateOne()
        {
            var characters = RandomNumberGenerator.GetString(Alphabet, 16);
            return string.Join('-', characters.Chunk(4).Select(group => new string(group)));
        }
    }
}
