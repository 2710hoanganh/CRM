using MediatR;
using Domain.Constants.AppEnum;
using Domain.Entities;
using System.ComponentModel.DataAnnotations;
using Application.Repositories;
using Application.Repositories.Base;
using Application.Services;
using Domain.Models.Common;

namespace Application.Features.Loan.Command
{
    public class PayLoanCommand : IRequest<Response<bool>>
    {
        [Required]
        public int UserRepaymentId { get; set; }

        [Required]
        public decimal AmountToPay { get; set; }

        public string? ReferenceNumber { get; set; }
    }

    public class PayLoanCommandHandler : IRequestHandler<PayLoanCommand, Response<bool>>
    {
        private readonly IUserRepaymentRepository _userRepaymentRepository;
        private readonly ILoanRepository _loanRepository;
        private readonly ILoanTransactionRepository _loanTransactionRepository;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IRedisService _redisService;

        public PayLoanCommandHandler(
            IUserRepaymentRepository userRepaymentRepository,
            ILoanRepository loanRepository,
            IRedisService redisService,
            ILoanTransactionRepository loanTransactionRepository,
            IUnitOfWork unitOfWork)
        {
            _userRepaymentRepository = userRepaymentRepository;
            _loanRepository = loanRepository;
            _redisService = redisService;
            _loanTransactionRepository = loanTransactionRepository;
            _unitOfWork = unitOfWork;
        }

        public async Task<Response<bool>> Handle(PayLoanCommand request, CancellationToken cancellationToken)
        {
            var lockKey = $"lock:pay-loan:repayment:{request.UserRepaymentId}";
            var lockValue = Guid.NewGuid().ToString();
            var lockAcquired = false;

            try
            {
                lockAcquired = await _redisService.ExistsAsync(lockKey);
                if (lockAcquired == true)
                {
                    return new Response<bool>(ResponseResult.ERROR, "Transactions on going", false, null);
                }

                // if not lock set new lock
                await _redisService.SetAsync(lockKey, lockValue, TimeSpan.FromSeconds(10));

                var userRepayment = await _userRepaymentRepository.GetById(request.UserRepaymentId, cancellationToken);

                if (userRepayment == null)
                {
                    throw new Exception("UserRepayment not found.");
                }

                var loan = await _loanRepository.GetById(userRepayment.LoanId, cancellationToken);

                if (userRepayment.Status == (int)UserRepatmentStatus.Paid)
                {
                    throw new Exception("This repayment is already paid.");
                }
                decimal remainingAmountToPay = request.AmountToPay;

                decimal penaltyRemaining = Math.Max(0, userRepayment.PenaltyAmount - userRepayment.PaidAmount);
                decimal amountForPenalty = Math.Min(remainingAmountToPay, penaltyRemaining);
                remainingAmountToPay -= amountForPenalty;

                decimal interestRemaining = Math.Max(0, userRepayment.InterestAmount - Math.Max(0, userRepayment.PaidAmount - userRepayment.PenaltyAmount));
                decimal amountForInterest = Math.Min(remainingAmountToPay, interestRemaining);
                remainingAmountToPay -= amountForInterest;

                decimal principalRemaining = Math.Max(0, userRepayment.PrincipalAmount - Math.Max(0, userRepayment.PaidAmount - userRepayment.PenaltyAmount - userRepayment.InterestAmount));
                decimal amountForPrincipal = Math.Min(remainingAmountToPay, principalRemaining);
                remainingAmountToPay -= amountForPrincipal;

                decimal totalRequired = userRepayment.PenaltyAmount + userRepayment.InterestAmount + userRepayment.PrincipalAmount;

                userRepayment.PaidAmount += (request.AmountToPay - remainingAmountToPay);
                loan.Paid += (request.AmountToPay - remainingAmountToPay);

                if (userRepayment.PaidAmount >= totalRequired)
                {
                    userRepayment.Status = (int)UserRepatmentStatus.Paid;
                }
                else
                {
                    userRepayment.Status = (int)UserRepatmentStatus.Partial;
                }

                var transaction = new LoanTransaction
                {
                    LoanId = loan.Id,
                    Amount = request.AmountToPay - remainingAmountToPay,
                    TransactionType = (int)TransactionType.Repayment,
                    ReferenceNumber = request.ReferenceNumber
                };

                await _loanTransactionRepository.Add(transaction, cancellationToken);
                await _userRepaymentRepository.Update(userRepayment, cancellationToken);
                await _loanRepository.Update(loan, cancellationToken);

                await _unitOfWork.SaveChangesAsync(cancellationToken);

                return new Response<bool>(ResponseResult.SUCCESS, null, true, null);
            }
            catch (Exception ex)
            {
                return new Response<bool>(ResponseResult.ERROR, ex.Message, false, null);
            }
            finally
            {
                await _redisService.RemoveAsync(lockKey);
            }
        }
    }
}
