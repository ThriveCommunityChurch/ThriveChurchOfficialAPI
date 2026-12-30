using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OtpNet;
using QRCoder;
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using ThriveChurchOfficialAPI.Core;
using ThriveChurchOfficialAPI.Core.Constants;
using ThriveChurchOfficialAPI.Core.Utilities;
using ThriveChurchOfficialAPI.Repositories;

namespace ThriveChurchOfficialAPI.Services
{
    /// <summary>
    /// Two-factor login: codes from an authenticator app (TOTP, RFC 6238), and recovery codes
    /// </summary>
    public class MfaService : IMfaService
    {
        private const string Issuer = "Thrive Media Tool";
        private const int SecretBytes = 20;

        // One step (30 seconds) of clock difference either way
        private static readonly VerificationWindow Window = new(previous: 1, future: 1);

        private readonly IMfaRepository _mfaRepository;
        private readonly ILogger<MfaService> _logger;
        private readonly byte[] _encryptionKey;

        /// <summary>
        /// Two-factor login Service Constructor
        /// </summary>
        /// <param name="mfaRepository">Storage for two-factor login</param>
        /// <param name="jwtSettings">The JWT secret also derives the key that encrypts app secrets</param>
        /// <param name="logger">Logger for changes and internal errors</param>
        public MfaService(IMfaRepository mfaRepository, IOptions<JwtSettings> jwtSettings, ILogger<MfaService> logger)
        {
            _mfaRepository = mfaRepository;
            _logger = logger;

            // Changing the JWT secret breaks app codes. Recovery codes keep working
            _encryptionKey = HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(jwtSettings.Value.SecretKey), Encoding.UTF8.GetBytes("mfa-secret-v1"));
        }

        /// <inheritdoc />
        public async Task<SystemResponse<MfaStatusResponse>> GetStatusAsync(string userId)
        {
            var mfa = await _mfaRepository.GetAsync(userId);
            var required = await _mfaRepository.GetRequiredAsync();
            if (mfa.HasErrors || required.HasErrors)
            {
                return new SystemResponse<MfaStatusResponse>(true, AuthenticationMessages.MfaUnavailable);
            }

            return new SystemResponse<MfaStatusResponse>(new MfaStatusResponse
            {
                Enabled = mfa.Result != null,
                EnabledAt = mfa.Result?.EnabledAt,
                RecoveryCodesLeft = mfa.Result?.RecoveryCodeHashes.Length ?? 0,
                Required = required.Result
            }, "Success");
        }

        /// <inheritdoc />
        public SystemResponse<MfaSetupResponse> CreateSetup(string username)
        {
            var secret = Base32Encoding.ToString(RandomNumberGenerator.GetBytes(SecretBytes)).TrimEnd('=');
            var issuer = Uri.EscapeDataString(Issuer);
            var uri = $"otpauth://totp/{issuer}:{Uri.EscapeDataString(username)}?secret={secret}&issuer={issuer}";
            var png = PngByteQRCodeHelper.GetQRCode(uri, QRCodeGenerator.ECCLevel.M, 6);

            return new SystemResponse<MfaSetupResponse>(new MfaSetupResponse
            {
                Secret = secret,
                QrCode = "data:image/png;base64," + Convert.ToBase64String(png)
            }, "Success");
        }

        /// <inheritdoc />
        public async Task<SystemResponse<string[]>> EnableAsync(string userId, string secret, string code)
        {
            var secretBytes = ParseSecret(secret);
            if (secretBytes == null)
            {
                return new SystemResponse<string[]>(true, AuthenticationMessages.MfaInvalidSecret);
            }

            if (!TryMatch(secretBytes, WithoutSpaces(code), out var step))
            {
                return new SystemResponse<string[]>(true, AuthenticationMessages.MfaWrongCode);
            }

            var (codes, hashes) = RecoveryCodes.Create();
            var added = await _mfaRepository.AddAsync(new UserMfa
            {
                UserId = userId,
                EncryptedSecret = Encrypt(secretBytes, userId),
                LastStep = step,
                RecoveryCodeHashes = hashes,
                EnabledAt = DateTime.UtcNow
            });

            if (added.HasErrors)
            {
                return new SystemResponse<string[]>(true, AuthenticationMessages.MfaUnavailable);
            }

            if (!added.Result)
            {
                return new SystemResponse<string[]>(true, AuthenticationMessages.MfaAlreadyOn);
            }

            _logger.LogInformation("Two-factor login turned on for user: {UserId}", userId);
            return new SystemResponse<string[]>(codes, "Success");
        }

