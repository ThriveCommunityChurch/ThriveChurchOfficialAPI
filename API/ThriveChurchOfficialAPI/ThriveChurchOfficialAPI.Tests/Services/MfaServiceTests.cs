using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OtpNet;
using System;
using System.Linq;
using System.Threading.Tasks;
using ThriveChurchOfficialAPI.Core;
using ThriveChurchOfficialAPI.Core.Constants;
using ThriveChurchOfficialAPI.Services;

namespace ThriveChurchOfficialAPI.Tests.Services
{
    [TestClass]
    public class MfaServiceTests
    {
        private const string UserId = "507f1f77bcf86cd799439011";

        private InMemoryMfaRepository _repository;
        private MfaService _service;

        [TestInitialize]
        public void Setup()
        {
            _repository = new InMemoryMfaRepository();
            _service = Create(_repository);
        }

        internal static MfaService Create(InMemoryMfaRepository repository, string key = "TestSecretKey123456789012345678901234567890") =>
            new(repository, Options.Create(new JwtSettings { SecretKey = key }), NullLogger<MfaService>.Instance);

        /// <summary>
        /// The code an app shows. Steps other than now are 30 seconds each
        /// </summary>
        internal static string AppCode(string secret, int steps = 0) =>
            new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(DateTime.UtcNow.AddSeconds(30 * steps));

        // Setup spends the previous step, so the current code can still be used
        private async Task<(string Secret, string[] RecoveryCodes)> EnableAsync()
        {
            var secret = _service.CreateSetup("someone").Result.Secret;
            var enabled = await _service.EnableAsync(UserId, secret, AppCode(secret, -1));
            Assert.IsFalse(enabled.HasErrors, enabled.ErrorMessage);
            return (secret, enabled.Result);
        }

        [TestMethod]
        public void CreateSetup_ReturnsANewSecretAndAPng()
        {
            var first = _service.CreateSetup("some one@example.com").Result;
            var second = _service.CreateSetup("some one@example.com").Result;

            Assert.AreEqual(20, Base32Encoding.ToBytes(first.Secret).Length);
            Assert.AreNotEqual(first.Secret, second.Secret);
            StringAssert.StartsWith(first.QrCode, "data:image/png;base64,iVBOR");
            Assert.AreEqual(0, _repository.Users.Count);
        }

        [TestMethod]
        public async Task Enable_StoresNothingReadable()
        {
            var (secret, codes) = await EnableAsync();

            var stored = _repository.Users[UserId];
            Assert.AreEqual(10, codes.Distinct().Count());
            Assert.IsFalse(stored.RecoveryCodeHashes.Intersect(codes).Any());
            Assert.IsFalse(stored.EncryptedSecret.Contains(secret));
            Assert.IsFalse(stored.EncryptedSecret.Contains(Convert.ToBase64String(Base32Encoding.ToBytes(secret)).TrimEnd('=')));
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("not base32 !")]
        [DataRow("MZXW6YTB")]
        public async Task Enable_BadSecret_IsRefused(string secret)
        {
            var result = await _service.EnableAsync(UserId, secret, "123456");

            Assert.AreEqual(AuthenticationMessages.MfaInvalidSecret, result.ErrorMessage);
        }

        [TestMethod]
        public async Task Enable_WrongCode_StoresNothing()
        {
            var secret = _service.CreateSetup("someone").Result.Secret;

            var result = await _service.EnableAsync(UserId, secret, AppCode(secret, 20));

            Assert.AreEqual(AuthenticationMessages.MfaWrongCode, result.ErrorMessage);
            Assert.AreEqual(0, _repository.Users.Count);
        }

        [TestMethod]
        public async Task Enable_Twice_KeepsTheFirst()
        {
            await EnableAsync();
            var stored = _repository.Users[UserId];
            var secret = _service.CreateSetup("someone").Result.Secret;

            var result = await _service.EnableAsync(UserId, secret, AppCode(secret));

            Assert.AreEqual(AuthenticationMessages.MfaAlreadyOn, result.ErrorMessage);
            Assert.AreSame(stored, _repository.Users[UserId]);
        }

