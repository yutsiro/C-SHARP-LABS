using System.Net.Http.Json;

namespace Truancy;

internal sealed class StudentSemester(HttpClient client, IReadOnlyDictionary<Subject, Uri> teachers, int interval)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var sessionId = Guid.NewGuid();
        var strategy = new ReconStrategy();
        var history = new History();
        var pleasure = 0;

        Console.WriteLine($"Семестр {sessionId}");
        for (var day = 1; day <= SemesterSimulator.SemesterDays; day++)
        {
            var plan = strategy.DecideDay(day, history);
            var dayPleasure = new DayPleasure();
            var path = SemesterHttp.LessonPath(sessionId, day);
            foreach (var (subject, attended) in Subjects.All.Zip(plan))
            {
                using var response = await client.PostAsJsonAsync(
                    new Uri(teachers[subject], path), new Attendance(attended), cancellationToken);
                response.EnsureSuccessStatusCode();
                var asked = await response.Content.ReadFromJsonAsync<bool>(cancellationToken);

                dayPleasure.RecordLesson(attended, asked);
                if (attended)
                {
                    history.RecordAttended(day, subject, asked);
                }
                else
                {
                    history.RecordSkipped(day, subject);
                    if (dayPleasure.Expelled)
                    {
                        Console.WriteLine($"День {day}: всего 0, в среднем 0{Environment.NewLine}Студент вылетел.");
                        return;
                    }
                }
            }

            pleasure += dayPleasure.Total;
            Console.WriteLine($"День {day}: всего {pleasure}, в среднем {(double)pleasure / day:F2}");
            if (day < SemesterSimulator.SemesterDays && interval > 0)
            {
                await Task.Delay(interval, cancellationToken);
            }
        }

        Console.WriteLine("Семестр завершён.");
    }
}
