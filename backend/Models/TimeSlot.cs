namespace backend.Models;

public class TimeSlot
{
    public int Id { get; set; }
    public ActivityType ActivityType { get; set; }
    public DayOfWeek DayOfWeek { get; set; }     // Monday, Tuesday... (built-in .NET enum)
    public TimeOnly StartTime { get; set; }      // e.g. 18:30, a session always lasts 45 min

    public int? DefaultCoachId { get; set; }     // coach usually in charge, can be changed per session
    public User? DefaultCoach { get; set; }
}