using Domain.Entities;
using Domain.Models.Common;
namespace Application.Repositories.Base
{
    public interface ITokenService
    {
        Task<string> GenerateAccessToken(User user, string? version);
        Task<string> GenerateRefreshToken(User user);
        Task<TokenParseInfo> GetPrincipalFromExpiredToken(string accessToken);
    }
}