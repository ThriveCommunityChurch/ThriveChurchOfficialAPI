using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Threading.Tasks;
using ThriveChurchOfficialAPI.Core;
using ThriveChurchOfficialAPI.Core.Constants;
using ThriveChurchOfficialAPI.Repositories;
using ThriveChurchOfficialAPI.Services;

namespace ThriveChurchOfficialAPI.Tests.Services
{
    /// <summary>
    /// Signing in, refreshing and enabling with two-factor login
    /// </summary>
    [TestClass]
    public class AuthenticationServiceMfaTests
    {
        private const string Password = "TestPassword123!";
        private static readonly string PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password, 4);

        private readonly Mock<IUserRepository> _users = new();
        private readonly Mock<IRefreshTokenRepository> _tokens = new();
        private readonly InMemoryMfaRepository _storage = new();
        private readonly RefreshToken _old = new() { Id = "1", ExpiresAt = DateTime.UtcNow.AddDays(1) };
        private RefreshToken _created;
        private readonly HttpContext _context = new DefaultHttpContext();
        private readonly User _user = new() { Id = "507f1f77bcf86cd799439011", Username = "testuser", PasswordHash = PasswordHash };
        private MfaService _mfa;
        private AuthenticationService _service;

        [TestInitialize]
        public void Setup()
        {
            var jwt = new Mock<IJwtService>();
            jwt.Setup(j => j.GenerateToken(_user)).Returns("token");
            jwt.Setup(j => j.GenerateRefreshToken()).Returns("refresh");

            _users.Setup(r => r.GetUserByUsernameAsync(_user.Username)).ReturnsAsync(new SystemResponse<User>(_user, "ok"));
            _users.Setup(r => r.GetUserByIdAsync(_user.Id)).ReturnsAsync(new SystemResponse<User>(_user, "ok"));
            _users.Setup(r => r.RecordFailedLoginAttemptAsync(_user.Id)).ReturnsAsync(new SystemResponse<User>(_user, "ok"));
            _tokens.Setup(r => r.CreateRefreshTokenAsync(It.IsAny<RefreshToken>()))
                .Callback<RefreshToken>(t => _created = t)
                .ReturnsAsync(new SystemResponse<RefreshToken>(new RefreshToken(), "ok"));
            _tokens.Setup(r => r.RevokeAllUserTokensAsync(_user.Id, It.IsAny<string>())).ReturnsAsync(new SystemResponse<int>(1, "ok"));
            _old.UserId = _user.Id;
            _tokens.Setup(r => r.GetRefreshTokenAsync("old")).ReturnsAsync(() => new SystemResponse<RefreshToken>(_old, "ok"));

            _mfa = MfaServiceTests.Create(_storage);
            _service = new AuthenticationService(_users.Object, jwt.Object, _tokens.Object, _mfa, NullLogger<AuthenticationService>.Instance);
        }

        private async Task<(string Secret, string[] RecoveryCodes)> TurnOnAsync()
        {
            var secret = _mfa.CreateSetup(_user.Username).Result.Secret;
            return (secret, (await _mfa.EnableAsync(_user.Id, secret, MfaServiceTests.AppCode(secret, -1))).Result);
        }

        private Task<SystemResponse<LoginResponse>> LoginAsync(string code = null, string setupSecret = null, string password = Password) =>
            _service.LoginAsync(_context, new LoginRequest
            {
                Username = _user.Username,
                Password = password,
                Code = code,
                MfaSetupSecret = setupSecret
            });

        private void AssertNoSession(SystemResponse<LoginResponse> response)
        {
            Assert.IsNull(response.Result?.Token);
            Assert.IsNull(response.Result?.RefreshToken);
            _tokens.Verify(r => r.CreateRefreshTokenAsync(It.IsAny<RefreshToken>()), Times.Never);
            _users.Verify(r => r.ResetFailedLoginAttemptsAsync(It.IsAny<string>()), Times.Never);
        }

        [TestMethod]
        public async Task Login_Off_NeedsOnlyThePassword()
        {
            var response = await LoginAsync();

            Assert.AreEqual("token", response.Result.Token);
            Assert.IsFalse(response.Result.MfaRequired);
            Assert.IsNull(response.Result.MfaSetup);
            Assert.IsFalse(_created.PassedMfa);
        }

