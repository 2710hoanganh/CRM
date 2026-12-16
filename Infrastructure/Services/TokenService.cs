using Application.Repositories.Base;
using Domain.Entities;
using Domain.Models.Common;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
namespace Infrastructure.Services
{
    public class TokenService : ITokenService
    {
        private readonly IOptions<JWT> _jwtSettings;
        public TokenService(IOptions<JWT> jwtSettings)
        {
            _jwtSettings = jwtSettings;
        }

        public Task<string> GenerateAccessToken(User user, string? version)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.Name, user.FirstName + " " + user.LastName),
                new Claim(ClaimTypes.Email, user.Email),
                new Claim(ClaimTypes.Role, user.Role.ToString()),
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Version, version ?? "1.0")
            };

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.Value.Key ?? string.Empty));
            var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
            var token = new JwtSecurityToken(
                _jwtSettings.Value.Issuer,
                _jwtSettings.Value.Audience,
                claims,
                expires: DateTime.Now.AddHours(_jwtSettings.Value.ExpiresIn),
                signingCredentials: credentials
            );
            return Task.FromResult(new JwtSecurityTokenHandler().WriteToken(token));
        }

        public Task<string> GenerateRefreshToken(User user)
        {
            var refreshToken = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(refreshToken);
            }
            return Task.FromResult(Convert.ToBase64String(refreshToken));
        }

        public Task<TokenParseInfo> GetPrincipalFromExpiredToken(string accessToken)
        {
            //TokenValidationParameters build-in of jwt framework use setting which gonna validate optional
            var tokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = false, // Quan trọng: bỏ qua check hết hạn
                ValidateIssuerSigningKey = true,
                ValidIssuer = _jwtSettings.Value.Issuer ?? string.Empty, //setting
                ValidAudience = _jwtSettings.Value.Audience ?? string.Empty, //setting
                IssuerSigningKey = new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes(_jwtSettings.Value.Key ?? string.Empty))//setting
            };

            var tokenHandler = new JwtSecurityTokenHandler();
            try
            {
                var principal = tokenHandler.ValidateToken(accessToken, tokenValidationParameters, out var securityToken);
                if (securityToken is not JwtSecurityToken jwtToken ||
                    !jwtToken.Header.Alg.Equals(SecurityAlgorithms.HmacSha256, StringComparison.InvariantCultureIgnoreCase))
                {
                    return Task.FromResult<TokenParseInfo?>(null);
                }

                var userIdClaim = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!int.TryParse(userIdClaim, out var userId))
                {
                    return Task.FromResult<TokenParseInfo?>(null);
                }

                var versionClaim = principal.FindFirst(ClaimTypes.Version)?.Value;
                return Task.FromResult<TokenParseInfo?>(new TokenParseInfo
                {
                    UserId = userId,
                    Version = versionClaim ?? "1.0"
                });
            }
            catch
            {
                return Task.FromResult<TokenParseInfo?>(null);
            }
        }
    }
}