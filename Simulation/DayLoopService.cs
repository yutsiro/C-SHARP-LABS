using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Truancy;

public sealed class DayLoopService(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    bool resume) : BackgroundService
{
    private static readonly TimeSpan DayInterval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var session = scope.ServiceProvider.GetRequiredService<SemesterSessionService>();
            await session.InitializeAsync(resume, stoppingToken);
            var simulator = session.Simulator;

            while (!simulator.Finished && !stoppingToken.IsCancellationRequested)
            {
                await session.AdvanceDayAsync(stoppingToken);
                Console.WriteLine(
                    $"День {simulator.Day}: всего {simulator.TotalPleasure}, в среднем {simulator.AveragePleasure:F2}");

                if (!simulator.Finished)
                {
                    await Task.Delay(DayInterval, stoppingToken);
                }
            }

            if (simulator.Expelled)
            {
                Console.WriteLine($"Студент вылетел на дне {simulator.ExpulsionDay}. Остановка.");
            }
            else if (simulator.Finished)
            {
                Console.WriteLine("Семестр завершён.");
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            Environment.ExitCode = 1;
        }
        finally
        {
            lifetime.StopApplication();
        }
    }
}