        [TestMethod]
        public async Task Login_On_AsksForACodeFirst()
        {
            await TurnOnAsync();

            var response = await LoginAsync();

            Assert.IsFalse(response.HasErrors);
            Assert.IsTrue(response.Result.MfaRequired);
            AssertNoSession(response);
        }

        [TestMethod]
        public async Task Login_On_WrongCode_StartsNoSession()
        {
            await TurnOnAsync();

            var response = await LoginAsync("AAAA-AAAA-AAAA-AAAA");

            Assert.AreEqual(AuthenticationMessages.MfaWrongCode, response.ErrorMessage);
            AssertNoSession(response);
        }

        [TestMethod]
        public async Task Login_On_WrongPassword_NeverMentionsTwoFactor()
        {
            var (secret, codes) = await TurnOnAsync();

            var response = await LoginAsync(codes[0], password: "wrong");

            Assert.AreEqual(AuthenticationMessages.LoginFailed, response.ErrorMessage);
            Assert.AreEqual(10, _storage.Users[_user.Id].RecoveryCodeHashes.Length);
            AssertNoSession(response);
        }

        [TestMethod]
        public async Task Login_On_RightCode_SignsIn()
        {
            var (secret, _) = await TurnOnAsync();

            var response = await LoginAsync(MfaServiceTests.AppCode(secret));

            Assert.AreEqual("token", response.Result.Token);
            Assert.IsNull(response.Result.RecoveryCodes);
            Assert.IsTrue(_created.PassedMfa);
            _users.Verify(r => r.ResetFailedLoginAttemptsAsync(_user.Id), Times.Once);
        }

        [TestMethod]
        public async Task Login_StorageDown_StartsNoSession()
        {
            _storage.Down = true;

            var response = await LoginAsync();

            Assert.AreEqual(AuthenticationMessages.MfaUnavailable, response.ErrorMessage);
            AssertNoSession(response);
        }

        [TestMethod]
        public async Task Login_Required_SetsItUpThenSignsIn()
        {
            _storage.Required = true;

            var first = await LoginAsync();
            AssertNoSession(first);
            var secret = first.Result.MfaSetup.Secret;

            var wrong = await LoginAsync(MfaServiceTests.AppCode(secret, 20), secret);
            Assert.AreEqual(AuthenticationMessages.MfaWrongCode, wrong.ErrorMessage);
            AssertNoSession(wrong);

            var done = await LoginAsync(MfaServiceTests.AppCode(secret), secret);
            Assert.AreEqual("token", done.Result.Token);
            Assert.AreEqual(10, done.Result.RecoveryCodes.Length);
            _tokens.Verify(r => r.RevokeAllUserTokensAsync(_user.Id, It.IsAny<string>()), Times.Once);

            Assert.IsTrue((await LoginAsync()).Result.MfaRequired);
        }

        [TestMethod]
        public async Task Login_On_ASetupSecretCannotReplaceTheRealOne()
        {
            await TurnOnAsync();
            var mine = _mfa.CreateSetup("attacker").Result.Secret;

            var response = await LoginAsync(MfaServiceTests.AppCode(mine), mine);

            Assert.AreEqual(AuthenticationMessages.MfaWrongCode, response.ErrorMessage);
            AssertNoSession(response);
        }

        [TestMethod]
        public async Task Login_Off_IgnoresASetupSecret()
        {
            var secret = _mfa.CreateSetup("x").Result.Secret;

            var response = await LoginAsync(MfaServiceTests.AppCode(secret), secret);

            Assert.AreEqual("token", response.Result.Token);
            Assert.AreEqual(0, _storage.Users.Count);
        }

        [TestMethod]
        [DataRow(false, false, false, true)]
        [DataRow(false, false, true, true)]
        [DataRow(false, true, false, false)]
        [DataRow(false, true, true, false)]
        [DataRow(true, false, false, false)]
        [DataRow(true, false, true, true)]
        [DataRow(true, true, false, false)]
        [DataRow(true, true, true, true)]
        public async Task Refresh_NeedsASessionThatPassed_OnceOnOrRequired(bool on, bool required, bool passed, bool works)
        {
            _old.PassedMfa = passed;
            if (on)
            {
                await TurnOnAsync();
            }
            _storage.Required = required;

            var response = await _service.RefreshTokenAsync(_context, new RefreshTokenRequest { RefreshToken = "old" });

            Assert.AreEqual(works, !response.HasErrors, response.ErrorMessage);
            _tokens.Verify(r => r.MarkTokenAsUsedAsync("1", It.IsAny<string>()), works ? Times.Once : Times.Never);
            Assert.AreEqual(works ? passed : null, _created?.PassedMfa);
        }

