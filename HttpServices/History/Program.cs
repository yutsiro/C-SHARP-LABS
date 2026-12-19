using Npgsql;
using Truancy;

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["urls"] is null)
{
    builder.WebHost.UseUrls(SemesterHttp.HistoryUrl);
}

if (builder.Configuration["QueueConnection"] is { Length: > 0 } queueConnection)
{
    builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(queueConnection));
    builder.Services.AddSingleton<LessonQueue>();
    builder.Services.AddHostedService<LessonQueueConsumer>();
}

var app = builder.Build();
var queue = app.Services.GetService<LessonQueue>();
if (queue is not null)
{
    await queue.EnsureReadyAsync(app.Lifetime.ApplicationStopping);
}

app.MapHistory(queue);
app.Run();
