using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

public class TimeSlotService
{
    private readonly AppDbContext _db;
    public TimeSlotService(AppDbContext db) { _db = db; }

    /// <summary>Typical week for an activity, sorted Monday through Sunday and then by time.</summary>
    /// <remarks>The weekday is stored as text, so sorting takes place in memory.</remarks>
    public async Task<List<TimeSlot>> GetAll(ActivityType activity)
    {
        var slots = await _db.TimeSlots
            .Where(t => t.ActivityType == activity)
            .ToListAsync();

        return slots
            .OrderBy(t => ((int)t.DayOfWeek + 6) % 7)
            .ThenBy(t => t.StartTime)
            .ToList();
    }

    /// <summary>
    /// The centre has one pool. Returns a slot on the same day across all activities
    /// that starts less than <see cref="Session.DurationMinutes"/> minutes before or after <paramref name="start"/>.
    /// </summary>
    public async Task<TimeSlot?> FindOverlap(DayOfWeek day, TimeOnly start, int? exceptId = null)
    {
        var sameDay = await _db.TimeSlots
            .Where(t => t.DayOfWeek == day && t.Id != exceptId)
            .ToListAsync();

        return sameDay
            .OrderBy(t => t.StartTime)
            .FirstOrDefault(t =>
                Math.Abs((t.StartTime.ToTimeSpan() - start.ToTimeSpan()).TotalMinutes) < Session.DurationMinutes);
    }

    public async Task<TimeSlot> Create(ActivityType activity, DayOfWeek day, TimeOnly start)
    {
        var slot = new TimeSlot { ActivityType = activity, DayOfWeek = day, StartTime = start };
        _db.TimeSlots.Add(slot);
        await _db.SaveChangesAsync();
        return slot;
    }

    /// <summary>Existing generated sessions keep their original times.</summary>
    public async Task<TimeSlot?> Update(int id, ActivityType activity, DayOfWeek day, TimeOnly start)
    {
        var slot = await _db.TimeSlots.FindAsync(id);
        if (slot is null) return null;

        slot.ActivityType = activity;
        slot.DayOfWeek = day;
        slot.StartTime = start;
        await _db.SaveChangesAsync();
        return slot;
    }

    /// <summary>Existing generated sessions are kept and detached from the time slot.</summary>
    public async Task<bool> Delete(int id)
    {
        var slot = await _db.TimeSlots.FindAsync(id);
        if (slot is null) return false;

        _db.TimeSlots.Remove(slot);
        await _db.SaveChangesAsync();
        return true;
    }
}
