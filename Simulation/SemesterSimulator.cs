namespace Truancy;

public sealed class SemesterSimulator
{
    public const int SemesterDays = 100;

    private readonly IReadOnlyDictionary<Subject, Teacher> _teachers;
    private readonly IRandomSource _random;
    private readonly ISkipStrategy _strategy;
    private readonly IStudentHistoryWriter _historyWriter;
    private readonly IReadOnlyStudentHistory _historyReader;
    private readonly int? _dayLimit;

    private Dictionary<Subject, bool> _yesterdayAsked = new();
    private int _day;
    private int _totalPleasure;
    private bool _expelled;
    private int _expulsionDay = -1;

    public SemesterSimulator(
        IReadOnlyDictionary<Subject, Teacher> teachers,
        IRandomSource random,
        ISkipStrategy strategy,
        IStudentHistoryWriter historyWriter,
        IReadOnlyStudentHistory historyReader,
        int? dayLimit = SemesterDays)
    {
        _teachers = teachers;
        _random = random;
        _strategy = strategy;
        _historyWriter = historyWriter;
        _historyReader = historyReader;
        _dayLimit = dayLimit;
    }

    public int Day => _day;
    public int TotalPleasure => _totalPleasure;
    public bool Expelled => _expelled;
    public int ExpulsionDay => _expulsionDay;
    public bool Finished => Expelled || Day >= _dayLimit;
    public double AveragePleasure => _day == 0 ? 0.0 : _totalPleasure / (double)_day;

    internal void Restore(int day, int totalPleasure, IReadOnlyDictionary<Subject, bool?> lastDay)
    {
        _day = day;
        _totalPleasure = totalPleasure;
        _yesterdayAsked = lastDay.ToDictionary(entry => entry.Key, entry => entry.Value == true);
    }

    public void AdvanceDay()
    {
        if (Finished)
        {
            return;
        }

        _day++;

        var plan = _strategy.DecideDay(_day, _historyReader);
        var decision = Subjects.All.Zip(plan)
            .ToDictionary(pair => pair.First, pair => pair.Second);

        var todayAsked = new Dictionary<Subject, bool>();
        var pleasure = new DayPleasure();

        foreach (var subject in Subjects.All)
        {
            var willAsk = _teachers[subject].WillAsk(_yesterdayAsked, _random);
            todayAsked[subject] = willAsk;

            var attended = decision[subject];
            pleasure.RecordLesson(attended, willAsk);
            if (attended)
            {
                _historyWriter.RecordAttended(_day, subject, willAsk);
            }
            else
            {
                _historyWriter.RecordSkipped(_day, subject);
            }

            if (pleasure.Expelled)
            {
                _expelled = true;
                _expulsionDay = _day;
                _totalPleasure = 0;
                return;
            }
        }

        _totalPleasure += pleasure.Total;
        _yesterdayAsked = todayAsked;
    }
}
