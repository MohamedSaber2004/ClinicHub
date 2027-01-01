using Asp.Versioning;
using ClinicHub.API.Filters;
using ClinicHub.API.Routes;
using ClinicHub.Application.Features.Home.Queries.GetHomeCounters;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ClinicHub.API.Controllers.Version1
{
    [ApiVersion("1.0")]
    [RoleAuthorize]
    public class HomeController : BaseApiController
    {
        public HomeController(IMediator mediator) : base(mediator)
        {
        }

        /// <summary>
        /// Get the home screen counters: unread notifications, upcoming active appointments and unread conversation messages.
        /// </summary>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        [HttpGet]
        [Route(ApiRoutes.Home.Counters)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetCounters(CancellationToken cancellationToken)
        {
            var result = await _mediator.Send(new GetHomeCountersQuery(), cancellationToken);
            return Ok(result);
        }
    }
}
