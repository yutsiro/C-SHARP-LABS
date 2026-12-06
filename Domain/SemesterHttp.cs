namespace Truancy;

public static class SemesterHttp
{
    public const string HistoryUrl = "http://127.0.0.1:5100";
    public const string LessonRoute = "/sessions/{sessionId:guid}/days/{day:int}/lessons";

    public static string TeacherUrl(Subject subject) =>
        $"http://127.0.0.1:{5101 + Array.IndexOf(Subjects.All, subject)}";

    public static string LessonPath(Guid sessionId, int day) =>
        $"/sessions/{sessionId}/days/{day}/lessons";

    public static string ObservationPath(Guid sessionId, int day, Subject subject) =>
        $"{LessonPath(sessionId, day)}/{subject}";

    public static bool IsSchoolDay(int day) => day is >= 1 and <= SemesterSimulator.SemesterDays;
}

public sealed record Attendance(bool Attended);

public sealed record LessonObservation(bool Attended, bool Asked);