        [TestMethod]
        public async Task CheckCode_AppCode_WorksOnce()
        {
            var (secret, _) = await EnableAsync();
            var code = AppCode(secret);

            var first = await _service.CheckCodeAsync(UserId, $" {code[..3]} {code[3..]} ");
            var second = await _service.CheckCodeAsync(UserId, code);

            Assert.IsFalse(first.HasErrors, first.ErrorMessage);
            Assert.AreEqual(AuthenticationMessages.MfaCodeUsed, second.ErrorMessage);
        }

        [TestMethod]
        [DataRow(-20)]
        [DataRow(20)]
        public async Task CheckCode_FarFromNow_IsWrong(int steps)
        {
            var (secret, _) = await EnableAsync();

            var result = await _service.CheckCodeAsync(UserId, AppCode(secret, steps));

            Assert.AreEqual(AuthenticationMessages.MfaWrongCode, result.ErrorMessage);
        }

        [TestMethod]
        public async Task CheckCode_RecoveryCode_WorksOnceHoweverItIsTyped()
        {
            var (_, codes) = await EnableAsync();
            var typed = codes[3].Replace("-", " ").ToLowerInvariant();

            var first = await _service.CheckCodeAsync(UserId, typed);
            var second = await _service.CheckCodeAsync(UserId, codes[3]);

            Assert.IsFalse(first.HasErrors, first.ErrorMessage);
            Assert.AreEqual(AuthenticationMessages.MfaWrongCode, second.ErrorMessage);
            Assert.AreEqual(9, (await _service.GetStatusAsync(UserId)).Result.RecoveryCodesLeft);
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("12345")]
        [DataRow("AAAA-AAAA-AAAA-AAAA")]
        public async Task CheckCode_Nonsense_IsWrong(string code)
        {
            await EnableAsync();

            Assert.AreEqual(AuthenticationMessages.MfaWrongCode, (await _service.CheckCodeAsync(UserId, code)).ErrorMessage);
        }

        [TestMethod]
        public async Task CheckCode_TooManyWrong_LocksAppCodesButNotRecoveryCodes()
        {
            var (secret, codes) = await EnableAsync();
            for (var i = 0; i < 10; i++)
            {
                Assert.AreEqual(AuthenticationMessages.MfaWrongCode, (await _service.CheckCodeAsync(UserId, AppCode(secret, 20))).ErrorMessage);
            }

            var locked = await _service.CheckCodeAsync(UserId, AppCode(secret));
            Assert.AreEqual($"{AuthenticationMessages.MfaTooManyCodes} 15 minutes.", locked.ErrorMessage);

            Assert.IsFalse((await _service.CheckCodeAsync(UserId, codes[0])).HasErrors);
            Assert.IsFalse((await _service.CheckCodeAsync(UserId, AppCode(secret))).HasErrors);
        }

        [TestMethod]
        public async Task CheckCode_AfterTheKeyChanged_OnlyRecoveryCodesWork()
        {
            var (secret, codes) = await EnableAsync();
            var service = Create(_repository, "AnotherSecretKey123456789012345678901234567");

            Assert.AreEqual(AuthenticationMessages.MfaAppCodesBroken, (await service.CheckCodeAsync(UserId, AppCode(secret))).ErrorMessage);
            Assert.IsFalse((await service.CheckCodeAsync(UserId, codes[0])).HasErrors);
        }

        [TestMethod]
        public async Task CheckCode_SecretMovedToAnotherUser_IsRefused()
        {
            const string other = "507f1f77bcf86cd799439012";
            var (secret, _) = await EnableAsync();
            _repository.Users[other] = new UserMfa { UserId = other, EncryptedSecret = _repository.Users[UserId].EncryptedSecret };

            Assert.AreEqual(AuthenticationMessages.MfaAppCodesBroken, (await _service.CheckCodeAsync(other, AppCode(secret))).ErrorMessage);
        }

