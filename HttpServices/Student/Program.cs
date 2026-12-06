using Microsoft.Extensions.Configuration;
using Truancy;

var configuration = new ConfigurationBuilder().AddEnvironmentVariables().AddCommandLine(args).Build();
var interval = configuration.GetValue("DayIntervalMilliseconds", 5000);
if (interval < 0)
{
    Console.Error.WriteLine("DayIntervalMilliseconds должен быть не меньше нуля.");
    return 1;
}

var teachers = Subjects.All.ToDictionary(
    subject => subject,
    subject => new Uri(configuration[$"Teachers:{subject}"] ?? SemesterHttp.TeacherUrl(subject)));
using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
using var stopping = new CancellationTokenSource();

void Stop(object? sender, ConsoleCancelEventArgs eventArgs)
{
    eventArgs.Cancel = true;
    stopping.Cancel();
}

Console.CancelKeyPress += Stop;
try
{
    await new StudentSemester(client, teachers, interval).RunAsync(stopping.Token);
    return 0;
}
catch (OperationCanceledException) when (stopping.IsCancellationRequested)
{
    return 0;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Преподаватель не ответил вовремя.");
    return 1;
}
catch (HttpRequestException exception)
{
    Console.Error.WriteLine($"Не удалось получить ответ преподавателя. {exception.Message}");
    return 1;
}
finally
{
    Console.CancelKeyPress -= Stop;
}
