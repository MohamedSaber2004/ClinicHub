using ClinicHub.Domain.Common;
using ClinicHub.Domain.Enums;

namespace ClinicHub.Application.Features.Subscriptions.DTOs
{
    public class SubscriptionDto
    {
        public Guid Id { get; set; }
        public Guid ClinicId { get; set; }
        public string? ClinicName { get; set; }
        public Guid PlanId { get; set; }
        public string? PlanName { get; set; }
        public int? MaxDoctors { get; set; }
        public int? MaxStaff { get; set; }
        public SubscriptionPlan Period { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public SubscriptionStatus Status { get; set; }
        public decimal Amount { get; set; }
        public DateTime? PaidAt { get; set; }
        public bool IsActive => Status == SubscriptionStatus.Active && EndDate > EgyptTime.Now;
        public List<string>? Permissions { get; set; }

        // Cancellation & refund history
        public DateTime? CancelledAt { get; set; }
        public SubscriptionCancellationSource? CancellationSource { get; set; }
        public decimal RefundAmount { get; set; }
        public PaymentRefundStatus RefundStatus { get; set; } = PaymentRefundStatus.None;
    }
}
