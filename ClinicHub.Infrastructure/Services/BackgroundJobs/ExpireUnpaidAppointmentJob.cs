using ClinicHub.Domain.Enums;
using ClinicHub.Infrastructure.UnitOfWork.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ClinicHub.Infrastructure.Services.BackgroundJobs;

/// <summary>
/// Exact-time Hangfire job scheduled when an appointment is accepted.
/// If the appointment is still unpaid (Status == Accepted) when its start time arrives,
/// it is automatically cancelled so the slot is released for other patients.
/// </summary>
public class ExpireUnpaidAppointmentJob
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<ExpireUnpaidAppointmentJob> _logger;

    public ExpireUnpaidAppointmentJob(IServiceProvider serviceProvider, ILogger<ExpireUnpaidAppointmentJob> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public async Task ExpireIfUnpaidAsync(Guid appointmentId, CancellationToken cancellationToken)
    {
        await using var scope = _serviceProvider.CreateAsyncScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var appointment = await unitOfWork.AppointmentRepository
            .GetFirstWithIncluding(a => a.Id == appointmentId)
            .FirstOrDefaultAsync(cancellationToken);

        if (appointment is null)
            return;

        if (appointment.Status != AppointmentStatus.Accepted)
            return;

        if (appointment.CheckedInAt.HasValue)
            return;

        appointment.Cancel("انتهت صلاحية الموعد لعدم إتمام الدفع قبل موعد الزيارة");
        await unitOfWork.SaveChangesAsync();

        _logger.LogInformation(
            "Appointment {AppointmentId} expired automatically due to unpaid status at start time.",
            appointmentId);
    }
}