        [TestMethod]
        public async Task Enable_RevokeFails_OldSessionStillCannotRefresh()
        {
            _tokens.Setup(r => r.RevokeAllUserTokensAsync(_user.Id, It.IsAny<string>())).ReturnsAsync(new SystemResponse<int>(true, "down"));
            var secret = _mfa.CreateSetup(_user.Username).Result.Secret;

            var enabled = await _service.EnableMfaAsync(_context, _user.Id,
                new EnableMfaRequest { Secret = secret, Code = MfaServiceTests.AppCode(secret) });
            Assert.AreEqual(10, enabled.Result.RecoveryCodes.Length);
            Assert.IsTrue(_created.PassedMfa);

            var refreshed = await _service.RefreshTokenAsync(_context, new RefreshTokenRequest { RefreshToken = "old" });
            Assert.IsTrue(refreshed.HasErrors);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task TurnedOnDuringALoginOrRefresh_ThatSessionCannotRefresh(bool refresh)
        {
            // Turns it on after the status was read and before the new token is stored
            _tokens.Setup(r => r.CreateRefreshTokenAsync(It.IsAny<RefreshToken>())).Returns<RefreshToken>(async token =>
            {
                await TurnOnAsync();
                _created = token;
                return new SystemResponse<RefreshToken>(token, "ok");
            });

            var session = refresh
                ? await _service.RefreshTokenAsync(_context, new RefreshTokenRequest { RefreshToken = "old" })
                : await LoginAsync();
            Assert.AreEqual("token", session.Result.Token);

            _created.Id = "2";
            _tokens.Setup(r => r.GetRefreshTokenAsync("refresh")).ReturnsAsync(new SystemResponse<RefreshToken>(_created, "ok"));
            var next = await _service.RefreshTokenAsync(_context, new RefreshTokenRequest { RefreshToken = "refresh" });
            Assert.IsTrue(next.HasErrors);
        }

        [TestMethod]
        public async Task Enable_EndsOtherSessionsAndStartsANewOne()
        {
            var secret = _mfa.CreateSetup(_user.Username).Result.Secret;

            var response = await _service.EnableMfaAsync(_context, _user.Id,
                new EnableMfaRequest { Secret = secret, Code = MfaServiceTests.AppCode(secret) });

            Assert.AreEqual("refresh", response.Result.RefreshToken);
            Assert.AreEqual(10, response.Result.RecoveryCodes.Length);
            _tokens.Verify(r => r.RevokeAllUserTokensAsync(_user.Id, It.IsAny<string>()), Times.Once);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task Enable_SessionFails_StillShowsTheRecoveryCodes(bool throws)
        {
            var create = _tokens.Setup(r => r.CreateRefreshTokenAsync(It.IsAny<RefreshToken>()));
            if (throws)
            {
                create.ThrowsAsync(new TimeoutException());
            }
            else
            {
                create.ReturnsAsync(new SystemResponse<RefreshToken>(true, "down"));
            }
            var secret = _mfa.CreateSetup(_user.Username).Result.Secret;

            var response = await _service.EnableMfaAsync(_context, _user.Id,
                new EnableMfaRequest { Secret = secret, Code = MfaServiceTests.AppCode(secret) });

            Assert.IsFalse(response.HasErrors);
            Assert.IsNull(response.Result.Token);
            Assert.AreEqual(10, response.Result.RecoveryCodes.Length);
        }

        [TestMethod]
        public async Task Enable_InactiveUser_IsRefused()
        {
            _user.IsActive = false;

            var response = await _service.EnableMfaAsync(_context, _user.Id, new EnableMfaRequest { Secret = "x", Code = "123456" });

            Assert.IsTrue(response.HasErrors);
            Assert.AreEqual(0, _storage.Users.Count);
        }
    }
}
