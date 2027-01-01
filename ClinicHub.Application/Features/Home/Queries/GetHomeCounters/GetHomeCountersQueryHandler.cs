using ClinicHub.Application.Common.Interfaces;
using ClinicHub.Application.Features.Home.DTOs;
using ClinicHub.Application.Features.Notifications.Queries.GetNotificationsCount;
using ClinicHub.Domain.Common;
using ClinicHub.Domain.Enums;
using ClinicHub.Infrastructure.UnitOfWork.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ClinicHub.Application.Features.Home.Queries.GetHomeCounters
{
    public class GetHomeCountersQueryHandler : IRequestHandler<GetHomeCountersQuery, HomeCountersDto>
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly ICurrentUserService _currentUserService;
        private readonly IMediator _mediator;

        public GetHomeCountersQueryHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService, IMediator mediator)
        {
            _unitOfWork = unitOfWork;
            _currentUserService = currentUserService;
            _mediator = mediator;
        }

        public async Task<HomeCountersDto> Handle(GetHomeCountersQuery request, CancellationToken cancellationToken)
        {
            var userId = _currentUserService.UserId;

            var notificationsCount = await _mediator.Send(new GetNotificationsCountQuery(), cancellationToken);

            var today = BaseEntity.AppNow.Date;
            var appointmentsCount = await _unitOfWork.AppointmentRepository
                .GetAllAsync(a => a.BookedByUserId == userId
                    && a.AppointmentDate >= today
                    && (a.Status == AppointmentStatus.Pending
                        || a.Status == AppointmentStatus.Accepted
                        || a.Status == AppointmentStatus.Confirmed))
                .CountAsync(cancellationToken);

            var conversationIds = await _unitOfWork.ConversationRepository
                .GetAllAsync(c => c.InitiatorId == userId || c.RecipientId == userId)
                .Select(c => c.Id)
                .ToListAsync(cancellationToken);

            var unreadMessagesCount = conversationIds.Count == 0
                ? 0
                : await _unitOfWork.MessageRepository
                    .GetAllAsync(m => conversationIds.Contains(m.ConversationId)
                        && m.SenderId != userId
                        && m.Status != MessageStatus.Read)
                    .CountAsync(cancellationToken);

            return new HomeCountersDto
            {
                NotificationsCount = notificationsCount,
                AppointmentsCount = appointmentsCount,
                UnreadMessagesCount = unreadMessagesCount
            };
        }
    }
}
