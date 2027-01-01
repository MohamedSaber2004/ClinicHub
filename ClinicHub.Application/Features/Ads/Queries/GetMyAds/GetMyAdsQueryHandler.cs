using ClinicHub.Domain.Common;
using ClinicHub.Application.Common.Interfaces;
using ClinicHub.Application.Features.Ads.DTOs;
using ClinicHub.Domain.Entities;
using ClinicHub.Domain.Enums;
using ClinicHub.Infrastructure.Services.Interfaces;
using ClinicHub.Infrastructure.UnitOfWork.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ClinicHub.Application.Features.Ads.Queries.GetMyAds;

public class GetMyAdsQueryHandler : IRequestHandler<GetMyAdsQuery, List<AdDto>>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly IPaymobService _paymobService;
    private readonly IBackgroundJobScheduler _jobScheduler;

    public GetMyAdsQueryHandler(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUserService,
        IPaymobService paymobService,
        IBackgroundJobScheduler jobScheduler)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
        _paymobService = paymobService;
        _jobScheduler = jobScheduler;
    }

    public async Task<List<AdDto>> Handle(GetMyAdsQuery request, CancellationToken cancellationToken)
    {
        if (_currentUserService.CurrentClinicId != request.ClinicId)
            return new List<AdDto>();

        var query = _unitOfWork.GetRepository<Advertisement, Guid>()
            .GetAllAsync(a => a.ClinicId == request.ClinicId);

        if (request.Status.HasValue)
            query = query.Where(a => a.Status == request.Status.Value);

        var ads = await query
            .Include(a => a.AdPackage)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync(cancellationToken);

        var pendingAds = ads.Where(a => a.Status == AdvertisementStatus.PendingPayment && a.PaymentId.HasValue).ToList();
        if (pendingAds.Count > 0)
        {
            var paymentIds = pendingAds.Select(a => a.PaymentId!.Value).Distinct().ToList();
            var payments = await _unitOfWork.PaymentRepository
                .GetAllAsync(p => paymentIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, cancellationToken);

            var adRepo = _unitOfWork.GetRepository<Advertisement, Guid>();
            var changed = false;

            foreach (var ad in pendingAds)
            {
                if (!payments.TryGetValue(ad.PaymentId!.Value, out var payment))
                    continue;

                if (payment.Status == PaymentStatus.Paid)
                {
                    ad.Activate(EgyptTime.Now, ad.DurationDays);
                    adRepo.Update(ad);
                    await _jobScheduler.ScheduleAdExpirationAsync(ad.Id, ad.EndDate);
                    changed = true;
                    continue;
                }

                if (payment.Status is PaymentStatus.Pending or PaymentStatus.Processing
                    && !string.IsNullOrWhiteSpace(payment.PaymobOrderId))
                {
                    try
                    {
                        var orderStatus = await _paymobService.GetOrderPaymentStatusAsync(payment.PaymobOrderId, cancellationToken);
                        if (orderStatus.Found && orderStatus.Paid)
                        {
                            payment.MarkAsPaid(payment.PaymobTransactionId ?? payment.PaymobOrderId ?? string.Empty, payment.PaymentMethod);
                            _unitOfWork.PaymentRepository.Update(payment);
                            ad.Activate(EgyptTime.Now, ad.DurationDays);
                            adRepo.Update(ad);
                            await _jobScheduler.ScheduleAdExpirationAsync(ad.Id, ad.EndDate);
                            changed = true;
                        }
                    }
                    catch
                    {
                        // Ignore gateway errors during listing; webhook or next refresh will reconcile.
                    }
                }
            }

            if (changed)
            {
                await _unitOfWork.SaveChangesAsync();
            }
        }

        return ads.Select(a => new AdDto
        {
            Id = a.Id,
            PackageId = a.AdPackageId ?? Guid.Empty,
            PackageNameAr = a.AdPackage?.NameAr ?? a.AdPackage?.Name,
            DurationDays = a.DurationDays,
            Amount = a.AmountPaid,
            Currency = a.Currency,
            Status = a.Status,
            StartDate = a.StartDate,
            EndDate = a.EndDate,
            CreatedAt = a.CreatedAt,
            ImageUrl = a.ImageUrl
        }).ToList();
    }
}
