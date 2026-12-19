using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PaymentHub.Core.DTO.Request;
using PaymentHub.Core.DTO.Response;
using PaymentHub.Core.Exceptions;
using PaymentHub.Domain.Common;
using PaymentHub.Infrastructure.Security;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace PaymentHub.Controllers
{
    [ApiController]
    [Route("api/auth")]
    public class AuthController : ControllerBase
    {
        private readonly UserManager<IdentityUser> _users;
        private readonly SignInManager<IdentityUser> _signIn;
        private readonly JwtTokenService _tokens;

        public AuthController(UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn, JwtTokenService tokens)
        {
            _users = users;
            _signIn = signIn;
            _tokens = tokens;
        }

        // Checks the password and returns a signed token. Five wrong passwords lock the account for 15 minutes.
        [HttpPost("login")]
        [AllowAnonymous]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            var user = await _users.FindByNameAsync(request.Username ?? string.Empty);
            if (user is null)
            {
                throw InvalidLogin();
            }

            var result = await _signIn.CheckPasswordSignInAsync(user, request.Password ?? string.Empty, lockoutOnFailure: true);
            if (!result.Succeeded)
            {
                throw InvalidLogin();
            }

            var roles = await _users.GetRolesAsync(user);
            var (token, expiresAt) = _tokens.CreateToken(user, roles);

            return Ok(new Response<LoginResponse>(new LoginResponse
            {
                AccessToken = token,
                ExpiresAt = expiresAt,
                UserName = user.UserName,
                Roles = roles.ToList(),
            }) { Code = StatusCodes.Status200OK });
        }

        // The same message for an unknown user and a wrong password, so the endpoint does not reveal which usernames exist.
        private static ApiException InvalidLogin() =>
            new("Invalid username or password.", 401, HttpStatusCode.Unauthorized);
    }
}
