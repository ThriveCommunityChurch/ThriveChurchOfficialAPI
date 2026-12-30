using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System.Security.Claims;
using System.Threading.Tasks;
using ThriveChurchOfficialAPI.Controllers;
using ThriveChurchOfficialAPI.Core;
using ThriveChurchOfficialAPI.Core.Constants;
using ThriveChurchOfficialAPI.Services;

namespace ThriveChurchOfficialAPI.Tests.Controllers
{
    [TestClass]
    public class MfaControllerTests
    {
        private readonly Mock<IMfaService> _mfa = new();
        private readonly Mock<IAuthenticationService> _authentication = new();

        private MfaController Controller(params Claim[] claims) => new(_mfa.Object, _authentication.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("userId", "42"), .. claims], "test"))
                }
            }
        };

        [TestMethod]
        [DataRow("Admin", true)]
        [DataRow("Editor", false)]
        public async Task GetStatus_OnlyAdminsCanSetRequired(string role, bool expected)
        {
            _mfa.Setup(m => m.GetStatusAsync("42")).ReturnsAsync(new SystemResponse<MfaStatusResponse>(new MfaStatusResponse(), "ok"));

            var result = await Controller(new Claim(ClaimTypes.Role, role)).GetStatus();

            Assert.AreEqual(expected, result.Value.CanSetRequired);
        }

        [TestMethod]
        [DataRow(AuthenticationMessages.MfaWrongCode, 400)]
        [DataRow(AuthenticationMessages.MfaCodeUsed, 400)]
        [DataRow(AuthenticationMessages.MfaOff, 409)]
        [DataRow(AuthenticationMessages.MfaIsRequired, 409)]
        [DataRow(AuthenticationMessages.MfaTooManyCodes + " 15 minutes.", 429)]
        [DataRow(AuthenticationMessages.MfaUnavailable, 503)]
        public async Task Disable_MapsErrors(string message, int status)
        {
            _mfa.Setup(m => m.DisableAsync("42", "123456")).ReturnsAsync(new SystemResponse<string>(true, message));

            var result = await Controller().Disable(new MfaCodeRequest { Code = "123456" });

            Assert.AreEqual(status, ((ObjectResult)result).StatusCode);
        }

        [TestMethod]
        [DataRow(AuthenticationMessages.LoginFailed, 401)]
        [DataRow(AuthenticationMessages.MfaWrongCode, 401)]
        [DataRow(AuthenticationMessages.MfaTooManyCodes + " 15 minutes.", 429)]
        [DataRow(AuthenticationMessages.MfaUnavailable, 503)]
        public async Task Login_MapsErrors(string message, int status)
        {
            var request = new LoginRequest();
            var controller = new AuthenticationController(_authentication.Object)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
            _authentication.Setup(a => a.LoginAsync(It.IsAny<HttpContext>(), request))
                .ReturnsAsync(new SystemResponse<LoginResponse>(true, message));

            var result = await controller.Login(request);

            Assert.AreEqual(status, ((ObjectResult)result.Result).StatusCode);
        }
    }
}
