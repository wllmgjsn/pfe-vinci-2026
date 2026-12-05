namespace backend.Models;

public enum Role { Admin, Client, Student, Coach }
public enum ActivityType { Aquabike, Aquagym, Aquapower }
public enum DurationUnit { Week, Month }
public enum SubscriptionStatus { PendingPayment, Upcoming, Active, Expired }
public enum PaymentMethod { Online, Cash, Card }
public enum SessionStatus { Scheduled, Cancelled }
public enum ReservationStatus { Confirmed, Cancelled, Present, Absent }