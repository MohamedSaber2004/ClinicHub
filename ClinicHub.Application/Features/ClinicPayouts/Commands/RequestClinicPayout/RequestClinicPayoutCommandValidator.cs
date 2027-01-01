using FluentValidation;

namespace ClinicHub.Application.Features.ClinicPayouts.Commands.RequestClinicPayout;

public class RequestClinicPayoutCommandValidator : AbstractValidator<RequestClinicPayoutCommand>
{
    public RequestClinicPayoutCommandValidator()
    {
        RuleFor(x => x.Amount)
            .GreaterThan(0)
            .WithMessage("المبلغ المطلوب يجب أن يكون أكبر من صفر.");

        RuleFor(x => x.PayoutType)
            .IsInEnum()
            .WithMessage("نوع التحويل غير صالح.");
    }
}
