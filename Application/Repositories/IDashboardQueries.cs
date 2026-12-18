using Application.Features.Loan.Query;

namespace Application.Repositories.Base
{
    public interface IDashboardQueries
    {
        Task<DashboardSummaryDto> GetAdminDashboardSummaryAsync(CancellationToken cancellationToken);
    }
}
