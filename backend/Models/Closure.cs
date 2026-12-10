namespace backend.Models;

public class Closure
{
    public int Id { get; set; }
    public DateOnly StartDate { get; set; }      // first closed day
    public DateOnly EndDate { get; set; }        // last closed day (same as StartDate for a single day)
    public string? Reason { get; set; }          // e.g. "Christmas holidays", "Bank holiday"

    /// <summary>Closed activity. A null value means the closure applies to all activities.</summary>
    public ActivityType? ActivityType { get; set; }
}