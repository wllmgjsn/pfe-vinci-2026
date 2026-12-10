namespace backend.Models;

public enum Role { Admin, Client, Student }
public enum ActivityType { Aquabike, Aquagym, Aquapower }
public enum DurationUnit { Week, Month }
public enum SubscriptionStatus { PendingPayment, Inactive, Active, Expired, Refunded, Removed }
public enum PaymentMethod { Online, Cash, Card }
public enum SessionStatus { Scheduled, Cancelled }
public enum ReservationStatus { Confirmed, Cancelled, LateCancelled, Present, Absent }