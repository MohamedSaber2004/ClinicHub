using ClinicHub.Domain.Common;
using ClinicHub.Application.Common.Exceptions;
using ClinicHub.Application.Common.Interfaces;
using ClinicHub.Application.Common.Options;
using ClinicHub.Application.Localization;
using ClinicHub.Domain.Entities;
using ClinicHub.Domain.Enums;
using ClinicHub.Infrastructure.UnitOfWork.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClinicHub.Application.Features.ClinicPayouts.Commands.RequestClinicPayout;

public class RequestClinicPayoutCommandHandler
    : IRequestHandler<RequestClinicPayoutCommand, ClinicPayoutRequestResultDto>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly IClinicLedgerService _ledger;
    private readonly PayoutSettings _payoutSettings;

    public RequestClinicPayoutCommandHandler(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUserService,
        IClinicLedgerService ledger,
        IOptions<PayoutSettings> payoutSettings)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
        _ledger = ledger;
        _payoutSettings = payoutSettings.Value;
    }

    public async Task<ClinicPayoutRequestResultDto> Handle(
        RequestClinicPayoutCommand request,
        CancellationToken cancellationToken)
    {
        var clinicId = _currentUserService.CurrentClinicId
            ?? throw new ForbiddenException(LocalizationKeys.ClinicMessages.ClinicNotFound.Value);

        var account = await _unitOfWork.GetRepository<ClinicPayoutAccount, Guid>()
            .GetAllAsync(a => a.ClinicId == clinicId && a.Status == PayoutAccountStatus.Verified)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new BadRequestException("يجب توثيق حساب التحويل البنكي قبل طلب صرف الأرباح.");

        var setting = await _unitOfWork.GetRepository<PlatformSetting, Guid>()
            .GetAllAsync(s => !s.IsDeleted)
            .OrderBy(s => s.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        var minAmount = setting?.MinimumPayoutAmount ?? _payoutSettings.MinimumPayoutAmount;
        if (request.Amount < minAmount)
            throw new BadRequestException($"الحد الأدنى لطلب السحب هو {minAmount:0.##} ج.");

        var fee = request.PayoutType == PayoutType.Instant
            ? Math.Round(_payoutSettings.InstantPayoutFixedFee + (request.Amount * _payoutSettings.InstantPayoutFeePercent / 100m), 2)
            : 0m;

        var netAmount = request.Amount - fee;
        if (netAmount <= 0)
            throw new BadRequestException("صافي المبلغ بعد خصم رسوم التحويل الفوري يجب أن يكون أكبر من صفر.");

        var now = EgyptTime.Now;
        var availableBalance = await _unitOfWork.GetRepository<ClinicLedgerEntry, Guid>()
            .GetAllAsync(e => e.ClinicId == clinicId && e.Status == LedgerEntryStatus.Available && e.AvailableAt <= now)
            .SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;

        if (availableBalance < request.Amount)
            throw new BadRequestException("الرصيد المتاح غير كافٍ لإتمام طلب السحب.");

        var prefix = request.PayoutType == PayoutType.Instant ? "INST" : "REQ";
        var today = EgyptTime.Now.Date;
        var sequence = await _unitOfWork.GetRepository<PayoutBatch, Guid>()
            .GetAllAsync(b => b.CreatedAt >= today)
            .CountAsync(cancellationToken) + 1;

        var batchCode = $"{prefix}-{today:yyyy-MM-dd}-{sequence:00}";
        var batch = PayoutBatch.Create(batchCode, today, now, _currentUserService.UserId);

        var itemId = Guid.NewGuid();
        var reserved = await _ledger.ReserveForPayoutItemAsync(clinicId, itemId, cancellationToken);
        if (reserved < minAmount)
        {
            await _ledger.ReleasePayoutItemAsync(itemId, cancellationToken);
            throw new BadRequestException("الرصيد المتاح القابل للحجز أقل من الحد الأدنى للسحب.");
        }

        var item = batch.AddItem(
            clinicId,
            account.Id,
            request.Amount,
            "EGP",
            itemId,
            request.PayoutType,
            fee,
            netAmount);

        await _unitOfWork.GetRepository<PayoutBatch, Guid>().AddAsync(batch);
        await _unitOfWork.SaveChangesAsync();

        return new ClinicPayoutRequestResultDto
        {
            ItemId = item.Id,
            BatchId = batch.Id,
            BatchCode = batch.Code,
            Amount = item.Amount,
            FeeAmount = item.FeeAmount,
            NetAmount = item.NetAmount,
            Currency = item.Currency,
            PayoutType = item.PayoutType,
            Status = item.Status
        };
    }
}
