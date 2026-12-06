using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Truancy;

var modes = args.Where(arg => arg is "--console" or "--host" or "--continue").ToArray();
if (modes.Length > 1)
{
    Console.Error.WriteLine("Выберите один режим: --console, --host или --continue.");
    return;
}

var mode = modes.SingleOrDefault();
if (mode is "--console")
{
    var simulator = LocalSemesterSession.CreateSimulator(new ReconStrategy(), SemesterSimulator.SemesterDays);
    while (!simulator.Finished)
    {
        simulator.AdvanceDay();
    }

    Console.WriteLine($"Итого за семестр: {simulator.TotalPleasure}, в среднем {simulator.AveragePleasure:F2}");
    return;
}

using var host = Host.CreateDefaultBuilder(args.Where(arg => arg != mode).ToArray())
    .ConfigureLogging(logging => logging.AddFilter("Microsoft", LogLevel.Error))
    .ConfigureServices((context, services) =>
    {
        services.AddScoped<ISkipStrategy, ReconStrategy>();
        if (mode is "--host")
        {
            services.AddScoped<ISemesterSession, LocalSemesterSession>();
        }
        else
        {
            var connectionString = context.Configuration["ConnectionStrings:Truancy"]
                ?? throw new InvalidOperationException("Задайте строку подключения ConnectionStrings__Truancy.");
            services.AddDbContext<SemesterDbContext>(options => options.UseNpgsql(connectionString));
            services.AddScoped<ISemesterSession, SemesterSessionService>();
        }

        services.AddHostedService(provider => new DayLoopService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<IHostApplicationLifetime>(),
            mode is "--continue"));
    })
    .Build();

var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
if (!Console.IsInputRedirected)
{
    Console.WriteLine("Нажмите любую клавишу, чтобы остановить симуляцию.");
    _ = Task.Run(() =>
    {
        Console.ReadKey(true);
        lifetime.StopApplication();
    });
}

await host.RunAsync();
