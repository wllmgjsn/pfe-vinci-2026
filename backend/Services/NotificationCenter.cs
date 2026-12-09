using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Services;

// Adds notifications to the context: the caller saves them with its own changes.
public static class NotificationCenter
{
	public static void Notify(AppDbContext db, int recipientId, string message) =>
		db.Notifications.Add(new Notification { RecipientId = recipientId, Message = message });

	public static Task NotifyClientAsync(
		AppDbContext db, int clientId, string message, CancellationToken cancellationToken) =>
		NotifyClientsAsync(db, [(clientId, message)], cancellationToken);

	public static async Task NotifyClientsAsync(
		AppDbContext db, IReadOnlyCollection<(int ClientId, string Message)> notices,
		CancellationToken cancellationToken)
	{
		if (notices.Count == 0) return;

		var clientIds = notices.Select(notice => notice.ClientId).Distinct().ToArray();
		var phoneContacts = await db.Users
			.Where(user => clientIds.Contains(user.Id) && user.Role == Role.Client
				&& !user.IsAnonymized && (user.Email == null || user.Email == "")
				&& user.PhoneNumber != null && user.PhoneNumber != "")
			.Select(user => new { user.Id, user.FirstName, user.LastName, user.PhoneNumber })
			.ToDictionaryAsync(user => user.Id, cancellationToken);

		var studentIds = phoneContacts.Count == 0 ? [] : await db.Users
			.Where(user => user.Role == Role.Student && user.IsActive)
			.Select(user => user.Id)
			.ToListAsync(cancellationToken);

		foreach (var (clientId, message) in notices)
		{
			Notify(db, clientId, message);
			if (!phoneContacts.TryGetValue(clientId, out var contact)) continue;

			var callReminder = $"Client à appeler : {contact.FirstName} {contact.LastName} ({contact.PhoneNumber}). " +
				$"Information à transmettre : {message}";
			if (callReminder.Length > Notification.MaxMessageLength)
			{
				var length = Notification.MaxMessageLength - 1;
				if (char.IsHighSurrogate(callReminder[length - 1])) length--;
				callReminder = callReminder[..length] + "…";
			}

			foreach (var studentId in studentIds)
			{
				Notify(db, studentId, callReminder);
			}
		}
	}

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
}