        /// <inheritdoc />
        public async Task<SystemResponse<string>> CheckCodeAsync(string userId, string code)
        {
            var mfa = await _mfaRepository.GetAsync(userId);
            if (mfa.HasErrors)
            {
                return new SystemResponse<string>(true, AuthenticationMessages.MfaUnavailable);
            }

            if (mfa.Result == null)
            {
                return new SystemResponse<string>(true, AuthenticationMessages.MfaOff);
            }

            var typed = WithoutSpaces(code);
            var error = IsAppCode(typed)
                ? await CheckAppCodeAsync(mfa.Result, typed)
                : await CheckRecoveryCodeAsync(userId, typed);

            return error == null
                ? new SystemResponse<string>(userId, "Success")
                : new SystemResponse<string>(true, error);
        }

        /// <inheritdoc />
        public async Task<SystemResponse<string>> DisableAsync(string userId, string code)
        {
            var required = await _mfaRepository.GetRequiredAsync();
            if (required.HasErrors)
            {
                return new SystemResponse<string>(true, AuthenticationMessages.MfaUnavailable);
            }

            if (required.Result)
            {
                return new SystemResponse<string>(true, AuthenticationMessages.MfaIsRequired);
            }

            var check = await CheckCodeAsync(userId, code);
            if (check.HasErrors)
            {
                return check;
            }

            var off = await _mfaRepository.TurnOffAsync(userId);
            if (off.HasErrors)
            {
                return new SystemResponse<string>(true, AuthenticationMessages.MfaUnavailable);
            }

            _logger.LogInformation("Two-factor login turned off for user: {UserId}", userId);
            return new SystemResponse<string>(userId, "Success");
        }

        /// <inheritdoc />
        public async Task<SystemResponse<string[]>> ReplaceRecoveryCodesAsync(string userId, string code)
        {
            var (codes, hashes) = RecoveryCodes.Create();
            var typed = WithoutSpaces(code);
            var error = IsAppCode(typed)
                ? await ReplaceWithAppCodeAsync(userId, typed, hashes)
                : await ReplaceWithRecoveryCodeAsync(userId, typed, hashes);

            if (error != null)
            {
                return new SystemResponse<string[]>(true, error);
            }

            _logger.LogInformation("Recovery codes replaced for user: {UserId}", userId);
            return new SystemResponse<string[]>(codes, "Success");
        }

        /// <inheritdoc />
        public async Task<SystemResponse<string>> SetRequiredAsync(string userId, string code, bool required)
        {
            var check = await CheckCodeAsync(userId, code);
            if (check.HasErrors)
            {
                return check;
            }

            var saved = await _mfaRepository.SetRequiredAsync(required, userId);
            if (saved.HasErrors)
            {
                return new SystemResponse<string>(true, AuthenticationMessages.MfaUnavailable);
            }

            _logger.LogInformation("Two-factor login required for every account: {Required}, set by user: {UserId}", required, userId);
            return new SystemResponse<string>(userId, "Success");
        }

        private async Task<string> ReplaceWithAppCodeAsync(string userId, string code, string[] hashes)
        {
            var check = await CheckCodeAsync(userId, code);
            if (check.HasErrors)
            {
                return check.ErrorMessage;
            }

            var replaced = await _mfaRepository.ReplaceRecoveryCodesAsync(userId, hashes);
            return replaced.HasErrors || !replaced.Result ? AuthenticationMessages.MfaUnavailable : null;
        }

