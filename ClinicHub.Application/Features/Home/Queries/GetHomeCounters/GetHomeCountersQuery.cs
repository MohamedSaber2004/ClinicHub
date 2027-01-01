using ClinicHub.Application.Features.Home.DTOs;
using MediatR;

namespace ClinicHub.Application.Features.Home.Queries.GetHomeCounters
{
    public class GetHomeCountersQuery : IRequest<HomeCountersDto>
    {
    }
}
