using ClinicHub.Application.Common.Interfaces;
using ClinicHub.Domain.Entities;
using ClinicHub.Persistence.Interceptors;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicHub.Persistence
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddPersistenceServices(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddScoped<RealtimeInvalidationInterceptor>();

            services.AddDbContext<ClinicHubContext>((serviceProvider, options) =>
            {
                options.UseSqlServer(configuration.GetConnectionString("CareClinicHubDb"),
                    x => x.UseNetTopologySuite());
                options.AddInterceptors(serviceProvider.GetRequiredService<RealtimeInvalidationInterceptor>());
            });

            services.AddScoped<IClinicHubContext>(provider => provider.GetRequiredService<ClinicHubContext>());

            return services;
        }
    }
}