        private async Task<string> ReplaceWithRecoveryCodeAsync(string userId, string code, string[] hashes)
        {
            var mfa = await _mfaRepository.GetAsync(userId);
            if (mfa.HasErrors)
            {
                return AuthenticationMessages.MfaUnavailable;
            }

            if (mfa.Result == null)
            {
                return AuthenticationMessages.MfaOff;
            }

            var replaced = await _mfaRepository.UseRecoveryCodeForNewOnesAsync(userId, RecoveryCodes.Hash(code), hashes);
            if (replaced.HasErrors)
            {
                return AuthenticationMessages.MfaUnavailable;
            }

            return replaced.Result ? null : AuthenticationMessages.MfaWrongCode;
        }

        private async Task<string> CheckAppCodeAsync(UserMfa mfa, string code)
        {
            var lockedUntil = await _mfaRepository.CountCodeTryAsync(mfa.UserId);
            if (lockedUntil.HasErrors)
            {
                return AuthenticationMessages.MfaUnavailable;
            }

            if (lockedUntil.Result is DateTime until)
            {
                var minutes = Math.Max(1, (int)Math.Ceiling((until - DateTime.UtcNow).TotalMinutes));
                return $"{AuthenticationMessages.MfaTooManyCodes} {minutes} {(minutes == 1 ? "minute" : "minutes")}.";
            }

            var secret = Decrypt(mfa.EncryptedSecret, mfa.UserId);
            if (secret == null)
            {
                _logger.LogError("Two-factor secret can't be decrypted for user: {UserId}. Did the JWT secret change?", mfa.UserId);
                return AuthenticationMessages.MfaAppCodesBroken;
            }

            if (!TryMatch(secret, code, out var step))
            {
                return AuthenticationMessages.MfaWrongCode;
            }

            var used = await _mfaRepository.UseStepAsync(mfa.UserId, step);
            if (used.HasErrors)
            {
                return AuthenticationMessages.MfaUnavailable;
            }

            return used.Result ? null : AuthenticationMessages.MfaCodeUsed;
        }

        // Not limited: 80 random bits can't be guessed, and these must work while app codes are locked
        private async Task<string> CheckRecoveryCodeAsync(string userId, string code)
        {
            var used = await _mfaRepository.UseRecoveryCodeAsync(userId, RecoveryCodes.Hash(code));
            if (used.HasErrors)
            {
                return AuthenticationMessages.MfaUnavailable;
            }

            if (!used.Result)
            {
                return AuthenticationMessages.MfaWrongCode;
            }

            _logger.LogInformation("Recovery code used by user: {UserId}", userId);
            return null;
        }

        // Six digits are an app code, anything else is a recovery code
        private static bool IsAppCode(string typed) => typed.Length == 6 && typed.All(char.IsAsciiDigit);

        private static bool TryMatch(byte[] secret, string code, out long step) =>
            new Totp(secret).VerifyTotp(code, out step, Window);

        private static string WithoutSpaces(string code) =>
            string.Concat((code ?? string.Empty).Where(c => !char.IsWhiteSpace(c)));

        private static byte[] ParseSecret(string secret)
        {
            try
            {
                var bytes = Base32Encoding.ToBytes(WithoutSpaces(secret));
                return bytes.Length == SecretBytes ? bytes : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        // Base64 of nonce, tag and ciphertext. The user ID is bound in, so a secret can't be moved to another user
        private string Encrypt(byte[] secret, string userId)
        {
            var nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
            var tag = new byte[AesGcm.TagByteSizes.MaxSize];
            var data = new byte[secret.Length];

            using var aes = new AesGcm(_encryptionKey, tag.Length);
            aes.Encrypt(nonce, secret, data, tag, Encoding.UTF8.GetBytes(userId));

            return Convert.ToBase64String([.. nonce, .. tag, .. data]);
        }

        private byte[] Decrypt(string encrypted, string userId)
        {
            try
            {
                var bytes = Convert.FromBase64String(encrypted).AsSpan();
                var nonceSize = AesGcm.NonceByteSizes.MaxSize;
                var tagSize = AesGcm.TagByteSizes.MaxSize;
                var data = bytes[(nonceSize + tagSize)..];
                var secret = new byte[data.Length];

                using var aes = new AesGcm(_encryptionKey, tagSize);
                aes.Decrypt(bytes[..nonceSize], data, bytes.Slice(nonceSize, tagSize), secret, Encoding.UTF8.GetBytes(userId));

                return secret;
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
            {
                return null;
            }
        }
    }
}
