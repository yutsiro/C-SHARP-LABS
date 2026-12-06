using Npgsql;
using Truancy;

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["QueueConnection"] is { Length: > 0 } queueConnection)
{
    builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(queueConnection));
    builder.Services.AddSingleton<LessonQueue>();
}

if (!Enum.TryParse<Subject>(builder.Configuration["Subject"], ignoreCase: true, out var subject)
    || !Enum.IsDefined(subject))
{
    throw new InvalidOperationException("Укажите предмет через --Subject.");
}

if (builder.Configuration["urls"] is null)
{
    builder.WebHost.UseUrls(SemesterHttp.TeacherUrl(subject));
}

builder.Services.AddHttpClient("History", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["HistoryUrl"] ?? SemesterHttp.HistoryUrl);
    client.Timeout = TimeSpan.FromSeconds(5);
});

var app = builder.Build();
var lessons = new TeacherLessons(
    subject, app.Services.GetRequiredService<IHttpClientFactory>(), app.Services.GetService<LessonQueue>());
app.MapPost(SemesterHttp.LessonRoute, lessons.RecordAsync);
app.Run();
