using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Threading.Tasks;
using ThriveChurchOfficialAPI.Core;
using ThriveChurchOfficialAPI.Core.Constants;
using ThriveChurchOfficialAPI.Services;

namespace ThriveChurchOfficialAPI.Controllers
{
    /// <summary>
    /// Two-factor login settings of the signed-in user
    /// </summary>
    [Authorize]
    [Route("api/authentication/mfa")]
    [ApiController]
    [Produces("application/json")]
    public class MfaController : ControllerBase
    {
        private const string AdminRole = "Admin";

        private readonly IMfaService _mfaService;
        private readonly IAuthenticationService _authenticationService;

        /// <summary>
        /// Two-factor login Controller Constructor
        /// </summary>
        /// <param name="mfaService">Two-factor login</param>
        /// <param name="authenticationService">Starts the new session once two-factor login is on</param>
        public MfaController(IMfaService mfaService, IAuthenticationService authenticationService)
        {
            _mfaService = mfaService;
            _authenticationService = authenticationService;
        }

        private string UserId => User.FindFirst("userId")?.Value;

        /// <summary>
        /// Get the user's two-factor login status
        /// </summary>
        /// <response code="200">OK - Returns the status</response>
        [HttpGet]
        [ProducesResponseType(typeof(MfaStatusResponse), 200)]
        public async Task<ActionResult<MfaStatusResponse>> GetStatus()
        {
            var response = await _mfaService.GetStatusAsync(UserId);
            if (response.HasErrors)
            {
                return Refused(response.ErrorMessage);
            }

            response.Result.CanSetRequired = User.IsInRole(AdminRole);
            return response.Result;
        }

        /// <summary>
        /// Get a new secret for an authenticator app. Nothing is stored until it is enabled
        /// </summary>
        /// <response code="200">OK - Returns the secret and its QR code</response>
        [HttpPost("setup")]
        [ProducesResponseType(typeof(MfaSetupResponse), 200)]
        public ActionResult<MfaSetupResponse> Setup()
        {
            var response = _mfaService.CreateSetup(User.FindFirst("username")?.Value ?? "admin");
            return response.HasErrors ? Refused(response.ErrorMessage) : response.Result;
        }

        /// <summary>
        /// Turn on two-factor login. The user's other sessions can't be renewed,
        /// but keep working until their access token expires
        /// </summary>
        /// <param name="request">The secret, and a code from the app</param>
        /// <response code="200">OK - Returns recovery codes and a new session</response>
        /// <response code="400">Bad Request - Wrong code</response>
        /// <response code="409">Conflict - It is already on</response>
        [HttpPost("enable")]
        [ProducesResponseType(typeof(LoginResponse), 200)]
        [ProducesResponseType(400)]
        [ProducesResponseType(409)]
        public async Task<ActionResult<LoginResponse>> Enable([FromBody] EnableMfaRequest request)
        {
            var response = await _authenticationService.EnableMfaAsync(HttpContext, UserId, request);
            return response.HasErrors ? Refused(response.ErrorMessage) : response.Result;
        }

        /// <summary>
        /// Turn off two-factor login
        /// </summary>
        /// <param name="request">An app code or a recovery code</param>
        /// <response code="200">OK - It is off</response>
        /// <response code="400">Bad Request - Wrong code</response>
        /// <response code="409">Conflict - It is already off, or required for every account</response>
        [HttpPost("disable")]
        [ProducesResponseType(200)]
        [ProducesResponseType(400)]
        [ProducesResponseType(409)]
        public async Task<ActionResult> Disable([FromBody] MfaCodeRequest request)
        {
            var response = await _mfaService.DisableAsync(UserId, request.Code);
            return response.HasErrors ? Refused(response.ErrorMessage) : Ok(new { message = "Two-factor login is off" });
        }

        /// <summary>
        /// Replace the recovery codes. The old ones stop working
        /// </summary>
        /// <param name="request">An app code or a recovery code</param>
        /// <response code="200">OK - Returns the new codes</response>
        /// <response code="400">Bad Request - Wrong code</response>
        /// <response code="409">Conflict - Two-factor login is off</response>
        [HttpPost("recovery-codes")]
        [ProducesResponseType(typeof(MfaRecoveryCodesResponse), 200)]
        [ProducesResponseType(400)]
        [ProducesResponseType(409)]
        public async Task<ActionResult<MfaRecoveryCodesResponse>> ReplaceRecoveryCodes([FromBody] MfaCodeRequest request)
        {
            var response = await _mfaService.ReplaceRecoveryCodesAsync(UserId, request.Code);
            return response.HasErrors
                ? Refused(response.ErrorMessage)
                : new MfaRecoveryCodesResponse { RecoveryCodes = response.Result };
        }

        /// <summary>
        /// Set whether every account must use two-factor login (Admin only)
        /// </summary>
        /// <param name="request">The setting, and an app code or a recovery code</param>
        /// <response code="200">OK - The setting is saved</response>
        /// <response code="400">Bad Request - Wrong code</response>
        /// <response code="403">Forbidden - Insufficient permissions</response>
        /// <response code="409">Conflict - The admin doesn't have two-factor login on</response>
        [Authorize(Roles = AdminRole)]
        [HttpPut("requirement")]
        [ProducesResponseType(200)]
        [ProducesResponseType(400)]
        [ProducesResponseType(403)]
        [ProducesResponseType(409)]
        public async Task<ActionResult> SetRequirement([FromBody] MfaRequirementRequest request)
        {
            var required = request.Required == true;
            var response = await _mfaService.SetRequiredAsync(UserId, request.Code, required);
            return response.HasErrors ? Refused(response.ErrorMessage) : Ok(new { required });
        }

        /// <summary>
        /// Turn a two-factor error into a response
        /// </summary>
        /// <param name="message">One of the two-factor messages</param>
        /// <param name="wrongCode">Status for a wrong code. Not 401 for a signed-in user, whose session is fine</param>
        internal static ObjectResult Refused(string message, int wrongCode = StatusCodes.Status400BadRequest)
        {
            var status = message switch
            {
                AuthenticationMessages.MfaWrongCode or
                AuthenticationMessages.MfaCodeUsed or
                AuthenticationMessages.MfaAppCodesBroken => wrongCode,

                AuthenticationMessages.MfaAlreadyOn or
                AuthenticationMessages.MfaOff or
                AuthenticationMessages.MfaIsRequired => StatusCodes.Status409Conflict,

                AuthenticationMessages.MfaUnavailable => StatusCodes.Status503ServiceUnavailable,

                _ when message.StartsWith(AuthenticationMessages.MfaTooManyCodes, StringComparison.Ordinal)
                    => StatusCodes.Status429TooManyRequests,

                _ => StatusCodes.Status400BadRequest
            };

            return status == StatusCodes.Status400BadRequest
                ? new BadRequestObjectResult(new { message })
                : new ObjectResult(new { message }) { StatusCode = status };
        }
    }
}
