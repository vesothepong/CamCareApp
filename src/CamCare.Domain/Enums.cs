namespace CamCare.Domain;

// Member names map to the PostgreSQL enum values by snake_case, for example PaymentPending to payment_pending.
public enum UserRole { Customer, Provider, Admin }

public enum ProviderStatus { Draft, Pending, Verified, Rejected, Suspended }

public enum ProviderType { Individual, Company }

public enum DocStatus { Pending, Approved, Rejected }

public enum UserStatus { Active, Suspended, Deleted }

public enum BookingType { FixedPrice, QuoteBased }

public enum PriceModel { Fixed, Hourly, Quote }

public enum LineKind { Labor, Material, Extra, Inspection }

public enum QuotationStatus { Pending, Accepted, RevisionRequested, Rejected, Expired, Superseded }

public enum BookingStatus
{
    Requested,
    Accepted,
    InspectionScheduled,
    Quoted,
    PaymentPending,
    Paid,
    InProgress,
    AwaitingConfirmation,
    Completed,
    Declined,
    Expired,
    Rejected,
    Cancelled,
    Disputed,
    Refunded,
}

public enum PaymentStatus { Pending, Succeeded, Failed, Refunded, PartiallyRefunded }

public enum PaymentMethod { Khqr, Card }

public enum LedgerAccount { Customer, Platform, Provider, Gateway }

public enum LedgerDirection { Debit, Credit }

public enum LedgerEntryType { CustomerPayment, PlatformCommission, ProviderEarning, GatewayFee, Refund, Payout }

public enum MessageKind { Text, Photo, System, Quotation }
