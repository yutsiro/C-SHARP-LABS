using System.Collections.Concurrent;
using Truancy;

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["urls"] is null)
{
    builder.WebHost.UseUrls(SemesterHttp.HistoryUrl);
}

var app = builder.Build();
var observations = new ConcurrentDictionary<(Guid SessionId, int Day, Subject Subject), LessonObservation>();
var lessons = app.MapGroup(SemesterHttp.LessonRoute + "/{subject}");

lessons.MapGet("/previous", IResult (Guid sessionId, int day, Subject subject) =>
{
    if (!SemesterHttp.IsSchoolDay(day) || !Enum.IsDefined(subject))
    {
        return TypedResults.BadRequest();
    }

    if (day == 1)
    {
        return TypedResults.Ok(false);
    }

    return observations.TryGetValue((sessionId, day - 1, subject), out var observation)
        ? TypedResults.Ok(observation.Asked)
        : TypedResults.NotFound();
});

lessons.MapPut("", IResult (Guid sessionId, int day, Subject subject, LessonObservation observation) =>
{
    if (!SemesterHttp.IsSchoolDay(day) || !Enum.IsDefined(subject))
    {
        return TypedResults.BadRequest();
    }

    var saved = observations.GetOrAdd((sessionId, day, subject), observation);
    return saved.Attended == observation.Attended
        ? TypedResults.Ok(saved)
        : TypedResults.Conflict();
});

app.Run();
