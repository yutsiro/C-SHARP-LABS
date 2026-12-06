using Npgsql;

namespace Truancy;

public sealed class LessonQueueConsumer(LessonQueue queue, ILogger<LessonQueueConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await queue.ConsumeAsync(stoppingToken) == 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(25), stoppingToken);
                }
            }
            catch (NpgsqlException exception) when (exception.IsTransient)
            {
                logger.LogWarning(exception, "Очередь временно недоступна.");
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
    }
}
