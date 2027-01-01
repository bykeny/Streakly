namespace HabitGoalTrackerApp.Services.Background;

public interface INotificationDispatchService
{
    Task<int> ProcessDueNotificationsAsync(CancellationToken cancellationToken = default);
}
