namespace Truancy;

public sealed class DayPleasure
{
    private int _skipped;

    public bool Expelled { get; private set; }
    public int Total => Expelled ? 0 : 1 + _skipped;

    public void RecordLesson(bool attended, bool asked)
    {
        if (!attended)
        {
            Expelled |= asked;
            _skipped++;
        }
    }
}
