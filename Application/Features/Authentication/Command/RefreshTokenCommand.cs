using Application.Repositories;
using Application.Repositories.Base;
using Domain.Constants.AppEnum;
using Domain.Models.Common;
using Domain.Models.DTO.Authentication;
using MediatR;
using Microsoft.Extensions.Options;

namespace Application.Features.Authentication.Command
{
    public class RefreshTokenCommand : IRequest<Response<TokenModel>>
    {
        public required RefreshTokenRequest Request { get; set; }

        public class RefreshTokenCommandHandler : IRequestHandler<RefreshTokenCommand, Response<TokenModel>>
        {
            private readonly ITokenService _tokenService;
            private readonly IUserRepository _userRepository;
            private readonly IAuthenticationRepository _authenticationRepository;
            private readonly IHashPassword _hashPassword;
            private readonly IUnitOfWork _unitOfWork;
            private readonly IOptions<JWT> _jwtSettings;

            public RefreshTokenCommandHandler(
                IAuthenticationRepository authenticationRepository,
                ITokenService tokenService,
                IUserRepository userRepository,
                IHashPassword hashPassword,
                IUnitOfWork unitOfWork,
                IOptions<JWT> jwtSettings)
            {
                _tokenService = tokenService;
                _userRepository = userRepository;
                _authenticationRepository = authenticationRepository;
                _hashPassword = hashPassword;
                _unitOfWork = unitOfWork;
                _jwtSettings = jwtSettings;
            }

            public async Task<Response<TokenModel>> Handle(RefreshTokenCommand request, CancellationToken cancellationToken)
            {
                try
                {
                    var tokenInfo = await _tokenService.GetPrincipalFromExpiredToken(request.Request.AccessToken);

                    if (tokenInfo == null)
                    {
                        return new Response<TokenModel>(ResponseResult.ERROR, "Invalid token", null, null);
                    }

                    // Validate user
                    var user = await _userRepository.GetOne(
                        x => x.Id == tokenInfo.UserId,
                        null,
                        null,
                        cancellationToken
                    );

                    if (user is null)
                    {
                        return new Response<TokenModel>(ResponseResult.ERROR, "User not found", null, null);
                    }

                    var authentication = await _authenticationRepository.GetOne(
                        x => x.UserId == user.Id,
                        orderBy: q => q.OrderByDescending(x => x.Version),
                        null,
                        cancellationToken);

                    if (authentication == null || string.IsNullOrEmpty(authentication.HashRefreshToken))
                    {
                        return new Response<TokenModel>(ResponseResult.ERROR, "Authentication record not found", null, null);
                    }

                    if (!await _hashPassword.VerifyPassword(request.Request.RefreshToken, authentication.HashRefreshToken))
                    {
                        return new Response<TokenModel>(ResponseResult.ERROR, "Invalid refresh token", null, null);
                    }

                    if (authentication.IsUsed || authentication.IsRevoked)
                    {
                        authentication.IsRevoked = true;
                        await _authenticationRepository.Update(authentication, cancellationToken);
                        await _unitOfWork.SaveChangesAsync(cancellationToken);

                        return new Response<TokenModel>(ResponseResult.ERROR, "Refresh token has been used or revoked", null, null);
                    }

                    if (authentication.ExpriredDate == null || authentication.ExpriredDate <= DateTime.UtcNow)
                    {
                        return new Response<TokenModel>(ResponseResult.ERROR, "Refresh token has expired", null, null);
                    }

                    if (double.TryParse(tokenInfo.Version, out var tokenVersion) && Math.Abs(tokenVersion - authentication.Version) > 0.0001)
                    {
                        return new Response<TokenModel>(ResponseResult.ERROR, "Token version mismatch", null, null);
                    }

                    // Rotate refresh token
                    authentication.IsUsed = true;
                    await _authenticationRepository.Update(authentication, cancellationToken);

                    var newVersion = authentication.Version + 1;
                    var newAccessToken = await _tokenService.GenerateAccessToken(user, newVersion.ToString());
                    var newRefreshToken = await _tokenService.GenerateRefreshToken(user);
                    var hashedRefreshToken = await _hashPassword.HashPassword(newRefreshToken);

                    await _authenticationRepository.Add(new Domain.Entities.Authentication
                    {
                        UserId = user.Id,
                        HashRefreshToken = hashedRefreshToken,
                        Version = newVersion,
                        ExpriredDate = DateTime.UtcNow.AddDays(7)
                    }, cancellationToken);

                    await _unitOfWork.SaveChangesAsync(cancellationToken);

                    return new Response<TokenModel>(ResponseResult.SUCCESS, "Token refreshed successfully", new TokenModel
                    {
                        AccessToken = newAccessToken,
                        RefreshToken = newRefreshToken,
                        TokenType = "Bearer",
                        ExpiresIn = _jwtSettings.Value.ExpiresIn
                    }, null);
                }
                catch (Exception ex)
                {
                    return new Response<TokenModel>(ResponseResult.ERROR, ex.Message, null, null);
                }
            }
        }
    }
}