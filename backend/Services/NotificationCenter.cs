using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

// Adds notifications to the context: the caller saves them with its own changes.
public static class NotificationCenter
{
	public static void Notify(AppDbContext db, int recipientId, string message) =>
		db.Notifications.Add(new Notification { RecipientId = recipientId, Message = message });

	// Every admin and student.
	public static async Task NotifyStaffAsync(AppDbContext db, string message, CancellationToken cancellationToken)
	{
		var staffIds = await db.Users
			.Where(user => user.Role == Role.Admin || user.Role == Role.Student)
			.Select(user => user.Id)
			.ToListAsync(cancellationToken);

		foreach (var staffId in staffIds)
		{
			Notify(db, staffId, message);
		}
	}

	// Admins only.
	public static async Task NotifyAdminsAsync(AppDbContext db, string message, CancellationToken cancellationToken)
	{
		var adminIds = await db.Users
			.Where(user => user.Role == Role.Admin)
			.Select(user => user.Id)
			.ToListAsync(cancellationToken);

		foreach (var adminId in adminIds)
		{
			Notify(db, adminId, message);
		}
	}

	// UC51: students phone the clients who cannot be reached otherwise.
	public static async Task NotifyStudentsAsync(AppDbContext db, string message, CancellationToken cancellationToken)
	{
		var studentIds = await db.Users
			.Where(user => user.Role == Role.Student && user.IsActive)
			.Select(user => user.Id)
			.ToListAsync(cancellationToken);

		foreach (var studentId in studentIds)
		{
			Notify(db, studentId, message);
		}
	}
}