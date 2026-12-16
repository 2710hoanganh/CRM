using Domain.Entities.Base;


namespace Domain.Entities
{
    public class Authentication : BaseEntity
    {
        public int UserId { get; set; }
        public string? HashRefreshToken { get; set; }
        public double Version { get; set; } = 1.0;
        public DateTime? ExpriredDate { get; set; }
        public bool IsUsed { get; set; } = false;
        public bool IsRevoked { get; set; } = false;
    }
}