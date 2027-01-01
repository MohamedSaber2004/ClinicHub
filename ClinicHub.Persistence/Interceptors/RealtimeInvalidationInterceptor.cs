using ClinicHub.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ClinicHub.Persistence.Interceptors;

/// <summary>
/// Global EF Core interceptor that broadcasts a unified Pusher "data-changed" event
/// after any successful database write (MediatR commands, webhooks, or Hangfire jobs).
/// </summary>
public class RealtimeInvalidationInterceptor : SaveChangesInterceptor
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<RealtimeInvalidationInterceptor> _logger;

    private static readonly HashSet<string> IgnoredEntities = new(StringComparer.OrdinalIgnoreCase)
    {
        "RefreshToken",
        "UserToken",
        "DeviceToken"
    };

    private List<PendingChange> _pendingChanges = [];

    public RealtimeInvalidationInterceptor(
        IServiceProvider serviceProvider,
        ILogger<RealtimeInvalidationInterceptor> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        _pendingChanges = CollectChanges(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        if (result > 0 && _pendingChanges.Count > 0)
        {
            var changes = _pendingChanges;
            _pendingChanges = [];
            await BroadcastAsync(changes);
        }
        else
        {
            _pendingChanges = [];
        }

        return await base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    private static List<PendingChange> CollectChanges(DbContext? context)
    {
        if (context is null)
            return [];

        var list = new List<PendingChange>();
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
                continue;

            var entityName = entry.Entity.GetType().Name;
            if (IgnoredEntities.Contains(entityName))
                continue;

            var clinicId = TryGetGuidProperty(entry, "ClinicId");
            var doctorId = TryGetGuidProperty(entry, "DoctorId");
            list.Add(new PendingChange(entityName, clinicId, doctorId));
        }

        return list;
    }

    private static Guid? TryGetGuidProperty(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, string propName)
    {
        var prop = entry.Metadata.FindProperty(propName);
        if (prop is null)
            return null;

        var val = entry.Property(propName).CurrentValue;
        return val is Guid g && g != Guid.Empty ? g : null;
    }

    private async Task BroadcastAsync(List<PendingChange> changes)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var pusher = scope.ServiceProvider.GetService<IPusherService>();
            if (pusher is null)
                return;

            var entities = changes.Select(c => c.Entity).Distinct().ToArray();
            var payload = new
            {
                entities,
                timestamp = DateTime.UtcNow
            };

            var channels = new HashSet<string> { "admin-global" };
            foreach (var c in changes)
            {
                if (c.ClinicId.HasValue)
                    channels.Add($"clinic-{c.ClinicId.Value}");
                if (c.DoctorId.HasValue)
                    channels.Add($"doctor-{c.DoctorId.Value}");
            }

            foreach (var channel in channels)
            {
                await pusher.TriggerEventAsync(channel, "data-changed", payload);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to broadcast real-time Pusher invalidation event.");
        }
    }

    private sealed record PendingChange(string Entity, Guid? ClinicId, Guid? DoctorId);
}
