using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Truancy;

var resume = args.Contains("--continue");
using var host = Host.CreateDefaultBuilder(args.Where(arg => arg != "--continue").ToArray())
    .ConfigureLogging(logging => logging.AddFilter("Microsoft", LogLevel.Error))
    .ConfigureServices((context, services) =>
    {
        var connectionString = context.Configuration["ConnectionStrings:Truancy"]
            ?? throw new InvalidOperationException("Задайте строку подключения ConnectionStrings__Truancy.");
        services.AddDbContext<SemesterDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<ISkipStrategy, ReconStrategy>();
        services.AddScoped<SemesterSessionService>();
        services.AddHostedService(provider => new DayLoopService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<IHostApplicationLifetime>(),
            resume));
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
