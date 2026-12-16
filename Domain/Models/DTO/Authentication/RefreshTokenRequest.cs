namespace Domain.Models.DTO.Authentication
{
    public class RefreshTokenRequest
    {
        public required string RefreshToken { get; set; }
        public required string AccessToken { get; set; }
    }
}