        [TestMethod]
        public async Task Disable_NeedsACode()
        {
            var (_, codes) = await EnableAsync();

            Assert.AreEqual(AuthenticationMessages.MfaWrongCode, (await _service.DisableAsync(UserId, "nope")).ErrorMessage);
            Assert.AreEqual(1, _repository.Users.Count);

            Assert.IsFalse((await _service.DisableAsync(UserId, codes[0])).HasErrors);
            Assert.AreEqual(0, _repository.Users.Count);
            Assert.AreEqual(AuthenticationMessages.MfaOff, (await _service.DisableAsync(UserId, codes[1])).ErrorMessage);
        }

        [TestMethod]
        public async Task Disable_WhileRequired_IsRefusedWithoutSpendingTheCode()
        {
            var (_, codes) = await EnableAsync();
            _repository.Required = true;

            Assert.AreEqual(AuthenticationMessages.MfaIsRequired, (await _service.DisableAsync(UserId, codes[0])).ErrorMessage);
            Assert.AreEqual(10, _repository.Users[UserId].RecoveryCodeHashes.Length);
        }

        [TestMethod]
        public async Task ReplaceRecoveryCodes_EndsTheOldOnes()
        {
            var (secret, old) = await EnableAsync();

            var replaced = await _service.ReplaceRecoveryCodesAsync(UserId, AppCode(secret));

            Assert.AreEqual(10, replaced.Result.Length);
            Assert.IsTrue((await _service.CheckCodeAsync(UserId, old[0])).HasErrors);
            Assert.IsFalse((await _service.CheckCodeAsync(UserId, replaced.Result[0])).HasErrors);
        }

        [TestMethod]
        public async Task ReplaceRecoveryCodes_WithARecoveryCode_KeepsItWhenSavingFails()
        {
            var (_, old) = await EnableAsync();

            _repository.ReplaceFails = true;
            Assert.AreEqual(AuthenticationMessages.MfaUnavailable, (await _service.ReplaceRecoveryCodesAsync(UserId, old[0])).ErrorMessage);
            Assert.AreEqual(10, _repository.Users[UserId].RecoveryCodeHashes.Length);

            _repository.ReplaceFails = false;
            var replaced = await _service.ReplaceRecoveryCodesAsync(UserId, old[0]);
            Assert.AreEqual(10, replaced.Result.Length);
            Assert.AreEqual(AuthenticationMessages.MfaWrongCode, (await _service.ReplaceRecoveryCodesAsync(UserId, old[1])).ErrorMessage);
        }

        [TestMethod]
        public async Task ReplaceRecoveryCodes_Off_IsRefused()
        {
            Assert.AreEqual(AuthenticationMessages.MfaOff, (await _service.ReplaceRecoveryCodesAsync(UserId, "AAAA-AAAA-AAAA-AAAA")).ErrorMessage);
        }

        [TestMethod]
        public async Task SetRequired_NeedsTheAdminToHaveItOn()
        {
            Assert.AreEqual(AuthenticationMessages.MfaOff, (await _service.SetRequiredAsync(UserId, "123456", true)).ErrorMessage);
            Assert.IsFalse(_repository.Required);

            var (_, codes) = await EnableAsync();
            Assert.IsFalse((await _service.SetRequiredAsync(UserId, codes[0], true)).HasErrors);
            Assert.IsTrue((await _service.GetStatusAsync(UserId)).Result.Required);

            Assert.IsFalse((await _service.SetRequiredAsync(UserId, codes[1], false)).HasErrors);
            Assert.IsFalse(_repository.Required);
        }

        [TestMethod]
        public async Task StorageDown_FailsClosed()
        {
            var (secret, codes) = await EnableAsync();
            _repository.Down = true;

            Assert.AreEqual(AuthenticationMessages.MfaUnavailable, (await _service.GetStatusAsync(UserId)).ErrorMessage);
            Assert.AreEqual(AuthenticationMessages.MfaUnavailable, (await _service.CheckCodeAsync(UserId, AppCode(secret))).ErrorMessage);
            Assert.AreEqual(AuthenticationMessages.MfaUnavailable, (await _service.DisableAsync(UserId, codes[0])).ErrorMessage);
            Assert.AreEqual(AuthenticationMessages.MfaUnavailable, (await _service.EnableAsync(UserId, secret, AppCode(secret))).ErrorMessage);
        }
    }
}
