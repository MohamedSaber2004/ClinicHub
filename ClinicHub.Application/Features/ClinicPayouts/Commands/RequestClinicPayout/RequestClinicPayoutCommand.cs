using ClinicHub.Application.Features.ClinicPayouts.DTOs;
using ClinicHub.Domain.Enums;
using MediatR;

namespace ClinicHub.Application.Features.ClinicPayouts.Commands.RequestClinicPayout;

public class RequestClinicPayoutCommand : IRequest<ClinicPayoutRequestResultDto>
{
    public decimal Amount { get; set; }
    public PayoutType PayoutType { get; set; } = PayoutType.Standard;
}

public class ClinicPayoutRequestResultDto
{
    public Guid ItemId { get; set; }
    public Guid BatchId { get; set; }
    public string BatchCode { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal FeeAmount { get; set; }
    public decimal NetAmount { get; set; }
    public string Currency { get; set; } = "EGP";
    public PayoutType PayoutType { get; set; }
    public PayoutItemStatus Status { get; set; }
}
