using ClinicHub.Application.Common.Exceptions;
using ClinicHub.Application.Common.Interfaces;
using ClinicHub.Infrastructure.UnitOfWork.Interfaces;
using MediatR;

namespace ClinicHub.Application.Features.Notifications.Commands.MarkNotificationAsRead
{
    public class MarkNotificationAsReadCommandHandler : IRequestHandler<MarkNotificationAsReadCommand, bool>
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly ICurrentUserService _currentUserService;

        public MarkNotificationAsReadCommandHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService)
        {
            _unitOfWork = unitOfWork;
            _currentUserService = currentUserService;
        }

        public async Task<bool> Handle(MarkNotificationAsReadCommand request, CancellationToken cancellationToken)
        {
            var currentUserId = _currentUserService.UserId;

            var notification = await _unitOfWork.NotificationRepository
                .GetFirstAsync(n => n.Id == request.NotificationId && !n.IsDeleted, cancellationToken);

            if (notification == null)
                throw new NotFoundException("Notification not found.");

            if (notification.UserId != currentUserId)
                throw new BadRequestException("Unauthorized action.");

            if (!notification.IsRead)
            {
                notification.MarkAsRead();
                _unitOfWork.NotificationRepository.Update(notification);
                await _unitOfWork.SaveChangesAsync();
            }

            return true;
        }
    }
}
